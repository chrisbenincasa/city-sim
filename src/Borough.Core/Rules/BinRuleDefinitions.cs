namespace Borough.Core.Rules;

using Borough.Core.Arithmetic;
using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Space;
using Borough.Core.Tables;

/// <summary>
/// Where a Bin Rule's term is drawn from or written to. <c>02 §4.1</c>'s four, and there are four.
/// </summary>
/// <remarks>
/// <para>
/// <b>There is no proximity scope.</b> Nearest-first selection among nearby options — a Parking Shed,
/// an Amenity set, a Provider List — always belongs to something that moves. <em>Movers choose;
/// Rules transform.</em> The one non-local scope is the District Pool, and a District is bounded by
/// where transport can be <em>ignored</em> where a shed is bounded by where it must be
/// <em>measured</em>, so the two radii cannot coincide.
/// </para>
/// <para>
/// <b>A scope answers <em>whose is it</em>, not <em>where do I look</em></b> (<c>adr/0050</c>). A
/// <see cref="Local"/> term is free because the Bin already belongs to the Building; a term crossing
/// an <b>ownership boundary</b> is a <b>trade</b>, and the Good moves one way while money moves the
/// other at the prevailing price. <b>No payment is ever authored in a Rule</b> — the price is
/// emergent, the quantity is the term's amount, and the counterparty follows from the scope — which
/// is what lets a term's amount stay a fixed integer permanently, since a derived apply count
/// provably cannot express a variable <em>rate</em>: the count cancels out of a ratio.
/// </para>
/// </remarks>
public enum Scope : byte
{
    /// <summary>Bins on the Building running the Rule. <b>Free — the Bin is already its own.</b></summary>
    Local = 0,

    /// <summary>
    /// Bins on the Building's District Pool. Requires road connectivity.
    /// </summary>
    /// <remarks>
    /// <b>A market, not a wider Bin lookup</b> (<c>adr/0050</c>). This term crosses an ownership
    /// boundary, so it is a purchase settled atomically with the Rule: the Rule fails on the Pool Bin
    /// when the District is out of stock and on the <em>money</em> Bin when the buyer cannot afford
    /// it, which is <c>adr/0024</c>'s bankruptcy-versus-starvation diagnosis falling out of the wait
    /// list rather than needing a mechanism. Implementing it as a lookup ships an unconserved economy.
    /// </remarks>
    Pool = 1,

    /// <summary>City-wide Bins — the treasury, aggregate statistics.</summary>
    Global = 2,

    /// <summary>
    /// Map Layer cells under the footprint. <b>Write-only</b>, and therefore never a Bin.
    /// </summary>
    /// <remarks>
    /// It appears here because a Ruleset author writes <c>scope = "map"</c>, and nowhere else: a map
    /// term is a <see cref="MapEmission"/> rather than a <see cref="Term"/>, because a Layer cell has
    /// no capacity to exceed, so a map output can never fail and no Rule ever waits on one.
    /// </remarks>
    Map = 3,
}

/// <summary>
/// Which Readout a derived apply count reads. A dense small integer.
/// </summary>
/// <remarks>
/// <b>The readable set is declared in the simulation</b> (<c>02 §4.1</c>), so this enumeration is the
/// core's and the names are <c>Borough.Formats</c>'s. That inversion is what discharges
/// <c>LEGIBLE CAUSE</c> by construction rather than by reference: no Rule can act on a quantity the
/// player has no way to inspect, because the declaration <em>is</em> what an inspector reads.
/// <b>Slice 7 task 7 populates it; until then every <c>derived</c> name refuses, which is correct
/// rather than provisional — no Readouts are declared, so none can be named.</b>
/// </remarks>
public readonly record struct ReadoutId(ushort Raw)
{
    /// <summary>No Readout. The apply count is a band instead.</summary>
    public static ReadoutId None => new(0);

    /// <summary>True when this names no Readout.</summary>
    public bool IsNone => Raw == 0;
}

/// <summary>
/// Which reportable condition a chain's terminal records. A dense small integer.
/// </summary>
/// <remarks>
/// <b>A Rule that carries one is a reporting terminal, and that is the whole discriminator.</b>
/// <c>02 §4.1</c>: a terminal <em>records a condition and leaves the chain failed</em>. Were it an
/// ordinary Rule it would succeed — recording has no input that can be short — and re-arm the head on
/// <c>rate</c>, walking the whole chain every <c>rate</c> Ticks for as long as the shortage lasts.
/// That is the polling cost subscription exists to remove, reintroduced through the last link, and
/// the corpus's own worked example contained it.
/// </remarks>
public readonly record struct ConditionId(ushort Raw)
{
    /// <summary>Not a reporting terminal.</summary>
    public static ConditionId None => new(0);

    /// <summary>True when this Rule records no condition.</summary>
    public bool IsNone => Raw == 0;
}

/// <summary>Which Bin a term addresses: a scope and a Resource, and nothing else.</summary>
/// <remarks>
/// <b>The unit the <c>fills</c> refusal is computed over.</b> <c>adr/0045</c>: a fallback chain is a
/// source ladder over <em>one Bin</em>, so what a link must relieve is a scope-and-Resource pair, not
/// a quantity. Separating it from <see cref="Term"/> is what lets that check be set arithmetic.
/// </remarks>
public readonly record struct BinRef(Scope Scope, ResourceId Resource);

/// <summary>One input or output of a Bin Rule: which Bin, and how much per application.</summary>
public readonly record struct Term(BinRef Bin, int Amount)
{
    /// <summary>
    /// When set, <see cref="Amount"/> is a quantity per Day rather than per application, and the
    /// engine derives the whole units this firing takes from <c>BinTable.Progress</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A daily quantity need not divide evenly across a Rule's firings, and this is what carries
    /// the shortfall.</b> A Rule firing every <c>rate</c> Ticks fires <c>Ticks.PerDay / rate</c>
    /// times a Day, so three units a Day over eight firings is neither zero nor eight. The remainder
    /// lives on the Bin because the grain the quantity is stated at is the actor and the consumed
    /// Good, which is <c>BinTable</c>'s row.
    /// </para>
    /// <para>
    /// ⚠ <b>Inputs only, and never <see cref="Scope.Pool"/>.</b> A purchase settles three deltas
    /// against a market row rather than drawing one Bin down, so it has no single Bin to carry a
    /// remainder. <see cref="RuleEngine"/> refuses both rather than reading the flag as per
    /// application.
    /// </para>
    /// <para>
    /// <b>An init property rather than a positional parameter</b>, on
    /// <see cref="RuleDefinition.Tenancy"/>'s precedent: false is the behaviour of every Ruleset
    /// written before this existed, so the existing construction sites all state it already.
    /// </para>
    /// </remarks>
    public bool PerDay { get; init; }
}

/// <summary>
/// A write to a Map Layer cell under the Building's footprint.
/// </summary>
/// <remarks>
/// <b>Its own type rather than a <see cref="Term"/> with a funny scope</b>, because <c>02 §4.1</c>
/// makes it a different kind of thing: a Layer cell has no capacity, so this cannot fail, cannot be
/// subscribed to, and cannot appear as an input. Spelling it as a Bin term with <c>Scope.Map</c>
/// would have made all three of those runtime checks instead of unrepresentable states.
/// </remarks>
public readonly record struct MapEmission(Layer Layer, int Amount)
{
    /// <summary>
    /// Whether a Rule may emit into <paramref name="layer"/> at all.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Only pollution accumulates from a source.</b> Land value is chased towards a target and
    /// Sealing is a property of a footprint, so neither is a quantity a Rule adds per application —
    /// which makes <c>layer = "land-value"</c> in a Rule's outputs a sentence with no meaning rather
    /// than a value out of range.
    /// </para>
    /// <para>
    /// <b>It lives here so that the loader and the engine cannot disagree.</b> The refusal belongs at
    /// the parse site under <c>adr/0048</c>, and the engine keeps its own throw as a backstop; a
    /// predicate stated twice is two predicates, and the one that drifts is the one nobody runs.
    /// </para>
    /// </remarks>
    public static bool IsEmittable(Layer layer) => layer == Layer.IndustrialPollution;
}

/// <summary>
/// How many times one Rule evaluation applies: a band, or a count derived from a Readout.
/// </summary>
/// <remarks>
/// <para>
/// <b>Either <c>{min, max}</c> or <c>derived</c>, never both</b> (<c>02 §4.1</c>), and the two
/// factories are what make that structural. Admitting both on one Rule would collide their failure
/// semantics: below <c>min</c> is a failure and a derived zero is a <em>success</em>.
/// </para>
/// <para>
/// <b><c>min = max</c> is the fixed case, not a second mechanism.</b> One form spells both, and which
/// a Rule uses is a modelling decision fixed at design time — <em>greedy when the actor works through
/// its stock, fixed when the actor owes a quantum.</em> A bakery bakes the flour it has; Upkeep draws
/// a defined quantum and must never draw more because the treasury happens to be full.
/// </para>
/// </remarks>
public readonly record struct ApplyCount
{
    private ApplyCount(int min, int max, ReadoutId derived, int percent)
    {
        Min = min;
        Max = max;
        Derived = derived;
        Percent = percent;
    }

    /// <summary>The floor. Below it the Rule fails and subscribes. Meaningless when derived.</summary>
    public int Min { get; }

    /// <summary>The ceiling. Meaningless when derived.</summary>
    public int Max { get; }

    /// <summary>The Readout <c>n</c> is computed from, or <see cref="ReadoutId.None"/>.</summary>
    public ReadoutId Derived { get; }

    /// <summary>
    /// The percentage of the Readout applied, <c>100</c> being one application per unit. Meaningless
    /// when banded.
    /// </summary>
    /// <remarks>
    /// <b>A percentage rather than a general ratio, because that is the shape <c>02 §4.1</c> names</b>
    /// — <em>"15% of gross income is one unit of money applied <c>gross_income × 15 / 100</c>
    /// times"</em>, and <c>CONTEXT</c> → Policy prefers percentages to flat amounts for the same
    /// reason: <em>a percentage is an apply count; a flat amount is an amount.</em> A designer needing
    /// a finer scale than one part in a hundred is the trigger for widening this, and it should widen
    /// to an explicit numerator and denominator rather than to an expression.
    /// </remarks>
    public int Percent { get; }

    /// <summary>Whether <c>n</c> is consulted rather than bounded.</summary>
    public bool IsDerived => !Derived.IsNone;

    /// <summary>A greedy or fixed count: apply as often as the inputs allow, within the band.</summary>
    public static ApplyCount Band(int min, int max) => new(min, max, ReadoutId.None, 0);

    /// <summary>A count computed from a Readout. Integer arithmetic, no expression language.</summary>
    /// <param name="readout">The declared Readout to consult.</param>
    /// <param name="percent">Percentage of it to apply; <c>100</c> is once per unit.</param>
    public static ApplyCount From(ReadoutId readout, int percent = 100) =>
        new(0, 0, readout, percent);
}

/// <summary>
/// The ceiling on a Bin: a finite number of units, or none at all.
/// </summary>
/// <remarks>
/// <b>An explicit unbounded rather than a large sentinel</b>, which <c>CONTEXT</c> → Resource asks for
/// by name. The distinction is not fussiness: a designer reading <c>capacity = 2147483647</c> cannot
/// tell a ceiling from its absence, and a designer *writing* it has authored a number that is nearly
/// a leak. Held as <see cref="int.MaxValue"/> underneath so that <c>capacity − level</c> — the form
/// <c>CONTEXT</c> prescribes precisely so it cannot overflow — stays one subtraction with no branch.
/// </remarks>
public readonly record struct BinCapacity
{
    private BinCapacity(long units, bool unbounded)
    {
        Units = units;
        IsUnbounded = unbounded;
    }

    /// <summary>
    /// The ceiling in units. <b>Meaningful even when unbounded, which is <c>adr/0065</c>.</b>
    /// </summary>
    /// <remarks>
    /// The old wording here was <em>meaningless, and never authored, when unbounded</em>, and it was
    /// half true: never authored is still right, and meaningless was the sentence that let a sentinel
    /// escape. <c>adr/0031</c> asked for an explicit unbounded marker precisely so that <em>a very
    /// large number pretending to be a bound</em> would not reach anything that divides by it, and it
    /// escaped anyway — <see cref="Borough.Core.Rules.BinTable.Create"/> writes this and drops
    /// <see cref="IsUnbounded"/>, so every consumer downstream has only ever seen the sentinel.
    /// <b>Under <c>adr/0065</c> the sentinel is honest instead of hidden</b>: there is no unbounded,
    /// only a ceiling far enough away that approaching it is a defect rather than a design limit, and
    /// <see cref="long.MaxValue"/> is ~10⁸× beyond any plausible city total.
    /// </remarks>
    public long Units { get; }

    /// <summary>Whether this Bin has no ceiling a Ruleset authored.</summary>
    public bool IsUnbounded { get; }

    /// <summary>A Bin with no ceiling, which is every Money Bin and nothing else.</summary>
    public static BinCapacity Unbounded => new(long.MaxValue, unbounded: true);

    /// <summary>A Bin holding at most <paramref name="units"/>.</summary>
    public static BinCapacity Of(long units)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(units);
        return new BinCapacity(units, unbounded: false);
    }
}

/// <summary>
/// Whose level a Bin holds. <b>The premises declare every Bin's capacity either way</b>
/// (<c>adr/0141</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>It is a property of the Bin and not of the Building</b>, which is what makes one kind able to
/// declare both: <c>rulesets/minimal.toml</c>'s dwelling keeps <c>repairs</c> — the roof — and hands
/// <c>sundries</c> to whoever lives there. The test is <c>CONTEXT.md</c> → Building's, stated as a
/// question about leaving: ***does the Bin empty when the tenant goes?*** Flour goes with the baker;
/// the roof does not.
/// </para>
/// <para>
/// ⚠ <b>Capacity does not move with it</b> (<c>adr/0141</c>, and it is the half found by trying to
/// route around it). <see cref="Borough.Core.Entities.World.CreateBin"/> reads its ceiling from the
/// <em>building</em> kind at the creation site, and neither a Household nor a Business has a kind
/// byte to read one from. ***A shop holds what fits in the shop, and what is in it is the
/// shopkeeper's.***
/// </para>
/// <para>
/// <b><see cref="Premises"/> is zero so that absence is the shipped behaviour.</b> Every Bin in
/// every Ruleset written before this existed belongs to its Building, and a defaulted enum saying so
/// is the difference between a migration and a rewrite.
/// </para>
/// </remarks>
public enum BinTenancy : byte
{
    /// <summary>The Building's own. It stays when the tenant leaves.</summary>
    Premises = 0,

    /// <summary>The Occupant's. <b>It leaves with them</b>, which is the whole definition.</summary>
    Occupant = 1,

    /// <summary>
    /// The Business tenanting the premises'. <b>A second Occupant and not a second kind of
    /// premises</b> (<c>adr/0147</c>, <c>adr/0166</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b><see cref="Occupant"/> could not simply be widened to cover it, and
    /// <c>rulesets/minimal.toml</c> is why.</b> That file's <c>dwelling</c> kind declares an occupant
    /// Bin, two occupant Rules <em>and</em> <c>business = "shop"</c>, so under <c>adr/0148</c> one
    /// kind holds a Household occupant and a Business occupant in the same Building, taking two of
    /// the same four <c>occupants</c> slots. ***A two-valued tenancy would have given every
    /// instantiated shop a larder and a <c>consume</c>***, on every shipped world, silently.
    /// </para>
    /// <para>
    /// ⚠ <b>A money Resource may be declared with this owner and no <c>capacity</c>, and such a
    /// declaration opens no Bin</b> — <c>World.OpenBalance</c> still does, at <c>long.MaxValue</c>.
    /// It exists so the tenancy derivation has something to look up for a term addressing money,
    /// which is <c>adr/0166</c>'s whole decline half: a money Bin is never declared, so
    /// <c>RulesetLoader.ApplyTenancies</c> found no declaration and fell through to
    /// <see cref="Premises"/> — ***deriving the bankruptcy Rule to the landlord***, silently rather
    /// than by refusal. <b>The alternative was an <c>owner</c> key on a <c>[[rule]]</c>, which
    /// <c>adr/0141</c> refuses by name and <c>rulesets/taxed.toml</c>'s header quotes.</b> ***The
    /// oddity of a declaration that allocates nothing is the price of leaving that ADR alone***, and
    /// it is <c>plans/0044</c> open decision 4, settled rather than stumbled into.
    /// </para>
    /// </remarks>
    Business = 2,
}

/// <summary>
/// One Bin a Building kind is given when it is built: which Resource, its capacity, and whose level
/// it is.
/// </summary>
/// <remarks>
/// <b>The kind declares an Occupant's Bin as well as its own, and that is not a contradiction.</b>
/// <c>adr/0141</c> splits <em>who declares the ceiling</em> from <em>who holds the level</em>, and
/// this type is the first place both appear together: the premises answer the first for every Bin on
/// the Lot, and <see cref="Tenancy"/> answers the second.
/// </remarks>
public readonly record struct BinDeclaration(
    ResourceId Resource, BinCapacity Capacity, BinTenancy Tenancy = BinTenancy.Premises);

/// <summary>
/// One Bin Rule, as ids and integers. The slices index into <see cref="Ruleset"/>'s flat arrays.
/// </summary>
public readonly record struct RuleDefinition(
    byte Kind,
    uint Rate,
    ApplyCount Apply,
    RuleId OnFail,
    bool HasFills,
    BinRef Fills,
    ConditionId Reports,
    int InputFirst,
    int InputCount,
    int OutputFirst,
    int OutputCount,
    int EmissionFirst,
    int EmissionCount)
{
    /// <summary>Whether this Rule records a condition and leaves the chain failed.</summary>
    public bool IsTerminal => !Reports.IsNone;

    /// <summary>
    /// Whose Rule this is: the premises', the Household Occupant's, or the Business Occupant's.
    /// <b>Derived from the Rule's own <see cref="Scope.Local"/> terms, never authored</b>
    /// (<c>adr/0141</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Derived rather than authored because the Bins already answer it.</b> <c>adr/0141</c>
    /// declined to split Rules from their Bins — *"a Rule whose Bins all belong to a tenant is a
    /// tenant's Rule wearing the premises' name"* — so an <c>owner</c> key on a <c>[[rule]]</c> would
    /// be a second, authorable statement of a fact the terms already make, and the failure mode of
    /// two statements of one fact is that they disagree. <b>The loader computes it and refuses a Rule
    /// whose local terms disagree</b>, which is <c>adr/0050</c> at the parse site: a term crossing an
    /// ownership boundary is a <em>trade</em>, and a trade is <see cref="Scope.Pool"/> rather than a
    /// second <see cref="Scope.Local"/>.
    /// </para>
    /// <para>
    /// <b>A Rule with no local term at all is the premises'.</b> Nothing about it leaves with a
    /// tenant, and the alternative — refusing it — would refuse a Rule that only emits into a Map
    /// Layer, which is a coherent thing for a building to do.
    /// </para>
    /// <para>
    /// <b>An init property rather than a positional parameter</b>, on
    /// <see cref="KindDefinition.CondemnAfterTicks"/>'s precedent and for its reason: the default is the
    /// behaviour of every Ruleset written before this existed, and the forty-odd construction sites
    /// in the test suite are all stating it.
    /// </para>
    /// </remarks>
    public BinTenancy Tenancy { get; init; }
}
