using System.IO.Compression;
using System.Text.Json;

namespace Tone.Core.Tests;

/// <summary>The files written by tools/parity from the Kotlin code, and the comparison against them.</summary>
public static class Ref
{
    public const double Relative = 1e-5;
    /// <summary>Floor for values at or near zero.</summary>
    public const double Absolute = 1e-6;

    public static readonly string Assets = Path.Combine(AppContext.BaseDirectory, "Assets", "Sound");

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<JsonObject>> Files = new();
    public static JsonObject Load(string name) => Files.GetOrAdd(name, n => new Lazy<JsonObject>(() =>
    {
        using var s = new GZipStream(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Reference", n + ".json.gz")), CompressionMode.Decompress);
        return JsonNode.Parse(s)!.AsObject();
    })).Value;

    public static float F(this JsonNode? n) => (float)D(n);
    public static double D(this JsonNode? n) => n!.GetValueKind() == JsonValueKind.String ? double.Parse(n.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture) : n.GetValue<double>();
    public static int I(this JsonNode? n) => (int)n.D();
    public static long L(this JsonNode? n) => (long)n.D();
    public static bool B(this JsonNode? n) => n!.GetValue<bool>();
    public static string S(this JsonNode? n) => n!.GetValue<string>();
    public static float[] Floats(this JsonNode? n) => n!.AsArray().Select(F).ToArray();
    public static IEnumerable<JsonObject> Objects(this JsonNode? n) => n!.AsArray().Select(x => x!.AsObject());

    public static JsonNode Num(double v) => double.IsFinite(v) ? JsonValue.Create(v) : JsonValue.Create(double.IsNaN(v) ? "NaN" : v > 0 ? "Infinity" : "-Infinity");
    public static JsonArray Arr(IEnumerable<float> a) => new(a.Select(x => (JsonNode?)Num(x)).ToArray());
    public static JsonArray Arr(IEnumerable<double> a) => new(a.Select(x => (JsonNode?)Num(x)).ToArray());
    public static JsonArray List<T>(IEnumerable<T> a, Func<T, JsonNode?> f) => new(a.Select(f).ToArray());

    /// <summary>Java's String.hashCode, the same in both languages.</summary>
    public static int Hash(string s) => s.Aggregate(0, (h, c) => unchecked(31 * h + c));

    /// <summary>Text and integers exact, other numbers within the tolerance.</summary>
    public static void Same(JsonNode? expected, JsonNode? actual, string path = "$")
    {
        var e = Element(expected); var a = Element(actual);
        Compare(e, a, path);
    }

    private static JsonElement Element(JsonNode? n) => JsonSerializer.Deserialize<JsonElement>(n?.ToJsonString() ?? "null");

    private static void Compare(JsonElement e, JsonElement a, string path)
    {
        if (e.ValueKind != a.ValueKind) Assert.Fail($"{path}: expected {Short(e)}, got {Short(a)}");
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                var keys = e.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToList();
                var got = a.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToList();
                if (!keys.SequenceEqual(got)) Assert.Fail($"{path}: keys expected [{string.Join(",", keys)}], got [{string.Join(",", got)}]");
                foreach (var k in keys) Compare(e.GetProperty(k), a.GetProperty(k), $"{path}.{k}");
                break;
            case JsonValueKind.Array:
                if (e.GetArrayLength() != a.GetArrayLength()) Assert.Fail($"{path}: length expected {e.GetArrayLength()}, got {a.GetArrayLength()}: {Short(a)}");
                for (var i = 0; i < e.GetArrayLength(); i++) Compare(e[i], a[i], $"{path}[{i}]");
                break;
            case JsonValueKind.Number:
                double x = e.GetDouble(), y = a.GetDouble();
                var whole = !e.GetRawText().AsSpan().ContainsAny('.', 'e', 'E');
                if (whole && Math.Abs(x) < int.MaxValue * 2.0) { if (x != y) Assert.Fail($"{path}: expected {x}, got {y}"); }
                else if (Math.Abs(x - y) > Math.Max(Relative * Math.Abs(x), Absolute)) Assert.Fail($"{path}: expected {x:R}, got {y:R}");
                break;
            case JsonValueKind.String:
                if (e.GetString() != a.GetString()) Assert.Fail($"{path}: expected {Short(e)}, got {Short(a)}");
                break;
        }
    }

    private static string Short(JsonElement e) { var s = e.GetRawText(); return s.Length > 300 ? s[..300] : s; }
}
