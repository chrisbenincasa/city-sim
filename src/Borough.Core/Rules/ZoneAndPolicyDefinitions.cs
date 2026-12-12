namespace Borough.Core.Rules;

using Borough.Core.Arithmetic;
using Borough.Core.Determinism;
using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Space;
using Borough.Core.Tables;

/// <summary>
/// One Zone Rule: a time trigger, a sample of Lots, and the kind it builds on those that qualify.
/// </summary>
/// <remarks>
/// <para>
/// <b>The second of <c>02 §4</c>'s two execution models, and the first Sweep Rule.</b> A Bin Rule is
/// attached to a Building and proposes in Tick phase 2 to be settled in phase 3; a Zone Rule is
/// attached to the city, fires on <see cref="Interval"/>, and acts where it runs, in phase 6. That
/// difference in *when an effect becomes visible within a Tick* is <c>adr/0033</c>'s observable
/// difference and the reason a mechanism may not change family for performance.
/// </para>
/// <para>
/// <b><see cref="Zone"/> is a bit index and it scopes what this Rule may build — never which Lots it
/// looks at</b> (<c>adr/0055</c>). The sample is drawn from every Lot; the bit is a term in the create
/// predicate. Filtering the population by it instead would let a player repaint a Lot and make the
/// Building on it unreachable, and therefore immortal.
/// </para>
/// <para>
/// <b><see cref="Interval"/> is Ruleset data rather than a scheduling knob</b>, which <c>02 §4.2</c>
/// settles in one sentence — *a Policy paying daily is a different city from one paying weekly*. It is
/// hash-bearing, and it is in <c>plans/0002</c> §D with a named ratifier, per <c>adr/0052</c>.
/// </para>
/// <para>
/// <b><see cref="RevisitTicks"/> is a duration and the sample is derived from it</b> (<c>adr/0059</c>).
/// It replaces an absolute count of Lots per trigger, which was the wrong unit: a constant count makes
/// the quantity the city actually feels — a fraction of the city per cycle — inversely proportional to
/// the size of the city, so the shipped Ruleset visited a Lot once per 0.12 Day at 1,000 Citizens and
/// once per 117 Days at 1,000,000, and built nothing at all at target scale. It is hash-bearing and
/// needs no ratifier, because its default is <see cref="Ticks.PerDay"/> and therefore derived.
/// </para>
/// </remarks>
/// <param name="Kind">The Building kind this Rule builds. Never zero — the loader refuses that.</param>
/// <param name="Zone">Which permission bit admits <paramref name="Kind"/> here.</param>
/// <param name="Interval">Ticks between triggers.</param>
/// <param name="RevisitTicks">How long the industry takes to look at every Lot once.</param>
public readonly record struct ZoneRuleDefinition(byte Kind, byte Zone, uint Interval, int RevisitTicks)
{
    /// <summary>
    /// <b>How much elapsed unserved need, in <em>household-Days</em>, raises a Building of this kind.</b>
    /// Zero means the Rule uses the tier-0 predicate instead.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b><c>adr/0163</c>'s tier 1 threshold, and <c>adr/0170</c>'s entry cost.</b> Demand is the sum
    /// of <c>tick − StarvedSince</c> over the buyers waiting on a District's market row for this
    /// kind's Good, so its unit is <em>Ticks of one household's hunger</em> and eight household-Days
    /// is one household hungry for eight Days or eight hungry for one.
    /// </para>
    /// <para>
    /// ⚠ <b>In Days rather than in Ticks</b>, which is <c>adr/0168</c>'s direction and <c>adr/0059</c>'s
    /// before it: ***author the felt quantity and derive the count***. A Tick figure here would be a
    /// number no designer could read, and the shortest expressible threshold being one household-Day
    /// is the point rather than a limitation.
    /// </para>
    /// <para>
    /// 🔴 <b>It is an ENTRY COST and not a forecast</b> (<c>adr/0170</c>). Raising a shop costs nobody
    /// anything today — no capital, no means test — so this is the only brake on birth, standing in
    /// for a capitalisation band that belongs to milestone 27. ***It may be loose; it may not be
    /// zero.***
    /// </para>
    /// </remarks>
    public int BuildThresholdDays { get; init; }

    /// <summary>
    /// <b>How long after raising one Building of this kind in a District before another may be raised
    /// there.</b> Zero means no cooldown.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The across-trigger damper, and it is NOT the claim.</b> The claim stops several Lots sampled
    /// in <em>one</em> pass from answering the same hunger; this stops the <em>next</em> pass building
    /// again before the shop just raised has had time to stock up and sell anything. Between them they
    /// are what <c>adr/0163</c> means by *a claim makes the demand a stock that answering it depletes*
    /// — one within a sweep, one across sweeps.
    /// </para>
    /// <para>
    /// ⚠ <b>Per DISTRICT, which is what makes it legal under <c>adr/0163</c>.</b> That record refuses a
    /// build-rate throttle because *"a throttle cannot tell five shops for one hungry neighbourhood
    /// from five shops for five"* — and a **global** throttle cannot. This one is keyed on the market
    /// row, so five hungry Districts each raise a shop on the same trigger and one hungry District
    /// raises one. ***The refusal was of a throttle that could not discriminate, and the reach unit is
    /// what supplies the discriminator.***
    /// </para>
    /// </remarks>
    public int CooldownDays { get; init; }

    /// <summary>
    /// <b>How much waiting by jobless Citizens, in <em>Citizen-Days</em>, raises a Building of this
    /// kind.</b> Zero means the Rule does not read joblessness.
    /// </summary>
    /// <remarks>
    /// A jobless Citizen here is one who found every post in reach full
    /// (<see cref="EmploymentState.NoVacancy"/>), counted in their home District. The signal is a
    /// second trigger beside <see cref="BuildThresholdDays"/>, with its own threshold, because a
    /// Building answers a fixed number of posts and not a fixed amount of hunger. It shares the
    /// per-District cooldown.
    /// </remarks>
    public int JoblessThresholdDays { get; init; }

    /// <summary>Whether this Rule uses <c>adr/0163</c>'s tier-1 demand signal rather than the Pool.</summary>
    public bool ReadsDemand => BuildThresholdDays > 0;

    /// <summary>The permission set a Lot must carry for this Rule to build on it.</summary>
    /// <remarks>
    /// Through <see cref="IntegerMath.ShiftLeft"/> rather than <c>&lt;&lt;</c>, per <c>BOR0204</c>:
    /// C# masks a shift count against the operand width, so an out-of-range <see cref="Zone"/> would
    /// silently wrap to a valid bit rather than throwing. The loader refuses such a bit at load time;
    /// this is the second side of that check, and the analyser is what insisted on it.
    /// </remarks>
    public ushort Admits => (ushort)IntegerMath.ShiftLeft(1, Zone);

    /// <summary>
    /// How many Lots one trigger evaluates in a city of <paramref name="lots"/> Lot slots.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b><c>ceil(lots × interval ÷ revisit_ticks)</c>, and the ceiling is the half that matters</b>
    /// (<c>adr/0059</c>). Flooring returns <b>zero</b> for any city smaller than
    /// <c>revisit_ticks ÷ interval</c> Lots — 256 at the defaults, which is every fixture in the suite
    /// and every city a player opens on — so it would make the mechanism silently stop existing on
    /// small worlds. That is the defect this derivation replaces, wearing the opposite sign.
    /// </para>
    /// <para>
    /// <b>The ceiling is also why a small city revisits <em>faster</em> than the file asks for</b>,
    /// rather than within rounding of it: at 132 Lots and the defaults the exact answer is 0.52 and the
    /// answer given is 1, so the industry surveys that city roughly twice a Day. The error is bounded
    /// by one Lot a trigger and its sign is toward doing the work, which is the direction a rounding
    /// error in a mechanism nobody can see should point.
    /// </para>
    /// <para>
    /// <b>In <see cref="long"/> because the product overflows an <see cref="int"/> and the answer does
    /// not.</b> 900,000 Lots at an interval of 8,191 is 7.4e9. The result is bounded by
    /// <paramref name="lots"/> wherever the loader has been through the file, since it refuses a
    /// revisit period shorter than the interval.
    /// </para>
    /// </remarks>
    /// <param name="lots">The Lot table's <em>slot</em> count, which is the population sampled from.</param>
    /// <exception cref="InvalidOperationException">
    /// <see cref="RevisitTicks"/> is not positive, which only a Ruleset built in code can be.
    /// </exception>
    public int SampleFor(int lots)
    {
        if (RevisitTicks < 1)
        {
            throw new InvalidOperationException(
                $"a Zone Rule has a revisit period of {RevisitTicks}. It is how long the development "
                + "industry takes to look at every Lot once, so it divides; the loader refuses "
                + "anything below the trigger interval, and this Ruleset was not built by it.");
        }

        return (int)IntegerMath.CeilDiv((long)lots * Interval, RevisitTicks);
    }
}

/// <summary>
/// Which population a <see cref="PolicyDefinition"/> sweeps.
/// </summary>
/// <remarks>
/// <b><c>02 §4.2</c> names three — <em>Households, Businesses, or Buildings matching a predicate</em>
/// — and one is built.</b> The other two are declared and throw by name where they would be resolved,
/// on <see cref="Scope.Pool"/>'s precedent, because a named hole is better than a case that silently
/// falls through and sweeps nobody. A Policy that swept nobody would report a trigger, no
/// applications and no failure, which is the silent non-event <c>02 §4.1</c> bans.
/// </remarks>
public enum PolicySubject : byte
{
    /// <summary>
    /// Reserved, and never a declared Policy's subject. A zeroed row must not read as whichever
    /// population happened to be declared first — <see cref="BinOwnerKind.None"/>'s reason.
    /// </summary>
    None = 0,

    /// <summary>Every live Household. The first one built (<c>plans/0033</c> task 5).</summary>
    Household = 1,

    /// <summary>
    /// Every live Business. Built by <c>adr/0149</c>, milestone 27 task 9.
    /// </summary>
    /// <remarks>
    /// ⚠ <b>It is the same loop over a different table, and that is the finding rather than the
    /// implementation.</b> A Business's balance is a Bin exactly as a Household's is
    /// (<c>adr/0114</c>), so what a Policy needs from its subject is <em>a slot count, a liveness
    /// test and a balance Bin</em> — three lines — and the reason this was not built at task 5 is
    /// that there were no Businesses. ***The candidate that looked closer, a Bin Rule armed on a
    /// trade, is a much larger mechanism***: <c>RuleEngine.Fire</c> resolves a Building from the
    /// Rule Instance, so a Business-subject Bin Rule needs the Bin engine's Building-centricity
    /// unpicked and not merely a branch. <c>adr/0149</c> records that attempt and its withdrawal.
    /// </remarks>
    Business = 2,

    /// <summary>
    /// Every standing Building matching a predicate. <b>Declared and not yet swept</b>, and it needs
    /// the predicate first.
    /// </summary>
    Building = 3,
}

/// <summary>
/// One Policy: the Sweep family's second member, and <c>02 §4.2</c>'s <em>Flow</em> kind.
/// </summary>
/// <remarks>
/// <para>
/// <b>A Policy sweeps where a Zone Rule samples, and that is a semantic difference rather than a
/// performance one</b> (<c>02 §4.2</c>). A developer genuinely does not evaluate every parcel, so a
/// <see cref="ZoneRuleDefinition"/>'s sample <em>is</em> the behaviour model; a transfer is an
/// <b>entitlement</b>, and paying a random subset of the eligible would be a defect rather than a
/// model. Anything reaching for a sample to make a Policy affordable has confused the two.
/// </para>
/// <para>
/// ⚠ <b>The transfer is a direction and an amount rather than two term lists, and that is what makes
/// conservation unrepresentable-wrong.</b> A <c>[[rule]]</c>'s terms are free-form, so
/// <c>RulesetLoader</c> needs <b>refusal 4</b> — <em>every money term needs a counterparty; a cost
/// paid to nobody is a leak, not a cost</em> — to catch a Rule that draws money and returns none. A
/// Policy names <see cref="From"/> and <see cref="To"/>, so the same quantity leaves one Bin and
/// enters the other by construction and there is no unbalanced shape to refuse.
/// ***A transfer written as a direction cannot leak; one written as two lists has to be checked.***
/// </para>
/// <para>
/// <b><see cref="Interval"/> is Ruleset data rather than a scheduling knob</b>, which <c>02 §4.2</c>
/// settles in the sentence this type is the first instance of — <em>a Policy paying daily is a
/// different city from one paying weekly</em>. A Sweep Rule never subscribes, so there is nothing for
/// a scheduler to be clever about.
/// </para>
/// <para>
/// <b>Only <see cref="Scope.Local"/> and <see cref="Scope.Global"/> are authorable.</b>
/// <see cref="Scope.Pool"/> is a <em>market</em> whose payment is implicit at the prevailing price
/// (<c>adr/0050</c>), so a Policy writing one would be authoring a payment the design says is never
/// authored; <see cref="Scope.Map"/> is not a Bin at all. The loader refuses both by name.
/// </para>
/// </remarks>
/// <param name="Subject">Which population this sweeps.</param>
/// <param name="Interval">Ticks between triggers. <b>Hash-bearing.</b></param>
/// <param name="Apply">
/// How much moves per member: a band, or a percentage of a Readout scoped to
/// <paramref name="Subject"/>. <b>Hash-bearing.</b>
/// </param>
/// <param name="From">Whose Bin the money leaves.</param>
/// <param name="To">Whose Bin it enters.</param>
/// <param name="Resource">The conserved Resource moved. <b>Structure</b>, not a number.</param>
/// <param name="Amount">How much one application moves. <b>Hash-bearing.</b></param>
/// <param name="Ceiling">
/// The most this Policy may pay out in one Day, and <b>zero means it rations nothing</b>. Only a
/// subsidy has one: a charge collects what is owed and a relief moves no Money at all.
/// <b>Hash-bearing.</b>
/// </param>
public readonly record struct PolicyDefinition(
    PolicySubject Subject,
    uint Interval,
    ApplyCount Apply,
    Scope From,
    Scope To,
    ResourceId Resource,
    int Amount,
    long Ceiling = 0,
    PolicyTool Tool = PolicyTool.Transfer,
    byte Trade = TradeKind.Any,
    ResourceId Utility = default);

/// <summary>
/// One <c>[[hinterland]]</c> table — <b>the economy behind one map edge</b> (<c>adr/0088</c>,
/// <c>adr/0131</c>, milestone 11 task 2).
/// </summary>
/// <remarks>
/// <para>
/// <b>It is the one authored anchor under every price in the design</b> (<c>adr/0026</c>,
/// <c>adr/0050</c>) — <c>CONTEXT.md</c> → Hinterland: *"a designer authors four objects and never
/// writes a price anywhere else."* Four edges means four of these, drifting independently, and that
/// is what makes the Outside legible: a single hidden anchor has no referent, where four comparable
/// markets are each other's referent.
/// </para>
/// <para>
/// 🔴 <b>Two fields, and the shortness is the decision rather than a stub.</b>
/// <c>adr/0131</c>: <b>a Hinterland field is authored in the milestone that reads it.</b> The rest of
/// what <c>CONTEXT.md</c> lists arrives with its reader — a median wage at 15, median rent and
/// service levels and the commute figure at 16 with the comparison. ⚠ <b>The price per Good arrived
/// EARLY, at 12 rather than at 13</b>, and it arrived by <c>adr/0131</c>'s own rule working rather
/// than failing: <c>adr/0135</c> gave the Pool price a ceiling, which made 12 the milestone that
/// reads it. <b>It is not a third field</b> — it lives in
/// <see cref="Ruleset.HinterlandPrices"/> beside this collection rather than inside this struct, for
/// the reason recorded there. ⚠ <b>Depth
/// and a recovery rate are the ones worth naming as absent</b>, because a stock is the first thing a
/// reader expects here: they are at <b>16</b> because <c>CONTEXT.md</c>'s drawdown gets both its
/// properties — *raises its rate* and *skews its mix* — from taking the most willing first, and the
/// willingness ordering <em>is</em> the comparison. A stock decrementing with nothing to order by can
/// express only availability, arrivals then none. ***A stock without an ordering is a wall, whatever
/// the design calls it*** — and the wall is the population ceiling that entry refuses by name.
/// </para>
/// <para>
/// <b>Keyed by <see cref="Edge"/> and not by declaration order</b>, which is where this parts company
/// from <see cref="PolicyDefinition"/> and <see cref="ZoneRuleDefinition"/>. Those two are iterated
/// and their index is a coordinate of a draw, so reordering the tables moves the State Hash. A
/// Hinterland is <em>looked up</em> — by the edge a gate stands on — so its order is not content, and
/// the loader refuses a second table for one edge rather than letting the later one win.
/// </para>
/// <para>
/// ⚠ <b>Nothing pairs a gate with a Hinterland at load, and it could not.</b> Which edge an Outside
/// Connection stands on is a property of where it was <em>placed</em>
/// (<see cref="Entities.World.EdgeOf"/>), not of the Ruleset, so a file declaring a gate kind and no
/// <c>[[hinterland]]</c> is not refusable here — the loader cannot see a world. The pairing is the
/// arrival path's, and it is milestone 11 task 4's.
/// </para>
/// </remarks>
/// <param name="Edge">
/// Which map edge this economy sits behind. <b>The identity</b>, and never
/// <see cref="MapEdge.None"/> in a loaded Ruleset.
/// </param>
/// <param name="EmigrantBalanceMin">
/// The floor of what a Household crossing into the city brings with it. <b>Hash-bearing</b> once
/// arrival draws it.
/// </param>
/// <param name="EmigrantBalanceMax">The ceiling of the same band. <b>Hash-bearing.</b></param>
public readonly record struct HinterlandDefinition(
    MapEdge Edge, Money EmigrantBalanceMin, Money EmigrantBalanceMax)
{
    /// <summary>
    /// What a home costs per Day out here, as a whole tenancy rather than a rate per floor Tile.
    /// </summary>
    /// <remarks>
    /// <para>
    /// ⚠ <b>Not <see cref="KindDefinition.RentPerFloorTile"/>'s unit.</b> The Outside has no floor
    /// area and no land value to read, so what it quotes is the figure a Household compares —
    /// <c>World.TenancyRent</c>'s output and not its rate.
    /// </para>
    /// <para>
    /// <b>adr/0023's whole argument, made concrete.</b> That decision rejected a hand-authored
    /// <c>V_outside</c> because it has no referent — <i>"neither a designer nor a playtester nor a
    /// player can say whether 4.7 is too generous"</i> — and its fix is units rather than mechanism:
    /// author the Outside <b>in the same fields a District exposes</b> and run it through the
    /// identical utility function. <c>rent 620</c> is a number a designer can defend and a player
    /// can read off a panel.
    /// </para>
    /// <para>
    /// ⚠ <b>Read only by 02 section 5.4's comparison, so it is required with a choice model and
    /// refused without one.</b> A Hinterland in a file that states no <c>mu_percent</c> is a market
    /// and a door and nothing weighs it against anywhere.
    /// </para>
    /// </remarks>
    public Money Rent { get; init; }

    /// <summary>
    /// The most this Hinterland pays the city for exports in one Day. Zero buys nothing.
    /// </summary>
    /// <remarks>
    /// It buys at its <c>prices</c>, the figure it also sells at, and only Goods a city firm made and
    /// had no room to store. The budget resets at each Day boundary.
    /// </remarks>
    public Money ExportBudget { get; init; }

    /// <summary>Qualified open posts reachable from an Outside home; absent means zero.</summary>
    public int ReachableJobs { get; init; }

    /// <summary>
    /// How far from a centre life out here is, in the Tiles the map is measured in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The centrality term needs the Outside measured from the SAME zero, and this is it.</b>
    /// A city dwelling scores its walk to the nearest <c>[[lattice]]</c> origin; giving the Outside
    /// no such figure would score it at zero — <em>perfectly central</em> — which is an artefact of
    /// where the distance scale happens to start and not something any file said.
    /// ***Only differences matter in a logit, so an unstated zero is a stated advantage.***
    /// </para>
    /// <para>
    /// ⚠ <b>It is a property of the ECONOMY behind the edge and not of the edge's position.</b> A
    /// Hinterland is never rendered and occupies no ground (<c>adr/0020</c>); what this states is
    /// how central life there feels, which is why a neighbouring city's suburb and a moor state
    /// different numbers from the same edge.
    /// </para>
    /// </remarks>
    public int CentralityTiles { get; init; }

    /// <summary>
    /// Whether an emigrant from here carries anything at all.
    /// </summary>
    /// <remarks>
    /// <b>A Hinterland whose emigrants arrive penniless is a real economy, not an unset field</b> —
    /// which is why a zero band is accepted where <see cref="KindDefinition.ArrivalsPerDay"/>'s zero
    /// is refused. A gate admitting nobody is a door that never opens; a Household arriving with
    /// nothing still arrives, still joins the Unplaced Pool and still has to be housed.
    /// </remarks>
    public bool Endows => EmigrantBalanceMax.Raw > 0;

    /// <summary>How many purse bands an emigrant balance range is cut into.</summary>
    public const int MoneyBands = 3;

    /// <summary>How many distinct amounts the emigrant balance range holds, inclusive.</summary>
    public long BalanceWidth => (EmigrantBalanceMax - EmigrantBalanceMin).Raw + 1;

    /// <summary>The least money a Household in <paramref name="band"/> carries.</summary>
    public Money BandFloor(int band) =>
        EmigrantBalanceMin + new Money(IntegerMath.CeilDiv(band * BalanceWidth, MoneyBands));

    /// <summary>The most money a Household in <paramref name="band"/> carries.</summary>
    public Money BandCeiling(int band) =>
        EmigrantBalanceMin
        + new Money(IntegerMath.CeilDiv((band + 1) * BalanceWidth, MoneyBands) - 1);

    /// <summary>
    /// Whether <paramref name="band"/> holds any amount at all.
    /// </summary>
    /// <remarks>
    /// A width-one purse range has only band zero. Reject authored stock in empty bands.
    /// </remarks>
    public bool DeclaresBand(int band) =>
        band >= 0 && band < MoneyBands && BandFloor(band) <= BandCeiling(band);

    /// <summary>Which band <paramref name="amount"/> falls in.</summary>
    public int BandOf(Money amount)
    {
        long offset = amount.Raw - EmigrantBalanceMin.Raw;
        long width = BalanceWidth;

        if (offset < 0)
        {
            offset = 0;
        }
        else if (offset > width - 1)
        {
            offset = width - 1;
        }

        return (int)IntegerMath.FloorDiv(MoneyBands * offset, width);
    }

    /// <summary>Where this Hinterland's opening stock starts in <c>Ruleset.HinterlandPopulations</c>.</summary>
    public int PopulationFirst { get; init; }

    /// <summary>How many opening compositions this Hinterland declares.</summary>
    public int PopulationCount { get; init; }

    /// <summary>
    /// What the Household whose never-reused id is <paramref name="entityId"/> carries across.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b><see cref="HouseholdRuleset.OpeningBalance"/>'s draw, on a different tag and a different
    /// band</b>, and every argument that one makes applies here unchanged: uniform over the band with
    /// no shape parameter, because a skew is a second decision with a number in it and nothing has
    /// measured which (<c>adr/0052</c>); drawn on the Household's own id at <see cref="Ticks.Zero"/>,
    /// because it answers <em>what sort of Household is this</em>; and consumed once rather than
    /// re-derived, because an endowment is issued and then spent.
    /// </para>
    /// <para>
    /// ⚠ <b>The two draws use different <see cref="PurposeTag"/>s and the reason is not the obvious
    /// one.</b> The populations do not overlap — a Household is founded <em>or</em> it arrives — so
    /// sharing would collide with nothing and would still be wrong: the same id takes the same
    /// fraction of whichever span it is given, so the family that would have been richest at the
    /// founding is the richest emigrant from every edge. <c>PurposeTag.EmigrantBalance</c> carries
    /// the argument in full.
    /// </para>
    /// <para>
    /// <b>The four edges differ deliberately, and the difference is the whole point of the object.</b>
    /// Four identical Hinterlands would make edge selection inert, which is the one thing
    /// <c>CONTEXT.md</c> → Hinterland says the Outside needs in order to be legible: *four comparable
    /// markets are each other's referent.*
    /// </para>
    /// </remarks>
    /// <param name="key">The world seed.</param>
    /// <param name="entityId">The Household's monotonic id — never its slot, which is recycled.</param>
    public Money EmigrantBalance(WorldKey key, ulong entityId)
    {
        long span = (EmigrantBalanceMax - EmigrantBalanceMin).Raw + 1;

        if (span <= 1)
        {
            return EmigrantBalanceMin;
        }

        ulong draw = Randomness.Draw(key, entityId, Ticks.Zero, PurposeTag.EmigrantBalance);

        return EmigrantBalanceMin + new Money((long)(draw % (ulong)span));
    }

    /// <summary>
    /// What a prospect from <paramref name="band"/> carries, drawn once and carried through.
    /// </summary>
    /// <remarks>
    /// Draw once within the composition band and retain the purse through reviews and admission.
    /// If a reload empties a return-only band, the current fallback is its floor.
    /// </remarks>
    /// <param name="key">The world seed.</param>
    /// <param name="entityId">The prospect's choice identity, which the Household then keeps.</param>
    /// <param name="band">Which third of the range this prospect stands in.</param>
    public Money BandBalance(WorldKey key, ulong entityId, int band)
    {
        Money floor = BandFloor(band);
        long span = (BandCeiling(band) - floor).Raw + 1;

        if (span <= 1)
        {
            return floor;
        }

        ulong draw = Randomness.Draw(key, entityId, Ticks.Zero, PurposeTag.ProspectPurse);

        return floor + new Money((long)(draw % (ulong)span));
    }
}

/// <summary>
/// One <c>[[band]]</c> — a <b>density band</b>, which is <c>adr/0025</c>'s cap.
/// </summary>
/// <remarks>
/// <para>
/// <b><c>adr/0025</c>: <em>"The player sets a ceiling, never a floor."</em></b> A band is permission
/// and never instruction — <em>"a high band on land nothing wants to build on grows nothing, and that
/// is information rather than a bug"</em> — and it is <b>capacity rather than quality</b>: a
/// high-density slum and a high-density tower are the same band.
/// </para>
/// <para>
/// <b>It is a permission set over kinds, and that is the ADR's own mechanism rather than a second
/// one.</b> <c>adr/0025</c> is explicit, in a pointer it added because the sentence had twice been
/// recorded as absent: <em>"a band expresses itself as which kinds a Lot permits (<c>adr/0055</c>),
/// and a kind declares its occupancy — so how many Occupants a Lot may carry is discharged through
/// the permission set rather than by a second mechanism."</em> So this carries the same sixteen bits
/// <see cref="Entities.LotTable.Zone"/> carries, meaning the same thing.
/// </para>
/// <para>
/// 🔴 <b>THE ZONE AND THE BAND ARE INTERSECTED AND NEVER UNIONED</b>, which is the whole of *cap*.
/// A Zone says what <em>uses</em> are allowed here; a band says at what <em>intensity</em>. Taking the
/// union would let a band <em>grant</em> a permission the player never painted, which is a floor
/// wearing a ceiling's name.
/// </para>
/// <para>
/// <b>A band's identity is its position in the file, counted from 1</b>, which is the convention every
/// <c>[[building]]</c> kind already follows. <b>Zero means <em>no band</em></b> — the state of every
/// block in every world written before bands existed — and a world with no <c>[[band]]</c> at all
/// behaves exactly as it did, which is what keeps this from being a change to twelve shipped
/// Rulesets.
/// </para>
/// <para>
/// ⚠ <b>DECLARATION ORDER IS INTENSITY ORDER, lowest first</b>, and that is authored rather than
/// derived — nothing in the file states a density. It is what the generator reads to lay bands out,
/// and reordering a file's <c>[[band]]</c> tables is therefore a change to the city rather than a
/// tidy-up. ⚠ <b>Nothing checks it</b>, because <em>intensity</em> is not a quantity this type
/// carries; a band admitting more occupants than the one below it is a property of the kinds it
/// names, and the loader cannot see an ordering the author did not state.
/// </para>
/// </remarks>
public readonly record struct BandDefinition
{
    /// <summary>Which kinds this band admits — <b>one bit per kind</b>, as a Zone is.</summary>
    public ushort Admits { get; init; }
}
