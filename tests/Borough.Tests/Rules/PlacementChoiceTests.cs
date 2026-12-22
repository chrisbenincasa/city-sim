using Borough.Core;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Rules;
using Borough.Formats;

namespace Borough.Tests.Rules;

/// <summary>
/// <c>plans/0045</c> row 28: the choice model reached through the engine rather than through its own
/// arithmetic.
/// </summary>
/// <remarks>
/// <para>
/// <b><c>ChoiceTests</c> asserts the distribution and this asserts that a city is drawn from it.</b>
/// The two are worth keeping apart: a softmax no Household ever calls would pass every test in that
/// class, which is the shape row 28 was opened about — <c>Transcendental.Exp</c> built, tested,
/// documented and never called.
/// </para>
/// <para>
/// ⚠ <b>The control is μ raised rather than μ removed</b>, and that is the design of these
/// assertions. Removing μ removes the utility function with it, so the two runs would differ in what
/// they score as well as in how sharply they act on it. Raising μ holds the scores fixed and moves
/// only the sharpness, which is the one variable 02 section 5.4 says to reach for.
/// </para>
/// <para>
/// ⚠ <b>Nothing here measures rent, and since <c>money-circulation</c> L7 that is a gap rather than
/// a finding.</b> Rent was per kind when this class was written, and a term identical across every
/// candidate cancels in a softmax, so there was nothing for a drawn city to weigh. Rent is a
/// per-tenancy figure now, the kind's rate over the floor a tenancy holds times one plus the land
/// value at its Lot, so two dwellings of one kind on different ground score differently.
/// <c>TenancyRentTests</c> reads that preference on a hand-built pair and holds the figure to a
/// save and a resumed run there; a city drawn at this scale does not weigh it yet.
/// </para>
/// </remarks>
public sealed class PlacementChoiceTests
{
    private const int Citizens = 12_000;
    private const ulong Ticks = 20_480;

    /// <summary>
    /// The sharpest scale parameter <c>chosen.toml</c>'s own friction admits.
    /// </summary>
    /// <remarks>
    /// Largest mu for which the fixture moving friction leaves an equal alternative above underflow.
    /// </remarks>
    private const int SharpestMu = 184;

    private static readonly WorldKey Key = WorldKey.FromSeed(0);

    private static string Source() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Rulesets", "chosen.toml"));

    /// <summary>chosen.toml with its scale parameter replaced, and nothing else.</summary>
    private static Ruleset At(int muPercent)
    {
        string toml = Source().Replace(
            "mu_percent                = 100",
            $"mu_percent                = {muPercent}",
            StringComparison.Ordinal);

        RulesetLoadResult result = RulesetLoader.Parse(toml, "chosen.toml");

        return result.Ruleset
            ?? throw new InvalidOperationException($"chosen.toml was refused:\n{result.Describe()}");
    }

    /// <summary>chosen.toml with what a family will pay to stay put replaced.</summary>
    private static Ruleset Settled(int movingCostsRent)
    {
        string toml = System.Text.RegularExpressions.Regex.Replace(
            Source(), @"moving_costs_rent\s*=\s*-?\d+",
            $"moving_costs_rent = {movingCostsRent}");

        RulesetLoadResult result = RulesetLoader.Parse(toml, "chosen.toml");

        return result.Ruleset
            ?? throw new InvalidOperationException($"chosen.toml was refused:\n{result.Describe()}");
    }

    private static (World World, PlacementActivity Activity) Measure(Ruleset rules)
    {
        World world = new(Citizens, rules, Key);
        Simulation simulation = new(world, Key);

        SyntheticCity.PopulateInto(world, Key, Core.Quantities.Ticks.Zero);

        long moved = 0;
        long reassessed = 0;

        for (ulong tick = 0; tick < Ticks; tick++)
        {
            simulation.Step(default);

            PlacementActivity slice = simulation.Placement.Drain();

            moved += slice.PreferredMoves.Sum;
            reassessed += slice.Reassessed.Sum;
        }

        return (world, new PlacementActivity(
            default, default, default, default, default, default,
            default(RuleFlow).Fold((int)reassessed),
            default,
            default(RuleFlow).Fold((int)moved)));
    }

    private static World Run(Ruleset rules)
    {
        World world = new(Citizens, rules, Key);
        Simulation simulation = new(world, Key);

        SyntheticCity.PopulateInto(world, Key, Core.Quantities.Ticks.Zero);

        for (ulong tick = 0; tick < Ticks; tick++)
        {
            simulation.Step(default);
        }

        return world;
    }

    [Fact]
    public void Future_paint_does_not_change_moves_between_standing_homes()
    {
        static (long Moves, ulong[] Homes) RunPainted(bool erase)
        {
            var world = new World(1_000, Settled(0), Key);
            var simulation = new Simulation(world, Key);
            SyntheticCity.PopulateInto(world, Key, Core.Quantities.Ticks.Zero);
            if (erase)
            {
                int count = world.HousingBuildings.Count(world);
                for (int i = 0; i < count; i++)
                    world.PaintUsePermissions(world.Lots.ParcelBounds(world.HousingBuildings.Nth(world, i)), 0);
            }
            long moves = 0;
            for (int tick = 0; tick < 2_048; tick++)
            {
                simulation.Step(default);
                moves += simulation.Placement.Drain().PreferredMoves.Sum;
            }
            var homes = new ulong[world.Households.Rows.SlotCount];
            for (int slot = 0; slot < homes.Length; slot++)
                if (world.Households.Rows.IsLive(slot) && world.Buildings.Rows.TryResolve(world.Households.Dwelling[slot], out int building))
                    homes[slot] = world.Buildings.Rows.IdAt(building);
            return (moves, homes);
        }
        var painted = RunPainted(false);
        var erased = RunPainted(true);
        Assert.True(painted.Moves > 0);
        Assert.Equal(painted.Moves, erased.Moves);
        Assert.Equal(painted.Homes, erased.Homes);
    }

    /// <summary>
    /// The mean walk to the centre over the Households that want to be near it.
    /// </summary>
    /// <remarks>
    /// <b><c>TasteTests</c>' quantity, read against μ rather than against taste.</b> That class
    /// asks whether a preference reaches the map at all; this asks whether acting on it harder
    /// changes where people end up.
    /// </remarks>
    private static long CentreMeanWalk(World world)
    {
        long walked = 0;
        int counted = 0;

        for (int slot = 0; slot < world.Households.Rows.SlotCount; slot++)
        {
            if (!world.Households.Rows.IsLive(slot)
                || !world.Buildings.Rows.TryResolve(world.Households.Dwelling[slot], out int building))
            {
                continue;
            }

            int taste = PlacementEngine.CentralityTaste(
                world.Rules, Key, world.Households.Rows.IdAt(slot), world.Households.LifeStage[slot]);

            if (taste <= Core.Arithmetic.Fixed.One / 2)
            {
                continue;
            }

            if (!world.Lots.Rows.TryResolve(world.Buildings.Lot[building], out int lot))
            {
                continue;
            }

            long east = world.Lots.East[lot].Raw;
            long north = world.Lots.North[lot].Raw;

            walked += (east < 0 ? -east : east) + (north < 0 ? -north : north);
            counted++;
        }

        Assert.True(counted > 0, "no housed Household wanted the centre, so nothing was measured.");

        return walked / counted;
    }

    /// <summary>
    /// Acting harder on the scores puts the families who want the centre nearer to it.
    /// </summary>
    /// <remarks>
    /// <b>This is the assertion that could not exist before the model did.</b> An argmax has one
    /// behaviour; a distribution has a family of them, and μ is what indexes it. A city that barely
    /// reads its own scores and one that obeys them absolutely are both reachable from one Ruleset
    /// key, and the shipped value sits between them.
    /// </remarks>
    [Fact]
    public void A_sharper_mu_puts_centre_seekers_nearer_the_centre()
    {
        long loose = CentreMeanWalk(Run(At(10)));
        long sharp = CentreMeanWalk(Run(At(SharpestMu)));

        Assert.True(
            sharp < loose,
            $"mu = {SharpestMu} percent left centre-seeking Households a mean {sharp} Tiles out and "
            + $"mu = 0.1 left them {loose}. A sharper choice must act harder on the scores, or "
            + "nothing reads them.");
    }

    /// <summary>
    /// Friction past adr/0038's horizon is refused at load rather than discovered in the city.
    /// </summary>
    [Fact]
    public void Friction_that_makes_an_equal_home_impossible_is_refused()
    {
        string toml = System.Text.RegularExpressions.Regex.Replace(
            Source(), @"moving_costs_rent\s*=\s*-?\d+", "moving_costs_rent = 2400");

        RulesetLoadResult result = RulesetLoader.Parse(toml, "chosen.toml");

        Assert.Null(result.Ruleset);
        Assert.Contains("moving impossible rather than expensive", result.Describe(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The ceiling is the keys together, so one more percent of μ refuses a file 184 accepts.
    /// </summary>
    [Fact]
    public void The_sharpest_mu_a_file_may_state_is_the_one_its_friction_leaves_room_for()
    {
        Assert.True(At(SharpestMu).Placement.EqualAlternativeSurvives);

        string toml = Source().Replace(
            "mu_percent                = 100",
            $"mu_percent                = {SharpestMu + 1}",
            StringComparison.Ordinal);

        Assert.Null(RulesetLoader.Parse(toml, "chosen.toml").Ruleset);
    }

    /// <summary>The draw is deterministic, which a hash-bearing choice has to be.</summary>
    [Fact]
    public void The_choice_is_reproducible()
    {
        Assert.Equal(Run(At(100)).HashState(), Run(At(100)).HashState());
    }

    /// <summary>
    /// μ moves the State Hash, so the key reaches the city rather than merely loading.
    /// </summary>
    [Fact]
    public void Mu_is_hash_bearing()
    {
        Assert.NotEqual(Run(At(100)).HashState(), Run(At(SharpestMu)).HashState());
    }

    /// <summary>
    /// A Household leaves a home it can do better than, which nothing in this city could do before.
    /// </summary>
    /// <remarks>
    /// <b>Every other departure is a threshold and this one is a comparison.</b> Priced out,
    /// starved out, evicted, condemned over — each is the city crossing a line on the family's
    /// behalf. This counter is the family deciding.
    /// </remarks>
    [Fact]
    public void Some_household_leaves_a_home_it_can_do_better_than()
    {
        Assert.True(
            Measure(Settled(720)).Activity.PreferredMoves.Sum > 0,
            "no Household preferred anywhere it was shown over where it lives, so the stay-put row "
                + "is the only one ever drawn and the comparison decides nothing.");
    }

    /// <summary>
    /// The whole authorable band, measured, because the top of it is surprising.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Two utility units of stickiness is a city playing musical chairs and eight is a city that
    /// has nearly stopped.</b> Over 20,480 Ticks at 12,000 Citizens: <b>240 a Day (2 units) moves
    /// 9,388 Households, 720 (6 units) moves 324, and 960 (8 units) moves 42.</b> Roughly 2,100
    /// Households are housed, so the first figure is every family moving four times in ten Days.
    /// </para>
    /// <para>
    /// 🔴 <b>The band stops where it does because adr/0038's horizon reaches gameplay.</b> Past
    /// <c>11.09 / μ</c> utility units a dwelling identical to the incumbent has weight EXACTLY zero
    /// and moving is impossible rather than rare, so the stickiness key has a ceiling and it moves
    /// with μ. A designer turning it up would once have found the city stop dead rather than slow
    /// down; <see cref="PlacementRuleset.EqualAlternativeSurvives"/> refuses that file at load
    /// instead, which is why 2,400 a Day is no longer a row here.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(240, 720)]
    [InlineData(720, 960)]
    public void Stickiness_tapers_across_every_band_a_file_may_state(
        int footlooseRent, int settledRent)
    {
        Assert.True(
            Measure(Settled(settledRent)).Activity.PreferredMoves.Sum
                < Measure(Settled(footlooseRent)).Activity.PreferredMoves.Sum,
            $"paying {settledRent} to stay put moved at least as many Households as paying "
                + $"{footlooseRent} did.");
    }

    /// <summary>
    /// Making the incumbent worth more keeps more families where they are.
    /// </summary>
    /// <remarks>
    /// <b>This is what says the stay-put row is a ROW and not a special case.</b> It is scored,
    /// weighed and drawn like every other candidate, so moving its utility moves how often it wins
    /// — which a hard threshold on "is anything better" could not do continuously.
    /// </remarks>
    [Fact]
    public void A_settled_city_moves_house_less_than_a_footloose_one()
    {
        long footloose = Measure(Settled(0)).Activity.PreferredMoves.Sum;
        long settled = Measure(Settled(960)).Activity.PreferredMoves.Sum;

        Assert.True(
            settled < footloose,
            $"a city where staying is worth 960 a Day moved {settled} Households and one where "
                + $"it is worth nothing moved {footloose}. The stay-put row is not being weighed.");
    }

    /// <summary>
    /// A world stating no μ is untouched by any of this, which is what kept every hash still.
    /// </summary>
    [Fact]
    public void A_world_that_states_no_mu_keeps_the_argmax()
    {
        Assert.True(At(100).Placement.Chooses);

        RulesetLoadResult control = RulesetLoader.Load(
            Path.Combine(AppContext.BaseDirectory, "Rulesets", "choosy.toml"));

        Assert.False(control.Ruleset!.Placement.Chooses);
    }
}
