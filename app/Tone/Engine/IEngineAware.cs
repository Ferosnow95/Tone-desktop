namespace Tone.Engine;

/// <summary>Implemented by pages that show engine data; called when the engine becomes (un)available.</summary>
public interface IEngineAware
{
    void Refresh();
}
