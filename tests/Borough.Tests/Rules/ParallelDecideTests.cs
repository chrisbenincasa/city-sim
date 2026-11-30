using Borough.Core;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Rules;
using Borough.Core.Space;
using Borough.Core.Tables;
using Borough.Formats;

namespace Borough.Tests.Rules;

/// <summary>
/// Lane 3A verification: parallel Phase 2 (<see cref="TickPhase.Decide"/>) thread-count
/// equivalence (<c>threads=1 == threads=8</c>), fast uncontested Phase 3 settlement, pre-Decide
/// barrier guards, and <see cref="ServiceAllowanceIndex"/> invariants.
/// </summary>
public sealed class ParallelDecideTests
{
    private static readonly WorldKey Key = WorldKey.FromSeed(42);

    private static Ruleset Load(string file)
    {
        string body = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Rulesets", file));
        RulesetLoadResult result = RulesetLoader.Parse(body, file);

        return result.Ruleset
            ?? throw new InvalidOperationException(
                $"{file} was refused, so this test cannot run:\n{result.Describe()}");
    }

    /// <summary>
    /// Parallel Phase 2 (<c>DecideWorkerCount = 8</c>) produces bit-identical State Hashes and
    /// RuleActivity counters as serial Phase 2 (<c>DecideWorkerCount = 1</c>) across shipped worlds
    /// exercising purchases, service contracting, delivered utilities, exports, and on_fail chains.
    /// </summary>
    [Theory]
    [InlineData("provisioned.toml", 1_000, 128)]
    [InlineData("offices.toml", 1_000, 128)]
    [InlineData("powered.toml", 1_000, 128)]
    [InlineData("exported.toml", 1_000, 128)]
    [InlineData("milled.toml", 1_000, 128)]
    public void Parallel_decide_matches_serial_bit_for_bit_across_all_term_families(
        string rulesetFile, int population, int ticks)
    {
        Ruleset rules = Load(rulesetFile);

        var serialWorld = new World(population, rules, Key);
        var parallelWorld = new World(population, rules, Key);

        SyntheticCity.PopulateInto(serialWorld, Key, Ticks.Zero);
        SyntheticCity.PopulateInto(parallelWorld, Key, Ticks.Zero);

        var serial = new Simulation(serialWorld, Key)
        {
            VerifyDecideWritesNothing = false,
            DecideWorkerCount = 1,
        };
        var parallel = new Simulation(parallelWorld, Key)
        {
            VerifyDecideWritesNothing = false,
            DecideWorkerCount = 8,
        };

        // Force parallel fan-out even on moderate due-counts so every non-trivial Tick runs across workers.
        parallel.Rules.ParallelThreshold = 2;

        long totalDue = 0;

        for (int tick = 0; tick < ticks; tick++)
        {
            serial.Step(default);
            parallel.Step(default);

            Assert.Equal(serialWorld.HashState(), parallelWorld.HashState());

            RuleActivity serialActivity = serial.Rules.Drain();
            RuleActivity parallelActivity = parallel.Rules.Drain();

            Assert.Equal(serialActivity, parallelActivity);
            totalDue += serialActivity.Due.Sum;
        }

        Assert.True(totalDue > 0, $"{rulesetFile} never evaluated any Bin Rules.");
        serial.CheckEndOfRun();
        parallel.CheckEndOfRun();
    }

    /// <summary>
    /// Contested Rules sharing Bins and descending <c>on_fail</c> chains on the same Tick produce
    /// identical State Hashes under <c>DecideWorkerCount = 1</c> and <c>DecideWorkerCount = 8</c>,
    /// and multiple worker threads genuinely execute Phase 2.
    /// </summary>
    [Fact]
    public void Contested_rules_and_on_fail_chains_match_across_workers_and_run_on_multiple_threads()
    {
        var flour = new ResourceId(1);
        var bread = new ResourceId(2);
        var grain = new ResourceId(3);
        var starved = new ConditionId(1);
        const byte bakery = 1;

        var ruleset = new Ruleset(
            resources: [ResourceFamily.Good, ResourceFamily.Good, ResourceFamily.Good],
            rules:
            [
                // Rule 1: greedy bake 1..3 (6 flour -> 4 bread), falls back to Rule 3 (mill)
                new RuleDefinition(bakery, 4, ApplyCount.Band(1, 3), new RuleId(3),
                    false, default, ConditionId.None, 0, 1, 0, 1, 0, 0),
                // Rule 2: contending fixed bake (6 flour -> 4 bread), falls back to Rule 4 (report)
                new RuleDefinition(bakery, 4, ApplyCount.Band(1, 1), new RuleId(4),
                    false, default, ConditionId.None, 0, 1, 0, 1, 0, 0),
                // Rule 3: mill (6 grain -> 6 flour), falls back to Rule 4 (report)
                new RuleDefinition(bakery, 4, ApplyCount.Band(1, 1), new RuleId(4),
                    false, default, ConditionId.None, 1, 1, 1, 1, 0, 0),
                // Rule 4: terminal report
                new RuleDefinition(bakery, 4, ApplyCount.Band(1, 1), RuleId.None,
                    false, default, starved, 0, 0, 0, 0, 0, 0),
            ],
            kinds: [new KindDefinition(0, 3, 0, 2)],
            inputs:
            [
                new Term(new BinRef(Scope.Local, flour), 6),
                new Term(new BinRef(Scope.Local, grain), 6),
            ],
            outputs:
            [
                new Term(new BinRef(Scope.Local, bread), 4),
                new Term(new BinRef(Scope.Local, flour), 6),
            ],
            emissions: [],
            bins:
            [
                new BinDeclaration(flour, BinCapacity.Of(60)),
                new BinDeclaration(bread, BinCapacity.Of(40)),
                new BinDeclaration(grain, BinCapacity.Of(60)),
            ],
            kindRules: [new RuleId(1), new RuleId(2)],
            zoneRules: []);

        static (World World, Simulation Sim) Build(Ruleset rules, int workers)
        {
            var world = new World(1_000, rules);
            var sim = new Simulation(world, Key)
            {
                VerifyDecideWritesNothing = true,
                DecideWorkerCount = workers,
            };

            for (int i = 0; i < 64; i++)
            {
                Handle<Lot> lot = world.Lots.Create(new Tiles(i * 3), new Tiles(2), zone: 1);
                Handle<Building> building = world.Buildings.Create(world.Lots, lot, bakery);

                foreach (BinDeclaration bin in rules.BinsOf(bakery))
                {
                    world.CreateBin(building, bin.Resource);
                }

                // Vary opening stocks so some buildings contend on flour, some rescue via mill, and some report.
                int flourBin = world.FindBin(world.Buildings.Rows.Resolve(building), new ResourceId(1));
                int grainBin = world.FindBin(world.Buildings.Rows.Resolve(building), new ResourceId(3));
                world.Deposit(world.Bins.Rows.At(flourBin), (i % 4) * 6, Ticks.Zero);
                world.Deposit(world.Bins.Rows.At(grainBin), (i % 3) * 6, Ticks.Zero);

                foreach (RuleId rule in rules.RulesOf(bakery))
                {
                    world.CreateRuleInstance(building, rule, Ticks.Zero, delay: 1);
                }
            }

            return (world, sim);
        }

        (World serialWorld, Simulation serial) = Build(ruleset, workers: 1);
        (World parallelWorld, Simulation parallel) = Build(ruleset, workers: 8);
        parallel.Rules.ParallelThreshold = 2;

        using var lastDone = new ManualResetEventSlim();
        var threads = new HashSet<int>();
        parallel.Rules.WorkerStarting = worker =>
        {
            lock (threads) { threads.Add(Environment.CurrentManagedThreadId); }
            if (worker == 0) { lastDone.Wait(TimeSpan.FromSeconds(10)); }
        };
        parallel.Rules.WorkerCompleted = worker =>
        {
            if (worker == 7) { lastDone.Set(); }
        };

        ThreadPool.GetMinThreads(out int minWorkers, out int minPorts);
        ThreadPool.SetMinThreads(Math.Max(minWorkers, ThreadPool.ThreadCount + 8), minPorts);
        try
        {
            for (int tick = 0; tick < 16; tick++)
            {
                lastDone.Reset();
                serial.Step(TickInput.Empty);
                parallel.Step(TickInput.Empty);

                Assert.Equal(serialWorld.HashState(), parallelWorld.HashState());
                Assert.Equal(serial.Rules.Drain(), parallel.Rules.Drain());
            }
        }
        finally
        {
            parallel.Rules.WorkerStarting = null;
            parallel.Rules.WorkerCompleted = null;
            ThreadPool.SetMinThreads(minWorkers, minPorts);
        }

        Assert.True(threads.Count > 1, $"Expected multiple worker threads, observed {threads.Count}.");
        serial.CheckEndOfRun();
        parallel.CheckEndOfRun();
    }

    /// <summary>
    /// <see cref="Simulation.VerifyDecideWritesNothing"/> passes on a market city, and invalidating
    /// <see cref="DistrictMarkets"/> right after <see cref="TickPhase.Wake"/> is caught by
    /// <see cref="DistrictMarkets.Ensure"/> during <see cref="TickPhase.Decide"/>.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void DistrictMarkets_Ensure_refuses_a_stale_rebuild_during_Decide(int workers)
    {
        Ruleset rules = Load("provisioned.toml");
        var world = new World(1_000, rules, Key);
        SyntheticCity.PopulateInto(world, Key, Ticks.Zero);
        Assert.True(world.Districts.Rows.LiveCount > 0);

        var sim = new Simulation(world, Key)
        {
            VerifyDecideWritesNothing = true,
            DecideWorkerCount = workers,
        };
        sim.Rules.ParallelThreshold = 2;

        // First, normal Ticks with VerifyDecideWritesNothing = true must pass cleanly because Wake
        // runs the pre-Decide barrier serially before Phase 2 opens.
        for (int t = 0; t < 4; t++)
        {
            sim.Step(default);
        }

        // Now force Markets stale right after Wake, just before Decide opens; a pool Rule due in
        // Decide must trip the stale-during-Decide guard rather than mutating lazily inside Phase 2.
        sim.PhaseCompleted = phase =>
        {
            if (phase == TickPhase.Wake)
            {
                world.Markets.Invalidate();
            }
        };

        InvalidOperationException? caught = null;

        for (int t = 0; t < 16; t++)
        {
            try
            {
                sim.Step(default);
            }
            catch (InvalidOperationException ex)
            {
                caught = ex;
                break;
            }
            catch (AggregateException ex)
            {
                caught = ex.InnerExceptions.OfType<InvalidOperationException>().FirstOrDefault();
                if (caught is not null)
                {
                    break;
                }

                throw;
            }
        }

        Assert.NotNull(caught);
        Assert.Contains("DistrictMarkets", caught.Message);
        Assert.Contains("Decide", caught.Message);
    }

    /// <summary>
    /// Invalidating <see cref="ServiceAllowanceIndex"/> right after <see cref="TickPhase.Wake"/> is
    /// caught by <see cref="ServiceAllowanceIndex.Ensure"/> during <see cref="TickPhase.Decide"/>.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void ServiceAllowanceIndex_Ensure_refuses_a_stale_rebuild_during_Decide(int workers)
    {
        Ruleset rules = Load("offices.toml");
        var world = new World(1_000, rules, Key);
        SyntheticCity.PopulateInto(world, Key, Ticks.Zero);

        var sim = new Simulation(world, Key)
        {
            VerifyDecideWritesNothing = true,
            DecideWorkerCount = workers,
        };
        sim.Rules.ParallelThreshold = 2;

        for (int t = 0; t < 4; t++)
        {
            sim.Step(default);
        }

        sim.PhaseCompleted = phase =>
        {
            if (phase == TickPhase.Wake)
            {
                world.ServiceAllowanceIndex.Invalidate();
            }
        };

        InvalidOperationException? caught = null;

        for (int t = 0; t < 128; t++)
        {
            try
            {
                sim.Step(default);
            }
            catch (InvalidOperationException ex)
            {
                caught = ex;
                break;
            }
            catch (AggregateException ex)
            {
                caught = ex.InnerExceptions.OfType<InvalidOperationException>().FirstOrDefault();
                if (caught is not null)
                {
                    break;
                }

                throw;
            }
        }

        Assert.NotNull(caught);
        Assert.Contains("ServiceAllowanceIndex", caught.Message);
        Assert.Contains("Decide", caught.Message);
    }

    /// <summary>
    /// <see cref="RuleEngine.DecideWorkerCount"/> validates its <c>1..8</c> bounds and folds
    /// <see cref="RuleEngine.ProviderRouteWork"/> deterministically across parallel workers.
    /// </summary>
    [Fact]
    public void DecideWorkerCount_bounds_and_ProviderRouteWork_folding_are_enforced()
    {
        Ruleset rules = Load("offices.toml");
        var world = new World(1_000, rules, Key);
        SyntheticCity.PopulateInto(world, Key, Ticks.Zero);

        var sim = new Simulation(world, Key);
        Assert.Throws<ArgumentOutOfRangeException>(() => sim.DecideWorkerCount = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => sim.DecideWorkerCount = 9);

        var serialWorld = new World(1_000, rules, Key);
        SyntheticCity.PopulateInto(serialWorld, Key, Ticks.Zero);

        var serial = new Simulation(serialWorld, Key) { DecideWorkerCount = 1 };
        var parallel = new Simulation(world, Key) { DecideWorkerCount = 8 };
        parallel.Rules.ParallelThreshold = 2;

        var serialWork = new RouteWork();
        var parallelWork = new RouteWork();
        serial.Rules.ProviderRouteWork = serialWork;
        parallel.Rules.ProviderRouteWork = parallelWork;

        for (int t = 0; t < 64; t++)
        {
            serial.Step(default);
            parallel.Step(default);
        }

        Assert.Equal(serialWorld.HashState(), world.HashState());
        Assert.Equal(serialWork.Requests, parallelWork.Requests);
        Assert.Equal(serialWork.Searches, parallelWork.Searches);
        Assert.Equal(serialWork.Settled, parallelWork.Settled);
    }

    /// <summary>
    /// Active local office contracting and reach-walk provider selection produce identical State
    /// Hashes and <see cref="RouteWork"/> counters across <c>DecideWorkerCount = 1</c> and <c>8</c>.
    /// </summary>
    [Fact]
    public void Active_service_contracting_and_office_reach_walks_match_across_workers()
    {
        World serialWorld = LocalServiceTests.Supplied();
        var file = new Borough.Tests.Persistence.MemorySave();
        Borough.Core.Persistence.SaveFile.Write(serialWorld, 0, file);

        World parallelWorld = Borough.Core.Persistence.SaveFile.Read(file, serialWorld.Rules, out _);

        var serial = new Simulation(serialWorld, serialWorld.Key)
        {
            VerifyDecideWritesNothing = true,
            DecideWorkerCount = 1,
        };
        var parallel = new Simulation(parallelWorld, serialWorld.Key)
        {
            VerifyDecideWritesNothing = true,
            DecideWorkerCount = 8,
        };
        parallel.Rules.ParallelThreshold = 2;

        var serialWork = new RouteWork();
        var parallelWork = new RouteWork();
        serial.Rules.ProviderRouteWork = serialWork;
        parallel.Rules.ProviderRouteWork = parallelWork;

        for (int t = 0; t < 128; t++)
        {
            serial.Step(default);
            parallel.Step(default);

            Assert.Equal(serialWorld.HashState(), parallelWorld.HashState());
            Assert.Equal(serial.Rules.Drain(), parallel.Rules.Drain());
        }

        Assert.True(serialWork.Searches > 0, "expected active office reach searches.");
        Assert.Equal(serialWork.Requests, parallelWork.Requests);
        Assert.Equal(serialWork.Searches, parallelWork.Searches);
        Assert.Equal(serialWork.Settled, parallelWork.Settled);
    }
}
