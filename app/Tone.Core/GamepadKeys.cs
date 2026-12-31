namespace Tone.Core;

public enum PadAction { Activate, Back, PrevTab, NextTab, HoldOriginal }

/// <summary>What a key does on the focused graph.</summary>
public enum GraphKey { Enter, Leave, PrevPoint, NextPoint, GainUp, GainDown, FreqUp, FreqDown, Wider, Narrower, Swallow, Pass }

/// <summary>Buttons and keys that matter here; the window maps its own input to these.</summary>
public enum PadKey { A, B, X, Y, L1, R1, L2, R2, DpadLeft, DpadRight, DpadUp, DpadDown, DpadCenter, Enter, NumpadEnter, Back, Escape, Other }

public static class GamepadKeys
{
    public const float GainStep = .5f;

    public static PadAction? Action(PadKey k) => k switch
    {
        PadKey.A => PadAction.Activate,
        PadKey.B => PadAction.Back,
        PadKey.L1 => PadAction.PrevTab,
        PadKey.R1 => PadAction.NextTab,
        PadKey.X => PadAction.HoldOriginal,
        _ => null,
    };

    private static bool Activates(PadKey k) => k is PadKey.DpadCenter or PadKey.Enter or PadKey.NumpadEnter or PadKey.A;
    private static bool Leaves(PadKey k) => k is PadKey.Back or PadKey.Escape or PadKey.B;

    public static GraphKey Graph(bool editing, PadKey k) =>
        !editing ? (Activates(k) ? GraphKey.Enter : GraphKey.Pass) :
        Leaves(k) ? GraphKey.Leave :
        k switch
        {
            PadKey.DpadLeft => GraphKey.PrevPoint,
            PadKey.DpadRight => GraphKey.NextPoint,
            PadKey.DpadUp => GraphKey.GainUp,
            PadKey.DpadDown => GraphKey.GainDown,
            _ => Activates(k) ? GraphKey.Swallow : GraphKey.Pass,
        };

    /// <summary>Parametric editing: directions move the point, L2 and R2 change its width, Y or A steps to the next one.</summary>
    public static GraphKey Parametric(bool editing, PadKey k) =>
        !editing ? Graph(false, k) :
        Leaves(k) ? GraphKey.Leave :
        k switch
        {
            PadKey.DpadLeft => GraphKey.FreqDown,
            PadKey.DpadRight => GraphKey.FreqUp,
            PadKey.DpadUp => GraphKey.GainUp,
            PadKey.DpadDown => GraphKey.GainDown,
            PadKey.L2 => GraphKey.Narrower,
            PadKey.R2 => GraphKey.Wider,
            _ => k == PadKey.Y || Activates(k) ? GraphKey.NextPoint : GraphKey.Pass,
        };

    /// <summary>The tab delta places along order from current, wrapping.</summary>
    public static int Tab(IReadOnlyList<int> order, int current, int delta)
    {
        var i = 0;
        for (var k = 0; k < order.Count; k++) if (order[k] == current) { i = k; break; }
        return order[((i + delta) % order.Count + order.Count) % order.Count];
    }
}
