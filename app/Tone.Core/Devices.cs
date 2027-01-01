namespace Tone.Core;

/// <summary>A device as the engine remembers it (devices.txt), in its priority order.</summary>
public sealed record EngineEntry(string Id, string Name, string FormFactor, bool Connected, bool Excluded, bool Output);

/// <summary>A device Windows lists as active or disabled.</summary>
public sealed record WindowsEntry(string Id, string Name, string FormFactor, bool Disabled);

/// <summary>One row of the Outputs or Inputs column.</summary>
public sealed record DeviceRow(string Id, string Name, string FormFactor, bool Connected, bool Disabled, bool Excluded, bool Output);

public static class DeviceList
{
    private static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// The listed devices in the saved order, and the order to save. A device keeps its place in that order while it is
    /// disabled or away. New ones the engine knows go where the engine put them; new ones it has never seen go last.
    /// </summary>
    /// <param name="listActive">Inputs: the engine knows none of them, so an active one is listed on Windows' word.</param>
    public static (List<DeviceRow> Rows, List<string> Order) Merge(IReadOnlyList<EngineEntry> engine,
        IReadOnlyList<WindowsEntry> windows, IReadOnlyList<string> saved, bool listActive = false)
    {
        var win = new Dictionary<string, WindowsEntry>(Ids);
        foreach (var w in windows) win[w.Id] = w;

        // a renamed device leaves its old entry behind under the same id: the connected or current one counts
        var known = new Dictionary<string, EngineEntry>(Ids);
        var engineOrder = new List<string>();
        foreach (var e in engine)
        {
            if (!known.TryGetValue(e.Id, out var held))
            {
                known[e.Id] = e;
                engineOrder.Add(e.Id);
            }
            else if (!held.Connected && (e.Connected || (win.TryGetValue(e.Id, out var w) && w.Name == e.Name)))
            {
                known[e.Id] = e;
            }
        }

        var order = saved.Distinct(Ids).ToList();
        var placed = new HashSet<string>(order, Ids);
        var after = -1;
        foreach (var id in engineOrder)
        {
            if (placed.Add(id)) order.Insert(after + 1, id);
            after = order.FindIndex(x => Ids.Equals(x, id));
        }
        foreach (var w in windows)
        {
            if (placed.Add(w.Id)) order.Add(w.Id);
        }

        var rows = new List<DeviceRow>();
        foreach (var id in order)
        {
            known.TryGetValue(id, out var e);
            win.TryGetValue(id, out var w);
            var disabled = w?.Disabled ?? false;
            var connected = !disabled && (listActive ? w != null : e?.Connected ?? false);
            if (!connected && !disabled) continue;
            var name = string.IsNullOrEmpty(w?.Name) ? e?.Name ?? "" : w.Name;
            var form = string.IsNullOrEmpty(e?.FormFactor) ? w?.FormFactor ?? "" : e.FormFactor;
            rows.Add(new DeviceRow(e?.Id ?? w!.Id, name, form, connected, disabled, e?.Excluded ?? false, connected && (e?.Output ?? false)));
        }
        return (rows, order);
    }

    /// <summary>The saved order after the listed devices were put in a new order; the others stay where they are.</summary>
    public static List<string> Reorder(IReadOnlyList<string> saved, IReadOnlyList<string> listed)
    {
        var moved = new HashSet<string>(listed, Ids);
        var next = new Queue<string>(listed);
        var order = saved.Select(id => moved.Contains(id) && next.Count > 0 ? next.Dequeue() : id).ToList();
        order.AddRange(next);
        return order;
    }
}

/// <summary>Which output should play. <c>usable</c> is the connected, switched-on outputs in priority order.</summary>
public static class OutputChoice
{
    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>At start and when processing is switched on: the user's choice if it can play, else the top one.</summary>
    public static string? Preferred(IReadOnlyList<string> usable, string? chosen) =>
        usable.FirstOrDefault(id => Same(id, chosen)) ?? usable.FirstOrDefault();

    /// <summary>
    /// After the devices changed: the output to switch to, or null to leave things as they are. A device that went away
    /// is replaced in priority order; the chosen one takes over again only with "Prioritize new devices" on.
    /// </summary>
    public static string? OnChange(IReadOnlyList<string> usable, string? chosen, string? playing, bool chosenCameBack,
        bool prioritizeNew, bool failover)
    {
        if (chosenCameBack && prioritizeNew && !Same(chosen, playing) && usable.Any(id => Same(id, chosen)))
        {
            return usable.First(id => Same(id, chosen));
        }
        return failover && !usable.Any(id => Same(id, playing)) ? usable.FirstOrDefault() : null;
    }
}
