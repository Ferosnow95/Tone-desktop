using System.Text.RegularExpressions;

internal static class Tests
{
    private static readonly (string Group, (string Id, string Title)[] Cards)[] Groups =
    [
        ("Tone", [("parametric", "Parametric EQ"), ("bass", "Bass"), ("vbass", "Virtual bass"), ("loudness", "Loudness"), ("dynloud", "Volume-aware loudness"),
            ("balance", "Balance"), ("autoeq", "AutoEQ"), ("target", "Target and tilt"), ("ddc", "DDC"), ("hearing", "Hearing match")]),
        ("Space", [("style", "Style"), ("reverb", "Reverb"), ("virtualizer", "Virtualizer"), ("depth", "Depth surround"), ("crossfeed", "Crossfeed"),
            ("widen", "Stereo widening"), ("convolver", "Convolver")]),
        ("Dynamics", [("preamp", "Preamp"), ("comp", "Compressor"), ("compander", "Multiband compander"), ("tube", "Vacuum tube"), ("limiter", "Limiter"),
            ("dynbass", "Dynamic bass"), ("warmth", "Analog warmth"), ("safety", "Ear safety"), ("scripts", "Scripts")]),
    ];

    /// <summary>Demo outputs as Demo.cs makes them.</summary>
    private static readonly string Phones = new RouteInfo(DeviceClass.Headphones, "Wired", "", "demo.1").Key;
    private static readonly string[] Others =
        [new RouteInfo(DeviceClass.Speaker, "speaker", "", "demo.2").Key, new RouteInfo(DeviceClass.Speaker, "speaker", "", "demo.3").Key];

    public static readonly (string Name, string? Page, string Size, Action<App> Run)[] All =
    [
        ("cards-tone", "effects", "1440x900", a => Cards(a, 0)),
        ("cards-space", "effects", "1440x900", a => Cards(a, 1)),
        ("cards-dynamics", "effects", "1440x900", a => Cards(a, 2)),
        ("shapes-and-depth", "effects", "1440x900", Shapes),
        ("graph-keyboard", "effects", "1440x900", GraphKeys),
        ("hold-for-original-by-space", "effects", "1440x900", HoldOriginal),
        ("lower-preamp-and-undo", "effects", "1440x900", Preamp),
        ("custom-link-copy-forget", "effects", "1440x900", PerOutput),
        ("switching-on-without-a-file-opens-the-picker", "effects", "1440x900", OpensPicker),
        ("scripts", "effects", "1440x900", Scripts),
        ("hearing-test-start-and-cancel", "effects", "1440x900", HearingTest),
        ("presets", "effects", "1440x900", Presets),
        ("pipeline-and-self-check", "effects", "1440x900", Monitor),
        ("event-log-export", "effects", "1440x900", LogExport),
        ("narrow-window", "effects", "1100x700", Narrow),
        ("mini-window-masters", "mini", "1440x900", Mini),
        ("no-audio-device", null, "", NoDevice),
    ];

    private static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception(what);
    }

    private static void Cards(App a, int g)
    {
        var (group, cards) = Groups[g];
        var problems = new List<string>();
        a.Segment("Effect group", group);
        Thread.Sleep(500);
        var label = g == 1 ? "Space" : "Tone and Dynamics";
        Check(a.Id("group-on").Name == label, "the group switch is called " + a.Id("group-on").Name);
        a.Changes("the group switch", () => App.Toggle(a.Id("group-on")));
        Check((g == 1 ? a.Profile.Switches.Space : a.Profile.Switches.Tone) == false, "the group switch did not switch its master off");
        a.Changes("the group switch back", () => App.Toggle(a.Id("group-on")));

        foreach (var (id, title) in cards)
        {
            try
            {
                App.Invoke(a.Id("card:" + id));
                App.Until(() => a.TryNamed(title, ControlType.Text, a.Details) != null, "the details did not open");
                Thread.Sleep(300);
                if (id == "parametric")
                {
                    // the band controls appear with the first band
                    a.Changes("Parametric on", () => App.Toggle(a.Id("on:parametric")));
                    if (!a.Profile.Fx.Parametric.Bands.Any()) a.Changes("Add band", () => a.Press("Add", a.Details));
                }
                if (id == "scripts") Check(a.Profile.Fx.LiveProg.Stack.Count > 0, "no scripts in the demo profile");
                if (id == "ddc") ImportDdc(a);
                if (id == "convolver") ImportImpulse(a);
                var sliders = Sliders(a, id);
                var switches = Switches(a).Length;
                if (a.TryId("on:" + id) != null)
                {
                    foreach (var control in new[] { "detail-on", "on:" + id })
                    {
                        a.Changes(control, () => App.Toggle(a.Id(control)));
                        if (a.DialogOpen) a.CloseDialog();
                        var before = a.Raw(a.GlobalFile);
                        App.Toggle(a.Id(control));
                        Thread.Sleep(700);
                        if (a.DialogOpen) a.CloseDialog();
                        Check(a.Raw(a.GlobalFile) != before, control + " did not change back");
                    }
                }
                Console.WriteLine($"      {title}: {sliders} sliders, {switches} switches");
            }
            catch (Exception e)
            {
                a.Report(App.Pictures, "card-" + id);
                File.WriteAllText(Path.Combine(App.Pictures, "card-" + id + ".json"), a.Raw(a.GlobalFile));
                problems.Add($"{title}: {e.Message}");
                if (a.Alive && a.DialogOpen) a.CloseDialog();
            }
            a.Healthy();
        }
        Check(problems.Count == 0, string.Join("; ", problems));
    }

    private static string Asset(params string[] parts) =>
        Path.Combine([Path.GetDirectoryName(App.Exe)!, "Assets", "Sound", .. parts]);

    /// <summary>DDC import: a copy of a bundled file under the user's own name.</summary>
    private static void ImportDdc(App a)
    {
        var mine = Path.Combine(a.Folder, "Mine.vdc");
        File.Copy(Directory.GetFiles(Asset("DDC"), "*.vdc")[0], mine);
        a.Press("Import file", a.Details);
        a.PickFile(mine);
        App.Until(() => a.TryNamed("Mine", ControlType.Text, a.Details) != null, "the imported DDC file is not shown");
    }

    /// <summary>An own impulse response, then deleted again, then a bundled one for the switches.</summary>
    private static void ImportImpulse(App a)
    {
        var mine = Path.Combine(a.Folder, "My room.wav");
        File.Copy(Directory.GetFiles(Asset("Convolver"), "*.wav")[0], mine);
        a.Changes("Import an impulse response", () =>
        {
            a.Press("Import file", a.Details);
            a.PickFile(mine);
        });
        Check(a.Profile.Capture.ConvolverFile.StartsWith("user:"), "the own response is not in use: " + a.Profile.Capture.ConvolverFile);
        a.Changes("Delete the own response", () => a.Press("Delete file", a.Details));
        a.Changes("Choose a bundled response", () =>
        {
            App.Toggle(a.Id("detail-on"));
            App.Until(() => a.DialogOpen, "no picker");
            App.Invoke(App.Wait(() => a.All(ControlType.Button).FirstOrDefault(b => b.Properties.Name.ValueOrDefault?.StartsWith("Use ") == true), "no bundled response"));
        });
        App.Until(() => !a.DialogOpen, "the picker stayed open");
        Thread.Sleep(500);
    }

    private static AutomationElement[] Switches(App a) =>
        a.Details.FindAllDescendants(c => c.ByClassName("ToneToggle")).Where(e => e.Properties.AutomationId.ValueOrDefault != "detail-on").ToArray();

    /// <summary>Moves every slider of the open card and flips every switch in it; each has to reach the profile.</summary>
    private static int Sliders(App a, string id)
    {
        var count = a.All(ControlType.Slider, a.Details).Length;
        for (var i = 0; i < count; i++)
        {
            var slider = a.All(ControlType.Slider, a.Details)[i];
            var name = slider.Properties.Name.ValueOrDefault;
            var range = slider.Patterns.RangeValue.Pattern;
            double min = range.Minimum.Value, max = range.Maximum.Value, now = range.Value.Value, quarter = (max - min) / 4;
            var next = now + quarter <= max ? now + quarter : now - quarter;
            a.Changes($"slider '{name}' of {id} ({now} to {next})", () => range.SetValue(next));
        }
        var switches = Switches(a).Length;
        for (var i = 0; i < switches; i++)
        {
            var name = Switches(a)[i].Properties.Name.ValueOrDefault;
            a.Changes($"switch '{name}' of {id}", () => App.Toggle(Switches(a)[i]));
            a.Changes($"switch '{name}' of {id} back", () => App.Toggle(Switches(a)[i]));
        }
        return count;
    }

    private static void Shapes(App a)
    {
        foreach (var shape in new[] { EqShape.V, EqShape.U, EqShape.Flat, EqShape.Custom })
        {
            a.Segment("Curve", shape.Label());
            App.Until(() => a.Profile.Tone.Shape == shape, shape + " was not stored");
            Thread.Sleep(400);
        }
        var depth = a.Named("Depth", ControlType.Slider);
        a.Changes("Depth", () => depth.Patterns.RangeValue.Pattern.SetValue(35));
        Check(a.Profile.Tone.Depth == 35, "depth is " + a.Profile.Tone.Depth);
    }

    private static readonly Regex Point = new(@"^[\d.]+ k?Hz, ");

    private static AutomationElement[] Points(App a) =>
        a.All(ControlType.Button).Where(b => Point.IsMatch(b.Properties.Name.ValueOrDefault ?? "")).ToArray();

    private static void GraphKeys(App a)
    {
        a.Segment("Curve", "Flat");
        Thread.Sleep(600);
        a.Segment("Curve", "Custom");
        Thread.Sleep(600);
        var points = Points(a);
        Check(points.Length == 10, points.Length + " points on the graph");
        a.Focus(points[0]);
        var start = a.Profile.Tone.Gains[0];
        a.Changes("Up", () => Keyboard.Type(VirtualKeyShort.UP));
        Check(a.Profile.Tone.Gains[0] > start, "Up did not raise the point");
        a.Changes("Down", () => Keyboard.Type(VirtualKeyShort.DOWN));
        Check(Math.Abs(a.Profile.Tone.Gains[0] - start) < .01f, "Down did not lower it again");
        Keyboard.Type(VirtualKeyShort.RIGHT);
        App.Until(() => a.Focused.Name.StartsWith("64 Hz"), "Right did not go to the next point");
        Keyboard.Type(VirtualKeyShort.LEFT);
        App.Until(() => a.Focused.Name.StartsWith("32 Hz"), "Left did not go back");
        var reached = new List<string> { a.Focused.Name };
        for (var i = 0; i < 9; i++)
        {
            Keyboard.Type(VirtualKeyShort.TAB);
            Thread.Sleep(150);
            reached.Add(a.Focused.Name);
        }
        Check(reached.Where(n => Point.IsMatch(n)).Distinct().Count() == 10, "Tab reached: " + string.Join(" | ", reached));
    }

    private static void HoldOriginal(App a)
    {
        var button = a.Id("original");
        string Status() => a.Id("original").Properties.ItemStatus.ValueOrDefault ?? "";
        a.Focus(button);
        Keyboard.Press(VirtualKeyShort.SPACE);
        try
        {
            App.Until(() => Status() == "Playing the original", "Space did not switch to the original", 4);
        }
        finally
        {
            Keyboard.Release(VirtualKeyShort.SPACE);
        }
        App.Until(() => Status() == "", "letting Space go did not switch back", 4);
    }

    private static void Preamp(App a)
    {
        var before = a.Profile.Capture.Trim;
        var button = a.Id("preamp");
        Check(button.Name == "Lower preamp", "the button reads " + button.Name);
        a.Changes("Lower preamp", () => App.Invoke(button));
        Check(a.Profile.Capture.Trim < before, $"preamp {before} became {a.Profile.Capture.Trim}");
        App.Until(() => a.Id("preamp").Name == "Undo", "no Undo");
        Thread.Sleep(800);
        a.Changes("Undo", () => App.Invoke(a.Id("preamp")));
        Check(a.Profile.Capture.Trim == before, $"Undo left {a.Profile.Capture.Trim}, not {before}");
    }

    private static void PerOutput(App a)
    {
        a.Segment("This output", "Custom");
        App.Until(() => !a.Store.Linked(Phones), "Custom did not unlink");
        Thread.Sleep(600);
        a.Segment("This output", "Link to Global");
        App.Until(() => a.Store.Linked(Phones), "Link to Global did not link");
        Thread.Sleep(600);
        Check(Others.All(a.Store.Linked), "the other outputs are not linked to start with");
        a.Press("Copy to…");
        App.Invoke(a.Named("All other outputs", ControlType.MenuItem));
        App.Until(() => Others.All(k => !a.Store.Linked(k)), "Copy to did not give the others their own settings");
        Check(a.Store.Load(Others[0], DeviceClass.Speaker).Tone.Shape == a.Profile.Tone.Shape, "the copy differs");
        a.Go("Settings");
        a.Press("Forget Odyssey G95SC (NVIDIA High Definition Audio)");
        App.Until(() => a.Store.Linked(Others[0]), "Forget left the output its own settings");
        Check(!a.Store.Linked(Others[1]), "Forget touched another output");
    }

    private static void OpensPicker(App a)
    {
        a.Card("Tone", "autoeq");
        a.Press("Remove", a.Details);
        App.Until(() => a.Store.AutoEqFor(new RouteInfo(DeviceClass.Headphones, "Wired", "Headphones (WH-1000XM4)", "demo.1")) == null, "Remove kept the profile");
        Thread.Sleep(800);
        foreach (var (group, id, title) in new[] { ("Tone", "autoeq", "AutoEQ profile"), ("Tone", "ddc", "DDC library"), ("Space", "convolver", "Impulse response") })
        {
            a.Card(group, id);
            Check(!App.IsOn(a.Id("on:" + id)), id + " shows as on without a file");
            App.Toggle(a.Id("on:" + id));
            App.Until(() => a.DialogOpen, id + ": no picker");
            a.Named(title);
            a.CloseDialog();
        }
    }

    private static void Scripts(App a)
    {
        a.Card("Dynamics", "scripts");
        List<string> Stack() => a.Profile.Fx.LiveProg.Stack.Select(r => r.Id).ToList();
        var start = Stack();
        Check(start.Count == 2, start.Count + " scripts to start with");
        a.Press("Add script", a.Details);
        App.Until(() => a.DialogOpen, "no script list");
        var add = App.Wait(() => a.All(ControlType.Button).FirstOrDefault(b => b.Name.StartsWith("Add ") && b.Name != "Add script" && b.IsEnabled), "nothing to add");
        a.Changes("Add", () => App.Invoke(add));
        App.Until(() => Stack().Count == 3 && !a.DialogOpen, "the script was not added");
        Thread.Sleep(600);

        // keyboard: choose the first row, then move it down twice without touching anything else
        var first = Stack()[0];
        var rows = a.All(ControlType.ListItem, a.Details);
        Check(rows.Length == 3, rows.Length + " rows");
        a.Focus(rows[0]);
        rows[0].Patterns.SelectionItem.Pattern.Select();
        Thread.Sleep(500);
        a.Focus(a.All(ControlType.ListItem, a.Details)[0]);
        void AltDown()
        {
            using (Keyboard.Pressing(VirtualKeyShort.ALT)) Keyboard.Type(VirtualKeyShort.DOWN);
        }
        a.Changes("Alt+Down", AltDown);
        Check(Stack()[1] == first, "Alt+Down did not move the script");
        Thread.Sleep(500);
        a.Changes("Alt+Down again", AltDown);
        Check(Stack()[2] == first, "the focus did not stay with the moved script");

        var name = a.All(ControlType.ListItem, a.Details)[0].Name;
        var id = Stack()[0];
        a.Changes("script off", () => App.Toggle(App.Wait(() => a.Details.FindAllDescendants(c => c.ByName(name)).FirstOrDefault(App.IsToggle), "no switch for " + name)));
        Check(!a.Profile.Fx.LiveProg.Stack.First(r => r.Id == id).On, "the script is still on");

        var moved = false;
        for (var row = 0; row < 3 && !moved; row++)
        {
            a.All(ControlType.ListItem, a.Details)[row].Patterns.SelectionItem.Pattern.Select();
            Thread.Sleep(700);
            if (a.All(ControlType.Slider, a.Details).FirstOrDefault() is not { } slider) continue;
            var range = slider.Patterns.RangeValue.Pattern;
            a.Changes("a script's slider", () => range.SetValue(Math.Abs(range.Value.Value - range.Maximum.Value) > 1e-6 ? range.Maximum.Value : range.Minimum.Value));
            moved = true;
        }
        Check(moved, "no script had a slider");

        name = a.All(ControlType.ListItem, a.Details)[0].Name;
        a.Changes("Remove", () => a.Press("Remove " + name, a.Details));
        Check(Stack().Count == 2, "not removed");
    }

    private static void HearingTest(App a)
    {
        a.Card("Tone", "hearing");
        a.Press("Take the test", a.Details);
        App.Until(() => a.DialogOpen, "no test");
        a.Press("Start");
        // with no audio device the runner cannot play the tone; either way the dialog has to say what happens
        var state = App.Wait(() => a.TryNamed("I hear it", ControlType.Button) != null ? "running"
            : a.TryNamed("The test tone could not be played.") != null ? "no tone, and it says so" : null, "Start did nothing");
        Console.WriteLine("      hearing test: " + state);
        a.CloseDialog();
        Check(a.Alive, "Tone closed");
        Check(!a.Profile.Fx.Hearing.On, "a cancelled test switched the effect on");
    }

    private static void Presets(App a)
    {
        var mine = Path.Combine(a.Folder, "Presets", "Test preset.tone.json");
        var copy = Path.Combine(a.Folder, "Presets", "Test preset copy.tone.json");
        a.Go("Presets");
        a.Press("New from current");
        App.Until(() => a.DialogOpen, "no name dialog");
        App.Wait(() => a.All(ControlType.Edit).FirstOrDefault(), "no name box").Patterns.Value.Pattern.SetValue("Test preset");
        App.Invoke(a.Id("PrimaryButton"));
        App.Until(() => File.Exists(mine), "New did not write the preset");
        var saved = a.Profile;
        Thread.Sleep(500);

        var factory = Directory.GetFiles(Path.Combine(Path.GetDirectoryName(App.Exe)!, "Assets", "Presets"), "Bass Boost.tone.json").Single();
        a.Changes("Apply a factory preset", () => a.Press("Apply Bass Boost"));
        a.Changes("Apply my preset", () => a.Press("Apply Test preset"));
        Check(a.Profile.Tone.Bass == saved.Tone.Bass && a.Profile.Tone.Gains.SequenceEqual(saved.Tone.Gains), "applying did not bring the saved settings back");
        Check(File.Exists(factory), "the factory preset is gone");

        a.Press("Test preset");
        a.Press("Duplicate");
        App.Until(() => File.Exists(copy), "no duplicate");
        a.Press("Test preset copy");
        a.Press("Delete preset");
        App.Until(() => a.DialogOpen, "no confirmation");
        App.Invoke(a.Id("PrimaryButton"));
        App.Until(() => !File.Exists(copy), "not deleted");

        a.Press("Test preset");
        a.Press("Export");
        var exported = Path.Combine(a.Folder, "Presets export", "Test preset.tone.json");
        App.Until(() => File.Exists(exported), "not exported");

        // a profile in the phone's format, under another name
        var phone = Path.Combine(a.Folder, "From phone.tone.json");
        var profile = saved with { Tone = saved.Tone with { Balance = 40 } };
        File.WriteAllText(phone, PresetFile.Write("From phone", profile));
        a.Press("Import");
        a.PickFile(phone);
        App.Until(() => File.Exists(Path.Combine(a.Folder, "Presets", "From phone.tone.json")), "not imported");
        a.Changes("Apply the imported profile", () => a.Press("Apply From phone"));
        Check(a.Profile.Tone.Balance == 40, "the imported profile did not arrive");
    }

    private static void Monitor(App a)
    {
        a.Go("Monitor");
        a.Press("Run self-check");
        a.Named("The audio engine is not running.");
        Check(a.TryNamed("Open Loud") == null && a.TryNamed("Open Limit") == null, "the pipeline shows tile names");
        a.Press("Open AutoEQ");
        App.Until(() => a.TryId("details") != null && a.TryNamed("AutoEQ", ControlType.Text, a.Details) != null, "the pipeline did not open AutoEQ");
        a.Go("Monitor");
        a.Press("Open Bass");
        App.Until(() => a.TryId("details") != null && a.TryNamed("Bass", ControlType.Text, a.Details) != null, "the pipeline did not open Bass");
    }

    private static void LogExport(App a)
    {
        a.Go("Monitor");
        var file = Path.Combine(a.Folder, "events.txt");
        a.Press("Export");
        a.PickFile(file);
        App.Until(() => File.Exists(file), "the log was not saved");
    }

    private static void Narrow(App a)
    {
        // the demo has just switched outputs
        Check(a.TryNamed("Show sources", ControlType.Button) != null, "the Outputs column is not folded");
        a.Named("Undo", ControlType.Button);
        a.Press("Show sources");
        a.Named("Outputs", ControlType.List);
        a.Named("Hide sources", ControlType.Button);
        a.Press("Hide sources");
        a.Named("Show sources", ControlType.Button);
    }

    private static void Mini(App a)
    {
        var mini = a.Other("Tone mini");
        var switches = App.Wait(() => mini.FindAllDescendants(c => c.ByClassName("ToneToggle")) is { Length: > 0 } s ? s : null, "no switches");
        var names = switches.Select(s => s.Properties.Name.ValueOrDefault ?? "").Where(n => n is "Tone and Dynamics" or "Space" or "Dynamics" or "Tone").ToList();
        Check(names.SequenceEqual(["Tone and Dynamics", "Space"]), "masters: " + string.Join(", ", names));
        foreach (var name in names)
        {
            a.Changes(name, () => App.Toggle(a.Named(name, scope: a.Other("Tone mini"))));
            Check((name == "Space" ? a.Profile.Switches.Space : a.Profile.Switches.Tone) == false, name + " did not switch off");
        }
    }

    private static void NoDevice(App a)
    {
        App.Wait(() => a.All(ControlType.Text).FirstOrDefault(t => t.Name.Contains("The Tone audio driver is not installed") ||
            t.Name.Contains("Tone needs its virtual audio device")), "no message about the missing driver", 20);
        a.Named("Install audio driver", ControlType.Button);
        foreach (var section in new[] { "Presets", "Monitor", "Settings", "Effects" })
        {
            a.Go(section);
            a.Healthy();
        }
        a.Card("Dynamics", "compander");
        a.Card("Tone", "hearing");
    }
}
