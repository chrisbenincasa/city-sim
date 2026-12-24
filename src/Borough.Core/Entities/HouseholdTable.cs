namespace Borough.Core.Entities;

using Borough.Core.Quantities;
using Borough.Core.Rules;
using Borough.Core.Tables;

/// <summary>
/// People sharing a dwelling and finances. Holds the money, and the member list.
/// </summary>
/// <remarks>
/// <para>
/// <b>Economics is <see cref="Touch.Cold"/> — entirely, and that is adr/0004's concrete case.</b>
/// Income, expenses, savings, purchases made and purchases missed are touched when a Household
/// transacts or when a panel inspects it, never on an ordinary Tick. It is what makes <em>ship with
/// role and routine, leave room for economics</em> real rather than aspirational: the later layer
/// extends a cold set of columns instead of restructuring a hot loop.
/// </para>
/// <para>
/// <b>Unemployment is not a column here.</b> S4 task 2 made it a derived readout — <em>a Household
/// where no contained Citizen holds a job</em> — walked through the member list. Should a profile
/// ever want it cached, it is declared <see cref="Disposition.Derived"/> with an invariant asserting
/// it matches the walk, because a stale bit is a Household that believes it is employed and never
/// seeks work: silent, and hash-bearing.
/// </para>
/// </remarks>
[Table]
public sealed class HouseholdTable
{
    private readonly Rows<Household> _rows;

    /// <summary>
    /// The row allocator, created before the table so an earlier table can address it.
    /// </summary>
    /// <remarks>
    /// <b><see cref="LotTable.Landowner"/> is why this is separable.</b> A Lot names the Household
    /// holding it, a Household names its dwelling and a Building names its Lot, so the three
    /// relations are a cycle and one of the tables cannot be handed the next one's table. The
    /// allocator depends on nothing, so the caller creates it, passes it to <see cref="LotTable"/>
    /// and passes it back here — and both tables still seal at the end of their own constructor,
    /// which is what <c>Rows.Seal</c> asks for.
    /// <para>
    /// ⚠ <b>The two tables must share one allocator.</b> A <see cref="LotTable"/> built on an
    /// allocator no <see cref="HouseholdTable"/> adopts has nowhere for a
    /// <see cref="LotTable.Landowner"/> to point, so a fixture that writes one there gets a handle
    /// that cannot resolve and a Lot that silently reads as city-held.
    /// </para>
    /// </remarks>
    /// <param name="capacity">Initial slot count. 360 Households per 1,000 Citizens, per S4 task 2.</param>
    public static Rows<Household> NewRows(int capacity) =>
        new("household", capacity, Buffering.OneCopy);

    /// <param name="rows">This table's allocator, from <see cref="NewRows"/>.</param>
    /// <param name="buildings">The table this one's dwelling handles address.</param>
    /// <param name="bins">The table this one's balance handles address.</param>
    public HouseholdTable(Rows<Household> rows, BuildingTable buildings, BinTable bins)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(buildings);
        ArgumentNullException.ThrowIfNull(bins);

        _rows = rows;

        Dwelling = _rows.SavedHandle("dwelling", buildings.Rows);
        LifeStage = _rows.Saved<byte>("life_stage");
        StageNext = _rows.Saved<int>("stage_next", Touch.Cold);
        NextStageDay = _rows.Saved<int>("next_stage_day", Touch.Cold);
        DwellingNext = _rows.Derived<int>("dwelling_next");
        PoolSlot = _rows.Derived<int>("pool_slot");
        MemberHead = _rows.Derived<int>("member_head");
        MemberTail = _rows.Derived<int>("member_tail");
        OwnedLotHead = _rows.Derived<int>("owned_lot_head");
        OwnedLotTail = _rows.Derived<int>("owned_lot_tail");
        FamilyCareRow = _rows.Derived<int>("family_care_row");
        ShoppingRow = _rows.Derived<int>("shopping_row");
        BinHead = _rows.SavedHandle("bin_head", bins.Rows);
        BinTail = _rows.SavedHandle("bin_tail", bins.Rows);
        Balance = _rows.DerivedHandle("balance", bins.Rows, reference: Reference.Required);

        // Saved, because nothing else records that a tenant is behind on its rent, and a reload that
        // forgot would restart every arrears clock in the city. ⚠ A debt is NOT negative money
        // (adr/0003), which is why this is its own column rather than a balance allowed below zero:
        // the Bin is a stock and the claim against it is not.
        RentDebt = _rows.Saved<Money>("rent_debt", Touch.Cold);
        RentDebtSinceDay = _rows.Saved<int>("rent_debt_since_day", Touch.Cold);

        // adr/0103's four Needs, and the set is now complete. The first two are BOUGHT -- a Rule
        // firing is the occasion -- and the last two are ATTENDED, where a Household's Trip to a
        // service Building is (adr/0032). ⚠ The two halves are one scalar type and two engines, so
        // they are declared together and written from different places on purpose.
        Sustenance = _rows.Saved<int>("sustenance", Touch.Cold);
        Satisfaction = _rows.Saved<int>("satisfaction", Touch.Cold);
        Education = _rows.Saved<int>("education", Touch.Cold);
        Health = _rows.Saved<int>("health", Touch.Cold);

        // What a Household is DOING, which CONTEXT.md keeps deliberately apart from what it is made
        // of: "Studying and Unemployment are states, not stages -- an In Education Household is 1-2
        // adults with no children, which is a Young Household exactly, so it fails the definition of
        // a stage." This is what stops the stage table accumulating rows that are really occupations.
        State = _rows.Saved<byte>("state", Touch.Cold);
        StateEndsDay = _rows.Saved<int>("state_ends_day", Touch.Cold);

        // Severable, for CitizenTable.Workplace's reason: a university is somebody else's Building and
        // demolishing it while a student is enrolled is the course ceasing to exist, which is a fact
        // about the city rather than a break in the handle.
        University = _rows.SavedHandle(
            "university", buildings.Rows, reference: Reference.Severable);

        // Save origin and choice identity: the gate may disappear, and no city row owns the prospect identity.
        Arrived = _rows.Saved<byte>("arrived", Touch.Cold);
        ArrivalEdge = _rows.Saved<byte>("arrival_edge", Touch.Cold);
        ChoiceIdentity = _rows.Saved<ulong>("choice_identity", Touch.Cold);
        _rows.Seal();
    }

    /// <summary>The slot allocator, the generation counters and the column list.</summary>
    public Rows<Household> Rows => _rows;

    /// <summary>Back-link to this Household's <c>FamilyCareTable</c> row, encoded (slot + 1), or 0.</summary>
    public Column<int> FamilyCareRow { get; }

    /// <summary>Back-link to this Household's <c>ShoppingTable</c> row, encoded (slot + 1), or 0.</summary>
    public Column<int> ShoppingRow { get; }

    /// <summary>
    /// What this Household is doing — see <see cref="Borough.Core.Rules.HouseholdState"/>. <b>A state
    /// and not a Life Stage</b>, and <c>CONTEXT.md</c> → <i>Life Stage</i> says why.
    /// </summary>
    public Column<byte> State { get; }

    /// <summary>The Day <see cref="State"/> ends, where the state has an end.</summary>
    public Column<int> StateEndsDay { get; }

    /// <summary>Where this Household is studying, or the unset handle.</summary>
    public HandleColumn<Building> University { get; }

    /// <summary>
    /// Whether this Household crossed a gate from a counted Outside.
    /// </summary>
    /// <remarks>
    /// Also marks the presence of ChoiceIdentity: zero is a valid prospect identity.
    /// </remarks>
    public Column<byte> Arrived { get; }

    /// <summary>
    /// Which edge this Household came in through, where <see cref="Arrived"/> says it did.
    /// </summary>
    /// <remarks>
    /// Retained if the origin gate is removed; it does not dictate the eventual departure destination.
    /// </remarks>
    public Column<byte> ArrivalEdge { get; }

    /// <summary>
    /// The coordinate this Household's preferences are drawn on, where it arrived with one.
    /// </summary>
    /// <remarks>
    /// Retained through admission and stage changes so housing tastes belong to the same family.
    /// </remarks>
    public Column<ulong> ChoiceIdentity { get; }

    /// <summary>
    /// Whose preferences to draw for the Household in <paramref name="slot"/>.
    /// </summary>
    /// <remarks>
    /// The Arrived flag distinguishes a valid zero prospect identity from a locally formed Household.
    /// </remarks>
    public ulong TasteIdentity(int slot) =>
        Arrived[slot] != 0 ? ChoiceIdentity[slot] : _rows.IdAt(slot);

    /// <summary>
    /// How well fed this Household is. <b>0 is ideal and negative is deficit.</b>
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A relative scalar and not a stockpile</b> (<c>CONTEXT.md</c> → Need, <c>04 §2</c>): it
    /// expresses <em>how well is this Household doing</em>, not how much food it has. The food it has
    /// is an integer in a Bin, and the two must not be confused — <c>04 §2</c> is titled <em>Goods are
    /// absolute; Needs are relative</em> for this reason.
    /// </para>
    /// <para>
    /// ⚠ <b>It falls on a failed occasion and recovers on a met one, and that is the WHOLE
    /// mechanism.</b> <c>04 §6</c> step 6: <em>"The Need is the accumulator … so a dry afternoon and a
    /// dry month are one mechanism at two depths, and nothing else in this chain has to remember
    /// anything."</em> There is no duration under it and no threshold in it —
    /// <c>adr/0102</c> is explicit that a threshold here would be <c>adr/0053</c>'s Failure Pressure,
    /// which is the <em>Building</em> mechanism and exists because abandonment has no actor.
    /// ***A Household has one.***
    /// </para>
    /// <para>
    /// 🔴 <b>NOTHING READS IT YET.</b> The reader is <c>02 §5.4</c>'s comparison against a Hinterland
    /// — <c>adr/0102</c>'s housed Departure, which is milestone 19 and which that ADR says
    /// <em>"inherits a specification rather than a design question"</em>. ⚠ <b>The utility
    /// aggregation form is itself unsettled</b> (<c>02 §5.4</c> files additive against multiplicative
    /// as <em>open</em>), so building a reader here would take an undesigned position. This milestone
    /// builds the accumulator; the comparison arrives after.
    /// </para>
    /// </remarks>
    public Column<int> Sustenance { get; }

    /// <summary>
    /// How well supplied with Consumer Goods this Household is. <b>0 is ideal.</b>
    /// </summary>
    /// <remarks>
    /// <b><see cref="Sustenance"/>'s sibling, differing only in speed.</b> <c>04 §1</c>: <em>"Food
    /// fails fast and hard … Consumer Goods fail slowly and softly."</em> The first chain produces
    /// crises and the second produces decline, which is why <c>NeedRuleset</c> rates them separately.
    /// </remarks>
    public Column<int> Satisfaction { get; }

    /// <summary>
    /// How well schooled this Household's children are. <b>0 is ideal.</b>
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>The first Need fed by ATTENDING rather than by buying</b> (<c>adr/0032</c>), and the
    /// difference is not a detail of plumbing: <see cref="Sustenance"/> moves when a Rule fires on a
    /// Bin, and this moves when somebody makes a <em>journey</em>. So a school across an uncrossable
    /// Arterial is 200 m away and does nothing for the Household beside it — which is the single case
    /// that decided <c>adr/0032</c>, and it is unrepresentable in a Bin.
    /// </para>
    /// <para>
    /// ⚠ <b>Zero here means <em>this world has no schools</em> as readily as it means <em>well
    /// served</em>, and the two are told apart by the Ruleset rather than by the column</b> —
    /// <c>Rules.ServesAny(Need.Education)</c>. That is <see cref="LifeStage"/>'s zero exactly, one
    /// table along, and it is why <c>ServiceEngine</c> asks the Ruleset at its front door instead of
    /// degrading a population that has nothing to attend.
    /// </para>
    /// </remarks>
    public Column<int> Education { get; }

    /// <summary>
    /// How well attended this Household's health is. <b>0 is ideal.</b>
    /// </summary>
    /// <remarks>
    /// <b><see cref="Education"/>'s twin, and <c>adr/0032</c> refuses to file it with fire.</b>
    /// <em>"Health belongs with schools, not with fire. A clinic is visited routinely; it is
    /// Attended. Only fire and police are genuinely insurance, which makes that category two services
    /// out of nine rather than the half the group looked like."</em> One engine serves both.
    /// </remarks>
    public Column<int> Health { get; }

    /// <summary>The column one Need is kept in, or <c>null</c> for <see cref="Need.None"/>.</summary>
    /// <remarks>
    /// <b>One accessor rather than a conditional at each of the four write sites.</b> The set was two
    /// and the ternary each caller wrote was readable; at four it is a chain that has to be got right
    /// in every reader, and a Need silently falling through to <see cref="Satisfaction"/> is a
    /// mis-attribution nothing would report. ⚠ <b>Null rather than a throw</b>, because
    /// <see cref="Need.None"/> is the ordinary answer for almost every Resource in almost every
    /// Ruleset and a caller asking about one is not making a mistake.
    /// </remarks>
    public Column<int>? NeedColumn(Need need) => need switch
    {
        Need.Sustenance => Sustenance,
        Need.Satisfaction => Satisfaction,
        Need.Education => Education,
        Need.Health => Health,
        _ => null,
    };

    /// <summary>The Building this Household lives in.</summary>
    public HandleColumn<Building> Dwelling { get; }

    /// <summary>Which of adr/0011's five Life Stages. Resolved through the Ruleset.</summary>
    /// <remarks>
    /// ⚠ <b>Written on creation and advanced by NOTHING until <c>plans/0046</c> stage 1</b>, which is
    /// what that milestone was opened to fix — the third dead column found in a week, after
    /// <c>Citizens.Age</c> and <c>Citizens.Health</c>. <b>Zero means <em>this world has no
    /// demographics</em></b> rather than <em>stage zero</em>: stage ids run from 1, and a Ruleset
    /// declaring no <c>[[life_stage]]</c> leaves every Household here for ever.
    /// </remarks>
    public Column<byte> LifeStage { get; }

    /// <summary>Link in this Household's Life Stage bucket — see <c>Rules.LifeStageWheel</c>.</summary>
    /// <remarks>
    /// <b><see cref="Disposition.Saved"/> rather than derived, on <c>RuleInstanceTable.QueueNext</c>'s
    /// reasoning and for <c>05 §3</c>'s rule.</b> A list may be derived only if its <em>order</em> is
    /// recoverable and not merely its membership. Membership here is recoverable —
    /// <see cref="NextStageDay"/> names the bucket — but the order within a bucket is arrival order,
    /// and a reload that rebuilt it by walking slots would transition one Day's Households in a
    /// different sequence from the run that saved it. ⚠ <b>That sequence is observable</b>: a
    /// transition draws a new countdown, and a draw taken in a different order lands different
    /// Households on different Days.
    /// </remarks>
    public Column<int> StageNext { get; }

    /// <summary>The Day this Household leaves its current Life Stage.</summary>
    /// <remarks>
    /// <para>
    /// <b>An absolute Day and not a countdown</b>, which is what lets the wheel's bucket be checked
    /// against it rather than trusted. A remaining-Days column would have to be decremented on every
    /// Household every Day — the whole-population scan the wheel exists to avoid — and would carry no
    /// evidence of which bucket it belonged in.
    /// </para>
    /// <para>
    /// ⚠ <b>Meaningless while <see cref="LifeStage"/> is zero.</b> A world with no stage table never
    /// arms a Household, so this column is zero everywhere in thirteen of the shipped files, and
    /// <c>Day 0</c> is not a claim that anything is due then.
    /// </para>
    /// </remarks>
    public Column<int> NextStageDay { get; }

    /// <summary>Link in the dwelling's occupant list.</summary>
    public Column<int> DwellingNext { get; }

    /// <summary>
    /// This Household's position in the Unplaced Pool, <b>plus one</b>; zero means housed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Derived, and rebuilt from the Pool rather than the other way round</b> — the Pool table is
    /// the saved side, because a member is chosen by position and a position has to survive a reload.
    /// This is the reverse index, and it exists for the same reason <see cref="LotTable.BuildingSlot"/>
    /// does: without it, <em>is this Household in the Pool</em> is a walk, and <c>02 §10</c>'s
    /// staggered tier may only ask <c>O(1)</c> questions.
    /// </para>
    /// <para>
    /// <b>Plus-one encoded because a zeroed row must read as <em>housed</em>.</b> Slots are zero-filled
    /// on growth and on free, so position 0 and <em>no position</em> would otherwise be the same value
    /// — and every Household in a freshly grown table would claim to be at the front of the queue.
    /// </para>
    /// </remarks>
    public Column<int> PoolSlot { get; }

    /// <summary>Head of the member list — see <see cref="CitizenTable.MemberNext"/>.</summary>
    public Column<int> MemberHead { get; }

    /// <summary>Tail of the member list.</summary>
    public Column<int> MemberTail { get; }

    /// <summary>Head of the Lots this Household owns — see <see cref="LotTable.OwnerNext"/>.</summary>
    public Column<int> OwnedLotHead { get; }

    /// <summary>Tail of the Lots this Household owns.</summary>
    public Column<int> OwnedLotTail { get; }

    /// <summary>
    /// This Household's money Bin — its balance (<c>adr/0114</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A balance is a Bin because a Bin is the only thing a Rule can blame and wait on.</b> This
    /// was two <c>Saved&lt;Money&gt;</c> columns, <c>money</c> and <c>savings</c>, until milestone 10
    /// task 4c. A Rule short of money held in a column cannot say what stopped it, has no list to
    /// join, is woken by nothing and reports no <c>Blocking</c> — so <c>adr/0050</c>'s bankruptcy
    /// diagnosis, which is the whole payoff, could not be written.
    /// </para>
    /// <para>
    /// <b>The link is here rather than on the Bin, and the asymmetry with a Building has a reason.</b>
    /// A Building holds <em>many</em> Bins because its kind declares many Resources, so it carries a
    /// list and each Bin names it back through <see cref="BinTable.Owner"/>. An actor holds
    /// exactly <em>one</em>, because money is one Resource — so a single saved handle is the whole
    /// relationship, <c>World.FindActorBin</c> is O(1) rather than a list walk, and
    /// <c>World.RebuildDerived</c> has nothing to rebuild. ⚠ <b>A second conserved Resource makes this
    /// wrong and throws by name</b> rather than silently holding the first one; <c>adr/0114</c>'s own
    /// revisit trigger already calls that a decision rather than a detail.
    /// </para>
    /// <para>
    /// ⚠ <b>Unset means the Ruleset in force names no money, not that this Household is broke.</b> A
    /// Bin exists only for a Resource a Ruleset declares, so a balance is conditional on the file —
    /// which a column never was. <see cref="Reference.Required"/> is still right: an unset handle is
    /// not dangling, and a <em>set</em> one whose Bin was freed under a living Household is a defect
    /// <c>Invariant.CrossTableHandleResolves</c> reports for free.
    /// </para>
    /// <para>
    /// ✅ <b><c>savings</c> is deleted rather than moved, and it was never a second account.</b> Every
    /// design sentence about it describes a <em>threshold</em> — <c>adr/0024</c>'s <em>"reserve sized
    /// by its Life Stage"</em>, its revisit trigger's <em>"savings buffer… where velocity is set"</em>
    /// — so a Household has one pool and what varies is how much of it it will spend. The reserve is
    /// derived from Life Stage and the Ruleset in force when something spends money, which is
    /// milestone <b>14</b>. ***A threshold stored as a stock reads as a second account, and every
    /// document that later names the pair inherits it.***
    /// </para>
    /// <para>
    /// 🔴 <b>It is <see cref="Disposition.Derived"/> as of <c>adr/0143</c>, and it used to be saved.</b>
    /// A Household now owns a <em>list</em> of Bins — <see cref="BinHead"/> — and the balance is one
    /// entry in it, so keeping a second saved handle to the same Bin would be two saved facts that can
    /// disagree. It is maintained at the write site and re-derived by <c>World.RebuildDerived</c>,
    /// exactly as a Building's Bin list is. ⚠ <b>The O(1) access it exists for is unchanged</b>; what
    /// moved is which of the two is the truth.
    /// </para>
    /// </remarks>
    public HandleColumn<Bin> Balance { get; }

    /// <summary>
    /// Head of this Household's own Bins. <b>The Household is the owner and this is the truth of it</b>
    /// (<c>adr/0141</c>, <c>adr/0143</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A Bin belongs to the Occupant whose leaving would empty it, and to the premises otherwise</b>
    /// — <c>adr/0141</c>. Flour goes with the baker; the roof does not. This list is the tenant's half
    /// of that line, threaded through <see cref="BinTable.OwnerNext"/>.
    /// </para>
    /// <para>
    /// <b>Saved rather than derived, and forced rather than chosen.</b> A Building's Bin list rebuilds
    /// because a Building-owned Bin names its Building; an Occupant-owned Bin names no owner at all, so
    /// <em>a derived list is only derivable when the element names its owner</em> — <c>DistrictPoolTable</c>'s
    /// rule, applied to the case that produced it. <c>adr/0143</c> records why the alternative, a
    /// polymorphic owner column on the Bin, is not built.
    /// </para>
    /// <para>
    /// ⚠ <b>Handles rather than slot indices</b>, so the State Hash folds a never-reused id rather than
    /// a recycled slot. <see cref="Tables.IndexList"/> is the <c>int</c> form and is right for a derived
    /// list, which is never folded; a saved one may not borrow it.
    /// </para>
    /// </remarks>
    public HandleColumn<Bin> BinHead { get; }

    /// <summary>Tail of this Household's Bins, so a new one appends rather than push-fronts.</summary>
    /// <remarks>
    /// <b>Append order is the order they were opened</b>, which is <c>adr/0033</c>'s reason for a tail
    /// on every intrusive list in this project: a push-front list hands back the reverse, and a walk
    /// whose order depends on insertion direction is a different city rather than a different
    /// implementation.
    /// </remarks>
    public HandleColumn<Bin> BinTail { get; }

    /// <summary>
    /// Rent this Household owes its Landowner and has not paid — <c>plans/money-circulation.md</c> L16.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A tenant short of its rent pays what it holds and owes the rest</b>, and later income pays
    /// the owed part before the Day's own charge. <see cref="RentDebtSinceDay"/> carries when the run
    /// began, and the two are read as a pair: ***this is the one that says whether the Household is
    /// behind***, because Day 0 is a legitimate Day and zero here is not.
    /// </para>
    /// <para>
    /// ⚠ <b>Bounded by <c>[rent] evicts_after_days</c> and by nothing else</b> (<c>adr/0006</c>).
    /// Past the deadline the tenancy ends — <see cref="World.Unplace"/> — and the debt goes with it,
    /// so the most a Household can owe is the deadline's worth of rent. A Ruleset stating no
    /// <c>[rent]</c> leaves this zero for the life of the city.
    /// </para>
    /// </remarks>
    public Column<Money> RentDebt { get; }

    /// <summary>
    /// The Day this Household's rent shortfall began, where <see cref="RentDebt"/> is positive.
    /// </summary>
    /// <remarks>
    /// <b>An absolute Day and not a countdown</b>, on <see cref="NextStageDay"/>'s reasoning: the
    /// sweep compares it against today, so nothing has to be decremented on every Household every
    /// Day. ⚠ <b>Meaningless while <see cref="RentDebt"/> is zero</b>, and cleared to zero with it
    /// whenever the debt clears — the pair never disagrees about whether the clock runs.
    /// </remarks>
    public Column<int> RentDebtSinceDay { get; }

    /// <summary>Whether this Household owes rent it could not pay.</summary>
    public bool IsBehindOnRent(int slot) => RentDebt[slot].Raw > 0;

    /// <summary>Whether this Household is in the Unplaced Pool.</summary>
    public bool IsUnplaced(int slot) => PoolSlot[slot] != 0;

    /// <summary>Where in the Pool it is, or <see cref="Rows.NoSlot"/> if it is housed.</summary>
    public int PoolPosition(int slot) => PoolSlot[slot] - 1;

    /// <summary>Records that this Household is now at <paramref name="position"/> in the Pool.</summary>
    public void EnterPool(int slot, int position) => PoolSlot[slot] = position + 1;

    /// <summary>Records that this Household is no longer in the Pool.</summary>
    public void LeavePool(int slot) => PoolSlot[slot] = 0;
}
