using System.Drawing;
using System.Text.Json.Nodes;

/// <summary>The Outputs and Inputs columns, on the demo's devices, which behave as Windows' do.</summary>
internal static class Devices
{
    private static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception(what);
    }

    private static string[] Order(App a) => a.All(ControlType.ListItem, a.Named("Outputs", ControlType.List))
        .Select(i => i.Properties.AutomationId.ValueOrDefault ?? "").Where(i => i.StartsWith("output:")).Select(i => i[7..]).ToArray();

    private static string Meta(App a, string id) => a.Id("meta:" + id).Properties.Name.ValueOrDefault ?? "";

    private static readonly string[] Outputs = ["demo.1", "demo.2", "demo.3", "demo.4"];
    private static readonly string[] Inputs = ["demo.mic1", "demo.mic2", "demo.mic3"];

    private static string InUse(App a, string[] ids) =>
        string.Join(",", ids.Where(id => a.TryId("meta:" + id) != null && Meta(a, id).StartsWith("In use")));

    private static void Uses(App a, string id, string how)
    {
        var ids = Inputs.Contains(id) ? Inputs : Outputs;
        App.Until(() => InUse(a, ids) == id, $"{how}: in use is '{InUse(a, ids)}', not {id}");
    }

    private static void Turn(App a, string id, bool on)
    {
        var toggle = a.Id("switch:" + id);
        Check(App.IsOn(toggle) != on, $"the switch of {id} is already {(on ? "on" : "off")}");
        App.Toggle(toggle);
        App.Until(() => App.IsOn(a.Id("switch:" + id)) == on, $"the switch of {id} did not go {(on ? "on" : "off")}");
        Thread.Sleep(500);
    }

    public static void OffStaysListed(App a)
    {
        var order = Order(a);
        Check(order.SequenceEqual(Outputs), "outputs: " + string.Join(",", order));
        Uses(a, "demo.1", "at start");
        Uses(a, "demo.mic1", "at start");
        Check(Meta(a, "demo.4") == "Disabled in Windows", "demo.4: " + Meta(a, "demo.4"));

        Turn(a, "demo.2", false);
        // past the next refresh
        Thread.Sleep(3000);
        Check(Order(a).SequenceEqual(order), "a disabled output moved: " + string.Join(",", Order(a)));
        Check(Meta(a, "demo.2") == "Disabled in Windows" && !App.IsOn(a.Id("switch:demo.2")), "demo.2: " + Meta(a, "demo.2"));

        // the playing one: the next usable one takes over
        Turn(a, "demo.1", false);
        Uses(a, "demo.3", "the playing output was switched off");
        Turn(a, "demo.3", false);
        a.Named("No output is on", ControlType.Text);
        Check(InUse(a, Outputs) == "", "in use with everything off: " + InUse(a, Outputs));
        Turn(a, "demo.3", true);
        Uses(a, "demo.3", "the only output was switched on");
        Turn(a, "demo.mic2", false);

        a.Restart();
        Check(Order(a).SequenceEqual(order), "after a restart: " + string.Join(",", Order(a)));
        foreach (var id in new[] { "demo.1", "demo.2", "demo.4" })
            Check(Meta(a, id) == "Disabled in Windows", $"after a restart {id}: {Meta(a, id)}");
        Check(!App.IsOn(a.Id("switch:demo.mic2")), "the input is on again after a restart");
        Turn(a, "demo.2", true);
        Check(Meta(a, "demo.2") != "Disabled in Windows" && Order(a).SequenceEqual(order), "demo.2 did not come back in place");
    }

    public static void ChooseWhatPlays(App a)
    {
        Uses(a, "demo.1", "at start");
        a.Id("output:demo.2").Patterns.SelectionItem.Pattern.Select();
        App.Until(() => a.TryId("use-this") != null, "the selected card offers nothing");
        Thread.Sleep(500);
        Uses(a, "demo.1", "selecting another card");
        Check(a.Id("use-this").Name == "Use this device", "the button says " + a.Id("use-this").Name);
        Check(a.Id("use-this").BoundingRectangle.Height >= 36 * a.Id("switch:demo.1").BoundingRectangle.Height / 20 - 2, "the button is low");
        App.Invoke(a.Id("use-this"));
        Uses(a, "demo.2", "the card's button");
        App.Until(() => a.TryId("use-this") == null, "the button stays on the output in use");

        App.Invoke(a.Id("use:demo.3"));
        Uses(a, "demo.3", "the small Use button");

        // double click; the first pointer input of a session can be swallowed
        a.Window.SetForeground();
        for (var attempt = 0; attempt < 3 && InUse(a, Outputs) != "demo.1"; attempt++)
        {
            a.Id("name:demo.1").DoubleClick();
            Thread.Sleep(1500);
        }
        Uses(a, "demo.1", "double click");

        ByMenu(a, "output:demo.2");
        Uses(a, "demo.2", "the menu, by keyboard");

        // the Use button itself, by keyboard
        a.Focus(a.Id("use:demo.3"));
        Keyboard.Type(VirtualKeyShort.SPACE);
        Uses(a, "demo.3", "Space on the Use button");

        a.Id("output:demo.4").Patterns.SelectionItem.Pattern.Select();
        App.Until(() => a.TryId("use-this")?.Name == "Turn on and use", "no 'Turn on and use' on a disabled output");
        App.Invoke(a.Id("use-this"));
        Uses(a, "demo.4", "turn on and use");
        Check(App.IsOn(a.Id("switch:demo.4")), "demo.4 is not on");

        App.Invoke(a.Id("use:demo.mic2"));
        Uses(a, "demo.mic2", "Use on an input");
        ByMenu(a, "input:demo.mic1");
        Uses(a, "demo.mic1", "the input menu");
        Check(InUse(a, Outputs) == "demo.4", "choosing an input moved the output");

        a.Restart();
        Uses(a, "demo.4", "after a restart");
    }

    private static void ByMenu(App a, string card)
    {
        a.Focus(a.Id(card));
        using (Keyboard.Pressing(VirtualKeyShort.SHIFT)) Keyboard.Type(VirtualKeyShort.F10);
        a.Named("Use this device", ControlType.MenuItem);
        foreach (var item in new[] { "Turn off in Windows", "Mute", "Move up", "Move down" })
            a.Named(item, ControlType.MenuItem);
        Thread.Sleep(500);
        if (a.Focused.Properties.Name.ValueOrDefault != "Use this device") Keyboard.Type(VirtualKeyShort.DOWN);
        Thread.Sleep(200);
        Keyboard.Type(VirtualKeyShort.RETURN);
        Thread.Sleep(500);
    }

    public static void NothingMovesOnHover(App a)
    {
        string[] parts = ["name:demo.3", "switch:demo.3", "output:demo.3"];
        a.Window.SetForeground();
        var window = a.Window.BoundingRectangle;
        void Away() => Pixels.PointAt(window.Left + 600, window.Top + 12);
        Away();
        Thread.Sleep(500);
        var before = parts.Select(p => a.Id(p).BoundingRectangle).ToArray();
        var card = before[2];
        // a point of the card's own fill, under its top edge
        Color Fill()
        {
            using var shot = FlaUI.Core.Capturing.Capture.Rectangle(card);
            return shot.Bitmap.GetPixel(card.Width / 2, 4);
        }
        var rest = Fill();
        var lit = false;
        // the first real pointer input of a session can be swallowed, so it comes in again until the card answers
        for (var attempt = 0; attempt < 8 && !lit; attempt++)
        {
            Away();
            Thread.Sleep(200);
            Pixels.PointAt(card.Left + card.Width / 3, card.Top + card.Height / 2);
            Thread.Sleep(800);
            lit = Fill() != rest;
        }
        Capture(a, "hover");
        Check(lit, $"the card {card} did not light up under the pointer");
        // the name may lose its end to the button and the number; where it starts, and the rest, stay
        var name = a.Id(parts[0]).BoundingRectangle;
        Check(name.Location == before[0].Location && name.Height == before[0].Height && name.Width <= before[0].Width,
            $"the name moved on hover from {before[0]} to {name}");
        for (var i = 1; i < parts.Length; i++)
            Check(a.Id(parts[i]).BoundingRectangle == before[i], $"{parts[i]} moved on hover from {before[i]} to {a.Id(parts[i]).BoundingRectangle}");
        Away();
        App.Until(() => a.Id(parts[0]).BoundingRectangle == before[0], "the name did not get its width back");
    }

    /// <summary>At the smallest checked size the header and the curve toolbar are whole, Outputs open or folded.</summary>
    public static void ToolsFit(App a)
    {
        void Whole(string state)
        {
            Thread.Sleep(1000);
            var shell = a.Id("main-shell").BoundingRectangle;
            var card = a.Id("graph-card").BoundingRectangle;
            void Inside(string what, AutomationElement e, Rectangle box, int least)
            {
                var r = e.BoundingRectangle;
                Console.WriteLine($"      {state}, {what}: {r.Width} x {r.Height}");
                Check(box.Contains(r) && r.Width >= least, $"{state}: {what} is cut off: {r} in {box}, at least {least} wide");
            }
            Check(a.Window.BoundingRectangle.Contains(shell) && shell.Contains(card), $"{state}: the page sticks out: {card} in {shell}");
            Inside("title", a.Id("title"), shell, 100);
            Inside("Custom or Global", a.Named("This output", ControlType.Group), shell, 150);
            Inside("preset", a.Id("preset"), shell, 120);
            Inside("curve shapes", a.Named("Curve", ControlType.Group), card, 250);
            Check(a.Named("Curve", ControlType.Group).BoundingRectangle.Width < 340, $"{state}: the frame of the shapes is stretched");
            Inside("depth label", a.Id("depth-label"), card, 25);
            Inside("depth slider", a.Named("Depth", ControlType.Slider), card, 60);
            Inside("depth value", a.Id("depth-value"), card, 30);
            Inside("hold for original", a.Id("original"), card, 115);
            Inside("graph options", a.Id("graph-options"), card, 36);
        }
        Whole("Outputs folded");
        a.Press("Show sources");
        Whole("Outputs open");
        Capture(a, "tools-narrow");
    }

    private static void Capture(App a, string name) =>
        FlaUI.Core.Capturing.Capture.Element(a.Window).ToFile(Path.Combine(App.Pictures, name + ".png"));

    /// <summary>Left out in devices.txt but enabled, and a device Windows will not switch.</summary>
    public static void UnusedAndRefused(App a)
    {
        a.Restart(() =>
        {
            var file = Path.Combine(a.Folder, "devices-demo.json");
            var state = JsonNode.Parse(File.ReadAllText(file))!;
            foreach (var d in state["Devices"]!.AsArray())
            {
                if ((string?)d!["Id"] == "demo.3") d["Excluded"] = true;
                if ((string?)d["Id"] == "demo.2") d["Refuses"] = true;
            }
            File.WriteAllText(file, state.ToJsonString());
        });
        Check(!App.IsOn(a.Id("switch:demo.3")) && Meta(a, "demo.3") == "Not used by Tone", "demo.3: " + Meta(a, "demo.3"));
        Turn(a, "demo.3", true);
        Check(Meta(a, "demo.3") != "Not used by Tone", "demo.3 is still left out");

        App.Toggle(a.Id("switch:demo.2"));
        App.Until(() => a.TryId("SwitchText")?.Name.StartsWith("Windows would not turn") == true, "no word that Windows refused");
        Check(App.IsOn(a.Id("switch:demo.2")) && Meta(a, "demo.2") != "Disabled in Windows", "the refused switch did not go back");
    }
}
