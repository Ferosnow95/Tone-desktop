namespace Tone.Core;

/// <summary>When a running engine should stop, and when a new one may start. All times are uptime milliseconds.</summary>
public static class CaptureRules
{
    public const long IdleMs = 45_000, SilentMs = 3000, StallMs = 2500;
    /// <summary>Audio can flow this long before a playback reading notices it.</summary>
    public const long ReadingLagMs = 2000;
    /// <summary>A playback reading must be this much newer than a session close to count.</summary>
    public const long CloseSettleMs = 500;

    public enum Verdict { Keep, Stall, Silent, Idle }

    public sealed record Run(long Now, long StartedAt, long LastBlockAt, long LastSignalAt, long SeenAt,
        /// <summary>For each app that is playing: since when.</summary>
        IReadOnlyList<long> ActiveSince, long? LastPlayedAt);

    /// <summary>A stall or digital silence counts only while something plays, confirmed by a playback reading taken after the limit.</summary>
    public static Verdict Check(Run r)
    {
        foreach (var playingSince in r.ActiveSince)
        {
            var since = Math.Max(playingSince, r.StartedAt);
            if (r.SeenAt - Math.Max(since, r.LastBlockAt) > StallMs) return Verdict.Stall;
            if (r.LastSignalAt <= Math.Max(r.StartedAt, since - ReadingLagMs) && r.SeenAt - since > SilentMs) return Verdict.Silent;
        }
        var quietSince = Math.Max(r.StartedAt, Math.Max(r.LastPlayedAt ?? 0, r.LastSignalAt));
        return r.ActiveSince.Count == 0 && r.Now - quietSince >= IdleMs ? Verdict.Idle : Verdict.Keep;
    }

    public static bool StillPlaying(long? closedAt, long seenAt) => closedAt == null || seenAt - closedAt >= CloseSettleMs;
}
