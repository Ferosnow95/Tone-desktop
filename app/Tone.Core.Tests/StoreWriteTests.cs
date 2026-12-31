using Tone.Core;
using Xunit;

namespace Tone.Core.Tests;

public sealed class StoreWriteTests
{
    [Fact]
    public async Task AFileSomethingElseHasOpenIsStillReplaced()
    {
        var path = Path.GetTempFileName();
        var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var release = Task.Run(async () =>
        {
            await Task.Delay(200);
            reader.Dispose();
        }, TestContext.Current.CancellationToken);

        Store.Write(path, "new");

        await release;
        Assert.Equal("new", File.ReadAllText(path));
        File.Delete(path);
    }
}
