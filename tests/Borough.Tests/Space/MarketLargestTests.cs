using Borough.Core;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Rules;
using Borough.Formats;

namespace Borough.Tests.Space;

/// <summary>
/// A market row's cached largest seller stock always equals the stock read seller by seller.
/// </summary>
public sealed class MarketLargestTests
{
    private static readonly WorldKey Key = WorldKey.FromSeed(0);

    [Fact]
    public void The_cached_largest_stock_matches_a_walk_of_the_sellers_every_tick()
    {
        var world = new World(2_000, Load("pictured.toml"), Key);
        var simulation = new Simulation(world, Key) { VerifyDecideWritesNothing = false };

        SyntheticCity.PopulateInto(world, Key, Ticks.Zero);

        int changes = 0;
        long[] previous = [];

        for (int tick = 0; tick < 512; tick++)
        {
            simulation.Step(default);

            int rows = world.DistrictPools.Rows.SlotCount;

            if (previous.Length < rows)
            {
                Array.Resize(ref previous, rows);
            }

            for (int row = 0; row < rows; row++)
            {
                if (!world.DistrictPools.Rows.IsLive(row))
                {
                    continue;
                }

                long largest = world.Markets.Largest(world, row);

                Assert.True(
                    largest == world.Markets.Stock(world, row).Largest,
                    $"market row {row} at Tick {world.Tick.Raw} caches a largest stock of {largest}, "
                    + $"and its sellers hold at most {world.Markets.Stock(world, row).Largest}.");

                if (largest != previous[row])
                {
                    changes++;
                    previous[row] = largest;
                }
            }
        }

        Assert.True(changes > 0, "no market row's largest stock ever moved, so nothing was compared.");
    }

    /// <summary>
    /// <see cref="Borough.Core.Space.DistrictMarkets.FindSeller"/> skips empty and insufficient
    /// sellers via its max-segment tree while returning the exact same seller as a linear scan from
    /// every start ordinal, including after the sole largest seller drops.
    /// </summary>
    [Fact]
    public void FindSeller_matches_linear_scan_for_every_start_and_batch_after_stock_moves()
    {
        var world = new World(2_000, Load("pictured.toml"), Key);
        var simulation = new Simulation(world, Key) { VerifyDecideWritesNothing = false };

        SyntheticCity.PopulateInto(world, Key, Ticks.Zero);

        for (int tick = 0; tick < 128; tick++)
        {
            simulation.Step(default);
        }

        int checkedRows = 0;

        for (int row = 0; row < world.DistrictPools.Rows.SlotCount; row++)
        {
            if (!world.DistrictPools.Rows.IsLive(row))
            {
                continue;
            }

            int sellers = world.Markets.SellerCount(world, row);

            if (sellers == 0)
            {
                continue;
            }

            checkedRows++;
            long largest = world.Markets.Largest(world, row);
            int expectedNonEmpty = 0;

            for (int i = 0; i < sellers; i++)
            {
                if (world.Bins.LevelAt(world.Markets.Seller(world, row, i).Bin) > 0)
                {
                    expectedNonEmpty++;
                }
            }

            Assert.Equal(expectedNonEmpty, world.Markets.NonEmptySellerCount(world, row));

            long[] batches = [0, 1, largest > 1 ? largest / 2 : 1, largest, largest + 1];

            foreach (long batch in batches)
            {
                for (int start = 0; start < sellers; start++)
                {
                    Borough.Core.Space.Offer expected = new(
                        Borough.Core.Tables.Rows.NoSlot, Borough.Core.Tables.Rows.NoSlot);

                    for (int i = 0; i < sellers; i++)
                    {
                        Borough.Core.Space.Offer candidate =
                            world.Markets.Seller(world, row, (start + i) % sellers);

                        if (world.Bins.LevelAt(candidate.Bin) >= batch)
                        {
                            expected = candidate;
                            break;
                        }
                    }

                    Borough.Core.Space.Offer actual =
                        world.Markets.FindSeller(world, row, start, batch);

                    Assert.Equal(expected, actual);
                }
            }
        }

        Assert.True(checkedRows > 0, "no populated market row was checked.");
    }

    private static Ruleset Load(string file)
    {
        string body = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Rulesets", file));
        RulesetLoadResult result = RulesetLoader.Parse(body, file);

        return result.Ruleset
            ?? throw new InvalidOperationException(
                $"{file} was refused, so this test cannot run:\n{result.Describe()}");
    }
}
