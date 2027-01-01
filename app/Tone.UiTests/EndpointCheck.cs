using Tone.Audio;
using Tone.Core;

/// <summary>
/// Tone's own code against the real Windows devices of this machine: list them, disable one, find it still listed as
/// disabled, and enable it again. Needs an elevated shell. Says so when the machine has no device to try it on.
/// </summary>
internal static class EndpointCheck
{
    public static int Run()
    {
        foreach (var inputs in new[] { false, true })
        {
            var list = Endpoints.Enumerate(inputs, includeOwn: true);
            if (list == null)
            {
                Console.WriteLine($"FAIL  Windows could not be asked for its {(inputs ? "inputs" : "outputs")}");
                return 1;
            }
            foreach (var d in list)
                Console.WriteLine($"      {(inputs ? "input" : "output")}: {d.Name} [{d.FormFactor}] {(d.Disabled ? "disabled" : "enabled")}");
            Console.WriteLine($"      default {(inputs ? "input" : "output")}: {Endpoints.Default(inputs) ?? "none"}");
        }
        var tried = 0;
        foreach (var inputs in new[] { false, true })
        {
            if (Endpoints.Enumerate(inputs, includeOwn: true)!.FirstOrDefault(d => !d.Disabled) is not { } device) continue;
            tried++;
            bool Is(bool disabled) => Endpoints.Enumerate(inputs, includeOwn: true)?.Any(d => d.Id == device.Id && d.Disabled == disabled) == true;
            bool Soon(bool disabled)
            {
                for (var i = 0; i < 50 && !Is(disabled); i++) Thread.Sleep(100);
                return Is(disabled);
            }
            var off = false;
            try
            {
                var hr = Endpoints.SetEnabled(device.Id, false);
                off = hr == 0 && Soon(true);
                Console.WriteLine($"      disable {device.Name}: 0x{hr:X8}, listed as disabled: {off}");
            }
            finally
            {
                Endpoints.SetEnabled(device.Id, true);
            }
            var restored = Soon(false);
            Console.WriteLine($"      enable {device.Name}: back: {restored}");
            if (!off || !restored)
            {
                Console.WriteLine("FAIL  the real disable and enable path");
                return 1;
            }
        }
        Console.WriteLine(tried == 0
            ? "::warning::No audio device on this machine: the real disable and enable path was NOT checked"
            : $"ok    real disable and enable, {tried} device(s)");
        return 0;
    }
}
