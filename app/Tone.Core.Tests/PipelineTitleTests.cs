using Tone.Core;
using Xunit;

public class PipelineTitleTests
{
    [Fact]
    public void EveryStageHasItsFullName()
    {
        Assert.Equal("Loudness", PipelineStages.Title("Loud"));
        Assert.Equal("Limiter", PipelineStages.Title("Limit"));
        Assert.Equal("Virtualizer", PipelineStages.Title("Virtual"));
        Assert.Equal("Balance", PipelineStages.Title("Balance"));
        Assert.Equal(PipelineStages.ScriptName("builtin:viper_dynamicbass.eel"), PipelineStages.Title("Bass manual"));

        var all = new Profile
        {
            Switches = new Switches(Crossfeed: true, Widen: true, Convolver: true),
        };
        string[] tiles = ["Loud", "Limit", "Virtual", "Widen", "Dyn bass", "Vol. loud", "V. bass", "Param EQ"];
        foreach (var captured in new[] { false, true })
            foreach (var stage in PipelineStages.Build(all, true, captured, false, null, false, false))
                Assert.DoesNotContain(PipelineStages.Title(stage.Name), tiles);
    }
}
