namespace Tone.Core.Tests;

public class DeviceListTests
{
    private static EngineEntry E(string id, bool connected = true, bool excluded = false, bool output = false, string? name = null) =>
        new(id, name ?? id.ToUpperInvariant(), "Speakers", connected, excluded, output);

    private static WindowsEntry W(string id, bool disabled = false, string? name = null) =>
        new(id, name ?? id.ToUpperInvariant(), "Speakers", disabled);

    private static string Ids(IEnumerable<DeviceRow> rows) => string.Join(",", rows.Select(r => r.Id));

    [Fact]
    public void A_disabled_device_the_engine_knows_keeps_its_place()
    {
        var (rows, order) = DeviceList.Merge([E("a"), E("b", connected: false), E("c")], [W("a"), W("b", true), W("c")], []);
        Assert.Equal("a,b,c", Ids(rows));
        Assert.True(rows[1].Disabled);
        Assert.False(rows[1].Connected);
        Assert.Equal(["a", "b", "c"], order);
    }

    [Fact]
    public void A_disabled_device_the_engine_never_saw_goes_last_and_stays_where_it_is_put()
    {
        var (rows, order) = DeviceList.Merge([E("a"), E("c")], [W("x", true), W("a"), W("c")], []);
        Assert.Equal("a,c,x", Ids(rows));

        var moved = DeviceList.Reorder(order, ["a", "x", "c"]);
        // after a restart the engine's list is the same and the saved order decides
        (rows, _) = DeviceList.Merge([E("a"), E("c")], [W("x", true), W("a"), W("c")], moved);
        Assert.Equal("a,x,c", Ids(rows));
        // enabled, and now learnt by the engine at the bottom of its list
        (rows, _) = DeviceList.Merge([E("a"), E("c"), E("x")], [W("x"), W("a"), W("c")], moved);
        Assert.Equal("a,x,c", Ids(rows));
    }

    [Fact]
    public void A_new_device_goes_where_the_engine_put_it()
    {
        var (rows, _) = DeviceList.Merge([E("new"), E("a"), E("b")], [], ["a", "b"]);
        Assert.Equal("new,a,b", Ids(rows));
        (rows, _) = DeviceList.Merge([E("a"), E("b"), E("new")], [], ["a", "b"]);
        Assert.Equal("a,b,new", Ids(rows));
    }

    [Fact]
    public void A_renamed_device_is_one_row_with_the_name_Windows_has()
    {
        EngineEntry[] engine = [E("a", connected: false, name: "Old"), E("b"), E("a", connected: false, name: "New")];
        var (rows, order) = DeviceList.Merge(engine, [W("a", true, "New"), W("b")], []);
        Assert.Equal("a,b", Ids(rows));
        Assert.Equal("New", rows[0].Name);
        Assert.Equal(2, order.Count);
    }

    [Fact]
    public void An_unplugged_device_is_not_listed_and_comes_back_to_its_place()
    {
        var (rows, order) = DeviceList.Merge([E("a"), E("b", connected: false), E("c")], [W("a"), W("c")], []);
        Assert.Equal("a,c", Ids(rows));
        (rows, _) = DeviceList.Merge([E("a"), E("b"), E("c")], [W("a"), W("b"), W("c")], order);
        Assert.Equal("a,b,c", Ids(rows));
    }

    [Fact]
    public void An_excluded_device_stays_marked_and_ids_match_in_any_letter_case()
    {
        var (rows, order) = DeviceList.Merge([E("{A}", excluded: true, output: false)], [W("{a}", name: "Monitor")], ["{a}"]);
        var row = Assert.Single(rows);
        Assert.True(row.Excluded);
        Assert.Equal("{A}", row.Id);
        Assert.Equal("Monitor", row.Name);
        Assert.Single(order);
    }

    [Fact]
    public void Inputs_are_listed_from_Windows_alone_in_the_saved_order()
    {
        var (rows, _) = DeviceList.Merge([], [W("m1"), W("m2", true), W("m3")], ["m3", "m2", "gone"], listActive: true);
        Assert.Equal("m3,m2,m1", Ids(rows));
        Assert.True(rows[1].Disabled);
        Assert.True(rows[2].Connected);
    }

    private static readonly string[] Usable = ["top", "mine"];

    [Fact]
    public void Start_uses_the_chosen_output_if_it_can_play()
    {
        Assert.Equal("mine", OutputChoice.Preferred(Usable, "MINE"));
        Assert.Equal("top", OutputChoice.Preferred(Usable, "unplugged"));
        Assert.Equal("top", OutputChoice.Preferred(Usable, null));
        Assert.Null(OutputChoice.Preferred([], "mine"));
    }

    [Theory]
    // playing, came back, prioritize new, failover -> switch to
    [InlineData("mine", false, true, true, null)]
    [InlineData("top", false, true, true, null)]
    [InlineData(null, false, false, true, "top")]
    [InlineData(null, false, false, false, null)]
    [InlineData("gone", false, false, true, "top")]
    [InlineData("top", true, true, true, "mine")]
    [InlineData("top", true, false, true, null)]
    public void A_change_of_devices(string? playing, bool back, bool prioritize, bool failover, string? expected) =>
        Assert.Equal(expected, OutputChoice.OnChange(Usable, "mine", playing, back, prioritize, failover));
}
