using System.Drawing;
using System.Runtime.InteropServices;
using FlaUI.Core.Capturing;

/// <summary>Measurements off the screen: text centred in its control, even gaps around a pill, hover over a whole card.</summary>
internal static partial class Pixels
{
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfo(uint action, int param, IntPtr value, uint flags);

    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);

    private const uint SetLogicalDpiOverride = 0x009F, MouseMove = 0x0001;

    /// <summary>Puts the pointer somewhere. Real moves follow, without which WinUI sees no hover.</summary>
    internal static void PointAt(int x, int y)
    {
        Mouse.Position = new Point(x, y);
        foreach (var by in new[] { 2, -2, 1, -1 })
        {
            Thread.Sleep(50);
            mouse_event(MouseMove, by, 0, 0, UIntPtr.Zero);
        }
    }

    /// <summary>Changes the scale of the runner's display, in steps of 25 % from its recommended one.</summary>
    public static void DisplayScale(int steps)
    {
        if (!SystemParametersInfo(SetLogicalDpiOverride, steps, IntPtr.Zero, 1))
            throw new Exception("the display scale could not be set: error " + Marshal.GetLastWin32Error());
        Thread.Sleep(3000);
    }

    private static Bitmap Shot(Rectangle at) => (Bitmap)Capture.Rectangle(at).Bitmap.Clone();

    private static double Light(Color c) => .299 * c.R + .587 * c.G + .114 * c.B;

    /// <summary>Free space above the capital and below the baseline of the text in a control, in screen pixels.</summary>
    private static (int Above, int Below) Text(Rectangle control, double scale)
    {
        using var shot = Shot(control);
        var edge = (int)Math.Ceiling(4 * scale);
        var ground = Light(shot.GetPixel(shot.Width / 2, edge));
        var most = 0.0;
        for (var y = edge; y < shot.Height - edge; y++)
            for (var x = edge; x < shot.Width - edge; x++)
                most = Math.Max(most, Math.Abs(Light(shot.GetPixel(x, y)) - ground));
        bool Ink(int x, int y) => Math.Abs(Light(shot.GetPixel(x, y)) - ground) > most * .4;

        // the capital: the first run of inked columns
        int top = int.MaxValue, column = edge;
        bool Inked(int x) => Enumerable.Range(edge, shot.Height - 2 * edge).Any(y => Ink(x, y));
        while (column < shot.Width - edge && !Inked(column)) column++;
        for (; column < shot.Width - edge && Inked(column); column++)
            top = Math.Min(top, Enumerable.Range(edge, shot.Height - 2 * edge).First(y => Ink(column, y)));
        // the baseline: the lowest row with much ink in it, which descenders do not have
        var rows = Enumerable.Range(0, shot.Height).Select(y => y < edge || y >= shot.Height - edge ? 0
            : Enumerable.Range(edge, shot.Width - 2 * edge).Count(x => Ink(x, y))).ToArray();
        var bottom = Array.FindLastIndex(rows, n => n >= rows.Max() * .3);
        if (top == int.MaxValue || bottom < top) throw new Exception("no text found in the control");
        return (top, shot.Height - 1 - bottom);
    }

    /// <summary>The edges of the filled pill of a chosen segment, in screen pixels.</summary>
    private static Rectangle Pill(Rectangle group, Rectangle segment, double scale)
    {
        using var shot = Shot(group);
        var seg = new Rectangle(segment.X - group.X, segment.Y - group.Y, segment.Width, segment.Height);
        // left of the text, below the rounded corner
        int x = seg.Left + (int)(8 * scale), y = seg.Top + (int)Math.Round(8 * scale);
        var fill = shot.GetPixel(x, y);
        bool Same(int px, int py) => px >= 0 && py >= 0 && px < shot.Width && py < shot.Height && Near(shot.GetPixel(px, py), fill);
        int left = x, right = seg.Right - (int)(8 * scale), top = y, bottom = y;
        while (Same(left - 1, y)) left--;
        while (Same(right + 1, y)) right++;
        while (Same(x, top - 1)) top--;
        while (Same(x, bottom + 1)) bottom++;
        return new Rectangle(group.X + left, group.Y + top, right - left + 1, bottom - top + 1);
    }

    private static bool Near(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) <= 5;

    public static void Measure(App a, int percent)
    {
        var dpi = GetDpiForWindow(a.Window.Properties.NativeWindowHandle.Value);
        var scale = dpi / 96.0;
        Console.WriteLine($"      scale {scale * 100:0} %");
        if (dpi != 96 * percent / 100) throw new Exception($"Tone runs at {scale * 100:0} %, not {percent} %");
        a.Window.SetForeground();
        var problems = new List<string>();
        void Away() => PointAt(a.Window.BoundingRectangle.Left + 200, a.Window.BoundingRectangle.Top + 12);
        void Even(string what, int one, int other)
        {
            if (Math.Abs(one - other) > 1) problems.Add($"{what}: {one} and {other}");
        }
        void Centred(string what, Rectangle control)
        {
            var (above, below) = Text(control, scale);
            Console.WriteLine($"      {what}: {control.Height} px high, {above} above the capital, {below} below the baseline");
            Even(what, above, below);
        }

        // in a folded window the notice of the output switch lies over the group tabs while it shows
        App.Until(() => a.TryId("UndoButton") == null, "the notice stayed", 25);
        Away();
        Thread.Sleep(500);
        foreach (var id in new[] { "original", "preset" })
        {
            var button = a.Id(id).BoundingRectangle;
            Centred("button " + id, button);
            Even("height of " + id, button.Height, (int)Math.Round(36 * scale));
        }

        var names = new[] { "Tone", "Space", "Dynamics" };
        for (var i = 0; i < names.Length; i++)
        {
            a.Segment("Effect group", names[i]);
            Away();
            Thread.Sleep(800);
            var group = a.Named("Effect group", ControlType.Group);
            var segments = names.Select(n => a.Named(n, scope: group).BoundingRectangle).ToArray();
            var frame = group.BoundingRectangle;
            var pill = Pill(frame, segments[i], scale);
            int top = pill.Top - frame.Top, bottom = frame.Bottom - pill.Bottom;
            // the outer sides end at the frame, the inner ones at the next segment
            var left = pill.Left - (i == 0 ? frame.Left : segments[i - 1].Right);
            var right = (i == 2 ? frame.Right : segments[i + 1].Left) - pill.Right;
            Console.WriteLine($"      pill {names[i]}: left {left}, right {right}, top {top}, bottom {bottom}");
            Even($"pill {names[i]} top and bottom", top, bottom);
            if (i == 0) Even("first pill left and top", left, top);
            if (i == 2) Even("last pill right and top", right, top);
            if (i == 1) Even("middle pill left and right", left, right);
            Centred("segment " + names[i], segments[i]);
        }

        a.Segment("Effect group", "Tone");
        Thread.Sleep(800);
        Away();
        Thread.Sleep(500);
        var card = a.Id("card:vbass").BoundingRectangle;
        using var rest = Shot(card);
        // the first real pointer input of a session can be swallowed, so it comes in again until the card answers
        Bitmap? lit = null;
        for (var attempt = 0; attempt < 5 && (lit == null || Light(lit.GetPixel(2, card.Height / 2)) - Light(rest.GetPixel(2, card.Height / 2)) < 5); attempt++)
        {
            Away();
            Thread.Sleep(200);
            PointAt(card.Left + card.Width / 3, card.Top + card.Height / 2);
            Thread.Sleep(800);
            lit?.Dispose();
            lit = Shot(card);
        }
        using var hover = lit!;
        foreach (var (where, x, y) in new[] { ("left", 1, card.Height / 2), ("right", card.Width - 2, card.Height / 2), ("top", card.Width / 2, 1), ("bottom", card.Width / 2, card.Height - 2) })
        {
            var change = Light(hover.GetPixel(x, y)) - Light(rest.GetPixel(x, y));
            Console.WriteLine($"      hover at the {where} edge of the card: {change:0.0} lighter");
            if (change < 5) problems.Add($"the hover fill does not reach the {where} edge of the card ({change:0.0})");
        }
        if (problems.Count > 0) throw new Exception(string.Join("; ", problems));
    }
}
