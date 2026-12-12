using System.Text.RegularExpressions;
using Borough.Core;
using Borough.Core.Arithmetic;
using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Rules;
using Borough.Core.Tables;
using Borough.Formats;

namespace Borough.Tests.Entities;

public sealed class MoneySettlementTests
{
    private static World Built()
    {
        RulesetLoadResult result = RulesetLoader.Load(
            Path.Combine(AppContext.BaseDirectory, "Rulesets", "minimal.toml"));

        Assert.True(result.Ok, result.Describe());

        World world = new(1_000, result.Ruleset!);
        Handle<Lot> lot = world.Lots.Create(new Tiles(1), new Tiles(2), zone: 1);
        Handle<Building> building = world.Buildings.Create(world.Lots, lot, kind: 1);

        world.CreateHousehold(building, lifeStage: 1);
        world.CreateHousehold(building, lifeStage: 1);
        world.Endow(world.Households.Rows.At(0), new Money(10_000));
        world.Endow(world.Households.Rows.At(1), new Money(10_000));

        return world;
    }

    private static Handle<Bin> Purse(World world, int household) => world.Households.Balance[household];

    private static long Level(World world, int household) =>
        world.Bins.LevelAt(world.Bins.Rows.Resolve(Purse(world, household)));

    private static long Issued(World world) => world.MoneySupply.Issued[MoneySupplyTable.Slot].Raw;

    [Fact]
    public void A_transfer_moves_money_between_bins_and_leaves_the_supply_alone()
    {
        World world = Built();
        long issued = Issued(world);

        world.Settlement.Transfer(Purse(world, 0), Purse(world, 1), 2_500, MoneyChannel.Trade, world.Tick);

        Assert.Equal(7_500, Level(world, 0));
        Assert.Equal(12_500, Level(world, 1));
        Assert.Equal(issued, Issued(world));
        Assert.Equal(2_500, world.Settlement.Cumulative(MoneyChannel.Trade));
        world.Invariants.RunEndOfRun(world);
    }

    [Fact]
    public void Paying_the_outside_takes_the_money_out_of_the_supply()
    {
        World world = Built();
        long issued = Issued(world);

        world.Settlement.PayOutside(Purse(world, 0), 4_000, MoneyChannel.UpkeepSpend, world.Tick);

        Assert.Equal(6_000, Level(world, 0));
        Assert.Equal(issued - 4_000, Issued(world));
        Assert.Equal(4_000, world.Settlement.Cumulative(MoneyChannel.UpkeepSpend));
        world.Invariants.RunEndOfRun(world);
    }

    [Fact]
    public void Receiving_from_the_outside_issues_the_money()
    {
        World world = Built();
        long issued = Issued(world);

        world.Settlement.ReceiveOutside(Purse(world, 1), 3_000, MoneyChannel.ExportProceeds, world.Tick);

        Assert.Equal(13_000, Level(world, 1));
        Assert.Equal(issued + 3_000, Issued(world));
        Assert.Equal(3_000, world.Settlement.Cumulative(MoneyChannel.ExportProceeds));
        world.Invariants.RunEndOfRun(world);
    }

    [Fact]
    public void A_write_off_retires_the_level_and_leaves_the_bin_for_its_owner_to_free()
    {
        World world = Built();
        long issued = Issued(world);
        int bin = world.Bins.Rows.Resolve(Purse(world, 0));

        long retired = world.Settlement.WriteOff(bin, MoneyChannel.Departure, world.Tick);

        Assert.Equal(10_000, retired);
        Assert.Equal(10_000, world.Bins.LevelAt(bin));
        Assert.Equal(issued - 10_000, Issued(world));
        Assert.Equal(10_000, world.Settlement.Cumulative(MoneyChannel.Departure));
    }

    [Fact]
    public void Only_the_settlement_writes_the_money_supply()
    {
        string core = Path.Combine(RepoRoot(), "src", "Borough.Core");
        var write = new Regex(@"Issued\s*\[[^\]]*\]\s*(\+|-|\*|/)?=(?!=)|Issued\.Span");

        string[] writers = Directory
            .EnumerateFiles(core, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(path => Path.GetFileName(path) != "MoneySettlement.cs")
            .Where(path => write.IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(core, path))
            .ToArray();

        Assert.Empty(writers);
    }

    [Fact]
    public void Two_readers_each_see_every_flow()
    {
        World world = Built();
        TreasuryFlowCursor first = default;
        TreasuryFlowCursor second = default;
        Span<MoneyFlow> flows = stackalloc MoneyFlow[(int)MoneyChannel.Count];

        world.Settlement.Read(ref first, flows);
        world.Settlement.Record(MoneyChannel.Rent, 300, new Ticks(1));
        world.Settlement.CloseTick();
        world.Settlement.Record(MoneyChannel.Rent, 500, new Ticks(2));
        world.Settlement.CloseTick();

        world.Settlement.Read(ref first, flows);
        Assert.Equal(new MoneyFlow(800, 500), flows[(int)MoneyChannel.Rent]);

        world.Settlement.Read(ref second, flows);
        Assert.Equal(new MoneyFlow(800, 500), flows[(int)MoneyChannel.Rent]);

        world.Settlement.Read(ref first, flows);
        Assert.Equal(default, flows[(int)MoneyChannel.Rent]);

        world.Settlement.Record(MoneyChannel.Rent, 200, new Ticks(3));
        world.Settlement.CloseTick();

        world.Settlement.Read(ref first, flows);
        Assert.Equal(new MoneyFlow(200, 200), flows[(int)MoneyChannel.Rent]);
        world.Settlement.Read(ref second, flows);
        Assert.Equal(new MoneyFlow(200, 200), flows[(int)MoneyChannel.Rent]);
    }

    [Fact]
    public void A_read_inside_a_tick_does_not_split_its_peak()
    {
        World world = Built();
        TreasuryFlowCursor cursor = default;
        Span<MoneyFlow> flows = stackalloc MoneyFlow[(int)MoneyChannel.Count];

        world.Settlement.Read(ref cursor, flows);
        world.Settlement.Record(MoneyChannel.Rent, 300, new Ticks(1));
        world.Settlement.Read(ref cursor, flows);
        Assert.Equal(new MoneyFlow(300, 300), flows[(int)MoneyChannel.Rent]);

        world.Settlement.Record(MoneyChannel.Rent, 400, new Ticks(1));
        world.Settlement.CloseTick();
        world.Settlement.Read(ref cursor, flows);

        Assert.Equal(new MoneyFlow(400, 400), flows[(int)MoneyChannel.Rent]);
    }

    [Fact]
    public void Drawing_cost_from_a_large_bin_does_not_overflow()
    {
        World world = Built();
        int bin = world.Bins.Rows.Resolve(Purse(world, 0));
        long cost = long.MaxValue / 2;

        world.Bins.AddCost(bin, cost);

        long share = world.Bins.DrawCost(bin, quantity: 3, level: 4);

        Assert.Equal((long)((Int128)cost * 3 / 4), share);
        Assert.Equal(cost - share, world.Bins.CostAt(bin));
    }

    [Theory]
    [InlineData(1_000L, 1L, 3L)]
    [InlineData(1_000L, 2L, 3L)]
    [InlineData(7L, 5L, 9L)]
    [InlineData(123_456_789L, 17L, 400L)]
    public void Drawing_cost_matches_floor_division_on_ordinary_values(long cost, long quantity, long level)
    {
        World world = Built();
        int bin = world.Bins.Rows.Resolve(Purse(world, 0));

        world.Bins.AddCost(bin, cost);

        Assert.Equal(IntegerMath.FloorDiv(cost * quantity, level), world.Bins.DrawCost(bin, quantity, level));
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "rulesets")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("no repository root above the test binaries.");
    }
}
