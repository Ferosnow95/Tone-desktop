using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tone.Core;

/// <summary>The forgiving readers of org.json: a missing or wrongly typed value gives the default, numbers and booleans are read from text.</summary>
public static class Json
{
    public static JsonObject Parse(string s) => JsonNode.Parse(s, null, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })!.AsObject();
    public static JsonObject? TryParse(string? s)
    {
        if (s == null) return null;
        try { var o = Parse(s); _ = o.Count; return o; } catch { return null; }
    }

    private static JsonElement? El(JsonNode? n) =>
        n is JsonValue v ? JsonSerializer.SerializeToElement(v) : null;

    public static double? AsDouble(JsonNode? n) => El(n) is not { } e ? null :
        e.ValueKind == JsonValueKind.Number ? e.GetDouble() :
        e.ValueKind == JsonValueKind.String ? J.DoubleOrNull(e.GetString()!.Trim()) : null;

    public static string? AsString(JsonNode? n) => El(n) is not { } e ? n?.ToJsonString() :
        e.ValueKind == JsonValueKind.String ? e.GetString() : e.GetRawText();

    public static bool IsNull(this JsonObject o, string k) => o[k] == null;
    public static double OptDouble(this JsonObject o, string k, double d) => AsDouble(o[k]) ?? d;
    public static float OptFloat(this JsonObject o, string k, double d) => (float)o.OptDouble(k, d);
    public static int OptInt(this JsonObject o, string k, int d) => AsDouble(o[k]) is { } x ? (double.IsNaN(x) ? 0 : (int)x) : d;
    public static bool OptBoolean(this JsonObject o, string k, bool d) => El(o[k]) is not { } e ? d :
        e.ValueKind == JsonValueKind.True ? true : e.ValueKind == JsonValueKind.False ? false :
        e.ValueKind != JsonValueKind.String ? d :
        string.Equals(e.GetString(), "true", StringComparison.OrdinalIgnoreCase) ? true :
        string.Equals(e.GetString(), "false", StringComparison.OrdinalIgnoreCase) ? false : d;
    /// <summary>A missing key gives the default; an explicit null reads as "null".</summary>
    public static string OptString(this JsonObject o, string k, string d = "") =>
        !o.ContainsKey(k) ? d : o[k] == null ? "null" : AsString(o[k]) ?? d;
    public static JsonObject? OptObject(this JsonObject o, string k) => o[k] as JsonObject;
    public static JsonArray? OptArray(this JsonObject o, string k) => o[k] as JsonArray;

    public static JsonObject Put(this JsonObject o, string k, JsonNode? v) { o[k] = v; return o; }
    public static JsonArray Array(IEnumerable<float> l) => new(l.Select(x => (JsonNode?)JsonValue.Create((double)x)).ToArray());
    public static JsonArray Array(IEnumerable<JsonNode?> l) => new(l.ToArray());
}
