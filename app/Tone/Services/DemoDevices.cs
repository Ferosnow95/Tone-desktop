using System.Text.Json;
using System.Text.Json.Serialization;
using Tone.Core;

namespace Tone.Services;

public sealed class DemoDevice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Form { get; set; } = "";
    public bool Input { get; set; }
    public bool Disabled { get; set; }
    public bool Excluded { get; set; }
    /// <summary>Windows refuses to switch it on or off.</summary>
    public bool Refuses { get; set; }
}

public sealed class DemoState
{
    public List<DemoDevice> Devices { get; set; } = [];
    public string? Output { get; set; }
    public string? DefaultInput { get; set; }
}

[JsonSerializable(typeof(DemoState))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal sealed partial class DemoJsonContext : JsonSerializerContext;

/// <summary>
/// Made-up devices for <c>--demo</c> that behave as Windows and the engine do: a disabled device is no longer connected,
/// and everything is kept in the demo folder, so it is there after a restart.
/// </summary>
public sealed class DemoDevices : IDeviceSystem
{
    private readonly string _file = Path.Combine(Settings.Folder, "devices-demo.json");
    private readonly object _gate = new();
    private readonly DemoState _state;

    public DemoDevices()
    {
        _state = (File.Exists(_file) ? JsonSerializer.Deserialize(File.ReadAllText(_file), DemoJsonContext.Default.DemoState) : null) ?? new DemoState
        {
            Devices =
            [
                new() { Id = "demo.1", Name = "Headphones (WH-1000XM4)", Form = "Headphones" },
                new() { Id = "demo.2", Name = "Odyssey G95SC (NVIDIA High Definition Audio)", Form = "DigitalAudioDisplayDevice" },
                new() { Id = "demo.3", Name = "Desk speakers (USB DAC)", Form = "Speakers" },
                new() { Id = "demo.4", Name = "Speakers (Steam Streaming Speakers)", Form = "Speakers", Disabled = true },
                new() { Id = "demo.mic1", Name = "Headset (WH-1000XM4)", Form = "Headset", Input = true },
                new() { Id = "demo.mic2", Name = "Microphone (USB mic)", Form = "Microphone", Input = true },
                new() { Id = "demo.mic3", Name = "Line In (USB DAC)", Form = "LineLevel", Input = true, Disabled = true },
            ],
            Output = "demo.1",
            DefaultInput = "demo.mic1",
        };
        Save();
    }

    private void Save()
    {
        Directory.CreateDirectory(Settings.Folder);
        File.WriteAllText(_file, JsonSerializer.Serialize(_state, DemoJsonContext.Default.DemoState));
    }

    private DemoDevice? Find(string id) => _state.Devices.FirstOrDefault(d => d.Id == id);

    private void Change(Action change)
    {
        lock (_gate)
        {
            change();
            Save();
        }
    }

    public bool Available => true;

    public IReadOnlyList<EngineEntry> Engine()
    {
        lock (_gate)
        {
            return _state.Devices.Where(d => !d.Input)
                .Select(d => new EngineEntry(d.Id, d.Name, d.Form, !d.Disabled, d.Excluded, !d.Disabled && d.Id == _state.Output)).ToList();
        }
    }

    public List<WindowsEntry>? Windows(bool inputs)
    {
        lock (_gate)
        {
            return _state.Devices.Where(d => d.Input == inputs).Select(d => new WindowsEntry(d.Id, d.Name, d.Form, d.Disabled)).ToList();
        }
    }

    public string? Default(bool inputs)
    {
        lock (_gate)
        {
            var id = inputs ? _state.DefaultInput : _state.Output;
            return _state.Devices.FirstOrDefault(d => d.Id == id && !d.Disabled)?.Id;
        }
    }

    public bool SetDefault(string id)
    {
        if (Find(id) is not { Disabled: false } d) return false;
        Change(() =>
        {
            if (d.Input) _state.DefaultInput = id;
            else _state.Output = id;
        });
        return true;
    }

    public int SetEnabled(string id, bool enabled)
    {
        if (Find(id) is not { Refuses: false } d) return unchecked((int)0x80070005);
        Change(() =>
        {
            d.Disabled = !enabled;
            if (!enabled && _state.Output == id) _state.Output = null;
            // Windows moves the default recording device on by itself
            if (d.Input && !enabled && _state.DefaultInput == id)
            {
                _state.DefaultInput = _state.Devices.FirstOrDefault(x => x.Input && !x.Disabled)?.Id;
            }
        });
        return 0;
    }

    public void SetOutput(string id)
    {
        if (Find(id) is { Disabled: false, Excluded: false }) Change(() => _state.Output = id);
    }

    public void SetExcluded(string id, bool excluded)
    {
        if (Find(id) is { } d) Change(() => d.Excluded = excluded);
    }

    public void SetPriority(string id, int index)
    {
        if (Find(id) is { } d)
        {
            Change(() =>
            {
                _state.Devices.Remove(d);
                _state.Devices.Insert(Math.Clamp(index, 0, _state.Devices.Count), d);
            });
        }
    }

    public void Forget(string id)
    {
    }
}
