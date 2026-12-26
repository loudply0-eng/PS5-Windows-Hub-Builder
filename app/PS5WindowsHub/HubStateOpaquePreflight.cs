using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PS5WindowsHub;

// Source-only preflight. This is not a migration or updater. No disk reads/writes,
// no dependence on the old QA four-path settings store, no original schema assumptions.
internal sealed record HubStateShape(string Path, string JsonType);
internal sealed record HubStateInspection(long Bytes, string Sha256, IReadOnlyList<HubStateShape> Shapes)
{
    internal string OriginalRelativePath => "LocalAppData/PS5WindowsHub/hub-state.json";
    internal bool ValuesEmitted => false;
    internal bool SchemaMapped => false;
}
internal sealed record HubStatePreservationPlan(HubStateInspection Original, HubStateInspection? Shadow,
    bool BytePreserved, string Status)
{
    internal bool MayWriteOriginal => false;
    internal bool MigrationProven => false;
    internal bool MayPublish => false;
}

internal static class HubStateOpaquePreflight
{
    internal const int MaximumBytes = 64 * 1024;
    internal const int MaximumDepth = 12;
    internal const int MaximumShapes = 200;
    internal const int MaximumArrayElements = 100;

    // Caller must supply the independently authenticated synthetic baseline bytes,
    // from a dedicated shadow copy. This API never opens a real user's state path.
    internal static HubStateInspection Inspect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is <= 0 or > MaximumBytes)
            throw new InvalidDataException("Hub state length outside bounded preflight.");
        var stable = bytes.ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(stable)).ToLowerInvariant();
        ReadOnlyMemory<byte> json = stable;
        if (stable.Length >= 3 && stable[0] == 0xef && stable[1] == 0xbb && stable[2] == 0xbf)
            json = json.Slice(3);
        try
        {
            // Validate UTF-8 before parsing so malformed names cannot be silently replaced.
            _ = new UTF8Encoding(false, true).GetString(json.Span);
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = MaximumDepth + 1
            });
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Hub state root is not an object.");
            var shapes = new HashSet<HubStateShape>();
            Visit(doc.RootElement, "$", 0, shapes);
            return new HubStateInspection(stable.LongLength, digest, shapes
                .OrderBy(x => x.Path, StringComparer.Ordinal).ThenBy(x => x.JsonType, StringComparer.Ordinal).ToArray());
        }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException)
        {
            // Do not leak original JSON values or raw parser text in a report.
            throw new InvalidDataException("Hub state is not valid bounded UTF-8 JSON.");
        }
    }

    private static void Visit(JsonElement element, string path, int level, HashSet<HubStateShape> shapes)
    {
        if (level > MaximumDepth) throw new InvalidDataException("Hub state shape depth exceeded.");
        string type = element.ValueKind switch
        {
            JsonValueKind.Object => "object",
            JsonValueKind.Array => "array",
            JsonValueKind.String => "string",
            JsonValueKind.Number => "number",
            JsonValueKind.True or JsonValueKind.False => "boolean",
            JsonValueKind.Null => "null",
            _ => throw new InvalidDataException("Unsupported JSON token.")
        };
        shapes.Add(new(path, type));
        if (shapes.Count > MaximumShapes) throw new InvalidDataException("Hub state shape count exceeded.");
        if (element.ValueKind == JsonValueKind.Object)
        {
            // Unknown fields are intentional. Reject ambiguity rather than choosing a duplicate key.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in element.EnumerateObject())
            {
                if (!SafeFieldName(property.Name) || !seen.Add(property.Name))
                    throw new InvalidDataException("Dynamic/path-like or ambiguous field name; no schema reported.");
                Visit(property.Value, path + "." + property.Name, level + 1, shapes);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            if (element.GetArrayLength() > MaximumArrayElements)
                throw new InvalidDataException("Hub state shape array bound exceeded.");
            // Array values are never reported; an empty array supplies no element schema.
            foreach (var item in element.EnumerateArray()) Visit(item, path + "[]", level + 1, shapes);
        }
    }

    private static bool SafeFieldName(string value) =>
        value.Length is > 0 and <= 80 && (char.IsLetter(value[0]) || value[0] == '_') &&
        value.All(c => char.IsLetterOrDigit(c) || c is '_' or ' ' or '-');

    internal static HubStatePreservationPlan CheckOpaquePreservation(ReadOnlySpan<byte> original, ReadOnlySpan<byte> syntheticShadow,
        string expectedOriginalSha256)
    {
        if (original.Length is <= 0 or > MaximumBytes) throw new InvalidDataException("Invalid baseline length.");
        var baselineBytes = original.ToArray();
        var baseline = Inspect(baselineBytes);
        if (expectedOriginalSha256 is null || expectedOriginalSha256.Length != 64 ||
            !expectedOriginalSha256.All(Uri.IsHexDigit) ||
            !string.Equals(baseline.Sha256, expectedOriginalSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Authenticated synthetic baseline pin mismatch.");
        if (syntheticShadow.Length is <= 0 or > MaximumBytes) return new(baseline, null, false, "SHADOW_INVALID_NO_WRITE");
        var shadowBytes = syntheticShadow.ToArray();
        HubStateInspection? shadow;
        try { shadow = Inspect(shadowBytes); }
        catch (InvalidDataException) { return new(baseline, null, false, "SHADOW_INVALID_NO_WRITE"); }
        // Until verified schema + field mappings exist, only exact byte preservation can pass.
        var same = CryptographicOperations.FixedTimeEquals(baselineBytes, shadowBytes);
        return new(baseline, shadow, same,
            same ? "OPAQUE_BYTES_PRESERVED_SCHEMA_NOT_MAPPED" : "SHADOW_DIFFERS_NO_WRITE");
    }
}
