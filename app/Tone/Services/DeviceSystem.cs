using Tone.Audio;
using Tone.Core;
using Tone.Engine;

namespace Tone.Services;

/// <summary>What <see cref="OutputState"/> asks of the engine and of Windows. The demo has one of its own.</summary>
public interface IDeviceSystem
{
    bool Available { get; }
    /// <summary>Every device the engine remembers, connected or not, in its priority order.</summary>
    IReadOnlyList<EngineEntry> Engine();
    /// <summary>Safe to call off the UI thread; null when it failed.</summary>
    List<WindowsEntry>? Windows(bool inputs);
    string? Default(bool inputs);
    bool SetDefault(string id);
    /// <summary>Returns an HRESULT, 0 when Windows did it.</summary>
    int SetEnabled(string id, bool enabled);
    void SetOutput(string id);
    void SetExcluded(string id, bool excluded);
    void SetPriority(string id, int index);
    void Forget(string id);
}

public sealed class RealDevices : IDeviceSystem
{
    public bool Available => ToneEngine.IsAvailable;

    public IReadOnlyList<EngineEntry> Engine() => ToneEngine.GetDevices()
        .Select(d => new EngineEntry(d.Id, d.Name, d.FormFactor, d.IsConnected, d.IsExcluded, d.IsOutput)).ToList();

    public List<WindowsEntry>? Windows(bool inputs) => Endpoints.Enumerate(inputs);
    public string? Default(bool inputs) => Endpoints.Default(inputs);
    public bool SetDefault(string id) => Endpoints.SetDefault(id);
    public int SetEnabled(string id, bool enabled) => Endpoints.SetEnabled(id, enabled);
    public void SetOutput(string id) => ToneEngine.SetOutput(id);
    public void SetExcluded(string id, bool excluded) => ToneEngine.SetDeviceExcluded(id, excluded);
    public void SetPriority(string id, int index) => ToneEngine.SetDevicePriority(id, index);
    public void Forget(string id) => ToneEngine.ForgetDevice(id);
}
