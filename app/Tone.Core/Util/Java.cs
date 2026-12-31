using System.Globalization;
using System.Text;

namespace Tone.Core;

/// <summary>Rounding, single precision maths and number text exactly as the phone app computes them.</summary>
public static class J
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Half rounds towards positive infinity; NaN gives 0.</summary>
    public static int Round(double x)
    {
        if (double.IsNaN(x)) return 0;
        var f = Math.Floor(x);
        return (int)(x - f >= 0.5 ? f + 1 : f);
    }
    public static float Pow(float a, float b) => (float)Math.Pow(a, b);
    public static float Sqrt(float a) => (float)Math.Sqrt(a);
    public static float Log10(float a) => (float)Math.Log10(a);
    public static float Log2(float a) => (float)(Math.Log(a) / Math.Log(2.0));
    public static float Ln(float a) => (float)Math.Log(a);
    public static float Exp(float a) => (float)Math.Exp(a);
    public static float Sin(float a) => (float)Math.Sin(a);
    public static float Cos(float a) => (float)Math.Cos(a);
    public static float Asin(float a) => (float)Math.Asin(a);
    public static float Hypot(float a, float b) => (float)Math.Sqrt((double)a * a + (double)b * b);
    public static float Fin(this float x, float d) => float.IsFinite(x) ? x : d;

    /// <summary>"%.nf": the shortest decimal form of the value, rounded half up.</summary>
    public static string F(double v, int decimals)
    {
        if (double.IsNaN(v)) return "NaN";
        if (double.IsInfinity(v)) return v > 0 ? "Infinity" : "-Infinity";
        var fmt = "F" + decimals;
        if (Math.Abs(v) >= 1e20) return v.ToString(fmt, Inv);
        var d = Math.Abs(v) < 1e-20 ? 0m : decimal.Parse(v.ToString("R", Inv), NumberStyles.Float, Inv);
        var s = Math.Round(Math.Abs(d), decimals, MidpointRounding.AwayFromZero).ToString(fmt, Inv);
        return double.IsNegative(v) ? "-" + s : s;
    }

    public static string Str(double v) => Num(v.ToString("R", Inv), v, Math.Abs(v));
    public static string Str(float v) => Num(v.ToString("R", Inv), v, Math.Abs(v));
    private static string Num(string r, double v, double a)
    {
        if (!double.IsFinite(v)) return F(v, 0);
        var e = r.IndexOf('E');
        if (a != 0 && (a < 1e-3 || a >= 1e7))
        {
            if (e < 0) r = double.Parse(r, Inv).ToString("0.################E0", Inv);
            e = r.IndexOf('E');
            var m = r[..e];
            if (!m.Contains('.')) m += ".0";
            return m + "E" + int.Parse(r[(e + 1)..], Inv);
        }
        if (e >= 0) r = decimal.Parse(r, NumberStyles.Float, Inv).ToString(Inv);
        return r.Contains('.') ? r : r + ".0";
    }

    /// <summary>Splits on \r\n, \n or \r.</summary>
    public static IEnumerable<string> Lines(string s)
    {
        var start = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] != '\n' && s[i] != '\r') continue;
            yield return s[start..i];
            if (s[i] == '\r' && i + 1 < s.Length && s[i + 1] == '\n') i++;
            start = i + 1;
        }
        yield return s[start..];
    }

    public static float? FloatOrNull(string s) =>
        float.TryParse(s, NumberStyles.Float, Inv, out var v) ? v : null;
    public static double? DoubleOrNull(string s) =>
        double.TryParse(s, NumberStyles.Float, Inv, out var v) ? v : null;
    public static int? IntOrNull(string s) =>
        int.TryParse(s, NumberStyles.AllowLeadingSign, Inv, out var v) ? v : null;

    /// <summary>The name an enum value has in saved settings: SmallRoom is SMALL_ROOM.</summary>
    public static string Name<E>(E v) where E : struct, Enum
    {
        var s = v.ToString();
        var b = new StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            if (i > 0 && char.IsUpper(s[i])) b.Append('_');
            b.Append(char.ToUpperInvariant(s[i]));
        }
        return b.ToString();
    }
    public static E EnumOr<E>(string? name, E d) where E : struct, Enum
    {
        foreach (var v in Enum.GetValues<E>()) if (Name(v) == name) return v;
        return d;
    }
}
