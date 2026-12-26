using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PS5WindowsHub;

internal static class OracleOriginalOfflineVerifierQa
{
    // Exact bytes of anonymous public stable metadata observed 2026-12-26.
    // No original signing private key, real release ZIP or game is included in this CI fixture.
    internal static readonly byte[] OriginalManifest=Convert.FromBase64String("eyJ2ZXJzaW9uIjoiMC4xLjYiLCJtaW5pbXVtX3N1cHBvcnRlZF92ZXJzaW9uIjoiMC4xLjUiLCJhc3NldF9uYW1lIjoiUFM1LVdpbmRvd3MtSHViLTAuMS42LnppcCIsImFzc2V0X3VybCI6Imh0dHBzOi8vdXBkYXRlcy5tYWhtb3VkYWxqdW9yYW55LnN0b3JlL3BzNS13aW5kb3dzL3N0YWJsZS9yZWxlYXNlcy92MC4xLjYvUFM1LVdpbmRvd3MtSHViLTAuMS42LnppcCIsInNpemVfYnl0ZXMiOjg1MDk3Njg5LCJzaGEyNTYiOiI0ZGZlMTBlMDRjODdlZTk2ZTYxM2RmM2M2OTFlZDU3MjY5NTQ3ZTJmNmIyZjUyODlhNmE1NmE4ODQ3NGRlMjJjIiwicmVsZWFzZV9ub3RlcyI6IlZlcnNpb24gbWV0YWRhdGEgb25seS4gTm8gZmVhdHVyZSBvciBlbmdpbmUgY2hhbmdlcy4ifQ==");
    internal static readonly byte[] OriginalSignature=Convert.FromBase64String("TUVVQ0lRQ1BEYklRZys5NWhnTmt4eVlsb3NZeXFqNHhDMlUvTVhIT2dST3B1K0U4Y2dJZ1NSekpMTkl1MmVmZWNmdHdGVVRFMmcwV3B1cVAycTRrQ1o2NGwzNitkd289");

    internal static int RunSynthetic()
    {
        int count=0;
        void Require(bool good,string name){if(!good)throw new InvalidOperationException(name);count++;}
        bool Reject(Action operation){
            try{operation();return false;}
            catch(Exception ex) when(ex is CryptographicException or InvalidDataException){return true;}
        }
        byte[] Bytes(string s)=>Encoding.UTF8.GetBytes(s);
        var original=OracleOriginalOfflineVerifier.VerifyOriginalMetadata(OriginalManifest,OriginalSignature,"0.1.6");
        Require(original.ManifestAuthenticated && !original.PackageVerified && !original.InstallAllowed && !original.PublicationAllowed &&
            original.Metadata.Version=="0.1.6" && original.Metadata.MinimumVersion=="0.1.5" &&
            original.Metadata.Size==85097689 && original.Metadata.Sha256==OracleOriginalOfflineVerifier.OriginalZipSha,
            "exact authentic original metadata, package verification NOT claimed without ZIP");
        var pub=Convert.FromBase64String(UpdateTrust.PublicKeyBase64);
        Require(OracleOriginalOfflineVerifier.Sha(pub)==OracleOriginalOfflineVerifier.PublicSpkiSha,"original public anchor exact");
        var m2=OriginalManifest.ToArray();m2[^2]^=1;var s2=OriginalSignature.ToArray();s2[10]=(byte)(s2[10]=='A'?'B':'A');
        Require(Reject(()=>OracleOriginalOfflineVerifier.VerifyOriginalMetadata(m2,OriginalSignature,"0.1.6")),"altered original manifest pin rejected");
        Require(Reject(()=>OracleOriginalOfflineVerifier.VerifyOriginalMetadata(OriginalManifest,s2,"0.1.6")),"altered original signature pin rejected");
        Require(Reject(()=>OracleOriginalOfflineVerifier.VerifyDetached(m2,OriginalSignature,pub)) &&
            Reject(()=>OracleOriginalOfflineVerifier.VerifyDetached(OriginalManifest,s2,pub)),"underlying original cryptographic tamper rejection");
        Require(Reject(()=>OracleOriginalOfflineVerifier.VerifyOriginalMetadata(OriginalManifest,OriginalSignature,"0.1.7")),"genuinely signed older original rejected for rollback");
        Require(Reject(()=>OracleOriginalOfflineVerifier.VerifyOriginalMetadata(OriginalManifest,OriginalSignature,"0.1.4")),"genuinely signed original rejects unsupported minimum");
        Require(Reject(()=>OracleOriginalOfflineVerifier.ValidateContract(Bytes(Encoding.UTF8.GetString(OriginalManifest)
            .Replace("updates.mahmoudaljuorany.store","wrong.invalid")),"0.1.6",OracleOriginalOfflineVerifier.Origin)),"semantic wrong original channel rejected");
        using var missingZip=new MemoryStream();
        Require(Reject(()=>OracleOriginalOfflineVerifier.VerifyOriginalPackage(OriginalManifest,OriginalSignature,missingZip,"0.1.6")),"original package proof cannot pass with missing ZIP");

        // Synthetic future QA: inert marker bytes, not PE executables and never installed or run.
        var markerExe=Bytes("synthetic QA marker, not executable");var markerDll=Bytes("synthetic QA library marker");
        var pins=new[]{new OfflineMemberPin("PS5-Windows-Hub.exe",markerExe.LongLength,OracleOriginalOfflineVerifier.Sha(markerExe)),
            new OfflineMemberPin("PS5-Windows-Hub.dll",markerDll.LongLength,OracleOriginalOfflineVerifier.Sha(markerDll))};
        byte[] Zip(params (string Name,byte[] Bytes,int Attrs)[] entries)
        {
            using var ms=new MemoryStream();
            using(var z=new ZipArchive(ms,ZipArchiveMode.Create,leaveOpen:true)){
                foreach(var e in entries){var entry=z.CreateEntry(e.Name,CompressionLevel.NoCompression);entry.ExternalAttributes=e.Attrs;
                    using var target=entry.Open();target.Write(e.Bytes);}
            }
            return ms.ToArray();
        }
        using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var qaPub=key.ExportSubjectPublicKeyInfo();
        byte[] Sig(byte[] manifest)=>Bytes(Convert.ToBase64String(key.SignData(manifest,HashAlgorithmName.SHA256,DSASignatureFormat.Rfc3279DerSequence)));
        byte[] Manifest(byte[] zip,string version="0.1.7",string minimum="0.1.6",string origin=OracleOriginalOfflineVerifier.QaOrigin,
            string? overrideName=null,string? overrideUrl=null){
            var name=overrideName??"PS5-Windows-Hub-"+version+".zip";
            return JsonSerializer.SerializeToUtf8Bytes(new {
                version,minimum_supported_version=minimum,asset_name=name,
                asset_url=overrideUrl??origin+"releases/v"+version+"/"+name,
                size_bytes=zip.LongLength,sha256=OracleOriginalOfflineVerifier.Sha(zip),
                release_notes="Synthetic QA test only; never install."
            });
        }
        var good=Zip(("PS5-Windows-Hub.exe",markerExe,0),("PS5-Windows-Hub.dll",markerDll,0));
        var qm=Manifest(good);var qs=Sig(qm);
        OfflineUpdateReceipt QCheck(byte[] data,byte[]? manifest=null,string installed="0.1.6",
            IReadOnlyList<OfflineMemberPin>? members=null)
        {
            manifest??=Manifest(data);
            using var ms=new MemoryStream(data,false);
            return OracleOriginalOfflineVerifier.VerifyQaFuturePackage(manifest,Sig(manifest),qaPub,ms,installed,members??pins);
        }
        var receipt=QCheck(good,qm);
        Require(receipt.TrustDomain=="SYNTHETIC_QA_ONLY"&&receipt.ManifestAuthenticated&&receipt.PackageVerified&&receipt.VerifiedMemberCount==2&&!receipt.InstallAllowed,"synthetic QA two-member package only integrity");
        Require(Reject(()=>OracleOriginalOfflineVerifier.VerifyOriginalMetadata(qm,qs,"0.1.6")),"QA signature never accepted on original path");
        Require(Reject(()=>OracleOriginalOfflineVerifier.VerifyQaFutureMetadata(OriginalManifest,OriginalSignature,pub,"0.1.6")),"original key never accepted on QA path");
        var altered=good.ToArray();altered[^10]^=1;
        Require(Reject(()=>QCheck(altered,qm)),"changed package rejected before ZIP reading");
        Require(Reject(()=>QCheck(good,Manifest(good,version:"0.1.5"))),"signed synthetic rollback rejected");
        Require(Reject(()=>QCheck(good,Manifest(good,minimum:"0.1.7"))),"signed synthetic unsupported minimum rejected");
        Require(Reject(()=>QCheck(good,Manifest(good,origin:OracleOriginalOfflineVerifier.Origin))),"signed QA metadata cannot point to original stable channel");
        Require(Reject(()=>QCheck(good,Manifest(good,overrideName:"Different.zip"))),"signed wrong asset name rejected");
        Require(Reject(()=>QCheck(good,Manifest(good,overrideUrl:OracleOriginalOfflineVerifier.QaOrigin+"releases/v0.1.7/PS5-Windows-Hub-0.1.7.zip?x=1"))),"signed URL with query rejected");
        Require(Reject(()=>QCheck(good,Manifest(good,version:"0.01.7"))),"noncanonical semver rejected");
        var wrongName=Zip(("nested/PS5-Windows-Hub.exe",markerExe,0),("PS5-Windows-Hub.dll",markerDll,0));
        Require(Reject(()=>QCheck(wrongName)),"signed package with nested member rejected");
        var duplicate=Zip(("PS5-Windows-Hub.exe",markerExe,0),("PS5-Windows-Hub.exe",markerExe,0));
        Require(Reject(()=>QCheck(duplicate)),"signed duplicate member rejected");
        var third=Zip(("PS5-Windows-Hub.exe",markerExe,0),("PS5-Windows-Hub.dll",markerDll,0),("extra.txt",markerDll,0));
        Require(Reject(()=>QCheck(third)),"signed package with extra member rejected");
        var linked=Zip(("PS5-Windows-Hub.exe",markerExe,unchecked((int)0xa0000000)),("PS5-Windows-Hub.dll",markerDll,0));
        Require(Reject(()=>QCheck(linked)),"signed symlink member rejected");
        var wrongHash=Zip(("PS5-Windows-Hub.exe",Bytes(new string('x',markerExe.Length)),0),("PS5-Windows-Hub.dll",markerDll,0));
        Require(Reject(()=>QCheck(wrongHash)),"valid signed archive with altered member pin rejected");
        Require(OracleOriginalOfflineVerifier.Sha(OriginalManifest)==OracleOriginalOfflineVerifier.OriginalManifestSha &&
            OracleOriginalOfflineVerifier.Sha(OriginalSignature)==OracleOriginalOfflineVerifier.OriginalSignatureSha,"exact original metadata bytes unchanged");
        Console.WriteLine("ORIGINAL_ORACLE_OFFLINE_CONTRACT_ASSERTIONS="+count);
        Console.WriteLine("ORIGINAL_PUBLIC_METADATA_AUTHENTICATED_SYNTHETIC_QA_PACKAGE_ONLY_NO_REAL_PACKAGE_DOWNLOAD_NO_INSTALL");
        return count;
    }
}
