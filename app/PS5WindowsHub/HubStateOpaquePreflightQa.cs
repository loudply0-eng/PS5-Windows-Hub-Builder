using System.Security.Cryptography;
using System.Text;

namespace PS5WindowsHub;

// Source-only tests, not automatically discovered/run by any existing workflow.
// Later QA must call this method only after the actual synthetic original shape is recorded.
internal static class HubStateOpaquePreflightQa
{
    internal static int RunSynthetic()
    {
        int count=0;
        void Require(bool good,string name) { if(!good) throw new InvalidOperationException(name); count++; }
        byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);
        string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
        bool Rejected(byte[] b)
        {
            try { HubStateOpaquePreflight.Inspect(b); return false; }
            catch(InvalidDataException) { return true; }
        }
        // Invented fields, NEVER treated as the original schema.
        var original=Bytes("{\"UnknownFlag\":true,\"UnknownList\":[{\"FutureField\":\"test-only\"}],\"EmptyArray\":[],\"Count\":4,\"NullValue\":null}");
        var snapshot=original.ToArray();
        var read=HubStateOpaquePreflight.Inspect(original);
        Require(read.Sha256==Sha(original) && read.Bytes==original.Length && !read.SchemaMapped && !read.ValuesEmitted,"read-only opaque original metadata");
        Require(read.Shapes.Contains(new("$.UnknownFlag","boolean")) &&
            read.Shapes.Contains(new("$.UnknownList[]","object")) &&
            read.Shapes.Contains(new("$.UnknownList[].FutureField","string")) &&
            read.Shapes.Contains(new("$.Count","number")) &&
            read.Shapes.Contains(new("$.NullValue","null")),"unrecognized fields retain type-only shapes");
        Require(read.Shapes.Contains(new("$.EmptyArray","array")) &&
            !read.Shapes.Any(s=>s.Path.StartsWith("$.EmptyArray[]",StringComparison.Ordinal)),"empty arrays do not invent schema");
        Require(!System.Text.Json.JsonSerializer.Serialize(read).Contains("test-only",StringComparison.Ordinal),"no values emitted");
        var plan=HubStateOpaquePreflight.CheckOpaquePreservation(original,original.ToArray(),Sha(original));
        Require(plan.BytePreserved && !plan.MayWriteOriginal && !plan.MigrationProven && !plan.MayPublish,"exact shadow preservation only, no migration claim");
        var edited=Bytes(Encoding.UTF8.GetString(original).Replace("test-only","changed"));
        Require(!HubStateOpaquePreflight.CheckOpaquePreservation(original,edited,Sha(original)).BytePreserved,"changed unknown value rejected");
        Require(!HubStateOpaquePreflight.CheckOpaquePreservation(original,Bytes("{}"),Sha(original)).BytePreserved,"missing unknown fields rejected");
        Require(!HubStateOpaquePreflight.CheckOpaquePreservation(original,Bytes(" "+Encoding.UTF8.GetString(original)),Sha(original)).BytePreserved,
            "reformatting cannot stand in for opaque equality");
        Require(HubStateOpaquePreflight.CheckOpaquePreservation(original,Bytes("broken"),Sha(original)).Status=="SHADOW_INVALID_NO_WRITE","invalid shadow rejected");
        try { HubStateOpaquePreflight.CheckOpaquePreservation(original,original,new string('0',64)); throw new InvalidOperationException("pin accepted"); }
        catch(InvalidDataException) { count++; }
        Require(Rejected(Bytes("{\"A\":1,\"a\":2}")) && Rejected(Bytes("{\"A\":1,\"A\":2}")),"duplicate names and case aliases rejected");
        Require(Rejected(Bytes("{\"C:\\\\User\\\\data\":\"value\"}")) && Rejected(Bytes("{\"secret:token\":1}")),"dynamic/path-like field names rejected");
        Require(Rejected(Bytes("[]")) && Rejected(Bytes("{\"a\":1,}")) && Rejected(new byte[]{0xff,0xff}),"bad root, malformed JSON and UTF8 rejected");
        Require(Rejected(new byte[HubStateOpaquePreflight.MaximumBytes+1]),"oversized state rejected");
        var bom=new byte[]{0xef,0xbb,0xbf}.Concat(original).ToArray();
        Require(HubStateOpaquePreflight.Inspect(bom).Sha256==Sha(bom) &&
            !HubStateOpaquePreflight.CheckOpaquePreservation(bom,original,Sha(bom)).BytePreserved,
            "BOM is part of opaque byte identity");
        Require(original.SequenceEqual(snapshot),"input bytes unchanged");
        Console.WriteLine("SYNTHETIC_OPAQUE_PREFLIGHT_ASSERTIONS="+count);
        Console.WriteLine("NO_IO_NO_SCHEMA_MAPPING_NO_ORIGINAL_WRITE_NO_OTA");
        return count;
    }
}
