namespace Tone.Core;

/// <summary>Impulse responses: the bundled ones and files the user imported.</summary>
public sealed class Convolvers(string folder, string assets)
{
    private const string AssetDir = "Convolver";
    private static readonly HashSet<string> Extensions = [".wav", ".flac", ".irs"];
    private static readonly Dictionary<string, (string Label, string Blurb)> Builtin = new()
    {
        ["Church.flac"] = ("Church", "A large, long room"),
        ["CorredHRTF_Crossfeed.wav"] = ("Headphone crossfeed", "Some of each side in the other ear, like speakers"),
        ["CorredHRTF_Surround1.wav"] = ("Surround, medium", "Virtual speakers around you, gentle"),
        ["CorredHRTF_Surround2.wav"] = ("Surround, wide", "Virtual speakers spread further apart"),
        ["SwapChannels.wav"] = ("Swap left and right", "Exchanges the two sides"),
    };

    private string UserDir() => Directory.CreateDirectory(Path.Combine(folder, "Convolver")).FullName;

    private static IEnumerable<string> Names(string dir) =>
        Directory.Exists(dir) ? Directory.GetFiles(dir).Select(x => Path.GetFileName(x)!).Order(StringComparer.Ordinal) : [];

    public List<string> List() => [.. Names(Path.Combine(assets, AssetDir)).Select(x => "builtin:" + x), .. Names(UserDir()).Select(x => "user:" + x)];

    private static (string Label, string Blurb)? Known(string id) =>
        id.StartsWith("builtin:", StringComparison.Ordinal) && Builtin.TryGetValue(id[8..], out var v) ? v : null;
    public static string Label(string id)
    {
        if (Known(id) is { } k) return k.Label;
        var n = id[(id.IndexOf(':') + 1)..];
        var dot = n.LastIndexOf('.');
        return dot < 0 ? n : n[..dot];
    }
    public static string? Blurb(string id) => Known(id)?.Blurb ?? (id.StartsWith("user:", StringComparison.Ordinal) ? "Imported file" : null);

    /// <summary>The path for an id, or null when it no longer exists.</summary>
    public string? FilePath(string id)
    {
        var name = Path.GetFileName(id[(id.IndexOf(':') + 1)..]);
        if (name.Length == 0) return null;
        var f = Path.Combine(id.StartsWith("user:", StringComparison.Ordinal) ? UserDir() : Path.Combine(assets, AssetDir), name);
        return File.Exists(f) ? f : null;
    }

    /// <summary>Removes an imported file; the bundled ones stay.</summary>
    public void Delete(string id)
    {
        if (id.StartsWith("user:", StringComparison.Ordinal)) File.Delete(Path.Combine(UserDir(), Path.GetFileName(id[5..])));
    }

    /// <summary>Copies the picked file; returns its id, or null when it is not a wav, flac or irs file.</summary>
    public string? Import(string path)
    {
        var name = Path.GetFileName(path);
        if (!Extensions.Contains(Path.GetExtension(name).ToLowerInvariant())) return null;
        try { File.Copy(path, Path.Combine(UserDir(), name), true); return "user:" + name; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
