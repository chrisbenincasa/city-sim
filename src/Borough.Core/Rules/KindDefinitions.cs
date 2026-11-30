namespace Borough.Core.Rules;

using Borough.Core.Arithmetic;
using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Space;
using Borough.Core.Tables;

/// <summary>One Building kind: the Bins it is given, the Rules it runs, and when it falls down.</summary>
public readonly record struct KindDefinition(
    int BinFirst, int BinCount, int RuleFirst, int RuleCount)
{
    /// <summary>
    /// How many TICKS a Rule of this kind may starve continuously before the premises are condemned
    /// and the Building is abandoned. Zero means it never is.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>A DURATION, AND IT WAS A COUNT OF MISSED FIRINGS UNTIL MILESTONE 17.</b>
    /// <c>adr/0053</c> chose the firing count so that a Ruleset retuning every <c>rate</c> would not
    /// silently retune every Building's lifespan. That reasoning is sound and it solved the wrong
    /// half: it protects the number from a cadence edit and leaves the <em>designer</em> unable to
    /// see what the number means. <c>condemn_after = 4</c> against <c>upkeep</c>'s rate of 16 is 64
    /// Ticks — <b>45 in-world minutes</b> — and it stood in all eighteen shipped Rulesets without
    /// one author ever writing a different value, because nothing on the page said it was
    /// three quarters of an hour.
    /// </para>
    /// <para>
    /// ⚠ <b>THE RULESET AUTHORS DAYS AND THIS FIELD HOLDS TICKS.</b> The designer-facing key is
    /// <c>condemn_after_days</c> and <c>RulesetLoader</c> multiplies it up, which is
    /// <c>adr/0048</c>'s division doing exactly what it is for — <i>the parse site is where a
    /// Ruleset is validated, and only integers cross into the core</i>. A Day is the coarsest unit
    /// that makes the mistake above unwritable on the page: the shortest decline a Ruleset can
    /// author is 2,048 Ticks, and 45 minutes is not expressible at all. <b>A fixture built in code
    /// may still hold any Tick count</b>, and most of them do, because a test that had to run a
    /// whole in-world Day to watch one Building fall down would be a four-minute assertion.
    /// </para>
    /// <para>
    /// <b>The PREMISES only</b> (<c>adr/0141</c>). This threshold judges the Rules the premises own —
    /// <c>upkeep</c> and its kin — and the tenants are judged separately against
    /// <see cref="TenancyEndsAfterTicks"/>. ⚠ <b>ONE key drove both verdicts until milestone 17</b>,
    /// so stripping decline from a world also stopped every tenancy in it from ever ending, which is
    /// how <c>rulesets/evicted.toml</c> — the one file whose whole purpose is a tenancy that ends —
    /// silently stopped demonstrating it.
    /// </para>
    /// <para>
    /// <b>On the kind rather than on the Zone Rule</b> (<c>adr/0055</c>, and task 3 of
    /// <c>plans/0014</c>). Any Zone Rule may sample any Lot, so a threshold declared per Zone Rule
    /// would make a Building's mortality depend on which Rule happened to look at it — where pressure
    /// is a property of the Building and of nothing else.
    /// </para>
    /// <para>
    /// <b>An init property rather than a positional parameter, and zero meaning immortal.</b>
    /// Decline is content a Ruleset opts into: a kind that falls down is a stronger claim than one
    /// that does not, and the default is the behaviour of every Ruleset written before this existed.
    /// The failure it could hide — a Zone Rule that condemns nothing because nobody wrote a threshold
    /// — is a Ruleset that loads clean and does nothing, which is the refusal class task 3
    /// established; it is left unrefused because a growth-only Ruleset is coherent and would be
    /// refused with it.
    /// </para>
    /// <para>
    /// <b>Hash-bearing and UNRATIFIED</b>, held in <c>plans/0002</c> §D1.
    /// </para>
    /// </remarks>
    public int CondemnAfterTicks { get; init; }

    /// <summary>
    /// How many TICKS a tenant's own Rule may starve continuously before the tenancy ends and the
    /// Occupant is unplaced. Zero means a tenancy of this kind never ends.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The tenant half of <c>adr/0141</c>'s split, and it is a separate number because it is a
    /// separate question.</b> The ADR split the <em>verdict</em> — a tenant's Failure Pressure ends
    /// the tenancy, the premises' condemns the Building — and stopped at the threshold, leaving
    /// <see cref="CondemnAfterTicks"/> answering both. ⚠ <b>That is not a tidiness defect</b>: it
    /// means a world cannot demonstrate a failing tenant without also demolishing its housing stock,
    /// and it cannot demonstrate decline without also evicting every tenant, so the two mechanisms
    /// could never be shown or tested apart.
    /// </para>
    /// <para>
    /// <b>On the PREMISES kind, and that is deliberate rather than convenient.</b> The obvious home
    /// is the tenant's own kind — but a Household has no kind byte at all (<c>adr/0141</c> found the
    /// same thing about Bin capacity and reached the same answer), and a Business does. A threshold
    /// that existed for one kind of tenant and not the other would be unaskable in
    /// <c>ZoneRuleEngine.Condemn</c>'s occupant walk, which does not know which it is holding.
    /// <b>So it is a property of the lease rather than of the tenant</b>, which is
    /// <c>adr/0141</c>'s own <i>the premises own the capacity</i> reaching the one thing left
    /// unassigned.
    /// </para>
    /// <para>
    /// <b>Authored as <c>tenancy_ends_after_days</c> and held in Ticks</b>, for
    /// <see cref="CondemnAfterTicks"/>'s reason, and hash-bearing and
    /// <b>UNRATIFIED</b>, held in <c>plans/0002</c> §D1.
    /// </para>
    /// </remarks>
    public int TenancyEndsAfterTicks { get; init; }

    /// <summary>
    /// How many TICKS the premises may starve continuously before the Building sheds one Occupant.
    /// Zero means it sheds none, and it must be shorter than <see cref="CondemnAfterTicks"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b><c>CONTEXT.md</c> → Failure Pressure's FIRST threshold, and it is the one that makes
    /// decline reversible by the city.</b> <i>"Past a threshold it loses occupancy and quality; past a
    /// further one it is abandoned."</i> The further one is <see cref="CondemnAfterTicks"/> and has
    /// existed since slice 10; this is the rung below it. ⚠ <b>Quality is deliberately not here</b> —
    /// it has no column, no term and no definition, so inventing one would put a hash-bearing number
    /// under a word no ADR defines (<c>plans/0045</c> decision 2).
    /// </para>
    /// <para>
    /// <b>What it buys is a NEGATIVE FEEDBACK LOOP, which is the only one in the build.</b> A premises
    /// Rule's demand scales with occupancy — <c>upkeep</c>'s <c>apply</c> is
    /// <c>{ derived = "occupancy" }</c> — so shedding an Occupant <em>lowers the demand that caused
    /// the shedding</em>. A Building that would have been abandoned instead thins out until it can
    /// cope, and at zero Occupants a derived Rule bands to <c>(0,0)</c> and fires with zero
    /// applications, which clears <c>StarvedSince</c> outright. ***So the correction terminates, and
    /// it terminates at a Building placement can refill rather than at a ruin.***
    /// </para>
    /// <para>
    /// 🔴 <b>THE PACING IS STATELESS AND THAT IS THE DESIGN, not a saving.</b> The target occupancy is
    /// <c>declared − elapsed / this</c>, so one Occupant goes at each multiple of the threshold and the
    /// count is a pure function of how long the premises have been failing. **The obvious spelling —
    /// shed one and reset the clock — was refused**: it also resets progress toward
    /// <see cref="CondemnAfterTicks"/>, so a kind stating both would shed for ever and never be
    /// condemned, and the second threshold would become dead code in every world that used the first.
    /// ⚠ <b>A column recording the last shed was refused as state pointed at by nothing</b> — it
    /// would be live state pointed at by nothing, where the same fact is already derivable from
    /// <c>StarvedSince</c>.
    /// </para>
    /// <para>
    /// <b>Shorter than <see cref="CondemnAfterTicks"/>, and the loader enforces it</b>
    /// (<c>adr/0048</c>): a first threshold at or past the second never fires, because the premises
    /// verdict is taken first and abandonment empties the Building. ***A key that can be authored into
    /// inertness is a key that will be***, which is <c>adr/0130</c>'s reason for refusing a stated
    /// zero arriving as a relation between two numbers rather than a range on one.
    /// </para>
    /// <para>
    /// <b>Authored as <c>sheds_occupant_after_days</c> and held in Ticks</b>, for
    /// <see cref="CondemnAfterTicks"/>'s reason, and hash-bearing and <b>UNRATIFIED</b>, held in
    /// <c>plans/0002</c> §D1.
    /// </para>
    /// </remarks>
    public int ShedsOccupantAfterTicks { get; init; }

    /// <summary>
    /// How many Days an abandoned Building of this kind stands before it collapses and its Lot
    /// returns to vacant.
    /// </summary>
    /// <remarks>
    /// <b>The sink for abandoned stock, and it is REQUIRED of any kind that can be abandoned and
    /// refused of any kind that cannot</b> — exactly <c>adr/0130</c>'s disposition for
    /// <c>gives_up_after_days</c>, and for the same reason: <i>a Pool with an inflow and no sink is
    /// <c>adr/0006</c></i>. A kind with a <see cref="CondemnAfterTicks"/> collects shells, so a kind with
    /// one and no collapse duration is an unbounded collection a Ruleset can author, and the loader
    /// refuses it rather than letting a city discover it at Tick 100,000.
    /// <para>
    /// 🔴 <b>MEASURED, not reasoned.</b> Milestone 17 task 1 made abandonment leave the shell
    /// standing with no sink at all, and the result was not a slow leak — <b>the city converts
    /// entirely to shells</b>: zero jobs, a land value field peaking at zero, and a divide-by-zero in
    /// the placement pass, across 19 tests in eight subsystems. ***A player-only sink cannot satisfy
    /// a Definition of done that requires a steady state at 100,000 Ticks with no player present.***
    /// </para>
    /// <para>
    /// <b>A duration in Days rather than a count of sweeps</b> (<c>adr/0059</c>, <c>adr/0130</c>):
    /// authoring the count would make the felt quantity move whenever a cadence was retuned. It is on
    /// the <em>kind</em> for <see cref="CondemnAfterTicks"/>'s reason — a concrete tower and a timber shed
    /// do not stand the same length of time — and it is <b>hash-bearing and UNRATIFIED</b>, held in
    /// <c>plans/0002</c> §D1.
    /// </para>
    /// </remarks>
    public int CollapsesAfterDays { get; init; }

    /// <summary>
    /// How many Ticks a Building of this kind may house <b>nobody</b> before the city abandons it.
    /// Zero means it stands empty for ever.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The stock's demand-side sink, and it is not a lifespan.</b>
    /// <see cref="CondemnAfterTicks"/> reads Failure Pressure, so a kind stating it declines whether
    /// anybody wants it or not; this reads occupancy, so only <em>surplus</em> stock dies. It is the
    /// mirror of <c>adr/0069</c>'s build predicate — a developer builds while the Unplaced Pool is
    /// non-empty, and gives up on a Building the Pool never came for — and it is what <c>02 §5.5</c>
    /// calls redevelopment's floor, <i>the case where nobody wants the land</i>.
    /// </para>
    /// <para>
    /// 🔴 <b>The world it was built for is <c>rulesets/aged.toml</c>, where the finding was not a
    /// leak.</b> A demographic city loses two thirds of its Households over 400 Days and keeps every
    /// one of its houses: <c>adr/0006</c> is green throughout, because the stock is bounded by peak
    /// demand and converges. ***What is unbounded is the RATIO whose denominator is free to fall*** —
    /// <c>posts per Citizen</c>, which is what <c>[[building]] jobs</c> was derived against. A
    /// monotone numerator over a falling denominator trends nowhere a collection check is looking.
    /// </para>
    /// <para>
    /// <b>It ABANDONS rather than demolishing, and that is <c>adr/0091</c> untouched.</b> Clearing
    /// land is bought rather than taken; nothing here razes anything. The Building becomes a shell on
    /// its Lot exactly as a condemned one does, and <see cref="CollapsesAfterDays"/> is the sink under
    /// both — which is why the loader requires that key alongside this one.
    /// </para>
    /// <para>
    /// ⚠ <b>It counts Households and not tenants</b> — see
    /// <see cref="Entities.BuildingTable.EmptySince"/>, which carries the reason and the trap.
    /// </para>
    /// <para>
    /// <b>Ticks here and Days in the file</b>, on <see cref="CondemnAfterTicks"/>'s precedent, and
    /// hash-bearing and <b>PROVISIONAL</b> — chosen by taste under <c>plans/0045</c> standing order 4,
    /// naming no ratifier.
    /// </para>
    /// </remarks>
    public int AbandonedWhenEmptyAfterTicks { get; init; }

    /// <summary>
    /// How long a Building of this kind may stand cut off from every Outside Connection before the
    /// city abandons it, in Ticks. Zero means never (<c>adr/0177</c>).
    /// </summary>
    /// <remarks>
    /// Authored in Days as <c>abandoned_after_cut_off_days</c>. Hash-bearing and provisional.
    /// </remarks>
    public int AbandonedAfterCutOffTicks { get; init; }

    /// <summary>
    /// Whether a <b>Household</b> may take a tenancy in a Building of this kind.
    /// <b>Whether, never how many.</b>
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>THIS REPLACED <c>occupants</c>, AND THE TWO ARE NOT THE SAME QUESTION ASKED DIFFERENTLY.</b>
    /// A count on the kind made every dwelling in the world hold the same number whatever ground it
    /// stood on; how many a Building holds is <b>derived</b> now, from its floor area over
    /// <c>[capacity] floor_tiles_per_occupant</c> (<c>plans/0053</c> step 3). ***The kind says what
    /// it does and the ground says how much of it.*** <c>adr/0068</c> carries a banner saying which
    /// half of its title went.
    /// </para>
    /// <para>
    /// <b><c>false</c> and an absent key are the same city, which is what a truth key buys.</b> A
    /// factory houses nobody and wants no ceremony for it. ⚠ <b>The failure this could hide is a
    /// dwelling kind whose author forgot the line, and it surfaces immediately and loudly</b>:
    /// nobody can move in and the Unplaced Pool stops draining — the opposite of the silent
    /// narrowing <c>02 §4.3</c>'s <c>apply</c> defect was.
    /// </para>
    /// <para>
    /// <b>A kind the Ruleset does not declare at all is a different thing from one declaring
    /// <c>false</c></b> — see <see cref="Entities.World.TryDeclaredOccupancy"/>. Dereliction must not
    /// evict, so a derelict kind keeps the Occupants it has and admits nobody new, where a kind
    /// stating <c>houses = false</c> has a real ceiling of zero.
    /// </para>
    /// <para>
    /// 🔴 <b>THIS WAS <c>tenanted</c>, AND IT MEANT BOTH KINDS OF TENANT AT ONCE.</b>
    /// <c>plans/0054</c> F1: <c>adr/0147</c> gives a Building one ceiling that a Household and a
    /// Business compete for, which is right — a shop on the ground floor takes a flat's worth of
    /// premises — but the <em>permission</em> was one boolean, so ***a kind that wanted a trade had
    /// to declare itself housing, and then families moved into the warehouse.*** An office, a
    /// supermarket and a depot were all unwritable. The ceiling is unchanged and undivided; what
    /// split is who may claim from it. See <see cref="Premises"/>.
    /// </para>
    /// </remarks>
    public bool Houses { get; init; }

    /// <summary>
    /// Whether a <b>Business</b> may take a tenancy in a Building of this kind.
    /// <b>Whether, never how many.</b>
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b><see cref="Houses"/>' other half, over the same ceiling</b> (<c>adr/0147</c>). A kind
    /// declaring both is mixed use — the flats above the shop — and one declaring neither is a
    /// Building nobody occupies, which a warehouse and a monument both are. ***The two are
    /// permissions and not capacities***: neither adds a tenancy, and a Building's tenancies are its
    /// floor area over <c>[capacity] floor_tiles_per_occupant</c> whichever of them is set.
    /// </para>
    /// <para>
    /// <b>It governs BOTH ways a trade arrives.</b> <see cref="Business"/> instantiates one at
    /// construction (<c>adr/0148</c>) and <c>PlacementEngine</c> premises one out of the unpremised
    /// pool (<c>adr/0147</c>), and a kind that admits neither admits both of nothing. ⚠ <b>A kind
    /// declaring <see cref="Business"/> and not this is REFUSED at load</b> rather than defaulted
    /// true: the trade would arrive with nowhere to sit, and a key that turned itself on could not
    /// be told from one the author meant.
    /// </para>
    /// <para>
    /// ⚠ <b>The word is the vocabulary's</b> — <c>CONTEXT.md</c> → Premises, where a Household is
    /// <em>housed</em> and a Business is <em>premised</em>, and <c>World.Premise</c> is already the
    /// method that does it. ***Two verbs the design already had, arriving as the two keys it was
    /// missing.***
    /// </para>
    /// </remarks>
    public bool Premises { get; init; }

    /// <summary>
    /// The Business kind a Building of this kind comes with, or <c>0</c> for none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b><c>adr/0148</c>: a premises kind may declare its trade, and construction instantiates it.</b>
    /// A Zone Rule raising a Building of this kind creates a <see cref="Entities.Business"/> of this
    /// trade, already premised, taking one of the Building's tenancies — <see cref="Premises"/> must
    /// admit it, and there are as many as its floor area divides into. ***It is drawn from no
    /// pool***, which is why this does not reach
    /// <c>adr/0069</c>'s <em>construction houses nobody</em>: nothing is taken out of the Unplaced Pool
    /// and nothing out of the unpremised one, so no demand signal is drained.
    /// </para>
    /// <para>
    /// <b>It is IDENTITY rather than tuning, and <see cref="RulesetShape"/> compares it</b> — alone
    /// among this type's members. Repointing a kind at a different trade on reload would leave every
    /// standing Building of it holding a shop of the wrong trade, which is the Bins-and-Rules case
    /// exactly (<c>02 §4.3</c>), so a reload that moves it is refused rather than migrated.
    /// </para>
    /// <para>
    /// ⚠ <b>The Business it makes carries no flag.</b> A kind-declared trade and a founded one differ
    /// in how they arrive and in nothing afterwards — condemn its premises and it lands in the
    /// unpremised pool with <c>adr/0144</c>'s empty balance like any other. <b>It has no founder</b>,
    /// because <c>adr/0146</c> governs founding and nobody founded this.
    /// </para>
    /// </remarks>
    public byte Business { get; init; }

    /// <summary>
    /// Whether a Building of this kind parks Vehicles at all. <b>Whether, and never how many.</b>
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b><see cref="Houses"/>' shape on the second axis</b> (<c>plans/0053</c>): capacity is
    /// geometry and behaviour is content, so the count divides floor area — <c>[capacity]
    /// floor_tiles_per_parking_space</c> — and what a kind knows, which no arithmetic could derive,
    /// is whether it carries parking at all.
    /// </para>
    /// <para>
    /// 🔴 <b>This key exists because a city-wide rate alone could not express <c>adr/0009</c>'s own
    /// second player-tool row</b> — <em>a detached house carries a driveway, a tower may not</em>.
    /// A rate with no predicate beside it gives every Building parking in proportion to its floor,
    /// which makes the tower the biggest provider in the city and says the reverse of what that ADR
    /// wants sayable. ***A parking minimum is a property of the city; an exemption from it is a
    /// property of the kind.***
    /// </para>
    /// </remarks>
    public bool Parked { get; init; }


    /// <summary>
    /// What one floor Tile of a Building of this kind costs a tenant per Day —
    /// <c>rent_per_floor_tile</c>. <see cref="Money.Zero"/> means the kind is free to occupy.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A rate and not a price</b> (<c>plans/money-circulation.md</c> L7). A tenancy's rent is this
    /// times the floor it occupies, times one plus the land value at its Lot, which
    /// <c>World.TenancyRent</c> computes and every reader goes through. So one kind charges a large
    /// Unit more than a small one and central ground more than peripheral, from one authored number.
    /// </para>
    /// <para>
    /// <b>A Business occupies its Unit's floor; a Household occupies an equal share of the Building's,
    /// over the tenancy count the kind declares.</b> Both tenancies of the same floor on the same
    /// ground pay the same.
    /// </para>
    /// <para>
    /// <b>It is both a filter and a score, and the two are different questions.</b>
    /// <c>PlacementEngine</c> skips a dwelling whose rent exceeds the seeker's balance — <c>02 §5.2</c>
    /// step 2b's <em>affordable?</em> — and <see cref="HousingUtility.Worth"/> weighs what is left
    /// against centrality, which is <c>02 §5.4</c>'s soft trade-off.
    /// </para>
    /// <para>
    /// <b>Nothing charges it.</b> Placement is the moment a Household chooses; the recurring charge is
    /// slice 4's mechanism and no money moves for rent today.
    /// </para>
    /// <para>
    /// 🔴 <b>PROVISIONAL wherever it is authored</b> — <c>plans/0045</c> standing order 4 suspends
    /// <c>adr/0052</c>.
    /// </para>
    /// </remarks>
    public Money RentPerFloorTile { get; init; }

    /// <summary>
    /// What the treasury pays to place a Building of this kind by hand — <c>placement_cost</c>.
    /// <see cref="Money.Zero"/> means the placement is free.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The city's first expenditure on an act of its own</b> (<c>plans/0070</c> row 32).
    /// <c>Simulation.ApplyService</c> charges it and refuses the click where the treasury cannot pay
    /// it in full, so a placement is a fiscal decision rather than a free one.
    /// </para>
    /// <para>
    /// ⚠ <b>The money leaves the supply and reaches nobody.</b> <c>adr/0035</c> §2 makes construction
    /// money a purchase of Materials, and imported Materials leave through the gate — no import path
    /// exists, so the withdrawal is paired with a <c>MoneySupplyTable.Issued</c> write-down in
    /// <c>World.SpendOnPlacement</c> and <see cref="Invariants.Invariant.MoneyIsConserved"/> stays an
    /// exact equality. It is counted as expenditure by <c>MoneyFlowCounter.Placement</c>, which is
    /// what keeps the treasury's balance the sum of its own flow columns.
    /// </para>
    /// <para>
    /// <b>Absent means free</b>, which is what every kind meant before the key existed — so a file
    /// that states nothing places what it always placed.
    /// </para>
    /// <para>
    /// 🔴 <b>PROVISIONAL wherever it is authored</b> — <c>plans/0045</c> standing order 4 suspends
    /// <c>adr/0052</c>.
    /// </para>
    /// </remarks>
    public Money PlacementCost { get; init; }

    /// <summary>
    /// How many Households a Building of this kind admits from the Outside per Day. Zero means this
    /// kind is not an Outside Connection at all.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Its presence is what declares the kind a gate</b> (<c>adr/0088</c>, milestone 11 task 1).
    /// There is no <c>outside_connection = true</c> beside it, and that is a decision rather than a
    /// saving: a boolean and a ceiling would be two spellings of one fact, and the pair could
    /// disagree — a gate declaring no throughput, or a throughput on a kind that is not a gate. The
    /// loader refuses a stated zero, so <b>every kind carrying this number is a gate and every gate
    /// carries a usable one</b>, exactly as <c>adr/0101</c>'s Shift band is made meaningful by being
    /// refused in both directions rather than by a third field saying whether it was stated.
    /// </para>
    /// <para>
    /// ⚠ <b>The name carries the unit because an unnamed unit is what cost this milestone a
    /// decision.</b> <c>adr/0088</c> makes an Outside Connection's throughput
    /// <c>min(declared ceiling, the Access Point's Segment capacity)</c> and calls which of the two
    /// binds *"the whole readout"* — and that second operand,
    /// <see cref="Space.RoadSegmentTable.CapacityPerDay"/>, is **whole Vehicles per Day**. That
    /// record was written about <b>Goods</b>. Milestone 11 moves <b>people</b>, and under
    /// <c>adr/0098</c> whether an arriving Household is a Vehicle at all is a property of the Ruleset
    /// in force — <c>minimal.toml</c> declares no <c>[households]</c>, so nobody drives and the
    /// Segment term bounds nothing. ***The two numbers were never in the same unit and nothing said
    /// so, because the formula was written down and the denominators were not.***
    /// <c>plans/0035</c> decision 9 moved the <c>min()</c> to milestone <b>12</b> with freight, and
    /// this key was named <c>arrivals_per_day</c> so the next reader cannot repeat it —
    /// <c>CLAUDE.md</c>'s <i>name a number after what it measures</i>.
    /// </para>
    /// <para>
    /// <b>Per Day rather than per Tick.</b> A Day is <c>CONTEXT.md</c>'s only time unit above the
    /// Tick, it is what <see cref="Space.RoadSegmentTable.CapacityPerDay"/> already uses for the
    /// quantity this one will one day be <c>min()</c>ed against, and it is the unit a designer means
    /// — *this port takes a hundred families a day* is a sentence somebody has a reason for, where a
    /// per-Tick rate is a sentence nobody does.
    /// </para>
    /// <para>
    /// <b>It bounds arrivals and nothing else</b>, which is what makes it ratifiable at 11 at all
    /// (<c>plans/0035</c> decision 6). Departures leave through a gate too and are not metered by it:
    /// the ceiling is <c>CONTEXT.md</c> → Outside Connection's *"infrastructure the player built"*,
    /// and a city does not build capacity to make people leave.
    /// </para>
    /// </remarks>
    public int ArrivalsPerDay { get; init; }

    /// <summary>
    /// Which Need a Building of this kind is attended for; <b><see cref="Need.None"/> means it is
    /// not a service Building</b>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b><see cref="ArrivalsPerDay"/>'s shape exactly, and taken deliberately rather than by
    /// analogy.</b> A gate is a <c>[[building]]</c> kind that states one extra key, and stating it is
    /// what makes the kind a gate — there is no separate <c>[[gate]]</c> table and no
    /// <c>is_gate = true</c> to disagree with the key. A school is the same: <c>serves</c> is both the
    /// declaration and the content, so a kind cannot be a service and decline to say what for.
    /// </para>
    /// <para>
    /// 🔴 <b>ONLY <c>adr/0032</c>'s ATTENDED services live here, and the other two modes are not
    /// missing.</b> That record sorts services by <em>who moves</em>: Attended (the Household
    /// travels — education, health, recreation), Dispatched (the Service travels — fire, police) and
    /// Networked (nobody moves — power, water, sewage). ***Only the Attended mode is a Need at all***
    /// — a Dispatched service is answered by <c>adr/0030</c>'s dispatch Trip and a Networked one by
    /// flow over the District graph, and neither is a scalar a Household carries. A key here naming
    /// <c>fire</c> would be filing a Service under the wrong mode, so
    /// <c>RulesetLoader</c> refuses it by name.
    /// </para>
    /// <para>
    /// ⚠ <b>There is no catchment key, and its absence is the decision.</b> <c>01 §2</c> describes
    /// this verb as <em>"place a Building with a catchment"</em> and <c>adr/0032</c> demoted the
    /// catchment from <b>mechanism</b> to <b>overlay</b>: coverage is composed from the same
    /// reachability the Trips use, so it is <em>derived</em> and authoring it would be authoring an
    /// answer the Road Graph already has. The single case that decided it is worth keeping in view —
    /// ***a school across an uncrossable Arterial is 200 m away and unreachable***, which a distance
    /// field calls excellent and a Trip calls impossible.
    /// </para>
    /// <para>
    /// ⚠ <b>A service kind is still an ordinary Building in every other respect.</b> It stands on a
    /// Lot, seals its footprint, may declare <see cref="Houses"/> or <see cref="Premises"/>, and can
    /// be condemned. What <c>adr/0026</c> adds and this build does not have is that its staffing is
    /// <em>demand-determined by catchment</em> — ***you cannot fix unemployment by hiring everyone as
    /// a teacher, because the number of teachers is set by the number of children*** — and that is
    /// <c>adr/0070</c> <em>unbuilt</em>: a school here employs whatever its floor area divides into,
    /// like any other kind.
    /// </para>
    /// </remarks>
    public Need Serves { get; init; }
    public WeeklyHours CareHours { get; init; }
    public int BedPercent { get; init; }

    /// <summary>
    /// Which school level a <see cref="Serves"/> <c>education</c> kind teaches — <b>1 primary,
    /// 2 secondary, 3 university</b>. Zero on every other kind.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Primary is a gate rather than a producer</b> (<c>CONTEXT.md</c> → <i>Schooling</i>). Tier 1
    /// is the floor already, so attending a primary school raises nobody; what it does is admit
    /// secondary attendance to the count at all. A childhood spent entirely in secondary schools with
    /// no primary behind it scores zero.
    /// </para>
    /// <para>
    /// ⚠ <b>Levels 1 and 2 are attended by a child and level 3 is not.</b> A university is entered by
    /// a Young Household In Education, which is a state rather than a Life Stage, so no
    /// <see cref="LifeStageDefinition.SchoolLevel"/> ever names 3 and the child attendance pass never
    /// gathers one.
    /// </para>
    /// </remarks>
    public byte SchoolLevel { get; init; }

    /// <summary>Whether this kind is a university — the only route to Skill Tier 3.</summary>
    public bool IsUniversity =>
        Serves == Need.Education && SchoolLevel == SchoolingRuleset.University;

    /// <summary>Whether a Building of this kind is attended for some Need.</summary>
    public bool IsService => Serves != Need.None;
}

/// <summary>
/// What a <c>[[business]]</c> trade declares: how many Citizens it employs, and the band its Shifts
/// start in.
/// </summary>
/// <remarks>
/// <para>
/// <b>The second kind namespace grows a definition</b> (<c>adr/0141</c>, milestone 27 task 7). Task 6
/// shipped <c>[[business]]</c> as names only, because a trade that declares nothing but its name buys
/// <em>identity</em> — a Business row can name its trade and keep that name across a reload — and a
/// read pass with no keys to read would be a walk over nothing. This is what it reads once there are
/// keys.
/// </para>
/// <para>
/// ⚠ <b>Two of <c>adr/0141</c>'s three, and the third is not this milestone's.</b> That ADR's
/// <em>Declares</em> row gives the trade <c>jobs</c>, shift hours <em>and the wage</em>. The wage
/// arrives with <c>adr/0026</c> at milestone 15 — <c>docs/06</c> places it there and
/// <see cref="Readouts"/> says the same — so there is no wage key here and a Ruleset stating one is
/// refused as unknown. <b>A doc comment in <c>RulesetShape</c> claimed all three arrived together and
/// was wrong about one</b> (<c>plans/0012</c>, Cause 4).
/// </para>
/// <para>
/// <b>Every member is <em>tuning</em>, which is why no shape check compares them.</b>
/// <see cref="RulesetShape"/> compares a Building kind's identity, its Bins and its Rules and
/// <b>does not compare a Building kind's occupancy or parking</b> — a ceiling is read at a write site and
/// pointed at by no live state, so lowering it reaches every Building already standing and dismisses
/// the overflow (<c>adr/0068</c>, <c>adr/0064</c>). ***The same is true here member for member***, so
/// a reload that retunes a trade needs no migration and produces no
/// <see cref="RulesetChange"/>. ⚠ <b>Hash-bearing all the same</b>: retuning moves the standing city.
/// </para>
/// <para>
/// ⚠ <b>This is where employment lives now, and the Building kind states none of it.</b> A Workplace
/// is a <see cref="Entities.Business"/> handle as of milestone 27 task 7, and
/// <c>[[building]] jobs</c> with its Shift band is <b>refused at load</b> rather than ignored
/// (<c>adr/0148</c>). ***A Building employs nobody; the trade tenanting it does.***
/// </para>
/// </remarks>
public readonly record struct BusinessKindDefinition
{
    public int WorkDays { get; init; }
    public WeeklyHours ShopHours { get; init; }

    /// <summary>
    /// The earliest in-world hour a job of this trade starts at. Paired with
    /// <see cref="ShiftStartLatestHour"/>.
    /// </summary>
    /// <remarks>
    /// <b><c>adr/0101</c>'s Shift band, on the trade rather than the premises</b>, which is that ADR's
    /// own word arriving where it pointed: a Shift start hour belongs to the <em>Workplace</em>, and a
    /// Workplace is where you are employed. ⚠ <b>A trade with no hours is half a mechanism</b>, and the
    /// defaulted <c>0</c> is refused rather than defaulted because <b>midnight is a real answer</b>
    /// and would be a placeholder that could not announce itself.
    /// </remarks>
    public int ShiftStartEarliestHour { get; init; }

    /// <summary>
    /// The latest in-world hour a job of this trade starts at. Equal bounds mean a trade whose Shifts
    /// all start together.
    /// </summary>
    public int ShiftStartLatestHour { get; init; }

    /// <summary>
    /// What one job of this trade pays a Citizen for one Day worked, in the smallest money unit.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The third of <c>adr/0141</c>'s three, and the corpus said it would arrive at milestone 15.</b>
    /// It arrives here instead, under <c>plans/0045</c>'s amnesty, because the money loop had exactly
    /// one direction: a Household could be taxed and a Business could be levied, and nothing anywhere
    /// paid anybody. ⚠ <b>PROVISIONAL</b> — chosen by taste rather than ratified, with no <c>§D</c>
    /// row and no ratifier, which is what the amnesty suspends <c>adr/0052</c> in order to allow.
    /// </para>
    /// <para>
    /// 🔴 <b>A DAILY RATE AND NOT WHAT LANDS ON PAYDAY, and the distinction is the whole reason
    /// <see cref="PayPeriodDays"/> is worth having.</b> Payday moves this multiplied by the Days
    /// actually worked, so moving a trade from daily to weekly pay changes <em>when</em> its workers
    /// are paid and never <em>how much</em> — the rhythm becomes a variable you can turn on its own.
    /// ***Declaring the lump instead would make every daily-against-weekly comparison a comparison of
    /// two different incomes***, and no reading off it could be attributed to the period.
    /// </para>
    /// <para>
    /// ⚠ <b>Optional, and zero means a trade that pays nothing</b> rather than a trade that has
    /// forgotten to say. That is the honest default for the nine shipped files that predate wages: a
    /// world whose trades all pay zero behaves exactly as it did before this key existed.
    /// </para>
    /// </remarks>
    public int WagePerDay { get; init; }

    /// <summary>
    /// How many Days pass between paydays for this trade. <c>1</c> is paid daily.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A property of the trade, the way its Shift band is</b> — a grocer may pay weekly while a
    /// shop pays daily, and that is the sort of difference a second kind table exists to express
    /// (<c>adr/0141</c>). Nothing about it is global, and it introduces no new unit of time:
    /// <c>7</c> is a week because seven Days is a week, and <c>CONTEXT.md</c> needs no new noun.
    /// </para>
    /// <para>
    /// ⚠ <b>Paydays are STAGGERED across Businesses and the offset is derived, not stored.</b> Every
    /// weekly trade paying on the same Day would put the city's whole payroll on one Tick — a cost
    /// spike, and a city where nobody is ever paid on a Tuesday. The offset is
    /// <c>hash(world_seed, business id, <see cref="Determinism.PurposeTag.WagePayday"/>)</c> taken
    /// against this, so it needs no column, survives a reload for free, and is stable for the life of
    /// the Business because a row id is monotonic and never reused.
    /// </para>
    /// <para>
    /// ⚠ <b>Refused at zero and refused negative.</b> A period of zero is a division by it, and a
    /// negative one is not a sentence anybody meant to write. <b>Required wherever
    /// <see cref="WagePerDay"/> is stated and refused without it</b>, in both directions: a rate with
    /// no period never pays and a period with no rate pays nothing, and each is half a mechanism.
    /// </para>
    /// </remarks>
    public int PayPeriodDays { get; init; }

    /// <summary>
    /// How many Days this trade may stay in arrears before it goes bankrupt. Required on a trade
    /// that pays a wage; <c>0</c> on one that does not.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A trade is in arrears from a payday it fails to meet in full until a payday on which it pays
    /// wages in full. A payday with nobody owed leaves arrears as they were. Unpaid wages are
    /// written off rather than carried, so arrears is a state and not a debt.
    /// </para>
    /// <para>
    /// <b>Days, not paydays.</b> The clock runs on every Day boundary, so the pay period changes how
    /// often solvency is tested but not how long a trade may stay insolvent.
    /// </para>
    /// <para>
    /// <b>Required, so failure is always possible.</b> A Ruleset tunes how long a trade survives in
    /// arrears and cannot switch failure off.
    /// </para>
    /// <para>
    /// 🔴 <b>IT WINDS THE TRADE UP, and it is NOT the unpremising a razed shop gets.</b> A trade between
    /// premises is solvent with nowhere to trade from and waits in the Unpremised Pool under
    /// <c>[placement] gives_up_after_days</c>. A bankrupt trade is gone: its staff are dismissed and
    /// its premises are left standing for somebody else.
    /// </para>
    /// </remarks>
    public int GoesBankruptAfterDaysInArrears { get; init; }

    /// <summary>
    /// How many Days a worker goes paid short, counted in whole pay periods, before leaving the job.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A payday that pays a worker less than they are owed adds the pay period to their run, and a
    /// payday that pays them in full ends it. A worker who leaves becomes unemployed and the ordinary
    /// job search may place them at a trade that pays.
    /// </para>
    /// <para>
    /// A trade that sets it also hires only while its till holds one pay period's wages for its staff
    /// and the new hire (<see cref="Entities.World.HasJob"/>). Without that, each worker who left
    /// would be replaced by one who would also go unpaid.
    /// </para>
    /// <para>
    /// <b>Zero means never</b>, reached by omitting the key, so a Ruleset that says nothing keeps
    /// workers at an employer that cannot pay them until it goes bankrupt.
    /// </para>
    /// </remarks>
    public int QuitsAfterDaysUnpaid { get; init; }

    /// <summary>
    /// How many pay periods of wages a Business keeps in its till before paying the rest to its owner.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The draw runs on a payday that paid every worker in full. The reserve is this many pay periods
    /// of the Day's graded wage bill. The owner is the Household that founded the Business, or, for a
    /// Business with none, a housed Household drawn on its first payday with a surplus (<c>adr/0176</c>).
    /// </para>
    /// <para>
    /// <b>Zero means never</b>, reached by omitting the key.
    /// </para>
    /// </remarks>
    public int PaysOwnerAbovePayPeriods { get; init; }

    /// <summary>
    /// The lowest Skill Tier this trade will hire — <b>a minimum, never a band</b>. Zero means it
    /// hires anybody.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A filter and not a penalty.</b> <c>02 §5.4</c>: <em>hard constraints are filters, soft
    /// trade-offs are utility</em>. A credential is the design's one genuine category boundary
    /// (<c>CONTEXT.md</c> → <i>Skill Tier</i>), so it removes candidates rather than scoring them
    /// down, and <c>EmploymentEngine</c> asks it beside the vacancy question and never after it.
    /// </para>
    /// <para>
    /// ⚠ <b>Over-qualification is not refused, deliberately.</b> A Tier 3 Citizen may take a Tier 1
    /// post. Refusing one would strand people for no mechanism's benefit and would make the wall
    /// two-sided, which is a second wall in a design that permits exactly one.
    /// </para>
    /// </remarks>
    public byte RequiresTier { get; init; }

    /// <summary>
    /// What this trade charges a Household In Education, per Day. Zero on every trade that is not a
    /// private university.
    /// </summary>
    /// <remarks>
    /// <b>The whole difference between a public university and a private one is which scarcity
    /// rations it</b> — a public one by places, floor area over
    /// <c>[capacity] floor_tiles_per_place</c>, and a private one by what a Household can pay. ***The
    /// degree is identical out of both***: letting money buy a better credential would turn a
    /// category back into a quantity, which is the one thing <c>CONTEXT.md</c> → <i>Skill Tier</i>
    /// says the 2 → 3 cut exists to avoid.
    /// </remarks>
    public int TuitionPerDay { get; init; }

    /// <summary>Whether this trade charges for a degree.</summary>
    public bool Charges => TuitionPerDay > 0;

    /// <summary>
    /// What the treasury pays into the balance of a Business of this trade that a Zone Rule opens.
    /// Zero pays nothing.
    /// </summary>
    /// <remarks>
    /// A transfer, so the money supply does not move. A Zone Rule opens no Business the treasury
    /// cannot pay for in full. A founded Business is capitalized by its founder and receives none.
    /// </remarks>
    public Money OpeningGrant { get; init; }
}


/// <summary>
/// One of <c>adr/0011</c>'s Life Stages: a countdown floor, the window it is drawn over, and the
/// stage it exits to.
/// </summary>
/// <remarks>
/// <para>
/// <b>A stage is a duration and a successor, and nothing else yet.</b> <c>adr/0011</c> hangs six
/// preference axes off this table and calls it <em>"the most load-bearing data in the design"</em> —
/// dwelling size, mixed-use tolerance, job-access weighting, school access, rent elasticity,
/// willingness to move. <b>Every one of them is a CONSUMER of a Life Stage rather than part of
/// one</b>, and <c>adr/0027</c> owns the drawing of them. <c>plans/0046</c> builds the clock; the
/// readers arrive after, and adding a field here before its reader exists is the dead-column disease
/// this milestone was opened to cure.
/// </para>
/// <para>
/// <b>The successor is AUTHORED and not derived from declaration order</b>, which is the one shape
/// decision in this type. <c>adr/0011</c>'s chain is not a line: <em>Young</em> exits to
/// <em>Family</em> or to <em>Childless</em> depending on a fertility decision, and <em>Childless</em>
/// and <em>Empty Nest</em> are separate terminals that <em>"behave identically going forward and are
/// deliberately kept separate"</em> because they are different diagnoses. ***An order-derived
/// successor would make the file's line order a mechanism***, and would silently re-route the chain
/// the first time somebody added a stage in the middle.
/// </para>
/// </remarks>
public readonly record struct LifeStageDefinition
{
    /// <summary>
    /// <c>N</c>: the fewest Days a Household spends in this stage. <b>A floor and not a length.</b>
    /// </summary>
    /// <remarks>
    /// <b>In Days, because there is no calendar and <c>CONTEXT.md</c> bans inventing one.</b>
    /// <em>Year</em>, <em>month</em> and <em>season</em> are named in its <i>Terms we deliberately do
    /// not use</i>; the precedent for anything wanting a longer unit is
    /// <see cref="BusinessKindDefinition.PayPeriodDays"/>, which is a week because seven Days is a
    /// week. ⚠ <b>Refused below 1.</b> A stage of zero Days is entered and left on the same Day, so a
    /// chain of them collapses the whole life into one Tick.
    /// </remarks>
    public int DurationDays { get; init; }

    /// <summary>
    /// <c>W</c>: the width of the window the countdown is drawn over, uniform on <c>[N, N+W)</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>This is the load-bearing half and it is easy to read as decoration.</b> Without it every
    /// Household created at Tick 0 leaves this stage on the same Day, and keeps doing so at every
    /// stage for the whole run — so the founding generation stays a single cohort and the city
    /// breathes in lockstep. ***That echo would read as a demographic mechanism and is an artefact of
    /// world creation.*** <c>adr/0011</c>'s amendment adds <c>W</c> for exactly this and calls it
    /// hash-bearing.
    /// </para>
    /// <para>
    /// ⚠ <b>Zero is ALLOWED and means the lockstep world above.</b> It is refused nowhere because a
    /// file demonstrating the echo is a legitimate thing to author — and because a key whose zero is
    /// a real answer must not be defaulted, which is
    /// <see cref="BusinessKindDefinition.ShiftStartEarliestHour"/>'s rule arriving here. <b>Refused
    /// negative</b>, which is a window that runs backwards.
    /// </para>
    /// </remarks>
    public int SpreadDays { get; init; }

    /// <summary>
    /// The stage a Household enters when this one ends; <b>zero means this stage is terminal</b>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Terminal is spelled as an absent key rather than as a self-reference</b>, and the loader
    /// refuses the self-reference outright. A stage naming itself is a Household that transitions for
    /// ever and arrives back where it was — indistinguishable from a typo, and expensive in a way
    /// nothing reports.
    /// </para>
    /// <para>
    /// ⚠ <b>Terminal now means DISSOLVES</b> (<c>plans/0046</c> stage 2), so the last stage in a chain
    /// is where a Household ends rather than where it piles up. A stage table whose chain has no
    /// terminal is a city nothing can leave, which the loader refuses.
    /// </para>
    /// </remarks>
    public byte NextStage { get; init; }

    /// <summary>
    /// The fewest children a Household bears on leaving this stage. <b>Zero is the whole point.</b>
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>A BAND and not a count, because <c>adr/0011</c> refuses a constant here</b> — ***"two
    /// children per Household is exact Citizen replacement… that threshold falls out of conservation
    /// rather than being chosen"***. A fixed count would make Replacement Rate a restatement of the
    /// Ruleset rather than a reading of the city, and the diagnosis the ADR wants to show a player
    /// (<em>"your city averages 1.4 children; replacement is 2.0"</em>) would be arithmetic on a
    /// declared number.
    /// </para>
    /// <para>
    /// ⚠ <b>Zero drawn is a REAL answer and routes to <see cref="ChildlessStage"/></b>, not to
    /// <see cref="NextStage"/>. That is <c>adr/0011</c>'s Young exit exactly: <em>"Zero sends the
    /// Household to Childless; otherwise to Family."</em> It is what makes a childless stage
    /// reachable at all, and until <c>plans/0046</c> stage 3 no shipped world could reach one.
    /// </para>
    /// <para>
    /// ⚠ <b>The draw is UNCONDITIONED and that is <em>undesigned</em> rather than a decision.</b>
    /// <c>adr/0011</c> conditions fertility on housing cost, dwelling size and job security, and the
    /// discrete-choice machinery all three would read does not exist. Under
    /// <c>adr/0070</c> that is not evidence about what fertility should be — it is a mechanism
    /// nobody has built, and the answer is build it. ***Do not read a number out of a run of this as
    /// a statement about affordability.***
    /// </para>
    /// </remarks>
    public int ChildrenMin { get; init; }

    /// <summary>The most children a Household bears on leaving this stage, inclusive.</summary>
    /// <remarks>
    /// <b>Inclusive, unlike <see cref="SpreadDays"/>' half-open window, and the difference is not an
    /// inconsistency.</b> A duration's window is a spread around a floor and reads naturally as
    /// <c>[N, N+W)</c>; a child count is a small enumerated set and an author writing
    /// <c>children_max = 3</c> means three children to be possible. ⚠ <b>Equal to
    /// <see cref="ChildrenMin"/> is allowed and means every Household bears the same number</b> —
    /// the lockstep answer, refused nowhere for <see cref="SpreadDays"/>' reason.
    /// </remarks>
    public int ChildrenMax { get; init; }

    /// <summary>
    /// Where a Household goes when it draws zero children; <b>zero means no stage bears here</b>.
    /// </summary>
    /// <remarks>
    /// <b>Its presence is what makes this stage a bearing stage</b>, so there is no separate
    /// <c>bears = true</c> key to disagree with it — the same shape
    /// <see cref="ChildrenBecome"/> uses one stage along. A stage stating a child band and no
    /// childless successor is refused: it would draw zero and have nowhere to send anybody.
    /// </remarks>
    public byte ChildlessStage { get; init; }

    /// <summary>
    /// The stage this one's children form on leaving it; <b>zero means the children do not leave</b>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b><c>adr/0011</c>'s Mature Family exit</b> — ***"the children become adults and form new Young
    /// Households, entering the Unplaced Pool"*** — and it is <b>authored rather than taken as stage
    /// 1</b>, for the reason <see cref="NextStage"/> is: a successor read off declaration order is a
    /// chain nobody wrote down, and the test that pins it is
    /// <c>The_successor_is_authored_rather_than_taken_from_declaration_order</c>.
    /// </para>
    /// <para>
    /// 🔴 <b>The Citizens are MOVED and never created, which is what makes conservation testable.</b>
    /// <c>adr/0011</c>: ***"Citizen count is conserved across the spawn transition — children become
    /// the adults of the new Households — which makes the invariant testable rather than
    /// asserted."*** The children were born at the bearing stage's exit; this transition rehomes
    /// them.
    /// </para>
    /// <para>
    /// ⚠ <b>ONE new Household per child, so Households grow where Citizens are conserved.</b> Two
    /// children replace two adults exactly, and they arrive as two Households of one adult rather
    /// than one of two — because pairing them would be a rule about who partners with whom, and
    /// nothing in the design says. ***Household count is not conserved here and Citizen count is***,
    /// which is the invariant <c>adr/0011</c> names.
    /// </para>
    /// </remarks>
    public byte ChildrenBecome { get; init; }

    /// <summary>The youngest a Citizen is when it becomes an adult in this stage, in Days.</summary>
    /// <remarks>
    /// <para>
    /// <b>This is <c>Citizens.Age</c>'s writer, and it is the amnesty queue item's literal ask.</b>
    /// The column has been declared, saved and hashed since the table was written and nothing has
    /// ever written it.
    /// </para>
    /// <para>
    /// 🔴 <b>A DRAWN age and not a LIVED one, which is <c>adr/0011</c> word for word</b> —
    /// ***"Adults carry a static age drawn on formation"***, and Citizens do not age. A lived age
    /// would need the Day of birth kept per Citizen, and nothing reads one: the schooling tier the
    /// ADR cares about is ***"derived from the Household's stage rather than from a per-Citizen
    /// counter"***. ⚠ <b>So this number does not advance and no run makes anybody older.</b>
    /// </para>
    /// <para>
    /// ⚠ <b>A child is age ZERO and that is the only marker of childhood there is</b>, which is what
    /// <c>World.IsOfWorkingAge</c> reads: <c>plans/0046</c> stage 4 stops a child taking a job or
    /// founding a Business. ***It moved the labour supply by 15% on <c>aged.toml</c>*** — 1,411 of
    /// 1,411 employed before the gate and 1,200 of 1,411 after — which is why that stage was kept
    /// apart from generation rather than landed with it.
    /// </para>
    /// </remarks>
    public int AdultAgeMinDays { get; init; }

    /// <summary>The oldest a Citizen is when it becomes an adult in this stage, in Days, inclusive.</summary>
    public int AdultAgeMaxDays { get; init; }

    /// <summary>
    /// <c>B</c>: where this stage sits on the space-against-centrality axis, as a percent.
    /// <b>0 wants room to breathe, 100 wants the middle of the city, 50 has no opinion.</b>
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This is <c>adr/0027</c>'s <em>base</em>, and it is half a number.</b> The other half is
    /// <see cref="CentralitySpreadPercent"/>, and the pair is deliberately the same shape as
    /// <see cref="DurationDays"/> and <see cref="SpreadDays"/> one field up — a floor and a width,
    /// authored per stage, drawn per Household. ***A stage supplies the range; it never supplies the
    /// value.***
    /// </para>
    /// <para>
    /// ⚠ <b>50 is the neutral value and it is the DEFAULT, so an author who says nothing gets the
    /// city they already had.</b> A Household at 50 scores every candidate identically, which
    /// collapses to the first-with-room accept that placement did before any of this existed. That
    /// continuity is the point: the mechanism arrives as a widening rather than as a replacement,
    /// and a world that declines to author it cannot be moved by it.
    /// </para>
    /// <para>
    /// 🔴 <b>PROVISIONAL wherever it is authored</b> — <c>plans/0045</c> standing order 4 suspends
    /// <c>adr/0052</c>, so the shipped values are chosen by taste, name no ratifier and open no §D
    /// row. ⚠ <b>What would ratify one is a city with a housing market in it</b>, because a
    /// preference for the centre is only meaningful against something that makes the centre cost
    /// more, and <c>rent</c> is unbuilt.
    /// </para>
    /// </remarks>
    public int CentralityBasePercent { get; init; }

    /// <summary>
    /// <c>W</c>: how wide this stage's opinion is, as a percent added on top of the base.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>THE SPREAD IS THE DESIGN AND THE BASE IS THE DETAIL, which is the opposite of how the
    /// pair reads.</b> <c>adr/0027</c>: <em>"the spread encodes how much a stage agrees with
    /// itself, and that is a real design lever rather than a tuning detail"</em>. Authoring a width
    /// is authoring <b>how much a demographic is a demographic</b> — a narrow stage behaves
    /// predictably in aggregate, a wide one produces divergent behaviour from identical
    /// circumstances.
    /// </para>
    /// <para>
    /// <b>The ADR's own worked example is the one to copy</b>: Empty Nest widest, because real
    /// retirement choices genuinely diverge — some downsize into walkable centres and others leave
    /// for somewhere quiet — and Family narrowest, because schools matter to nearly all of them.
    /// ***The disagreement about which way retirees move was the evidence that this is a range and
    /// not a value.***
    /// </para>
    /// <para>
    /// ⚠ <b>Zero is ALLOWED and means the stage agrees with itself completely</b> — every Household
    /// in it draws the base exactly. It is refused nowhere, for <see cref="SpreadDays"/>'s reason: a
    /// file demonstrating a monolithic demographic is a legitimate thing to author, and a key whose
    /// zero is a real answer must not be defaulted into meaning something else.
    /// </para>
    /// <para>
    /// ⚠ <b>The failure this key can cause is quiet, and <c>adr/0027</c> names it</b>: ranges so wide
    /// that stages stop being distinguishable in aggregate. The point of a stage is that it produces
    /// a <em>trend</em>; if Family and Empty Nest behave the same at the population level, the widths
    /// have eaten the mechanism they were meant to soften. <b>The recovery is narrower ranges and
    /// never constants.</b>
    /// </para>
    /// </remarks>
    public int CentralitySpreadPercent { get; init; }

    /// <summary>Whether a Household leaving this stage draws a child count.</summary>
    public bool Bears => ChildlessStage != 0;

    /// <summary>Whether a Household leaving this stage sends its children out to form their own.</summary>
    public bool Spawns => ChildrenBecome != 0;

    /// <summary>
    /// Which school level this stage's children attend — <b>1 primary, 2 secondary</b>. Zero on a
    /// stage with no schoolchildren, which is every stage in a Ruleset declaring no school.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The level is a property of the stage rather than of the child</b>, so nothing is stored on
    /// a Citizen saying which school they are owed. <c>CONTEXT.md</c> → <i>Schooling</i>: the three
    /// levels <em>"attach to the Life Stages that already exist"</em>, Family to primary and Mature
    /// Family to secondary. Children move up a level because the Household advanced, which is the
    /// mechanism already there rather than a second clock.
    /// </para>
    /// <para>
    /// ⚠ <b><see cref="SchoolingRuleset.University"/> is refused here.</b> A university is attended
    /// by a Young Household In Education — a <em>state</em> and not a stage — so no stage names it.
    /// </para>
    /// </remarks>
    public byte SchoolLevel { get; init; }

    /// <summary>
    /// How heavily this stage weighs rent against everything else it wants from a home, as a
    /// percent of the neutral weight.
    /// </summary>
    /// <remarks>
    /// Scales preference for rent, not the affordability budget. Zero ignores rent in utility only.
    /// </remarks>
    public int RentWeightPercent { get; init; }

    /// <summary>
    /// The daily rent a jobless Household in this stage will pay to stay in the city rather than
    /// leave for a Hinterland; zero adds no reluctance beyond the ordinary cost of moving.
    /// </summary>
    /// <remarks>
    /// A utility term on the incumbent home, never a duration or a gate (<c>adr/0102</c>).
    /// </remarks>
    public int LeavingCostsRent { get; init; }
}
