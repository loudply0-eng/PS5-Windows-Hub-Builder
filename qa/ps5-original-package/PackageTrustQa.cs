using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal static class PackageTrustQa
{
    private const string OriginalSpkiSha="773d9d46e3f8904cacdf4b4bcf0ac415db529c2dc11d1b827cc3ca1edb2bca6d";
    private const string OriginalManifest="eyJ2ZXJzaW9uIjoiMC4xLjYiLCJtaW5pbXVtX3N1cHBvcnRlZF92ZXJzaW9uIjoiMC4xLjUiLCJhc3NldF9uYW1lIjoiUFM1LVdpbmRvd3MtSHViLTAuMS42LnppcCIsImFzc2V0X3VybCI6Imh0dHBzOi8vdXBkYXRlcy5tYWhtb3VkYWxqdW9yYW55LnN0b3JlL3BzNS13aW5kb3dzL3N0YWJsZS9yZWxlYXNlcy92MC4xLjYvUFM1LVdpbmRvd3MtSHViLTAuMS42LnppcCIsInNpemVfYnl0ZXMiOjg1MDk3Njg5LCJzaGEyNTYiOiI0ZGZlMTBlMDRjODdlZTk2ZTYxM2RmM2M2OTFlZDU3MjY5NTQ3ZTJmNmIyZjUyODlhNmE1NmE4ODQ3NGRlMjJjIiwicmVsZWFzZV9ub3RlcyI6IlZlcnNpb24gbWV0YWRhdGEgb25seS4gTm8gZmVhdHVyZSBvciBlbmdpbmUgY2hhbmdlcy4ifQ==";
    private const string OriginalSignatureBytes="TUVVQ0lRQ1BEYklRZys5NWhnTmt4eVlsb3NZeXFqNHhDMlUvTVhIT2dST3B1K0U4Y2dJZ1NSekpMTkl1MmVmZWNmdHdGVVRFMmcwV3B1cVAycTRrQ1o2NGwzNitkd289";
    private static string Sha(byte[] b)=>Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
    private static void Require(bool good,string code){if(!good)throw new InvalidOperationException(code);}
    private static bool Rejected(Action a){try{a();return false;}catch(TargetInvocationException ex) when(ex.InnerException is CryptographicException){return true;}}
    public static int Main(string[] args)
    {
        if(args.Length!=0)return 91;
        var work=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,".."));
        var result=Path.Combine(work,"trust-receipt.json");
        try
        {
            var stage=Path.Combine(work,"package-stage");var dll=Path.Combine(stage,"PS5-Windows-Hub.dll");var exe=Path.Combine(stage,"PS5-Windows-Hub.exe");
            var asm=Assembly.LoadFrom(dll);var identity=asm.GetName();
            Require(identity.Name=="PS5-Windows-Hub"&&identity.Version.ToString()=="0.1.7.0"&&(identity.GetPublicKeyToken()?.Length??0)==0,"ORIGINAL_ASSEMBLY_IDENTITY");
            var v=FileVersionInfo.GetVersionInfo(exe);
            Require(v.FileMajorPart==0&&v.FileMinorPart==1&&v.FileBuildPart==7&&v.ProductName=="PS5 WINDOWS HUB","ORIGINAL_EXE_IDENTITY");
            var original=(string)asm.GetType("PS5WindowsHub.UpdateTrust",true).GetField("PublicKeyBase64",BindingFlags.Static|BindingFlags.NonPublic).GetRawConstantValue();
            Require(Sha(Convert.FromBase64String(original))==OriginalSpkiSha,"ORIGINAL_PUBLIC_ANCHOR");
            var verify=asm.GetType("PS5WindowsHub.SignedUpdateManifest",true).GetMethod("Verify",BindingFlags.Static|BindingFlags.NonPublic);
            void OriginalVerify(byte[] m,string sig,string key,string installed)=>verify.Invoke(null,new object[]{m,sig,key,installed});
            var orig=Convert.FromBase64String(OriginalManifest);var sig=Encoding.ASCII.GetString(Convert.FromBase64String(OriginalSignatureBytes));
            OriginalVerify(orig,sig,original,"0.1.6");
            Require(Rejected(()=>OriginalVerify(orig,sig,original,"0.1.7")),"ACTUAL_ORIGINAL_ROLLBACK_REJECTED");
            string pkg=Path.Combine(work,"PS5-Windows-Hub-0.1.7.zip");
            var bytes=File.ReadAllBytes(pkg);
            using(var zip=new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read))
            {
                Require(zip.Entries.Select(e=>e.FullName).SequenceEqual(new[]{"PS5-Windows-Hub.exe","PS5-Windows-Hub.dll"}),"EXACT_TWO_ROOT_MEMBERS");
                foreach(var e in zip.Entries){using var s=e.Open();using var m=new MemoryStream();s.CopyTo(m);Require(m.ToArray().SequenceEqual(File.ReadAllBytes(Path.Combine(stage,e.FullName))),"PACKAGE_MEMBER_READBACK");}
            }
            byte[] Metadata(string origin)=>JsonSerializer.SerializeToUtf8Bytes(new {
                version="0.1.7",minimum_supported_version="0.1.6",asset_name="PS5-Windows-Hub-0.1.7.zip",
                asset_url=origin+"releases/v0.1.7/PS5-Windows-Hub-0.1.7.zip",size_bytes=bytes.LongLength,sha256=Sha(bytes),
                release_notes="Ephemeral offline QA signature only; not official."
            });
            using var qa=ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var pub=Convert.ToBase64String(qa.ExportSubjectPublicKeyInfo());
            var metadata=Metadata("https://qa.invalid/ps5-windows/test/");
            string Sign(byte[] b)=>Convert.ToBase64String(qa.SignData(b,HashAlgorithmName.SHA256,DSASignatureFormat.Rfc3279DerSequence));
            var qaSig=Sign(metadata);
            Require(qa.VerifyData(metadata,Convert.FromBase64String(qaSig),HashAlgorithmName.SHA256,DSASignatureFormat.Rfc3279DerSequence),"EPHEMERAL_QA_SIGNATURE");
            Require(Rejected(()=>OriginalVerify(metadata,qaSig,pub,"0.1.6")),"ACTUAL_ORIGINAL_QA_CHANNEL_REJECTED");
            // Metadata only; no request to this real channel. Prove actual fixed original trust rejects QA signature even for correct path.
            var stableShape=Metadata("https://updates.mahmoudaljuorany.store/ps5-windows/stable/");
            Require(Rejected(()=>OriginalVerify(stableShape,Sign(stableShape),original,"0.1.6")),"ACTUAL_ORIGINAL_KEY_REJECTS_QA_SIGNATURE");
            File.WriteAllText(result,JsonSerializer.Serialize(new{assembly_identity="PS5-Windows-Hub,0.1.7.0",original_exe_product=true,
                actual_original_verifier_accepts_authenticated_016_metadata=true,actual_original_rollback_rejects=true,
                two_members_exact=true,qa_ephemeral_signature=true,actual_original_key_rejects_qa=true,actual_original_qa_channel_rejects=true,
                original_private_key_access=false,publication_allowed=false,package_sha256=Sha(bytes),marker="ORIGINAL_SHAPED_PACKAGE_QA_TRUST_PASS_NO_RELEASE"}),new UTF8Encoding(false));
            return 0;
        }
        catch(Exception ex)
        {
            string code=ex is InvalidOperationException&&System.Text.RegularExpressions.Regex.IsMatch(ex.Message,"^[A-Z0-9_]+$")?ex.Message:ex.GetType().Name;
            File.WriteAllText(result,JsonSerializer.Serialize(new{failure=code}),new UTF8Encoding(false));return 92;
        }
    }
}
