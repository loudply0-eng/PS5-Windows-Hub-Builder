using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PS5WindowsHub;

internal sealed record OfflineUpdateMetadata(string Version, string MinimumVersion, string AssetName, string AssetUrl,
    long Size, string Sha256, string ReleaseNotes);
internal sealed record OfflineMemberPin(string Name,long Size,string Sha256);
internal sealed record OfflineUpdateReceipt(OfflineUpdateMetadata Metadata, string TrustDomain,
    bool ManifestAuthenticated, bool PackageVerified, int VerifiedMemberCount)
{
    internal bool InstallAllowed => false;
    internal bool PublicationAllowed => false;
}

internal static class OracleOriginalOfflineVerifier
{
    internal const string Origin = "https://updates.mahmoudaljuorany.store/ps5-windows/stable/";
    internal const string QaOrigin = "https://qa.invalid/ps5-windows/test/";
    internal const string PublicSpkiSha = "773d9d46e3f8904cacdf4b4bcf0ac415db529c2dc11d1b827cc3ca1edb2bca6d";
    internal const string OriginalZipSha = "4dfe10e04c87ee96e613df3c691ed57269547e2f6b2f5289a6a56a88474de22c";
    internal const long OriginalZipSize = 85097689;
    internal const string OriginalManifestSha = "bb820902c17802b5373c2dbd91cb3f4a923330d180de891b1d1fe8cf9caf02d0";
    internal const string OriginalSignatureSha = "0871569c9ac977c55e412d2ba5ac6f8321a5a975b32b858bfd707008d90d3e58";
    private static readonly OfflineMemberPin[] OriginalMembers =
    {
        new("PS5-Windows-Hub.exe",162698240,"b15efd0d5b8f0aee5bda2a2be97da01b07f57559d2546fcb218fabfc6a47a0eb"),
        new("PS5-Windows-Hub.dll",252416,"31d5c08ade1fee27937cb73a80e9a3a2bdb0f4c74ecac289aa0a63aab41fced1")
    };
    private static readonly HashSet<string> Fields = new(StringComparer.Ordinal)
    { "version","minimum_supported_version","asset_name","asset_url","size_bytes","sha256","release_notes" };
    private static string Hex(byte[] b)=>Convert.ToHexString(b).ToLowerInvariant();
    internal static string Sha(ReadOnlySpan<byte> b)=>Hex(SHA256.HashData(b));
    private static Version StableVersion(string s)
    {
        if(!Regex.IsMatch(s,@"\A(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\z",RegexOptions.CultureInvariant) ||
            !Version.TryParse(s,out var v)) throw new CryptographicException("Version format rejected.");
        return v;
    }

    // The original trust method NEVER receives a caller-supplied key.
    internal static OfflineUpdateReceipt VerifyOriginalMetadata(byte[] manifest,byte[] signature,string installedVersion)
    {
        if(manifest.Length!=379 || Sha(manifest)!=OriginalManifestSha ||
            signature.Length!=96 || Sha(signature)!=OriginalSignatureSha)
            throw new CryptographicException("Exact authenticated original metadata pin mismatch.");
        var pub=Convert.FromBase64String(UpdateTrust.PublicKeyBase64);
        if(Sha(pub)!=PublicSpkiSha)throw new CryptographicException("Original public trust anchor mismatch.");
        VerifyDetached(manifest,signature,pub);
        var m=ValidateContract(manifest,installedVersion,Origin);
        if(m.Version!="0.1.6" || m.MinimumVersion!="0.1.5" || m.Size!=OriginalZipSize || m.Sha256!=OriginalZipSha ||
            m.ReleaseNotes!="Version metadata only. No feature or engine changes.")
            throw new CryptographicException("Original release identity mismatch.");
        return new(m,"ORIGINAL_ORACLE_016",true,false,0);
    }

    internal static OfflineUpdateReceipt VerifyOriginalPackage(byte[] manifest,byte[] signature,Stream zip,string installedVersion)
    {
        var result=VerifyOriginalMetadata(manifest,signature,installedVersion);
        int n=VerifyPackage(zip,result.Metadata,OriginalMembers);
        return result with {PackageVerified=true,VerifiedMemberCount=n};
    }

    // Independent detached-crypto fixture helper; not a trust path and cannot accept/publish a package.
    internal static void VerifyDetached(byte[] manifest,byte[] signature,byte[] publicSpki)
    {
        if(manifest.Length is <=0 or >65536 || signature.Length is <=0 or >256 || publicSpki.Length is <=0 or >512)
            throw new CryptographicException("Bounded signature inputs required.");
        byte[] sig;
        try{
            if(signature.Any(x=>x>127))throw new FormatException();
            sig=Convert.FromBase64String(Encoding.ASCII.GetString(signature).Trim());
        }catch(FormatException){throw new CryptographicException("Malformed signature.");}
        if(sig.Length is <8 or >72)throw new CryptographicException("Invalid P-256 DER signature length.");
        using var e=ECDsa.Create();
        e.ImportSubjectPublicKeyInfo(publicSpki,out var read);
        if(read!=publicSpki.Length || e.KeySize!=256 || e.ExportParameters(false).Curve.Oid.Value!="1.2.840.10045.3.1.7" ||
            !e.VerifyData(manifest,sig,HashAlgorithmName.SHA256,DSASignatureFormat.Rfc3279DerSequence))
            throw new CryptographicException("Detached signature rejected.");
    }

    // Semantic validation without network requests; used by two separately gated trust domains.
    internal static OfflineUpdateMetadata ValidateContract(byte[] manifest,string installedVersion,string origin)
    {
        if(origin!=Origin && origin!=QaOrigin)throw new CryptographicException("Unknown test contract.");
        if(manifest.Length is <=0 or >65536)throw new CryptographicException("Bounded manifest required.");
        try{
            using var json=JsonDocument.Parse(manifest,new JsonDocumentOptions {MaxDepth=4,AllowTrailingCommas=false,CommentHandling=JsonCommentHandling.Disallow});
            if(json.RootElement.ValueKind!=JsonValueKind.Object)throw new JsonException();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var p in json.RootElement.EnumerateObject())
                if(!Fields.Contains(p.Name)||!seen.Add(p.Name))throw new JsonException("Unknown or duplicate property.");
            if(!seen.SetEquals(Fields))throw new JsonException("Required fields missing.");
            string Str(string n)=>json.RootElement.GetProperty(n).GetString()??throw new JsonException();
            var version=Str("version");var minimum=Str("minimum_supported_version");var name=Str("asset_name");
            var url=Str("asset_url");var sha=Str("sha256");var notes=Str("release_notes");
            var size=json.RootElement.GetProperty("size_bytes").GetInt64();
            var v=StableVersion(version);var min=StableVersion(minimum);var installed=StableVersion(installedVersion);
            if(v<min || min>installed || v<installed)throw new CryptographicException("Rollback or unsupported minimum version.");
            if(name!="PS5-Windows-Hub-"+version+".zip" || url!=origin+"releases/v"+version+"/"+name ||
                !Uri.TryCreate(url,UriKind.Absolute,out var uri) || uri.Scheme!="https" || uri.Port!=443 ||
                uri.UserInfo.Length!=0 || uri.Query.Length!=0 || uri.Fragment.Length!=0)
                throw new CryptographicException("Exact channel or asset path rejected.");
            if(size is <=0 or >1073741824 || !Regex.IsMatch(sha,@"\A[0-9a-f]{64}\z") ||
                Encoding.UTF8.GetByteCount(notes)>16384)throw new CryptographicException("Invalid asset bounds.");
            return new(version,minimum,name,url,size,sha,notes);
        }catch(Exception ex) when(ex is JsonException or InvalidOperationException or FormatException or OverflowException)
        {throw new CryptographicException("Manifest schema invalid.");}
    }

    // Synthetic future QA trust only. No actual original signing key or URL can be accepted here.
    internal static OfflineUpdateReceipt VerifyQaFutureMetadata(byte[] manifest,byte[] signature,byte[] ephemeralQaPublicSpki,string installedVersion)
    {
        if(Sha(ephemeralQaPublicSpki)==PublicSpkiSha)throw new CryptographicException("Original key prohibited on QA trust path.");
        VerifyDetached(manifest,signature,ephemeralQaPublicSpki);
        var m=ValidateContract(manifest,installedVersion,QaOrigin);
        return new(m,"SYNTHETIC_QA_ONLY",true,false,0);
    }

    internal static OfflineUpdateReceipt VerifyQaFuturePackage(byte[] manifest,byte[] signature,byte[] ephemeralQaPublicSpki,
        Stream inertZip,string installedVersion,IReadOnlyList<OfflineMemberPin> inertPins)
    {
        var m=VerifyQaFutureMetadata(manifest,signature,ephemeralQaPublicSpki,installedVersion);
        int n=VerifyPackage(inertZip,m.Metadata,inertPins);
        return m with {PackageVerified=true,VerifiedMemberCount=n};
    }

    private static int VerifyPackage(Stream zip,OfflineUpdateMetadata m,IReadOnlyList<OfflineMemberPin> pins)
    {
        if(!zip.CanSeek||!zip.CanRead||zip.Length!=m.Size||m.Size is <=0 or >1073741824)
            throw new InvalidDataException("Archive size mismatch.");
        zip.Position=0;
        if(Hex(SHA256.HashData(zip))!=m.Sha256)throw new CryptographicException("Archive digest mismatch.");
        var expected=new Dictionary<string,OfflineMemberPin>(StringComparer.Ordinal);
        foreach(var p in pins)
            if(!expected.TryAdd(p.Name,p)||p.Size is <1 or >536870912||!Regex.IsMatch(p.Sha256,@"\A[0-9a-f]{64}\z"))throw new InvalidDataException("Member pins invalid.");
        if(expected.Count!=2||!expected.ContainsKey("PS5-Windows-Hub.exe")||!expected.ContainsKey("PS5-Windows-Hub.dll"))
            throw new InvalidDataException("Exactly two original root-named members required.");
        zip.Position=0;
        using var archive=new ZipArchive(zip,ZipArchiveMode.Read,leaveOpen:true);
        if(archive.Entries.Count!=2)throw new InvalidDataException("Wrong member count.");
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in archive.Entries)
        {
            uint attrs=unchecked((uint)entry.ExternalAttributes);
            uint kind=(attrs>>16)&0xf000;
            if((attrs&0x400)!=0||kind is not (0 or 0x8000)||!expected.TryGetValue(entry.FullName,out var pin)||
                !seen.Add(entry.FullName)||entry.Length!=pin.Size)
                throw new InvalidDataException("Wrong, linked, duplicate or unsafe package member.");
            using var member=entry.Open();
            if(Hex(SHA256.HashData(member))!=pin.Sha256)throw new CryptographicException("Member digest mismatch.");
        }
        if(seen.Count!=2)throw new InvalidDataException("Missing package members.");
        return seen.Count;
    }

    // Fixed local guest mapping. No arbitrary path selector, no HTTP client, extraction or installation.
    private static FileStream OpenLocalGuestInput(string name)
    {
        if(!string.Equals(Environment.UserName,"WDAGUtilityAccount",StringComparison.OrdinalIgnoreCase)||
            name is not ("manifest.json" or "manifest.sig.base64" or "PS5-Windows-Hub-0.1.6.zip"))
            throw new InvalidDataException("Explicit offline guest scope required.");
        const string root=@"C:\QaInputs";
        for(DirectoryInfo? d=new(root);d is not null;d=d.Parent)
            if((d.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Linked input root rejected.");
        string file=Path.Combine(root,name);
        if((File.GetAttributes(file)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)
            throw new InvalidDataException("Linked or non-file input rejected.");
        return new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
    }

    internal static OfflineUpdateReceipt VerifyOriginalGuestInputs()
    {
        static byte[] ReadExactBounded(Stream f,int n){
            if(f.Length!=n)throw new InvalidDataException("Input size mismatch.");
            var b=new byte[n];f.ReadExactly(b);if(f.ReadByte()!=-1)throw new InvalidDataException("Input changed.");return b;
        }
        using var m=OpenLocalGuestInput("manifest.json");using var s=OpenLocalGuestInput("manifest.sig.base64");
        var raw=ReadExactBounded(m,379);var sig=ReadExactBounded(s,96);
        // Authenticate before even opening the package.
        VerifyOriginalMetadata(raw,sig,"0.1.6");
        using var zip=OpenLocalGuestInput("PS5-Windows-Hub-0.1.6.zip");
        return VerifyOriginalPackage(raw,sig,zip,"0.1.6");
    }
}
