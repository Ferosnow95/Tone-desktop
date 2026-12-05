using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;
using Tone.Diagnostics;

namespace Tone.Services;

/// <summary>Headphone corrections from the AutoEq project (jaakkopasanen/AutoEq), fetched on demand and cached.</summary>
public static partial class AutoEq
{
    private const string Base = "https://raw.githubusercontent.com/jaakkopasanen/AutoEq/master/results/";
    private static readonly HttpClient s_http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly string CacheDir = Path.Combine(Settings.Folder, "AutoEq");
    private static List<(string Name, string Path)>? s_index;

    [GeneratedRegex(@"^- \[(?<name>[^\]]+)\]\(\./(?<path>[^)]+)\)", RegexOptions.Multiline)]
    private static partial Regex IndexLine();

    /// <summary>All headphones in the AutoEq results index (name and results path).</summary>
    public static async Task<IReadOnlyList<(string Name, string Path)>> GetIndexAsync()
    {
        if (s_index != null)
        {
            return s_index;
        }
        string file = Path.Combine(CacheDir, "INDEX.md");
        string text;
        try
        {
            text = await s_http.GetStringAsync(Base + "INDEX.md");
            Directory.CreateDirectory(CacheDir);
            await File.WriteAllTextAsync(file, text);
        }
        catch (Exception ex)
        {
            Log.Error("AutoEq index", ex);
            text = File.Exists(file) ? await File.ReadAllTextAsync(file) : "";
        }
        s_index = IndexLine().Matches(text)
            .Select(m => (m.Groups["name"].Value, Uri.UnescapeDataString(m.Groups["path"].Value)))
            .DistinctBy(x => x.Item1)
            .ToList();
        return s_index;
    }

    /// <summary>The correction for a headphone in dB at <see cref="Eq.IsoBands31"/>, or null if it can't be loaded.</summary>
    public static async Task<float[]?> GetCorrectionAsync(string name)
    {
        var index = await GetIndexAsync();
        var entry = index.FirstOrDefault(e => e.Name == name);
        if (entry.Path == null)
        {
            return null;
        }
        string leaf = entry.Path.TrimEnd('/').Split('/')[^1];
        string url = Base + string.Join('/', entry.Path.TrimEnd('/').Split('/').Select(Uri.EscapeDataString)) + "/" + Uri.EscapeDataString(leaf + " GraphicEQ.txt");
        try
        {
            string text = await s_http.GetStringAsync(url);
            return Parse(text);
        }
        catch (Exception ex)
        {
            Log.Error("AutoEq download " + name, ex);
            return null;
        }
    }

    /// <summary>Parses "GraphicEQ: 20 -1.2; 21 -1.3; ..." and samples it at the ISO bands.</summary>
    public static float[]? Parse(string text)
    {
        int i = text.IndexOf("GraphicEQ:", StringComparison.OrdinalIgnoreCase);
        if (i < 0)
        {
            return null;
        }
        var freqs = new List<float>();
        var gains = new List<float>();
        foreach (var pair in text[(i + 10)..].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = pair.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 &&
                float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float f) &&
                float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float g))
            {
                freqs.Add(f);
                gains.Add(g);
            }
        }
        if (freqs.Count < 2)
        {
            return null;
        }
        return Eq.IsoBands31.Select(f => Math.Clamp(Eq.Interpolate(freqs, gains, f), -24f, 24f)).ToArray();
    }
}
