using System.Diagnostics;

if (args is ["--endpoints"]) return EndpointCheck.Run();

// screen rectangles and pictures in the display's own pixels
Pixels.SetProcessDpiAwarenessContext(-4);
App.Exe = Path.GetFullPath(args[0]);
var pictures = App.Pictures = Directory.CreateDirectory(args[1]).FullName;
var only = args.Skip(2).ToArray();
var failed = new List<string>();
foreach (var (name, page, size, test) in Tests.All)
{
    if (only.Length > 0 && !only.Any(o => name.Contains(o, StringComparison.OrdinalIgnoreCase))) continue;
    var clock = Stopwatch.StartNew();
    App? app = null;
    var scaled = name.EndsWith("-150", StringComparison.Ordinal);
    try
    {
        if (scaled) Pixels.DisplayScale(2);
        app = new App(page, size);
        test(app);
        app.Healthy();
        Console.WriteLine($"ok    {name} ({clock.Elapsed.TotalSeconds:0} s)");
    }
    catch (Exception e)
    {
        failed.Add(name);
        Console.WriteLine($"FAIL  {name}: {e.Message}");
        Console.WriteLine("      " + string.Join("\n      ", (e.StackTrace ?? "").Split('\n').Where(l => l.Contains("Tests.cs")).Select(l => l.Trim()).Take(3)));
        app?.Report(pictures, name);
    }
    finally
    {
        app?.Dispose();
        if (scaled) Pixels.DisplayScale(0);
    }
}
Console.WriteLine(failed.Count == 0 ? "PASS" : $"FAIL: {failed.Count} ({string.Join(", ", failed)})");
return failed.Count == 0 ? 0 : 1;
