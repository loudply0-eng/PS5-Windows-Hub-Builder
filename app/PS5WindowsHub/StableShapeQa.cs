#if QA_STABLE_SHAPE
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PS5WindowsHub;

internal static class StableShapeQa
{
    internal const string Branch = "refs/heads/qa/ps5-stable-shape-017-20261226";
    internal const string GuestRoot = @"C:\QARuntime\Candidate017";
    private const string Exe = "PS5-Windows-Hub.exe";
    private const string Dll = "PS5-Windows-Hub.dll";
    private const string Zip = "PS5-Windows-Hub-0.1.7.zip";

    private static bool Equal(string? a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    private static string BasePath=>Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
    internal static bool IsHostedContract()
    {
        if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")!="true" ||
           Environment.GetEnvironmentVariable("RUNNER_OS")!="Windows" ||
           Environment.GetEnvironmentVariable("GITHUB_REPOSITORY")!="loudply0-eng/PS5-Windows-Hub-Builder" ||
           Environment.GetEnvironmentVariable("GITHUB_REF")!=Branch) return false;
        string? workspace=Environment.GetEnvironmentVariable("GITHUB_WORKSPACE");
        return !string.IsNullOrWhiteSpace(workspace)&&Equal(BasePath,Path.Combine(workspace,"qa-stage")) &&
            Equal(Environment.ProcessPath,Path.Combine(BasePath,Exe));
    }

    internal static bool IsGuestRuntime(string[] args)
    {
        if(!Equal(Environment.UserName,"WDAGUtilityAccount") || !Equal(BasePath,GuestRoot) ||
            !Equal(Environment.ProcessPath,Path.Combine(GuestRoot,Exe)))return false;
        try
        {
            for(DirectoryInfo? d=new(GuestRoot);d is not null;d=d.Parent)
                if(!d.Exists||(d.Attributes&FileAttributes.ReparsePoint)!=0)return false;
            // Do not assume a guest is isolated just because the user name matches.
            foreach(var ni in NetworkInterface.GetAllNetworkInterfaces())
                if(ni.OperationalStatus==OperationalStatus.Up && ni.GetIPProperties().GatewayAddresses.Any(g=>
                    !g.Address.Equals(System.Net.IPAddress.Any)&&!g.Address.Equals(System.Net.IPAddress.IPv6Any)))return false;
            var config=SandboxRuntimeConfig.Parse(args);
            return config?.StateShadowPin is not null;
        }
        catch{return false;}
    }

    internal static int RunHostedContract()
    {
        if(!IsHostedContract())return 91;
        var workspace=Environment.GetEnvironmentVariable("GITHUB_WORKSPACE")!;
        var receiptDir=Path.Combine(workspace,"qa-receipt");
        var package=Path.Combine(workspace,"qa-package",Zip);
        var report=Path.Combine(receiptDir,"ps5-stable-shape-qa-receipt.json");
        try
        {
            if(Directory.Exists(receiptDir))throw new InvalidDataException("Receipt root already exists.");
            // The compiled self-contained executable itself enters the real existing 149 UI assertions.
            if(DiagnosticsSettingsQa.Run()!=0)return 92;
            var self=Assembly.GetExecutingAssembly().GetName();
            var sibling=AssemblyName.GetAssemblyName(Path.Combine(BasePath,Dll));
            if(self.Name!="PS5-Windows-Hub"||sibling.Name!=self.Name||self.Version?.ToString()!="0.1.7.0"||sibling.Version!=self.Version)
                throw new InvalidDataException("Assembly identity mismatch.");
            var exeMeta=FileVersionInfo.GetVersionInfo(Path.Combine(BasePath,Exe));
            if(exeMeta.FileMajorPart!=0||exeMeta.FileMinorPart!=1||exeMeta.FileBuildPart!=7||
                exeMeta.ProductName?.Contains("QA Sandbox Only",StringComparison.Ordinal)!=true)
                throw new InvalidDataException("Executable QA identity mismatch.");
            var actualNames=Directory.GetFiles(BasePath).Select(Path.GetFileName).OrderBy(n=>n,StringComparer.Ordinal).ToArray();
            if(!actualNames.SequenceEqual(new[]{Dll,Exe}))throw new InvalidDataException("Exactly two staged files required.");
            string Hash(string p){using var f=File.OpenRead(p);return Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();}
            var pins=new[]{Exe,Dll}.Select(n=>new OfflineMemberPin(n,new FileInfo(Path.Combine(BasePath,n)).Length,Hash(Path.Combine(BasePath,n)))).ToArray();
            if(pins[0].Size<50000000||pins[1].Size<100000)throw new InvalidDataException("Expected actual self-contained EXE and managed DLL.");
            var digest=Hash(package);var size=new FileInfo(package).Length;
            var manifest=JsonSerializer.SerializeToUtf8Bytes(new {
                version="0.1.7",minimum_supported_version="0.1.6",asset_name=Zip,
                asset_url=OracleOriginalOfflineVerifier.QaOrigin+"releases/v0.1.7/"+Zip,
                size_bytes=size,sha256=digest,release_notes="Source-built QA Sandbox-only package. NOT an official update."
            });
            using var ephemeral=ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var pub=ephemeral.ExportSubjectPublicKeyInfo();
            var signature=Encoding.ASCII.GetBytes(Convert.ToBase64String(ephemeral.SignData(manifest,HashAlgorithmName.SHA256,DSASignatureFormat.Rfc3279DerSequence)));
            using var stream=File.OpenRead(package);
            var verified=OracleOriginalOfflineVerifier.VerifyQaFuturePackage(manifest,signature,pub,stream,"0.1.6",pins);
            if(!verified.PackageVerified||verified.VerifiedMemberCount!=2||verified.InstallAllowed||verified.PublicationAllowed)
                throw new InvalidDataException("QA package verification failed.");
            bool Rejected(Action a){try{a();return false;}catch(Exception ex) when(ex is CryptographicException or InvalidDataException){return true;}}
            var original=Convert.FromBase64String(UpdateTrust.PublicKeyBase64);
            if(OracleOriginalOfflineVerifier.Sha(original)!=OracleOriginalOfflineVerifier.PublicSpkiSha||
                !Rejected(()=>OracleOriginalOfflineVerifier.VerifyDetached(manifest,signature,original))||
                !Rejected(()=>OracleOriginalOfflineVerifier.VerifyOriginalMetadata(manifest,signature,"0.1.6"))||
                !Rejected(()=>OracleOriginalOfflineVerifier.VerifyQaFutureMetadata(manifest,signature,original,"0.1.6"))||
                !Rejected(()=>OracleOriginalOfflineVerifier.VerifyQaFutureMetadata(manifest,signature,pub,"0.1.8")))
                throw new InvalidDataException("Trust isolation or rollback negative failed.");
            var tampered=pins.ToArray();tampered[0]=tampered[0] with {Sha256=new string('0',64)};
            if(!Rejected(()=>OracleOriginalOfflineVerifier.VerifyQaFuturePackage(manifest,signature,pub,stream,"0.1.6",tampered)))
                throw new InvalidDataException("Member mutation not rejected.");
            Directory.CreateDirectory(receiptDir);
            File.WriteAllText(report,JsonSerializer.Serialize(new {
                scope="Source-built self-contained stable identity shape, QA only; not an original update",
                assembly_name=self.Name,assembly_version=self.Version.ToString(),exe_product=exeMeta.ProductName,
                ui_assertions=149,actual_self_contained_exe_entrypoint=true,package_bytes=size,package_sha256=digest,
                members=pins,qa_signature_verified=true,qa_key_rejected_by_original=true,original_key_rejected_by_qa=true,
                rollback_rejected=true,wrong_member_pin_rejected=true,production_key_access=false,install_allowed=false,
                publication_allowed=false,actual_original_upgrade_proven=false,full_original_functional_parity=false,
                fixture_library_persistence_tested=true,marker="QA_STABLE_SHAPE_017_TWO_MEMBERS_AUTHENTICATED_NO_RELEASE_NO_UPGRADE"
            },new JsonSerializerOptions{WriteIndented=true}),new UTF8Encoding(false));
            return 0;
        }
        catch(Exception ex)
        {
            Console.Error.WriteLine(ex.GetType().Name+": "+ex.Message);
            return 93;
        }
    }
}
#endif
