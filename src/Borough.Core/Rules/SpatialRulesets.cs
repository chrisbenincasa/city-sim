namespace Borough.Core.Rules;

using Borough.Core.Arithmetic;
using Borough.Core.Determinism;
using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Space;
using Borough.Core.Tables;

/// <summary>
/// The <c>[roads]</c> table — <b>what a Ruleset says about the shape and speed of the road
/// network</b>, realised by <c>Borough.Core.Space.RoadGenerator</c> and read on every rebuild of the
/// Road Graph's derived columns.
/// </summary>
/// <remarks>
/// <para>
/// <b>Ruleset data rather than a parameter struct or a <c>const</c>, on the rule that put
/// <c>[layers]</c> and <c>[placement]</c> in TOML</b> (<c>adr/0015</c>: <i>everything the designer
/// would want to change lives in the Ruleset and is hot-reloadable</i>). The spike carried these as
/// <c>GraphParameters</c>, a swept benchmark axis, which is the right shape for a measurement and the
/// wrong one for content.
/// </para>
/// <para>
/// <b>The whole table is optional and its absence means there are no roads</b>, which is
/// <see cref="PlacementRuleset"/>'s polarity rather than <c>[layers]</c>'s. A default here would put
/// eight hash-bearing numbers in the binary with nobody having authored them (<c>adr/0052</c>), and
/// the failure that hides is quiet: a city laced with roads its author never asked for. A city with
/// no roads is loud — <c>--roads</c> refuses to print, every catchment query still throws, and no Lot
/// has frontage — which is <c>HONEST DEGRADATION</c> choosing the visible failure.
/// </para>
/// <para>
/// <b>The speeds are authored in km/h and the capacities in Vehicles per hour, and both are converted
/// exactly at load.</b> <c>02 §2</c> is categorical that there are no seconds in the library and no
/// metres; the conversion therefore happens where a human authors a number and never at runtime,
/// which is the arrangement <c>adr/0071</c> carries over from the spike unchanged.
/// </para>
/// <para>
/// <b>Every number here is hash-bearing and none is ratified.</b> The three speeds and the road
/// density have named ratifiers in <c>plans/0002</c> §D and no values; <c>adr/0071</c> chose their
/// <em>representation</em> and states in terms that choosing one ratifies no value.
/// </para>
/// </remarks>
/// <param name="BlockTiles">
/// Street grid spacing in Tiles — the block, and <b>the axis that sets Segment count</b>. A Cell is
/// 32 Tiles, so 32 is one Street on every Cell boundary.
/// </param>
/// <param name="BlockSpreadTiles">
/// How much wider the wide line of each four-line period is, and how much narrower the narrow one —
/// <b>and <c>0</c> means the lattice is uniform</b>. <c>plans/0045</c> row 25.
/// ⚠ <b>It is not a spacing and it is not a mean.</b> Every period sums to four nominal blocks
/// whatever this is, so it moves the <em>uniformity</em> and never the <em>grain</em>, which is what
/// <c>--morphology</c> reads.
/// </param>
/// <param name="ArterialCount">How many freeform Arterials cross the map.</param>
/// <param name="ArterialJunctionTiles">Tiles of Arterial between authored Junction pieces.</param>
/// <param name="FootCrossingEvery">
/// Keep a foot crossing at every <i>n</i>th Street an Arterial severs. <b>Severance's dial</b> —
/// between junctions an Arterial carries no pedestrian Arcs at all, so this decides whether a
/// neighbourhood is cut off from the shops that served it.
/// </param>
/// <param name="FootPathsPerThousandBlocks">Foot-only block cut-throughs per thousand blocks.</param>
/// <param name="StreetSpeed">A Street's free-flow speed.</param>
/// <param name="ArterialSpeed">An Arterial's free-flow speed.</param>
/// <param name="WalkSpeed">
/// Walking pace. <b>Both a foot-only Segment's free-flow speed and the ceiling on the foot traversal
/// of any Segment</b> — a pedestrian walks at walking pace on a boulevard and in a lane alike.
/// </param>
/// <param name="StreetCapacityPerDay">A Street's flow capacity, whole Vehicles per Day.</param>
/// <param name="ArterialCapacityPerDay">An Arterial's flow capacity, whole Vehicles per Day.</param>
/// <param name="FootPathCapacityPerDay">
/// A foot-only Segment's flow capacity. Nominal and non-zero, so that <c>volume / capacity</c> is
/// defined on a Segment no Vehicle can enter rather than dividing by zero.
/// </param>
public readonly record struct RoadRuleset(
    int BlockTiles,
    int BlockSpreadTiles,
    int ArterialCount,
    int ArterialJunctionTiles,
    int FootCrossingEvery,
    int FootPathsPerThousandBlocks,
    Speed StreetSpeed,
    Speed ArterialSpeed,
    Speed WalkSpeed,
    int StreetCapacityPerDay,
    int ArterialCapacityPerDay,
    int FootPathCapacityPerDay)
{
    /// <summary>A Ruleset whose world has no roads.</summary>
    public static RoadRuleset None => default;

    /// <summary>
    /// What the treasury pays each Day for every live Road Segment — <c>upkeep_per_segment_per_day</c>.
    /// Zero means roads cost nothing to keep.
    /// </summary>
    public Money UpkeepPerSegmentPerDay { get; init; }

    /// <summary>The shortest Segment a lay or a split may leave, in Tiles — <c>min_segment_length_tiles</c>.</summary>
    public int MinSegmentLengthTiles { get; init; }

    /// <summary>The shallowest angle at which a new Street may meet a Segment, in degrees — <c>min_crossing_angle_degrees</c>.</summary>
    public int MinCrossingAngleDegrees { get; init; }

    /// <summary>The tightest curve a Street may be laid on, in Tiles — <c>min_curve_radius_tiles</c>.</summary>
    public int MinCurveRadiusTiles { get; init; }

    /// <summary>
    /// How far from the town's middle the generator keeps every grid line, in percent of the town's
    /// radius — <c>dense_core_percent</c>.
    /// </summary>
    public int DenseCorePercent { get; init; }

    /// <summary>
    /// The share of 2×2 square groups beyond the dense core whose middle Streets the generator leaves
    /// out, in percent — <c>merged_block_percent</c>. Zero keeps every line.
    /// </summary>
    public int MergedBlockPercent { get; init; }

    /// <summary>
    /// The merge chance a fully wooded group adds beyond the dense core, in percent —
    /// <c>woodland_merge_percent</c>. Partial cover adds its share.
    /// </summary>
    public int WoodlandMergePercent { get; init; }

    /// <summary>Whether there are roads at all. <see cref="BlockTiles"/> is what a graph cannot lack.</summary>
    public bool Runs => BlockTiles != 0;

    /// <summary>The free-flow speed of a Segment of this kind, in the Ruleset currently in force.</summary>
    public Speed SpeedFor(RoadKind kind) => kind switch
    {
        RoadKind.Arterial => ArterialSpeed,
        RoadKind.FootPath => WalkSpeed,
        _ => StreetSpeed,
    };

    /// <summary>The flow capacity of a Segment of this kind, in the Ruleset currently in force.</summary>
    public int CapacityFor(RoadKind kind) => kind switch
    {
        RoadKind.Arterial => ArterialCapacityPerDay,
        RoadKind.FootPath => FootPathCapacityPerDay,
        _ => StreetCapacityPerDay,
    };
}

/// <summary>
/// One <c>[[lattice]]</c> table — <b>where the generator lays a Street lattice</b>, and the only
/// thing a Ruleset can say about <em>where development is</em>.
/// </summary>
/// <remarks>
/// <para>
/// <b>A Lattice is authored and a Settlement, a District and a centre are all derived, which is the
/// whole reason this is not called any of them.</b> <c>CONTEXT.md</c> → Settlement is a commute shed:
/// <i>"connectivity is transitive, so a contiguously-developed lattice is one Settlement however large
/// the graph"</i>. Two Lattices joined by a road within the Commute Budget are therefore <b>one</b>
/// Settlement, and a file authoring two <c>[[settlement]]</c> tables that produced one Settlement
/// would be contradicting the term it borrowed. <c>adr/0134</c>'s <b>centre</b> is the same hazard one
/// level down — a centre is a prominence peak the watershed <em>finds</em>, and a key that authored
/// one would be authoring the answer.
/// </para>
/// <para>
/// <b>Two numbers and no third, because the extent and the population share are derived.</b> A
/// Lattice paves what its share of the world's Lots needs — <c>SyntheticCity.PavedTiles</c>, which is
/// the expression that already sized the single lattice — and the shares are equal. Authoring either
/// would put two more unratified hash-bearing numbers per table into a file whose whole content is a
/// gap (<c>adr/0052</c>), and neither is what the gap is made of. <b>The origins are the gap.</b>
/// </para>
/// <para>
/// <b>The absence of the table is one Lattice at the origin corner</b>, which is what every world this
/// build could generate before 2026-08-22 — so no shipped Ruleset's State Hash moves by this key
/// arriving. It is <c>[layers]</c>'s polarity rather than <c>[roads]</c>'s, and legitimately: there
/// <em>is</em> an earlier behaviour to preserve here, and it is exactly one Lattice at (0, 0).
/// </para>
/// <para>
/// ⚠ <b>World-creation data, not tuning.</b> Where the land is cannot be reloaded — a standing city
/// does not move — so a second Lattice appearing on a hot reload would describe ground that has no
/// roads on it. It is not yet in <c>RulesetLoader.Reload</c>'s frozen set for the reason that set is
/// small: <c>LayerConstants</c> is what a world records, and a world records no Lattice. <b>What it
/// records is the graph the Lattices produced</b>, and <c>RoadGenerator.LayInto</c> refuses a world
/// that already has Segments.
/// </para>
/// </remarks>
/// <param name="OriginEastTiles">
/// The Tile the lattice's west edge stands on. A multiple of <c>[roads] block_tiles</c>, so that every
/// Node in the world sits on one block grid and the link between two Lattices is a whole number of
/// blocks.
/// </param>
/// <param name="OriginNorthTiles">The Tile the lattice's south edge stands on. Same constraint.</param>
public readonly record struct LatticeDefinition(int OriginEastTiles, int OriginNorthTiles);

/// <summary>
/// The <c>[districts]</c> table — <b>when a concentration of Buildings is a centre</b>
/// (<c>adr/0134</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>One key, because a watershed only needs to be told what counts as a peak.</b> Everything else a
/// District has — where it starts, where it stops, how many there are — falls out of the
/// Building-density field and the road components. <c>adr/0134</c>'s claim is exactly that: the count
/// follows the centres, so there is no count to author, no extent to author and no ceiling to author.
/// </para>
/// <para>
/// <b>Absence means no Districts are derived at all</b>, on <see cref="RoadRuleset.None"/>'s polarity
/// and for a sharper reason than convenience. The threshold is hash-bearing and unratified
/// (<c>adr/0052</c>), and a default in the binary is a hash-bearing number nobody chose, in a file
/// nobody can see, ratified by nothing. A file that wants Districts states the table.
/// </para>
/// <para>
/// ⚠ <b>Nothing in this project reads a District yet.</b> <c>Scope.Pool</c> still throws; the Pool
/// Bins are milestone 12 task 5. So a Ruleset that states this table gets rows in
/// <see cref="Space.DistrictTable"/> and no behaviour, which is what makes the derivation testable
/// before anything depends on it being right.
/// </para>
/// </remarks>
/// <param name="ProminencePercent">
/// How far a peak must stand above the saddle that joins it to a taller peak, as a percentage
/// <b>of its own height</b>, before it is a centre of its own.
/// <para>
/// <b>Relative rather than absolute, and that is the decision this key encodes.</b> An absolute
/// Building count would be tied without saying so to <c>[lots] lots_per_segment</c>, which is what
/// makes a built Cell on the shipped lattice hold the number of Buildings it holds: the same authored
/// number would mean <em>a large fraction of a peak</em> on one lattice and a rounding error on
/// another.
/// </para>
/// <para>
/// ⚠ <b>Hash-bearing and UNRATIFIED</b> — <c>plans/0002</c> §D1, whose ratifier is milestone 15. The
/// Building-density field is flat on every shipped Ruleset, so no world that exists today can tell one
/// value of this from another; that is a reason to name the ratifier and not a reason to withhold the
/// number (<c>adr/0052</c>, and <c>plans/0037</c> decision 3).
/// </para>
/// </param>
/// <param name="RevisitTicks">
/// How often the extent is re-derived, in Ticks. <b>The cadence, and it is hash-bearing</b>
/// (<c>adr/0134</c>).
/// <para>
/// ⚠ <b>It is NOT a Map Layer cadence and must not be added to <c>[layers]</c> by resemblance.</b>
/// <c>adr/0044</c> owns that one and it is a different number about a different field: a Layer's
/// cadence decides when a source becomes visible to a Rule, and this decides how often a boundary is
/// allowed to have moved. They are also read in different phases.
/// </para>
/// <para>
/// <b>Slow on purpose.</b> Re-evaluation is one of <c>adr/0134</c>'s three stability mechanisms, and
/// the argument is borrowed rather than new — <c>04 §4</c> damps prices because <em>"an undamped price
/// signal produces the same oscillation pathology as undamped congestion feedback"</em>, and it
/// transfers to a boundary unchanged.
/// </para>
/// </param>
/// <param name="HysteresisPercent">
/// How decisively the field must favour a new District before a Cell changes, as a percentage of the
/// level at which its own basin reaches it.
/// <para>
/// <b><c>adr/0134</c>'s second mechanism, and its words are <em>"a Cell changes District only when the
/// field difference clears a band, never on a tie"</em>.</b> The field difference here is exact rather
/// than analogous: a Cell's basin reaches it at some flood level, and a rival basin reaches it at the
/// level the two basins first touched. ⚠ <b>Everything a basin gains BELOW that touch level is reached
/// by both at the same level and is therefore a genuine tie</b> — the watershed's answer there is a
/// scan order, not a finding, and this is the key that stops a scan order being felt.
/// </para>
/// <para>
/// ⚠ <b>Hash-bearing and UNRATIFIED</b>, on <see cref="ProminencePercent"/>'s footing exactly and for
/// its reason: the field is flat on every shipped Ruleset, so no boundary on any world that exists is
/// ever contested. <c>plans/0002</c> §D1, ratifier milestone 15.
/// </para>
/// </param>
/// <param name="MigrateCells">
/// The most Cells that may change District in one re-evaluation. <b>The damping bound.</b>
/// <para>
/// 🔴 <b>It bounds how far a boundary MOVES and not how much work the evaluation does.</b>
/// <c>adr/0134</c>: <em>"a boundary migrates by at most a bounded number of Cells per evaluation, so it
/// never jumps."</em> ***A work bound would be a profiler's number, and sizing a District from a
/// profiler is what <c>plans/0037</c> forbids by name*** — extent decides pooling, which is a change to
/// the city and not an optimisation.
/// </para>
/// <para>
/// ⚠ <b>Only a Cell moving from one District to ANOTHER counts against it.</b> A Cell joining its first
/// District — new ground, newly built on — is growth rather than migration, and counting it would
/// freeze a growing city's boundaries against a budget its own construction was spending. A Cell whose
/// District is being destroyed moves for free too, because the alternative is membership of a row that
/// no longer exists.
/// </para>
/// </param>
public readonly record struct DistrictRuleset(
    int ProminencePercent, int RevisitTicks, int HysteresisPercent, int MigrateCells)
{
    /// <summary>A Ruleset whose city has no Districts.</summary>
    /// <remarks>
    /// <b>Absence is the unset spelling, on <see cref="ParkingRuleset.None"/>'s rule.</b> Every
    /// percentage in range means something — a low one splits a city at every dip, a high one keeps it
    /// whole — so no value inside the range can do duty as <em>unset</em>.
    /// </remarks>
    public static DistrictRuleset None => default;

    /// <summary>Whether this city has Districts at all.</summary>
    public bool Runs => ProminencePercent > 0;

    /// <summary>Whether a re-evaluation falls on this Tick.</summary>
    /// <remarks>
    /// <b>Tick 0 is excluded because world creation has already evaluated</b> — re-running the
    /// watershed on the first Step would be the same answer computed twice, and at task 5 it would be
    /// a District destroyed and recreated before anything had a chance to use it.
    /// </remarks>
    public bool RevisitsOn(Ticks tick) =>
        Runs && tick.Raw > 0 && tick.Raw % (ulong)RevisitTicks == 0;
}

/// <summary>
/// The <c>[capacity]</c> table — <b>how much floor one of anything takes</b>.
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>IT EXISTS BECAUSE ENUMERATING CAPACITY PER KIND DOES NOT SCALE, AND THE EVIDENCE WAS IN
/// <c>rulesets/</c> THE WHOLE TIME.</b> Thirty-nine <c>[[building]] occupants</c> declarations across
/// the shipped files carried exactly <b>two</b> distinct kinds and <b>three</b> distinct values, and
/// thirty-two <c>[[business]] jobs</c> declarations carried two. ***A number repeated thirty times is
/// not thirty decisions***, and a game whose cities are meant to run to a million people cannot ask an
/// author to write one down for every combination of form and use.
/// </para>
/// <para>
/// 🔴 <b><c>adr/0068</c> DECIDED THE OPPOSITE AND ITS PREMISE IS GONE.</b> That record argues from
/// <c>adr/0064</c> that occupancy belongs on the kind because <em>there is no distinguishing
/// property</em> — no two Buildings of one kind differed in any way the engine could read. <b>There is
/// one now.</b> A Lot carries a parcel, the parcel carries a footprint and the footprint carries a
/// floor area, and those differ Building by Building. ***The decision was right on the day and its
/// reason expired two commits before this one.*** ⚠ <b>No ADR records the change</b>, because
/// <c>plans/0045</c>'s amnesty forbids writing one; <c>adr/0068</c> is annotated and the argument is in
/// <c>plans/0053</c>.
/// </para>
/// <para>
/// <b>Three rates, and each has a source outside this repository.</b> A Tile is 16 m². A dwelling of
/// about 96 m² is <b>6</b> Tiles; an office worker at about 16 m² is <b>1</b>; a parking minimum of one
/// space per dwelling is <b>6</b> again. ⚠ <b>They are still chosen and still unratified</b> — what
/// changed is that there are three of them instead of thirty-nine, and that each is a quantity somebody
/// outside this project has measured.
/// </para>
/// <para>
/// ⚠ <b>A kind still says WHETHER it houses; only the count derives.</b>
/// <see cref="KindDefinition.Houses"/> is the whole of what <c>occupants</c> became — capacity is
/// geometry and behaviour is content, and a school is not a boarding house because it is large.
/// </para>
/// <para>
/// ⚠ <b>Absence is a city in each case.</b> No <c>[capacity]</c> table means no Building holds anybody;
/// no <c>floor_tiles_per_job</c> means nobody is employed anywhere; no
/// <c>floor_tiles_per_parking_space</c> means the city has no parking. <b>A parking minimum is a
/// property of a city and not of a building</b>, which is where it sits in every real planning code and
/// is a better home than the per-kind key it replaces.
/// </para>
/// <para>
/// 🔴 <b><see cref="FloorTilesPerPlace"/> IS THE FOURTH RATE AND ITS ABSENCE MEANS THE OPPOSITE
/// OF THE OTHER THREE.</b> They are supplies, so an absent one is a city with none of that thing; this
/// one is a <em>ceiling</em>, so an absent one is a city where no service Building is ever full.
/// ***An unstated bound is no bound***, and it has to be that way round: the other reading would make
/// every school in every Ruleset shipped before this key existed serve nobody, silently, on the day
/// the key was added. ⚠ <b>The cost is that it is opt-in, and a key nobody opts into is a mechanism
/// nobody reviews</b> — which is why <c>RulesetLoader</c> refuses it in a file that declares no
/// service kind rather than letting it sit inert.
/// </para>
/// <para>
/// ⚠ <b>It has no anchor outside this repository and the other three do.</b> A dwelling, a desk and
/// a parking space are quantities somebody has measured; ***the standing city says nothing about a
/// school place*** — no kind has ever declared a place count, so there is no thirty-nine-declaration
/// division to perform and nothing to divide. It is chosen, under <c>plans/0045</c> standing order 4,
/// and what a reading of the shipped world does with it belongs in <c>rulesets/schooled.toml</c>'s
/// header rather than folded into this sentence.
/// </para>
/// </remarks>
/// <param name="FloorTilesPerOccupant">How much floor one tenancy takes. Zero means nobody is housed.</param>
/// <param name="FloorTilesPerJob">How much floor one job takes. Zero means nobody is employed.</param>
/// <param name="FloorTilesPerParkingSpace">How much floor one parking space is owed. Zero means none.</param>
/// <param name="FloorTilesPerPlace">
/// How much floor one attendance a Day takes at a service Building. <b>Zero means no service Building
/// is ever full</b> — a ceiling and not a supply, so its absence removes a bound instead of removing
/// a thing.
/// </param>
public readonly record struct CapacityRuleset(
    int FloorTilesPerOccupant,
    int FloorTilesPerJob,
    int FloorTilesPerParkingSpace,
    int FloorTilesPerPlace = 0)
{
    /// <summary>A Ruleset in which nothing holds anybody.</summary>
    public static CapacityRuleset None => default;

    /// <summary>How many of something a floor area holds, at a rate. Zero rate means none.</summary>
    /// <remarks>
    /// <b>At least one where the rate is stated and any floor exists</b>, which is the one place this
    /// rounds rather than truncating. ***A Building with a wall on it holds somebody***; a footprint
    /// smaller than one dwelling is a small dwelling and not an empty lot.
    /// </remarks>
    public static int Holds(int floorTiles, int rate)
    {
        if (rate <= 0 || floorTiles <= 0)
        {
            return 0;
        }

        int held = Arithmetic.IntegerMath.FloorDiv(floorTiles, rate);

        return held < 1 ? 1 : held;
    }
}

/// <summary>
/// The <c>[lots]</c> table — <b>how zoned land is carved into parcels</b> (<c>adr/0078</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>One number, and it is the only one the subdivider takes.</b> <c>02 §2.2</c> asks for
/// <i>"Lot depth and width targets"</i>; width is this, and <b>depth does not exist</b> — a Lot has
/// no extent in <c>LotTable</c>, so a depth would be a hash-bearing world-creation number chosen for
/// a consumer nobody has designed. Lots hang on Segments and everything else is block interior,
/// structurally.
/// </para>
/// <para>
/// 🔴 <b><see cref="SetbackTiles"/> IS THE SECOND KEY AND IT ARRIVED BECAUSE THE SIMULATION AND THE
/// DRAWING DISAGREED ABOUT WHAT A BUILDING COVERS.</b> The core sealed the <em>whole parcel</em> —
/// garden included — while the shell drew a wall on 55–100% of the frontage and 45–85% of the depth,
/// so ***Sealing was about twice what the picture showed*** and the four numbers that decided it lived
/// in <c>Borough.Godot</c>, where no Ruleset could retune them and no State Hash could see them. That
/// is <c>adr/0015</c>'s rule — a number a designer would want to change is Ruleset data — applied to
/// numbers that had escaped it by being drawing constants.
/// </para>
/// <para>
/// ⚠ <b>ONE KEY REPLACES FOUR, AND THE SHAPE IS DERIVED FROM IT.</b> A setback is a length rather
/// than a fraction, so <b>coverage rises with the parcel</b> without anybody stating that it should:
/// at the shipped lattice a detached plot is 6 × 6 Tiles and keeps about <b>44%</b>, a terrace's
/// 6 × 16 keeps <b>58%</b>, and a slab's 16 × 16 keeps <b>77%</b>. ***A fraction would have made every
/// density cover the same share of its ground***, which is the failure the shell's own
/// <c>DepthFillLow</c> comment describes one level down. ⚠ <b>The four setbacks are drawn
/// independently per parcel</b>, so a street varies and no two houses sit on the same line —
/// see <see cref="Determinism.PurposeTag.BuildingFootprint"/>, which draws on the ground rather than
/// on the Lot.
/// </para>
/// <para>
/// <b><see cref="LotsPerSegment"/> is derived rather than chosen</b>, which is why this table had one
/// key instead of the two <c>plans/0022</c> predicted. It is <c>CONTEXT.md</c> → Address's own working
/// figure — <i>"five Buildings share a Segment"</i> — which is the premise of the decision that keeps
/// an Address off a Node and therefore of the ~30,000-Segment figure every routing cost is priced
/// against. If that figure moves, this moves with it and one sentence fixes both.
/// </para>
/// </remarks>
/// <param name="LotsPerSegment">How many Lots one Street Segment carries, both sides together.</param>
/// <param name="SetbackTiles">
/// The most ground a Building leaves on each side of its parcel, in Tiles.
/// </param>
/// <param name="CarParkCentres">
/// Whether trade blocks are carved as <see cref="Space.BlockPattern.CarParkCentre"/>s.
/// </param>
/// <param name="TradeFormsByBand">
/// Whether each trade block draws its form from its band's tier, by
/// <see cref="Space.BlockPatterns.TradeForm(byte, int, Space.TradeFormWeights, WorldKey, int, int)"/>.
/// </param>
/// <param name="TradeFormWeights">How often each form is drawn within its tier.</param>
public readonly record struct LotRuleset(
    int LotsPerSegment, int SetbackTiles, int StoreysPerRung = 1, int PatternSpread = 0,
    int StreetHalfWidthTiles = 1, Space.ResidentialPlots Plots = default, bool CarParkCentres = false,
    bool TradeFormsByBand = false, Space.TradeFormWeights TradeFormWeights = default,
    int MinTowerPodiumStoreys = Space.BuildingPlan.TowerPodiumStoreys,
    int MaxTowerPodiumStoreys = Space.BuildingPlan.TowerPodiumStoreys)
{
    /// <summary>
    /// What clearing an occupied Building costs per Tile of Lot footprint on ground of zero land
    /// value — <c>demolition_price_per_tile</c>. Zero means occupied demolition is free.
    /// </summary>
    public Money DemolitionPricePerTile { get; init; }

    /// <summary>A Zone Rule's builder pays this Money outside the city per floor Tile. Null means no charge.</summary>
    public Money? ConstructionChargePerFloorTile { get; init; }

    /// <summary>A buyer keeps this Money per Household member in its own balance.</summary>
    public Money? BuyerReservePerMember { get; init; }

    /// <summary>Days between the city's offers of the built Lots it holds. Null means the city never sells.</summary>
    public int? CitySaleIntervalDays { get; init; }

    /// <summary>The pattern a block takes when no density band covers it — <c>block_pattern</c>.</summary>
    public Space.BlockPattern UnbandedPattern { get; init; }

    /// <summary>Either authored key enables paid construction, including an explicit zero.</summary>
    public bool LandSales => ConstructionChargePerFloorTile.HasValue || BuyerReservePerMember.HasValue;

    /// <summary>
    /// The shallowest a new plot may shrink to when it overlaps claimed ground, in Tiles —
    /// <c>min_plot_depth_tiles</c>. Zero means an overlapping plot is dropped.
    /// </summary>
    public int MinPlotDepthTiles { get; init; }

    /// <summary>Whether trade blocks take trade forms at all.</summary>
    public bool TradeForms => CarParkCentres || TradeFormsByBand;

    /// <summary>A Ruleset whose land cannot be subdivided at all.</summary>
    public static LotRuleset None => default;

    /// <summary>Whether the subdivider runs.</summary>
    public bool Runs => LotsPerSegment > 0;

    public int ParcelCeiling(Space.BlockGround ground) => Plots.Runs
        ? Plots.Ceiling(ground) + Space.BlockPatterns.Ceiling(LotsPerSegment)
        : Space.BlockPatterns.Ceiling(LotsPerSegment);

    public int Carve(WorldKey key, Space.BlockPattern pattern, Space.BlockGround ground,
        Span<Space.Parcel> into)
    {
        if (Plots.Applies(Space.BlockPatterns.CarveAs(pattern)))
        {
            return Plots.Carve(ground, StreetHalfWidthTiles, into, pattern == Space.BlockPattern.HighStreetBlock);
        }

        if (pattern == Space.BlockPattern.SalesYard)
        {
            return Space.SalesYard.Carve(ground, into);
        }

        int count = Space.BlockPatterns.Carve(key, pattern, ground, LotsPerSegment, into);

        if (pattern != Space.BlockPattern.CarParkCentre || count != 1)
        {
            return count;
        }

        ulong draw = Determinism.Randomness.Draw(key, ground.Patch, Quantities.Ticks.Zero, Determinism.PurposeTag.PadSide);

        return Space.PadSite.Split(into[0], ground, StreetHalfWidthTiles, (draw & 1) != 0, into);
    }

    public byte Height(WorldKey key, Space.Parcel parcel, Space.BlockPattern pattern, int blockTiles)
    {
        if (Space.BlockPatterns.IsPrecinct(pattern))
        {
            return (byte)Space.Precinct.Storeys(pattern);
        }

        if (pattern is Space.BlockPattern.CarParkCentre or Space.BlockPattern.PadSite or Space.BlockPattern.SalesYard
                or Space.BlockPattern.MarketHall
            || Space.BlockPatterns.IsSupermarket(pattern))
        {
            return 1;
        }

        pattern = Space.BlockPatterns.CarveAs(pattern);
        if (Plots.Applies(pattern))
        {
            int added = pattern == Space.BlockPattern.Detached ? 0
                : Space.BlockPatterns.Rung(pattern, blockTiles, LotsPerSegment) * StoreysPerRung;
            int height = Plots.HouseStoreys + added;
            return (byte)(height > 255 ? 255 : height);
        }
        int podium = PodiumOn(key, parcel.East, parcel.North);
        return StoreysOn(key, parcel.East, parcel.North,
            Space.BlockPatterns.Storeys(pattern, blockTiles, LotsPerSegment, StoreysPerRung, podium), StoreysPerRung);
    }

    /// <summary>
    /// The storeys a Tower's podium stands on the parcel whose corner is at
    /// (<paramref name="east"/>, <paramref name="north"/>).
    /// </summary>
    /// <remarks>
    /// Every Lot draws one, and only a Tower reads it. A fixed range takes no draw, so a Ruleset that
    /// states none keeps the two-storey podium and its State Hash. The Tower's storeys are solved
    /// against this podium, so a taller podium buys a shorter shaft at the same plot ratio.
    /// </remarks>
    public byte PodiumOn(WorldKey key, Quantities.Tiles east, Quantities.Tiles north)
    {
        int low = MinTowerPodiumStoreys;
        int span = MaxTowerPodiumStoreys - low;
        if (span <= 0)
        {
            return (byte)low;
        }

        ulong patch = ((ulong)(uint)east.Raw << 32) | (uint)north.Raw;
        ulong draw = Determinism.Randomness.Draw(
            key, patch, Quantities.Ticks.Zero, Determinism.PurposeTag.TowerPodium);

        return (byte)(low + (int)((draw >> 32) % (ulong)(span + 1)));
    }

    public (Quantities.Tiles East, Quantities.Tiles North, Quantities.Tiles Wide, Quantities.Tiles Deep)
        Footprint(WorldKey key, Space.Parcel parcel, Space.BlockGround ground, Space.BlockPattern pattern)
    {
        if (pattern == Space.BlockPattern.CarParkCentre)
            return Space.CarParkCentre.Footprint(parcel, ground, StreetHalfWidthTiles);
        if (pattern == Space.BlockPattern.PadSite)
            return Space.PadSite.Footprint(parcel, ground, StreetHalfWidthTiles);
        if (pattern == Space.BlockPattern.SalesYard)
            return Space.SalesYard.Footprint(parcel, ground, StreetHalfWidthTiles, ShedOnEast(key, parcel));
        if (Space.BlockPatterns.IsSupermarket(pattern))
            return Space.TownSupermarket.Footprint(parcel, ground, StreetHalfWidthTiles);
        if (Space.BlockPatterns.IsPrecinct(pattern))
            return Space.Precinct.Footprint(parcel, ground, StreetHalfWidthTiles);
        if (pattern == Space.BlockPattern.MarketHall)
            return Space.MarketHall.Footprint(parcel, ground, StreetHalfWidthTiles);
        if (pattern == Space.BlockPattern.HighStreetBlock && parcel.Face == Space.BlockFace.South)
            return Clipped(parcel.East.Raw, parcel.North.Raw, parcel.Wide.Raw, parcel.Deep.Raw, ground);
        if (!Plots.Applies(pattern) || pattern != Space.BlockPattern.Detached)
            return Footprint(key, parcel, ground);
        bool horizontal = parcel.Face is Space.BlockFace.South or Space.BlockFace.North;
        int desiredWide = horizontal ? Plots.HouseWidthTiles : Plots.HouseDepthTiles;
        int desiredDeep = horizontal ? Plots.HouseDepthTiles : Plots.HouseWidthTiles;
        int wide = desiredWide < parcel.Wide.Raw ? desiredWide : parcel.Wide.Raw;
        int deep = desiredDeep < parcel.Deep.Raw ? desiredDeep : parcel.Deep.Raw;
        return (new(parcel.East.Raw + Arithmetic.IntegerMath.FloorDiv(parcel.Wide.Raw - wide, 2)),
            new(parcel.North.Raw + Arithmetic.IntegerMath.FloorDiv(parcel.Deep.Raw - deep, 2)),
            new(wide), new(deep));
    }

    private static bool ShedOnEast(WorldKey key, Space.Parcel parcel)
    {
        ulong patch = ((ulong)(uint)parcel.East.Raw << 32) | (uint)parcel.North.Raw;

        return (Determinism.Randomness.Draw(key, patch, Quantities.Ticks.Zero, Determinism.PurposeTag.YardSide) & 1) != 0;
    }

    /// <summary>Clips the drawn setbacks to the block's reserved Street edges.</summary>
    public (Quantities.Tiles East, Quantities.Tiles North, Quantities.Tiles Wide, Quantities.Tiles Deep)
        Footprint(WorldKey key, Space.Parcel parcel, Space.BlockGround ground)
    {
        var footprint = Footprint(key, parcel.East, parcel.North, parcel.Wide, parcel.Deep);
        return Clipped(footprint.East.Raw, footprint.North.Raw, footprint.Wide.Raw, footprint.Deep.Raw, ground);
    }

    /// <summary>A Building's footprint on a rotated plot, drawn in the plot's own frame.</summary>
    /// <remarks>
    /// The setback draw is keyed on the plot's corner Tile, as it is for a lattice parcel. On an
    /// east-facing plot the result equals the lattice footprint.
    /// </remarks>
    public Space.OrientedRectangle Footprint(WorldKey key, Space.OrientedRectangle parcel)
    {
        int east = (int)Arithmetic.IntegerMath.ShiftRight(parcel.EastQ16, Arithmetic.Fixed.FractionalBits);
        int north = (int)Arithmetic.IntegerMath.ShiftRight(parcel.NorthQ16, Arithmetic.Fixed.FractionalBits);
        var drawn = Footprint(key, new Quantities.Tiles(east), new Quantities.Tiles(north),
            new Quantities.Tiles(parcel.Wide), new Quantities.Tiles(parcel.Deep));
        if (drawn.Wide.Raw <= 0 || drawn.Deep.Raw <= 0)
        {
            return default;
        }

        long along = drawn.East.Raw - east, back = drawn.North.Raw - north;
        return parcel with
        {
            EastQ16 = (int)(parcel.EastQ16 + (along * parcel.AxisEastQ16) - (back * parcel.AxisNorthQ16)),
            NorthQ16 = (int)(parcel.NorthQ16 + (along * parcel.AxisNorthQ16) + (back * parcel.AxisEastQ16)),
            Wide = drawn.Wide.Raw,
            Deep = drawn.Deep.Raw,
        };
    }

    /// <summary>A rectangle clipped to the block's street edges.</summary>
    private (Quantities.Tiles East, Quantities.Tiles North, Quantities.Tiles Wide, Quantities.Tiles Deep)
        Clipped(int east, int north, int wide, int deep, Space.BlockGround ground)
    {
        int right = east + wide;
        int top = north + deep;
        int westEdge = ground.East + StreetHalfWidthTiles;
        int southEdge = ground.North + StreetHalfWidthTiles;
        int eastEdge = ground.East + ground.Wide - StreetHalfWidthTiles;
        int northEdge = ground.North + ground.Deep - StreetHalfWidthTiles;
        if (east < westEdge) east = westEdge;
        if (north < southEdge) north = southEdge;
        if (right > eastEdge) right = eastEdge;
        if (top > northEdge) top = northEdge;
        if (right <= east || top <= north)
            return (Quantities.Tiles.Zero, Quantities.Tiles.Zero, Quantities.Tiles.Zero, Quantities.Tiles.Zero);
        return (new(east), new(north), new(right - east), new(top - north));
    }

    /// <summary>
    /// <b>The footprint one parcel carries</b> — the parcel inset by four independently drawn
    /// setbacks.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Each side is drawn on <c>[0, SetbackTiles]</c>, inclusive at both ends.</b> Zero is a
    /// building on the pavement, which a terrace is; the ceiling is a full garden. ⚠ <b>The draw is on
    /// the PARCEL'S CORNER and not on the Lot</b>, so the same patch of ground puts a Building back
    /// where the last one stood.
    /// </para>
    /// <para>
    /// ⚠ <b>A parcel too small to inset keeps its whole self.</b> The setbacks are clamped so the
    /// footprint is at least one Tile each way — ***a Building covering nothing is not a garden***, and
    /// at <c>block_tiles = 4</c> a parcel is one Tile across.
    /// </para>
    /// </remarks>
    private (Quantities.Tiles East, Quantities.Tiles North, Quantities.Tiles Wide, Quantities.Tiles Deep)
        Footprint(WorldKey key, Quantities.Tiles east, Quantities.Tiles north,
            Quantities.Tiles wide, Quantities.Tiles deep)
    {
        if (wide.Raw < 1 || deep.Raw < 1)
        {
            return (Quantities.Tiles.Zero, Quantities.Tiles.Zero, Quantities.Tiles.Zero, Quantities.Tiles.Zero);
        }

        if (SetbackTiles < 1)
        {
            return (east, north, wide, deep);
        }

        // The patch's own corner, packed. Two Tiles coordinates fit a ulong with room to spare, and
        // the map is 16,384 a side.
        ulong patch = ((ulong)(uint)east.Raw << 32) | (uint)north.Raw;
        ulong draw = Determinism.Randomness.Draw(
            key, patch, Quantities.Ticks.Zero, Determinism.PurposeTag.BuildingFootprint);

        int span = SetbackTiles + 1;

        // Four independent bytes of one draw rather than four draws: the stream is counter-based and
        // one call is one mix, and the bytes of a mixed word are independent of each other.
        int west = (int)((draw & 0xFF) % (ulong)span);
        int easterly = (int)(((draw >> 8) & 0xFF) % (ulong)span);
        int southerly = (int)(((draw >> 16) & 0xFF) % (ulong)span);
        int northerly = (int)(((draw >> 24) & 0xFF) % (ulong)span);

        Trim(wide.Raw, ref west, ref easterly);
        Trim(deep.Raw, ref southerly, ref northerly);

        return (new Quantities.Tiles(east.Raw + west),
            new Quantities.Tiles(north.Raw + southerly),
            new Quantities.Tiles(wide.Raw - west - easterly),
            new Quantities.Tiles(deep.Raw - southerly - northerly));
    }

    /// <summary>
    /// <b>How many storeys a Building on this parcel stands</b> — the pattern's height, plus a draw
    /// <b>one rung wide</b>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>ONE RUNG OF VARIATION AND NO MORE</b>, drawn on the parcel's corner like the setbacks.
    /// ⚠ <b>It is what stops a block reading as a wall</b>, and its width is derived rather than
    /// chosen: a jitter narrower than the ladder's own step cannot blur the ladder, and a jitter
    /// exactly one step wide is the widest that leaves two rungs merely TOUCHING. ⚠ <b>Touching and
    /// not disjoint.</b> The draw spans <c>0..step</c> <em>inclusive</em>, so one rung's tallest
    /// height is the next one's shortest and a Building standing at it names either — which is what
    /// the original <c>0 or 1</c> mask did too, so the widening cost nothing that was there before
    /// (<c>plans/0057</c>). The tag is <see cref="Determinism.PurposeTag.BuildingFootprint"/>'s and
    /// the bit range is its own, so a tall Building is not also a deep one.
    /// </para>
    /// <para>
    /// 🔴 <b>IT SAID <em>ONE STOREY OF VARIATION AND NO MORE, BECAUSE TWO WOULD BLUR THE LADDER</em>,
    /// AND THAT SENTENCE WAS TRUE OF A LADDER WHOSE STEP IS ONE.</b> It was written when every rung
    /// was one storey above the last, so a jitter of two spanned three rungs and the height stopped
    /// naming a density. <c>plans/0056</c> made the step a Ruleset value; at
    /// <c>storeys_per_rung = 3</c> a jitter of three spans one rung and blurs nothing. ***The
    /// argument was never about the number two; it was about the jitter against the step, and it
    /// discharges itself once the step can move.***
    /// </para>
    /// <para>
    /// ⚠ <b>At <c>storeys_per_rung = 1</c> this is bit-identical to what it replaced</b> — a draw
    /// over <c>{0, 1}</c> — so no world that does not state the key moves a State Hash.
    /// </para>
    /// </remarks>
    public static byte StoreysOn(
        WorldKey key,
        Quantities.Tiles east,
        Quantities.Tiles north,
        int patternStoreys,
        int storeysPerRung)
    {
        ulong patch = ((ulong)(uint)east.Raw << 32) | (uint)north.Raw;
        ulong draw = Determinism.Randomness.Draw(
            key, patch, Quantities.Ticks.Zero, Determinism.PurposeTag.BuildingFootprint);

        // Inclusive of the step, so the jitter is one rung wide: at a step of 1 that is {0, 1},
        // which is the mask this replaced. Same modulo the Footprint draw above it uses, on the same
        // word, and `Arithmetic`'s raw-division lint does not reach a ulong remainder by a constant
        // the caller has already been range-checked on.
        int spread = storeysPerRung < 1 ? 1 : storeysPerRung;
        int storeys = patternStoreys + (int)(((draw >> 32) & 0xFF) % (ulong)(spread + 1));

        return (byte)(storeys < 1 ? 1 : storeys > 255 ? 255 : storeys);
    }

    /// <summary>Shrinks two setbacks until they leave at least one Tile between them.</summary>
    private static void Trim(int span, ref int low, ref int high)
    {
        while (low + high >= span)
        {
            if (high > low)
            {
                high--;
            }
            else
            {
                low--;
            }
        }
    }
}

/// <summary>
/// The <c>[trips]</c> table — <b>what a Ruleset says about travelling</b>: what a crossing costs
/// (<c>adr/0074</c>) and where the Commute Budget's three rungs fall (<c>adr/0095</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>The Budget is three edges and only the last one refuses</b> (<c>adr/0095</c>).
/// <see cref="Fast"/> and <see cref="Moderate"/> grade a commute that happens anyway;
/// <see cref="CommuteBudget"/> is the <em>ceiling</em>, and it alone produces
/// <see cref="Movement.TripFate.ExceededCommuteBudget"/>. The reason is that
/// <c>adr/0017</c>'s satisficing rule is supposed to be graded and a single threshold makes a cliff
/// of it: a city whose commutes creep from twelve minutes to nineteen reports <b>zero</b>, and then
/// reports a cliff, arriving exactly when <c>01 §4</c>'s spatial fix has stopped being cheap.
/// </para>
/// <para>
/// <b>The three are all-or-nothing.</b> A Ruleset states every rung or no Budget at all — there is no
/// ceiling without grading, because a default for either lower rung would be the thing
/// <c>adr/0052</c> forbids, a hash-bearing number chosen because the schema wanted one. The loader
/// refuses a set that is not strictly increasing.
/// </para>
/// <para>
/// <b>Four numbers, all hash-bearing, and the ceiling is unset in a different sense from the
/// rest.</b> The crossing cost
/// is <em>chosen with a named ratifier</em> under <c>adr/0052</c> — a candidate value the first long
/// run reports the walk-Leg distribution at, against zero. The Commute Budget cannot be chosen the
/// same way, because it is a <b>percentile of a distribution that does not exist until commutes
/// do</b>, and picking one now would fabricate the thing the milestone exists to measure.
/// </para>
/// <para>
/// <b>So an omitted budget means there is no ceiling, and that is a stated city rather than a
/// placeholder.</b> Session F's finding is the constraint: <i>a placeholder whose value sits inside
/// the range of legitimate answers cannot announce itself</i>. Every minute count is a legitimate
/// budget, so no minute count can mean <i>unset</i> — <see cref="TravelTime.Impassable"/> can,
/// because it is outside the range and nothing can author it. A city with no Budget refuses no Trip
/// for its length, <see cref="Movement.TripFate.ExceededCommuteBudget"/> stays structurally
/// unreachable, and the Census says so. <b>That is also the only city in which the unconditioned
/// cost distribution can be measured</b>, since a Budget in force censors the distribution it would
/// be a percentile of.
/// </para>
/// <para>
/// <b>The absent table means the city has no Trip model at all</b>, which is <c>[roads]</c>'s
/// polarity rather than <c>[layers]</c>'s. It is carried as an impassable <em>crossing</em> rather
/// than as a flag because every other optional table has a key that cannot legitimately be zero and
/// this one does not: zero is a perfectly good crossing cost — it is rung 1, what the corpus had by
/// omission — so <c>crossing == 0</c> could never have meant <i>absent</i>. Under the sentinel a
/// consumer that skips the refusal produces an impassable Leg rather than a silently free crossing,
/// which fails loudly in the direction <c>HONEST DEGRADATION</c> asks for.
/// </para>
/// </remarks>
/// <param name="CrossingCost">
/// What it costs on foot to reach the other side of a Segment. <b>Charged exactly when two Addresses
/// share a Segment and differ in side</b> (<c>adr/0074</c>) and silent everywhere else, because
/// <i>the same side</i> stops meaning anything once a route turns a corner.
/// </param>
/// <param name="Fast">
/// The top of the <see cref="CommuteRung.Fast"/> band. <b>Refuses nothing</b> — it is where the
/// grading starts, not where anything fails.
/// </param>
/// <param name="Moderate">
/// The top of the <see cref="CommuteRung.Moderate"/> band, and equally toothless. A commute above it
/// and below the ceiling is <see cref="CommuteRung.Unsavoury"/> and still happens.
/// </param>
/// <param name="CommuteBudget">
/// <b>The ceiling</b>, and the only one of the three edges that produces a Trip Fate: the line
/// between a Trip that completes and one whose Fate is <i>exceeded commute budget</i>, or
/// <see cref="TravelTime.Impassable"/> for a city that has no such line.
/// </param>
public readonly record struct TripRuleset(
    TravelTime CrossingCost, TravelTime Fast, TravelTime Moderate, TravelTime CommuteBudget)
{
    /// <summary>
    /// A Ruleset whose city does not travel. <b>Not <c>default</c></b> — see the type's remarks: a
    /// zeroed crossing cost is a legitimate authored value, so absence needs the sentinel.
    /// </summary>
    public static TripRuleset None => new(
        TravelTime.Impassable, TravelTime.Impassable, TravelTime.Impassable, TravelTime.Impassable);

    /// <summary>Whether there is a Trip model at all.</summary>
    public bool Runs => !CrossingCost.IsImpassable;

    /// <summary>Whether a Trip's length can make it fail.</summary>
    public bool HasCommuteBudget => !CommuteBudget.IsImpassable;

    /// <summary>
    /// Whether a Trip costing <paramref name="cost"/> is one this city's people will make.
    /// </summary>
    /// <remarks>
    /// <b>An impassable cost answers <c>false</c> and it is not over budget</b> — it is no route, a
    /// different Fate with a different diagnosis, and the caller tests for it first. Answering
    /// <c>false</c> here as well is a backstop rather than the meaning: a caller that forgot must not
    /// send somebody down a route that does not exist.
    /// </remarks>
    public bool WithinBudget(TravelTime cost) => !cost.IsImpassable && cost <= CommuteBudget;

    /// <summary>
    /// Which band <paramref name="cost"/> falls in, or <c>false</c> when it is over the ceiling or
    /// has no route at all.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The rung is derived from the cost every time it is asked for and is never stored</b>
    /// (<c>adr/0095</c>). It is a function of a Trip's cost and the Ruleset in force, and the Ruleset
    /// is hot-reloadable, so a stored rung would be <c>adr/0064</c>'s frozen-at-construction defect
    /// on a third axis: retuning a rung would grade the commutes made after the reload and leave
    /// every standing one carrying the old file's opinion.
    /// </para>
    /// <para>
    /// <b>Failing for <em>no route</em> and for <em>over the ceiling</em> in the same way is safe
    /// here and would not be at the Trip's write site.</b> This answers <i>is there a rung</i>, and
    /// there is no rung for either; <see cref="Movement.TripEngine"/> separates them because they are
    /// different Fates with different diagnoses, and it tests for impassability first.
    /// </para>
    /// </remarks>
    public bool TryRung(TravelTime cost, out CommuteRung rung)
    {
        rung = CommuteRung.Fast;

        if (!WithinBudget(cost))
        {
            return false;
        }

        rung = cost <= Fast ? CommuteRung.Fast
            : cost <= Moderate ? CommuteRung.Moderate
            : CommuteRung.Unsavoury;

        return true;
    }
}

/// <summary>
/// The <c>[traffic]</c> table — <b>what a Segment costs to drive when other people are on it</b>.
/// The volume-delay function, and it is BPR (<c>CONTEXT.md</c> → Volume-Delay Function).
/// </summary>
/// <remarks>
/// <para>
/// <b><c>free_flow × (1 + α(v/c)^β)</c>, evaluated on one Segment's own volume over its own
/// capacity.</b> <c>03 §3.2</c>'s whole argument for the fidelity ladder is that this formula is used
/// <em>only where it is strong</em> — unstressed Segments, where it sits near free-flow — and that the
/// saturated regime, where a memoryless function of one Segment cannot represent queueing or
/// spillback, is handled by the Microscopic tier instead.
/// </para>
/// <para>
/// ⚠ <b>The units do not match and the conversion is the load-bearing part.</b>
/// <see cref="Space.RoadSegmentTable.CapacityPerDay"/> counts Vehicles <em>passing</em> — a flow —
/// and <see cref="Space.RoadSegmentTable.VolumeForward"/> counts Vehicles <em>present</em> — a stock.
/// BPR's ratio is flow over flow. What converts one to the other is <c>adr/0041</c>'s own assumption
/// that <b>a vehicle crosses about one Segment per Tick</b>, which makes *present this Tick* and
/// *passing this Tick* the same number, so the denominator is <b>capacity per Tick</b>. That is exact
/// at the shipped figures rather than approximate: a Street's 3,600 Vehicles an hour is one a second,
/// a Tick is 42.1875 s (<c>adr/0094</c>), and <c>86,400 ÷ 2,048 = 42.1875</c>. ***The unit of a
/// quantity is not its denomination*** — the two columns are both in Vehicles and belong to different
/// kinds.
/// </para>
/// <para>
/// ⚠ <b>The crossing rate that licenses it is <em>measured at 0.79–0.83</em>, not 1.0</b> (S2 R2a,
/// reported free-flow and at the morning peak). So the ratio is overstated by about a fifth and the
/// VDF reads slightly busier than the city is. Recorded rather than corrected, because a correction
/// factor here would be a fourth hash-bearing number with no ratifier at all, and the direction is
/// conservative — it promotes sooner, which is the side <c>03 §3.4</c>'s self-correction argument
/// wants to err on.
/// </para>
/// <para>
/// <b>The three numbers have a <em>source</em> and are still unratified.</b> α = 0.15 and β = 4 are
/// textbook BPR and are what S2 ran; ⚠ the clamp is recoverable from S2 R8.0's own published figure —
/// *"an arc at the clamp costs **39.4×** free-flow"* — since <c>1 + 0.15 × 4⁴ = 39.4</c> exactly, so
/// S2's clamp was <c>v/c = 4</c>. <b>A source is not a ratification</b>: S2 is a synthetic harness
/// and every figure in this corpus that moved from a fixture to a real world moved the same way.
/// <c>adr/0052</c>, and the row is in <c>plans/0002</c> §D.
/// </para>
/// <para>
/// ⚠ <b>Past the clamp the multiplier is constant, and that is a blindness rather than a safeguard.</b>
/// S2 R8.3 measured it directly: above the ceiling *the router cannot tell a bad jam from a
/// catastrophic one*, and the share of readings past it is the column that showed Sight earning its
/// keep. The clamp exists because <c>β = 4</c> is a quartic and an unclamped <c>v/c</c> of 10 costs
/// 1,501× free-flow, which is positive feedback — a jammed arc's Travellers dwell longer, so its
/// volume rises further.
/// </para>
/// </remarks>
/// <param name="Alpha">BPR's α. The delay at exactly capacity, as a fraction of free-flow.</param>
/// <param name="Beta">BPR's β. The exponent, a small whole number.</param>
/// <param name="Clamp">The largest <c>v/c</c> the function will read. Above it, cost is constant.</param>
public readonly record struct TrafficRuleset(Ratio Alpha, int Beta, Ratio Clamp)
{
    /// <summary>
    /// A Ruleset whose roads never slow down.
    /// </summary>
    /// <remarks>
    /// <b>Free-flow everywhere is the meaning of omission</b>, on <see cref="JobRuleset.None"/>'s
    /// polarity — and here it is also the behaviour every Ruleset had before 5c task 6, so a file that
    /// states no <c>[traffic]</c> keeps exactly the city it had.
    /// </remarks>
    public static TrafficRuleset None => default;

    /// <summary>Whether this city's roads slow down at all.</summary>
    public bool Runs => Beta > 0;

    /// <summary>
    /// What a Segment costs to traverse at <paramref name="load"/>, given its free-flow time.
    /// </summary>
    /// <remarks>
    /// <b>Integer-only and left-to-right</b>: the power is <see cref="Beta"/> repeated
    /// <see cref="Ratio"/> multiplications rather than a call to anything, because there is no
    /// <c>Math.Pow</c> in this project and a Q16.16 multiply is the whole of what is needed for an
    /// exponent that is a small whole number.
    /// </remarks>
    public TravelTime Apply(TravelTime freeFlow, Ratio load)
    {
        if (!Runs || freeFlow.IsImpassable || load <= Ratio.Zero)
        {
            return freeFlow;
        }

        Ratio ratio = load > Clamp ? Clamp : load;
        Ratio power = ratio;

        for (int i = 1; i < Beta; i++)
        {
            power *= ratio;
        }

        return freeFlow * (Ratio.One + (Alpha * power));
    }
}

/// <summary>
/// The <c>[parking]</c> table — <b>how far a driver will walk from a Car Park</b> (<c>adr/0009</c>,
/// milestone 7 task 2).
/// </summary>
/// <remarks>
/// <para>
/// <b>One number, and it is the shed's whole shape.</b> A Parking Shed is the ordered set of Car
/// Parks within this reach of a Building's pedestrian Access Point; arrival takes the nearest with
/// space, and the walk from it is a Leg. So the radius decides which Car Park a car takes, which
/// decides the walk Leg, which counts against the Commute Budget, which decides whether the Trip
/// fails — <b>hash-bearing</b> by four steps, and unratified since 2018-era prose.
/// </para>
/// <para>
/// <b>Authored in metres and stored in <see cref="Tiles"/>, and the unit was a decision.</b> Every
/// measurement this corpus holds about the quantity is in metres — S2 R5.6's <em>110 Car Parks found
/// at 400 m against 596 at 800 m</em> — so a key in metres is the one a reader can check against the
/// evidence without converting, which is <c>plans/0012</c> <b>Cause 5</b>'s reading half: quote the
/// sentence, not the digits. ⚠ <b>Minutes were the live alternative and were refused</b>: the shed's
/// bound is stated in the Commute Budget's currency, which would have made the upper bound a refusal
/// rather than a sentence — but a key in minutes invites the one derivation
/// <c>adr/0083</c> forbids by name (<em>five minutes at 5 km/h is 417 m</em>), and it would make shed
/// membership move when a designer retunes <c>walk_speed_kph</c>. <b>A radius in metres is the same
/// set of Car Parks however fast anybody walks.</b>
/// </para>
/// <para>
/// ⚠ <b><c>adr/0083</c>'s upper bound is stated and not enforced, and a guard for it was written and
/// withdrawn.</b> A shed wider than the Commute Budget's walk allowance has outer Car Parks that can
/// never be taken — but the Budget is a ceiling on a <b>whole journey</b> and a parking walk is one
/// <b>Leg</b> inside it, so the only non-arbitrary threshold available is the whole Budget, which is
/// far looser than the real constraint. ***A bound stated as a constraint on choosing a number is not
/// thereby a predicate over two files.*** It lives in <c>plans/0002</c> §D2 and in
/// <c>minimal.toml</c>'s header.
/// </para>
/// </remarks>
/// <param name="RadiusMetres">
/// How far a driver will walk from a Car Park, in metres, as authored. <b>Kept as authored rather
/// than only as <see cref="Radius"/></b>: a diagnostic that reported a rounded Tile count would be
/// reporting a number the designer never wrote, and reload comparison is against the file.
/// </param>
/// <param name="Stalls">
/// The stall and aisle sizes a car-park centre's surface car park is laid out with.
/// </param>
public readonly record struct ParkingRuleset(
    int RadiusMetres, int ShedKeeps, Space.StallSizes Stalls = default)
{
    /// <summary>
    /// A Ruleset whose cities have no Parking Shed.
    /// </summary>
    /// <remarks>
    /// <b>Absence is the unset spelling, on <see cref="HouseholdRuleset.None"/>'s rule.</b> Every
    /// radius in range means something — a small one is a city of driveways, a large one a city of
    /// long walks — so no value inside the range can do duty as <em>unset</em>, and the absence has
    /// to be the absence of the table. A file that states <c>[parking]</c> must state the radius.
    /// </remarks>
    public static ParkingRuleset None => default;

    /// <summary>Whether this city has a Parking Shed at all.</summary>
    public bool Runs => RadiusMetres > 0;

    /// <summary>
    /// The reach, in <see cref="Tiles"/> — what the shed is actually built against.
    /// </summary>
    /// <remarks>
    /// <b>Rounded up</b> (<see cref="Tiles.FromMetres"/>), because a radius is a reach and a shed
    /// silently shorter than its file says is supply the city has and cannot find.
    /// </remarks>
    public Tiles Radius => Tiles.FromMetres(RadiusMetres);

    /// <summary>
    /// How many Car Parks a Building's shed holds — the nearest <see cref="ShedKeeps"/> of them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This and <see cref="RadiusMetres"/> are not two knobs for one thing, and which one binds is
    /// a property of the world rather than of the file.</b> The <b>cap bounds the work</b> and binds
    /// where supply is dense; the <b>radius bounds the walk</b> and binds where supply is sparse —
    /// because with fewer than this many Car Parks in reach the kept set never fills, the ball's early
    /// exit never fires, and it walks the whole radius. Measured on a generated city at 400 m, the
    /// <em>minimum</em> over every Building is 35 Car Parks in range, so there the cap binds at every
    /// door and the radius binds nowhere. A player's thinly-built edge is the other case.
    /// </para>
    /// <para>
    /// ⚠ <b>World-creation, and it must not be hot-reloadable</b>, on <c>[layers] kernel_metres</c>'
    /// precedent: the shed table is fixed-width, so a reload that changed this would reallocate every
    /// shed in the city.
    /// </para>
    /// </remarks>
    public int Keeps => ShedKeeps;
}
