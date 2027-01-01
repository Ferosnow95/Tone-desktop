using System.Diagnostics;
using System.Text;
using FlaUI.Core.Capturing;
using FlaUI.UIA3;

/// <summary>One running Tone with its own throwaway settings folder.</summary>
internal sealed class App : IDisposable
{
    public static string Exe = "";
    public static string Pictures = "";
    private Process _process = null!;
    private readonly UIA3Automation _automation = new();
    private FlaUI.Core.Application _app = null!;
    private static readonly string LogFile =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tone", "tone.log");

    public readonly string Folder = Directory.CreateTempSubdirectory("tone-ui").FullName;
    private readonly string? _page;
    private readonly string _size;
    public Window Window { get; private set; } = null!;
    public bool Demo => _page != null;

    public App(string? page = "effects", string size = "1440x900")
    {
        _page = page;
        _size = size;
        Start();
    }

    /// <summary>Closes Tone and starts it again on the same folder.</summary>
    public void Restart(Action? between = null)
    {
        _process.Kill();
        _process.WaitForExit(5000);
        _app.Dispose();
        between?.Invoke();
        Start();
    }

    private void Start()
    {
        if (File.Exists(LogFile)) File.Delete(LogFile);
        var start = new ProcessStartInfo(Exe) { UseShellExecute = false };
        if (_page != null)
        {
            foreach (var a in new[] { "--demo", _page, "--size", _size }) start.ArgumentList.Add(a);
            start.Environment["TONE_DEMO_DIR"] = Folder;
        }
        _process = Process.Start(start)!;
        // by id: FlaUI disposes a Process object that is handed to it
        _app = FlaUI.Core.Application.Attach(_process.Id);
        Window = _app.GetMainWindow(_automation, TimeSpan.FromSeconds(30)) ?? throw new Exception("Tone showed no window");
        Id("card:bass", 30);
        // the demo builds its page a moment after the window, and saves its starting profile
        if (Demo)
        {
            Until(() => File.Exists(GlobalFile), "the demo profile was never saved");
            Thread.Sleep(2000);
        }
    }

    public bool Alive => !_process.HasExited;

    public void Healthy()
    {
        if (!Alive) throw new Exception($"Tone closed by itself (code {_process.ExitCode})");
        if (File.Exists(LogFile) && ReadShared(LogFile) is var log && log.Contains("Unhandled exception", StringComparison.Ordinal))
            throw new Exception("Tone logged: " + log[log.IndexOf("Unhandled exception", StringComparison.Ordinal)..].Split('\n').Take(6).Aggregate((a, b) => a + b));
    }

    private static string ReadShared(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return new StreamReader(f).ReadToEnd();
    }

    // Elements. Pages rebuild after most changes, so nothing is kept: every use looks again.

    public static T Wait<T>(Func<T?> get, string what, double seconds = 8) where T : class
    {
        var clock = Stopwatch.StartNew();
        Exception? last = null;
        while (true)
        {
            try
            {
                if (get() is { } found) return found;
            }
            catch (Exception e) { last = e; }
            if (clock.Elapsed.TotalSeconds > seconds) throw new Exception(what + (last == null ? "" : ": " + last.Message));
            Thread.Sleep(100);
        }
    }

    public static void Until(Func<bool> done, string what, double seconds = 8) => Wait<object>(() => done() ? true : null, what, seconds);

    public AutomationElement? TryId(string id) => Window.FindFirstDescendant(c => c.ByAutomationId(id));
    public AutomationElement Id(string id, double seconds = 8) => Wait(() => TryId(id), "no element with id " + id, seconds);

    public AutomationElement[] All(ControlType type, AutomationElement? scope = null) =>
        (scope ?? Window).FindAllDescendants(c => c.ByControlType(type));

    public AutomationElement? TryNamed(string name, ControlType? type = null, AutomationElement? scope = null) =>
        (scope ?? Window).FindFirstDescendant(c => type is { } t ? c.ByName(name).And(c.ByControlType(t)) : c.ByName(name));

    public AutomationElement Named(string name, ControlType? type = null, AutomationElement? scope = null, double seconds = 8) =>
        Wait(() => TryNamed(name, type, scope), $"no {type} named '{name}'", seconds);

    public void Press(string name, AutomationElement? scope = null) => Invoke(Named(name, ControlType.Button, scope));

    public static void Invoke(AutomationElement e) => e.Patterns.Invoke.Pattern.Invoke();

    public static bool IsToggle(AutomationElement e) => e.Patterns.Toggle.IsSupported;

    public static void Toggle(AutomationElement e) => e.Patterns.Toggle.Pattern.Toggle();

    public static bool IsOn(AutomationElement e) => e.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.On;

    /// <summary>A segment of a segmented control: the control is a named group of toggle buttons.</summary>
    public void Segment(string group, string label) => Toggle(Named(label, scope: Named(group, ControlType.Group)));

    /// <summary>Settings and back again.</summary>
    public void OpenSettings()
    {
        Press("Settings");
        Named("Back", ControlType.Button);
        Thread.Sleep(700);
    }

    public void Back()
    {
        Press("Back");
        Id("card:bass");
        Thread.Sleep(700);
    }

    /// <summary>Opens a closed part of Settings.</summary>
    public void Expand(string name)
    {
        var section = Wait(() => Window.FindAllDescendants(c => c.ByName(name)).FirstOrDefault(e => e.Patterns.ExpandCollapse.IsSupported), "no section " + name);
        section.Patterns.ExpandCollapse.Pattern.Expand();
        Thread.Sleep(700);
    }

    public void Card(string group, string id)
    {
        Segment("Effect group", group);
        Thread.Sleep(300);
        Invoke(Id("card:" + id));
        Thread.Sleep(400);
    }

    public AutomationElement Details => Id("details");

    public bool DialogOpen => TryId("CloseButton") != null;

    public void CloseDialog()
    {
        Invoke(Id("CloseButton"));
        Until(() => !DialogOpen, "the dialog stayed open");
        Thread.Sleep(300);
    }

    public void Focus(AutomationElement e)
    {
        Window.SetForeground();
        e.Focus();
        Thread.Sleep(200);
    }

    public AutomationElement Focused => _automation.FocusedElement();

    /// <summary>Another window of this Tone.</summary>
    public AutomationElement Other(string title) => Wait(() => _automation.GetDesktop().FindFirstChild(c => c.ByName(title).And(c.ByProcessId(_process.Id))),
        "no window " + title, 15);

    /// <summary>Types a path into the Windows file window that has just been opened.</summary>
    public void PickFile(string path)
    {
        // the file window opens with its name box focused
        Until(() => Focused.Properties.Name.ValueOrDefault?.StartsWith("File name", StringComparison.Ordinal) == true, "no file window", 15);
        Thread.Sleep(1000);
        Keyboard.Type(path);
        Thread.Sleep(300);
        Keyboard.Type(VirtualKeyShort.RETURN);
        Thread.Sleep(1500);
    }

    // What is stored

    public string GlobalFile => Path.Combine(Folder, "profiles", "Global.json");
    public string Raw(string path) => File.Exists(path) ? ReadShared(path) : "";
    public ProfileStore Store => new(Folder, Folder);
    public Profile Profile => Store.Load("none", DeviceClass.Headphones);

    /// <summary>Does something and waits until the stored profile is different for it.</summary>
    public void Changes(string what, Action act, string? file = null)
    {
        file ??= GlobalFile;
        var before = Raw(file);
        act();
        Until(() => Raw(file) is { Length: > 0 } now && now != before, what + " did not change what is stored", 5);
        // one save may follow another, and the page is rebuilt after it
        Thread.Sleep(450);
    }

    public void Report(string folder, string name)
    {
        try
        {
            if (File.Exists(LogFile)) File.WriteAllText(Path.Combine(folder, name + ".log"), ReadShared(LogFile));
            Capture.Screen().ToFile(Path.Combine(folder, name + ".png"));
            var tree = new StringBuilder();
            void Walk(AutomationElement e, int depth)
            {
                tree.Append(' ', depth).Append(e.Properties.ControlType.ValueOrDefault).Append(" '").Append(e.Properties.Name.ValueOrDefault)
                    .Append("' #").Append(e.Properties.AutomationId.ValueOrDefault).Append(' ').AppendLine(e.Properties.ClassName.ValueOrDefault);
                if (depth < 14) foreach (var child in e.FindAllChildren()) Walk(child, depth + 1);
            }
            Walk(Window, 0);
            File.WriteAllText(Path.Combine(folder, name + ".txt"), tree.ToString());
        }
        catch (Exception e)
        {
            Console.WriteLine("      no picture: " + e.Message);
        }
    }

    public void Dispose()
    {
        try
        {
            if (!_process.HasExited) { _process.Kill(); _process.WaitForExit(5000); }
        }
        catch (InvalidOperationException) { }
        _automation.Dispose();
        _app.Dispose();
    }
}
