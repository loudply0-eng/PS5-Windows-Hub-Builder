using System.Security.Cryptography;
using System.Text.Json;

namespace PS5WindowsHub;

// Guest-only compatibility experiment. Only the empirically observed LibraryGames array changes.
// Other bytes (including unknown fields, profile/scan-root elements and selection) remain opaque.
internal sealed class GuestLibraryWorkingStore
{
    internal const string FixtureMarker = "PS5 QA inert plain text reference only, not a game or valid package.";
    private readonly string baselinePath, shadowPath, workingPath, pin;
    private readonly Func<string,string> validateReference;
    private readonly byte[] baseline;
    private byte[]? lastWorking;
    internal IReadOnlyList<string> Entries { get; private set; }

    internal static GuestLibraryWorkingStore OpenGuest(SandboxRuntimeConfig cfg)
    {
        if (!string.Equals(Environment.UserName,"WDAGUtilityAccount",StringComparison.OrdinalIgnoreCase) || cfg.StateShadowPin is null)
            throw new InvalidDataException("Synthetic guest state pin required.");
        return new GuestLibraryWorkingStore(@"C:\QARuntime\StateShadow",cfg.StateShadowPin,
            p=>ValidateReference(cfg,p));
    }

    internal static bool IsInertReference(SandboxRuntimeConfig cfg,string path)
    {
        if (!Path.GetExtension(path).Equals(".pkg",StringComparison.OrdinalIgnoreCase)) return false;
        ValidateInert(cfg,path);
        return true;
    }

    internal static string ValidateReference(SandboxRuntimeConfig cfg,string path) =>
        Path.GetExtension(path).Equals(".pkg",StringComparison.OrdinalIgnoreCase)
            ? ValidateInert(cfg,path) : SandboxRuntimeGuard.ValidateGame(cfg,path);

    private static string ValidateInert(SandboxRuntimeConfig cfg,string path)
    {
        if (!Path.IsPathFullyQualified(path)) throw new InvalidDataException("Absolute synthetic reference required.");
        var full=Path.GetFullPath(path);
        if (!full.Equals(@"C:\QAObservation\fixture\qa-reference.pkg",StringComparison.OrdinalIgnoreCase) &&
            (!SandboxRuntimeGuard.Within(cfg.GameRoot,full) || !Path.GetFileName(full).Equals("qa-reference.pkg",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Only approved inert reference fixture is accepted.");
        var raw=ReadBounded(full,128);
        if (!raw.AsSpan().SequenceEqual(System.Text.Encoding.UTF8.GetBytes(FixtureMarker)))
            throw new InvalidDataException("Not the exact inert fixture.");
        return full;
    }

    // Synthetic CI uses a private temp directory. Production entry point is not changed.
    internal GuestLibraryWorkingStore(string folder,string expectedPin,Func<string,string> validator)
    {
        PhysicalDirectory(folder);
        baselinePath=Path.Combine(folder,"baseline-hub-state.json");
        shadowPath=Path.Combine(folder,"shadow-hub-state.json");
        workingPath=Path.Combine(folder,"library-working-hub-state.json");
        pin=expectedPin;validateReference=validator;
        baseline=ReadBounded(baselinePath);
        var checkedState=HubStateOpaquePreflight.CheckOpaquePreservation(baseline,ReadBounded(shadowPath),pin);
        if (!checkedState.BytePreserved || !Original016MeasuredShape.Check(checkedState.Original).KnownFieldsMatch)
            throw new InvalidDataException("Verified synthetic state copies required.");
        var original=ParseEntries(baseline);
        Entries=original;
        if (File.Exists(workingPath))
        {
            lastWorking=ReadBounded(workingPath);
            var current=ParseEntries(lastWorking);
            if (!ReplaceArray(baseline,current).AsSpan().SequenceEqual(lastWorking))
                throw new InvalidDataException("Working copy changed outside the allowed library array.");
            Entries=current;
        }
    }

    internal void Save(IEnumerable<string> paths)
    {
        var unique=paths.Select(validateReference).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (unique.Length>HubStateOpaquePreflight.MaximumArrayElements)throw new InvalidDataException("Too many references.");
        if (!ReadBounded(baselinePath).AsSpan().SequenceEqual(baseline) ||
            !ReadBounded(shadowPath).AsSpan().SequenceEqual(baseline))
            throw new InvalidDataException("Baseline or shadow changed.");
        if (lastWorking is null ? File.Exists(workingPath) :
            !File.Exists(workingPath)||!ReadBounded(workingPath).AsSpan().SequenceEqual(lastWorking))
            throw new InvalidDataException("Working copy changed; no overwrite.");
        var bytes=ReplaceArray(baseline,unique);
        if(bytes.Length>HubStateOpaquePreflight.MaximumBytes)throw new InvalidDataException("State length exceeded.");
        if (!ParseEntries(bytes).SequenceEqual(unique,StringComparer.Ordinal))
            throw new InvalidDataException("Working copy verification failed.");
        var dir=Path.GetDirectoryName(workingPath)!;
        PhysicalDirectory(dir);
        var temp=Path.Combine(dir,".library-"+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough))
            {f.Write(bytes);f.Flush(true);}
            if(lastWorking is null) File.Move(temp,workingPath);
            else { _=ReadBounded(workingPath); File.Replace(temp,workingPath,null); }
            lastWorking=bytes;Entries=unique;
        }
        finally { if(File.Exists(temp))File.Delete(temp); }
    }

    private string[] ParseEntries(byte[] bytes)
    {
        var shape=HubStateOpaquePreflight.Inspect(bytes);
        if(!Original016MeasuredShape.Check(shape).KnownFieldsMatch)
            throw new InvalidDataException("Measured fields absent or wrong type.");
        var offset=Bom(bytes);
        using var doc=JsonDocument.Parse(bytes.AsMemory(offset));
        var entries=doc.RootElement.GetProperty("LibraryGames").EnumerateArray().Select(e=>
            e.ValueKind==JsonValueKind.String ? validateReference(e.GetString()!) :
            throw new InvalidDataException("Only observed string references supported.")).ToArray();
        if(entries.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=entries.Length)
            throw new InvalidDataException("Ambiguous duplicate source entries.");
        return entries;
    }

    private static int Bom(byte[] b)=>b.Length>=3&&b[0]==0xef&&b[1]==0xbb&&b[2]==0xbf?3:0;

    // Replace precisely the original top-level array token, not the document or any other value.
    internal static byte[] ReplaceArray(byte[] source,IReadOnlyList<string> entries)
    {
        var offset=Bom(source);
        var r=new Utf8JsonReader(source.AsSpan(offset));
        while(r.Read())
        {
            if(r.TokenType!=JsonTokenType.PropertyName||r.CurrentDepth!=1||!r.ValueTextEquals("LibraryGames"))continue;
            if(!r.Read()||r.TokenType!=JsonTokenType.StartArray)throw new InvalidDataException("Library array absent.");
            var start=checked(offset+(int)r.TokenStartIndex);
            r.Skip();
            var end=checked(offset+(int)r.BytesConsumed);
            var replacement=JsonSerializer.SerializeToUtf8Bytes(entries);
            var result=new byte[start+replacement.Length+source.Length-end];
            source.AsSpan(0,start).CopyTo(result);
            replacement.CopyTo(result.AsSpan(start));
            source.AsSpan(end).CopyTo(result.AsSpan(start+replacement.Length));
            return result;
        }
        throw new InvalidDataException("Library array absent.");
    }

    private static void PhysicalDirectory(string path)
    {
        for(DirectoryInfo? d=new(Path.GetFullPath(path));d is not null;d=d.Parent)
            if(!d.Exists||(d.Attributes&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("Physical guest directory required.");
    }
    private static byte[] ReadBounded(string path,int bound=HubStateOpaquePreflight.MaximumBytes)
    {
        PhysicalDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var info=new FileInfo(path);
        if(!info.Exists||(info.Attributes&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)
            throw new InvalidDataException("Regular guest file required.");
        using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(f.Length<=0||f.Length>bound)throw new InvalidDataException("Guest file size exceeded.");
        var data=new byte[(int)f.Length];f.ReadExactly(data);
        if(f.ReadByte()!=-1)throw new InvalidDataException("Guest file changed.");
        return data;
    }
}
