namespace Borough.Core.Rules;

using Borough.Core.Arithmetic;
using Borough.Core.Determinism;
using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Space;
using Borough.Core.Tables;

/// <summary>
/// Everything the placement pass takes from the Ruleset: how often it runs, how long it takes to
/// look at everybody, and how many dwellings a Household considers per occasion.
/// </summary>
/// <remarks>
/// <para>
/// <b><c>02 §5.2</c> step 2, which had no implementation and no owner until <c>adr/0069</c>.</b>
/// Placement drains the Unplaced Pool into vacant declared capacity in Buildings that already stand,
/// which is the thing that was missing when a Zone Rule raising a Building was the only door into a
/// dwelling in the entire simulation.
/// </para>
/// <para>
/// <b>Absent means the city does not house people</b>, which is a coherent Ruleset and is what every
/// fixture written before this meant. It is <em>not</em> given working defaults: the numbers below
/// are hash-bearing and <c>CLAUDE.md</c>'s rule is that a tuning value belongs in the file rather
/// than in the binary, so a default here would be the <c>const</c> that rule forbids wearing a
/// different hat. <see cref="LayerRuleset.Default"/> can have one because its default *is* the prior
/// behaviour; there is no prior behaviour here.
/// </para>
/// </remarks>
/// <param name="Interval">Ticks between passes. Zero means placement does not run.</param>
/// <param name="RevisitTicks">How long the pass takes to look at every member of the Pool once.</param>
/// <param name="Candidates">Dwellings a Household considers per occasion — <c>02 §5.3</c>'s <c>N</c>.</param>
/// <param name="GivesUpAfterDays">
/// How long a Household keeps looking before it gives up and leaves. <b>Zero means nobody ever gives
/// up</b>, which is only a coherent Ruleset in a file with no gate in it.
/// </param>
public readonly record struct PlacementRuleset(
    uint Interval, int RevisitTicks, int Candidates, int GivesUpAfterDays,
    int ReconsiderTicks)
{
    /// <summary>Deficit that can prompt a move; zero disables shortage reassessment.</summary>
    public int MoveAtNeed { get; init; }

    /// <summary>
    /// 02 section 5.4's scale parameter as a percent; zero means the file states no choice model.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Absence is the deterministic pick, and that is the model rather than a fallback.</b> An
    /// argmax over scored candidates <em>is</em> the logit's μ→∞ limit, so a file that states no μ
    /// gets a city that already existed and a file that states one buys the distribution. There is
    /// no third behaviour and no default to argue.
    /// </para>
    /// <para>
    /// ⚠ <b>A feel parameter whose ratifier is a person at the controls.</b> 02 section 5.4 is
    /// unusually explicit that the literature fixes μ at 1 for reasons that only apply when fitting
    /// coefficients to observed data — <i>"when the city feels too herdy or too random, tune μ, not
    /// the coefficients"</i>. ⚠ <b>It also sets where options stop existing</b>: the horizon is
    /// <c>11.09 / μ</c> utility units and doubling μ halves it (adr/0038).
    /// </para>
    /// </remarks>
    public int MuPercent { get; init; }

    /// <summary>
    /// How many Tiles of distance are worth one utility unit; zero when no choice model is stated.
    /// </summary>
    public int CentralityTilesPerUnit { get; init; }

    /// <summary>
    /// How much daily rent is worth one utility unit; zero when no choice model is stated.
    /// </summary>
    public int RentPerUnit { get; init; }

    /// <summary>Daily rent equivalent of ln(1 + reachable vacancies); zero disables the term.</summary>
    public int JobsRent { get; init; }

    /// <summary>
    /// The daily rent a Household will pay to avoid moving; zero means moving costs it nothing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>adr/0017's switching threshold, authored as money rather than as utility.</b> That ADR
    /// requires a Household to switch <i>"only when a known alternative is substantially better"</i>,
    /// and *substantially* is the number. Stating it as rent gives it the referent adr/0023 demands:
    /// <i>would this family pay 40 a Day to stay where it is</i> is a question a designer can answer
    /// and a player can read off a panel, where <i>is the incumbency bonus 0.7 utility units</i> is
    /// not.
    /// </para>
    /// <para>
    /// ⚠ <b>It is a term in the utility function and never a gate.</b> A threshold would make moving
    /// impossible below it and certain above it; a term shifts the probability, which is what keeps
    /// two identical Households facing the same marginal improvement from both moving on the same
    /// Tick. 02 section 5.4's <i>soft trade-offs are utility</i>, and being settled somewhere is the
    /// softest trade-off in the model.
    /// </para>
    /// <para>
    /// ⚠ <b>This is what gives <see cref="RentPerUnit"/> a difference to weigh.</b> Rent is per kind
    /// and no world stands two housing kinds, so the rent term cancels across candidates — but the
    /// incumbent's advantage is denominated in the same money and does not cancel, because only one
    /// candidate has it.
    /// </para>
    /// </remarks>
    public int MovingCostsRent { get; init; }

    /// <summary>Whether the file states 02 section 5.4's choice model.</summary>
    public bool Chooses => MuPercent > 0;

    /// <summary>What staying where you are is worth, in Q16.16 utility units.</summary>
    public int StayingPut => RentPerUnit == 0
        ? 0
        : (int)IntegerMath.FloorDiv((long)MovingCostsRent * Fixed.One, RentPerUnit);

    /// <summary>The scale parameter in Q16.16.</summary>
    public int Mu => (int)IntegerMath.FloorDiv((long)MuPercent * Fixed.One, 100);

    /// <summary>
    /// Whether a dwelling exactly as good as the incumbent still has a weight the model can hold.
    /// </summary>
    /// <remarks>
    /// Reject friction that alone makes an equal alternative underflow. Worse alternatives
    /// may still legitimately lie beyond the choice horizon.
    /// </remarks>
    public bool EqualAlternativeSurvives =>
        !Chooses || !Transcendental.UnderflowsFor(Mu, 0, StayingPut);

    /// <summary>A Ruleset whose city houses nobody.</summary>
    public static PlacementRuleset None => default;

    /// <summary>Whether placement runs at all.</summary>
    public bool Runs => Interval != 0;

    /// <summary>Whether a Household in the Pool ever gives up.</summary>
    public bool GivesUp => GivesUpAfterDays > 0;

    /// <summary>
    /// How long a Household keeps looking, in Ticks.
    /// </summary>
    /// <remarks>
    /// <b>The file states Days and the engine holds Ticks</b>, which is
    /// <c>[[building]] arrivals_per_day</c>'s idiom and the same reason: the felt quantity is *how
    /// long a family waits for a home*, and a Tick is a sampling rate rather than a unit anybody
    /// thinks in (<c>adr/0094</c>). Authoring it in Ticks would make the felt quantity move whenever
    /// <c>TICKS_PER_DAY</c> did.
    /// </remarks>
    public long GivesUpAfterTicks => (long)GivesUpAfterDays * Ticks.PerDay;

    /// <summary>
    /// How many occasions a Household gets before it gives up, at the cadence in force.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Derived, and this is the direction <c>adr/0130</c> is about.</b> The Ruleset authors the
    /// duration and the count falls out of <see cref="RevisitTicks"/> — so retuning the placement
    /// cadence changes how many looks a family gets and <em>not</em> how long they wait, which is
    /// what somebody editing <c>[placement]</c> would expect. Authored the other way round, the felt
    /// quantity would move every time a cadence was tuned (<c>adr/0059</c>, one level down).
    /// </para>
    /// <para>
    /// ⚠ <b>Nothing bounds on this and it is Evidence.</b> It is the *over 4 months* half of
    /// <c>00-vision.md</c>'s <i>"Considered 20 dwellings over 4 months"</i> — a description of what a
    /// Household got, reported beside the count of what it saw. Bounding on it would put the Pool's
    /// sink behind a random draw: the sample is drawn rather than swept, so a Household that is never
    /// picked accrues no occasions and would never leave, which is exactly the
    /// <see href="../../docs/adr/0006-no-collection-grows-with-elapsed-time.md">adr/0006</see> hole
    /// the bound exists to close.
    /// </para>
    /// </remarks>
    public long OccasionsBeforeGivingUp =>
        RevisitTicks <= 0 ? 0 : IntegerMath.FloorDiv(GivesUpAfterTicks, RevisitTicks);

    /// <summary>
    /// How many Pool members one pass considers, given <paramref name="pool"/> of them.
    /// </summary>
    /// <remarks>
    /// <b><c>adr/0059</c>'s derivation, over the Pool instead of over the Lot table.</b> The file
    /// states a <em>duration</em> — how long a Household waits between being looked at — and the count
    /// falls out of it, so the mechanism does not silently stop existing as the city grows. That is
    /// the defect <c>adr/0059</c> was written for, and placement would have had it in the identical
    /// form: an absolute count against a Pool that scales with the population is a city that houses a
    /// steadily smaller fraction of the people waiting.
    /// <para>
    /// The ceiling is load-bearing for the same reason it is there: flooring returns <b>zero</b> for
    /// any Pool smaller than <c>revisit_ticks ÷ interval</c>, which is every fixture in the suite and
    /// every city a player opens on, so placement would appear not to exist on small worlds.
    /// </para>
    /// </remarks>
    /// <param name="pool">How many Households are unplaced.</param>
    public int SampleFor(int pool)
    {
        if (RevisitTicks < Interval)
        {
            throw new InvalidOperationException(
                $"placement has a revisit period of {RevisitTicks} Ticks and an interval of "
                + $"{Interval}. The period is how long the pass takes to look at every unplaced "
                + "Household once, so it divides; the loader refuses anything below the interval, "
                + "and this Ruleset was not built by it.");
        }

        return (int)IntegerMath.CeilDiv((long)pool * Interval, RevisitTicks);
    }

    /// <summary>Whether housed Households are periodically reassessed for rent affordability.</summary>
    public bool Reconsiders => ReconsiderTicks > 0;

    /// <summary>
    /// How many housed Households one pass reassesses, given <paramref name="households"/> of them.
    /// </summary>
    /// <remarks>
    /// <b><see cref="FoundingRuleset.SampleFor"/>'s derivation over a different population.</b>
    /// </remarks>
    public int SampleForReassess(int households, uint interval)
    {
        if (ReconsiderTicks < 1)
        {
            throw new InvalidOperationException(
                $"placement has a reconsider period of {ReconsiderTicks}. It is how long the "
                + "pass takes to reassess every housed Household once, so it divides; the loader "
                + "refuses anything below the interval, and this Ruleset was not built by it.");
        }

        return (int)IntegerMath.CeilDiv((long)households * interval, ReconsiderTicks);
    }
}

/// <summary>
/// The <c>[founding]</c> table: what it costs a Household to found a Business, and how often every
/// Household reconsiders founding one.
/// </summary>
/// <remarks>
/// <para>
/// <b><c>adr/0145</c>'s founding channel, and the whole table is two numbers because the trigger is
/// deliberately thin.</b> A Household founds on its own <em>means</em> and never on the city's
/// <em>need</em> — so there is no threshold on shop count, no vacancy term and no demand key, and the
/// absence of those keys is the decision rather than an omission. ***A key that read a shortage would
/// be the RCI meter this design refuses, whatever it was called.***
/// </para>
/// <para>
/// ⚠ <b><see cref="ReconsiderTicks"/> is a DURATION and the sample is derived from it</b>
/// (<c>adr/0059</c>): the file states how long it takes every Household to consider founding once, and
/// the engine divides. Authoring a count instead would make the quantity the city actually feels — the
/// fraction of it starting a business per cycle — depend on how big the city is.
/// </para>
/// <para>
/// <b>There is no arrival band here and that is not an oversight.</b> <c>adr/0145</c>'s other channel
/// is a Business arriving through a gate, and what an immigrant carries belongs to the
/// <see cref="HinterlandDefinition"/> it comes from, exactly as a Household's does. ***Two channels,
/// two homes, because the numbers answer to different worlds.***
/// </para>
/// </remarks>
public readonly record struct FoundingRuleset(Money FoundingBand, int ReconsiderTicks)
{
    /// <summary>A Ruleset in which no Household ever founds a Business.</summary>
    public static FoundingRuleset None => default;

    /// <summary>Whether the founding channel runs at all.</summary>
    /// <remarks>
    /// <b>Keyed on the period rather than on the band</b>, because a band of zero is a coherent world
    /// — a shop founded with no capital, which then cannot pay for anything and gives up — whereas a
    /// period of zero is not a cadence at all. ⚠ <b>The loader refuses a zero period</b>, so this
    /// reads <c>false</c> only for a file that states no <c>[founding]</c> table.
    /// </remarks>
    public bool Runs => ReconsiderTicks != 0;

    /// <summary>
    /// How many Households to look at this pass, given how many there are.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b><see cref="PlacementRuleset.SampleFor"/>'s derivation with a different population</b>, and
    /// the same <c>adr/0059</c> argument underneath it. ⚠ <b>The draw is with REPLACEMENT</b>, so this
    /// is a rate and not coverage: about <c>1/e</c> of Households go unlooked-at in any period, and a
    /// reader wanting *every Household considered once* will not get it from this number.
    /// </para>
    /// <para>
    /// ⚠ <b>It divides by the period and multiplies by the trigger interval</b>, which is
    /// <c>[placement]</c>'s — the founding pass runs on placement's trigger rather than owning one.
    /// A second cadence would be a second thing to tune for no stated benefit, and the loader refuses
    /// a <c>[founding]</c> table in a file with no <c>[placement]</c>.
    /// </para>
    /// </remarks>
    /// <param name="households">How many Households the sample is drawn from.</param>
    /// <param name="interval">The <c>[placement]</c> trigger interval, in Ticks.</param>
    public int SampleFor(int households, uint interval)
    {
        if (ReconsiderTicks < 1)
        {
            throw new InvalidOperationException(
                $"[founding] has a reconsider period of {ReconsiderTicks}. It is how long every "
                + "Household takes to consider founding once, so it divides; the loader refuses "
                + "anything below the placement interval, and this Ruleset was not built by it.");
        }

        return (int)IntegerMath.CeilDiv((long)households * interval, ReconsiderTicks);
    }
}

/// <param name="DecayPercent">
/// How much of the standing consumption rate survives one Day, as a percentage. The rest of the
/// weight goes to the Day just ended. <b>Hash-bearing.</b>
/// </param>
/// <param name="MoveCapPercent">
/// The furthest a price may travel in one recompute, as a percentage of the ceiling.
/// <b>Hash-bearing</b>, and it is what stops <c>04 §4</c>'s predicted oscillation from being a
/// square wave.
/// </param>
/// <summary>
/// Which of <c>adr/0103</c>'s four Needs a Resource or a service kind feeds.
/// </summary>
/// <remarks>
/// <para>
/// <b>All four, and the split is now between what feeds them rather than between which exist.</b>
/// <c>adr/0103</c> closes the set at Sustenance, Satisfaction, Education and Health. The first two
/// are <em>bought</em> — a Resource declares <c>[[resource]] need</c> and a Rule firing is the
/// occasion. The last two are <em>attended</em> (<c>adr/0032</c>): a Household travels to a service
/// Building, which declares <see cref="KindDefinition.Serves"/>, and the Trip is the occasion.
/// ***So a Resource still cannot feed Education or Health, and <c>RulesetLoader.ReadNeed</c> still
/// refuses both by name — but the reason changed from <em>undesigned</em> to <em>wrong door</em>.***
/// </para>
/// <para>
/// 🔴 <b>The last two were parked and <c>docs/deferred.md</c> named the exact thing that would
/// un-park them</b>: <em>"A civic Building that a Household draws on. <c>Service</c> is the unapplied
/// verb and <c>School</c> is zero files; the moment one exists, the occasion exists and the
/// degradation rule follows from it rather than being chosen."</em> The verb is applied, so the
/// occasion exists and the rule followed. ***Nothing here was chosen that the trigger did not
/// supply.***
/// </para>
/// <para>
/// ⚠ <b>Education and Health are ONE mechanism and not two.</b> <c>adr/0032</c>: <em>"Health belongs
/// with schools, not with fire. A clinic is visited routinely; it is Attended."</em> Refusing
/// <c>serves = "health"</c> while allowing <c>education</c> would re-draw the line that record
/// removed, and would need an argument nobody has.
/// </para>
/// </remarks>
public enum Need : byte
{
    /// <summary>A Resource that feeds no Need. Every Resource in every Ruleset until milestone 28.</summary>
    None = 0,

    /// <summary>Fed by Food. <c>04 §1</c>: <em>fails fast and hard</em>, and produces crises.</summary>
    Sustenance = 1,

    /// <summary>Fed by Consumer Goods. <em>Fails slowly and softly</em>, and produces decline.</summary>
    Satisfaction = 2,

    /// <summary>
    /// Fed by attending a school. <b>The first Need whose occasion is a Trip and not a Rule
    /// firing</b> (<c>adr/0032</c>).
    /// </summary>
    /// <remarks>
    /// <b>It has no Good and never will.</b> <c>04 §1</c>'s Good → Need diagram is not a total map,
    /// which is what <c>ReadNeed</c>'s refusal has always said; what it lacked was somewhere to point
    /// instead, and <see cref="KindDefinition.Serves"/> is now that place.
    /// </remarks>
    Education = 3,

    /// <summary>
    /// Fed by attending a clinic. <b><see cref="Education"/>'s twin, and deliberately not its
    /// sibling-by-analogy</b> — <c>adr/0032</c> sorts services by <em>who moves</em>, and both of
    /// these are Attended.
    /// </summary>
    Health = 4,
}

/// <summary>
/// How far a Need moves on a failed occasion and on a met one, and how far down it may go.
/// </summary>
/// <remarks>
/// <para>
/// <b>A Need is a relative scalar where 0 is ideal and negative values are deficit</b>
/// (<c>CONTEXT.md</c> → Need, <c>04 §2</c>). It is <em>not</em> a stockpile — it expresses <em>how
/// well is this Household doing</em> — so these are steps on a scale nobody banks.
/// </para>
/// <para>
/// 🔴 <b>Every number here is PROVISIONAL and chosen by taste</b>, under <c>plans/0045</c> standing
/// order 4, which suspends <c>adr/0052</c>. No ratifier, no <c>plans/0002</c> §D row. <c>adr/0102</c>
/// authorises no number and never did; what the corpus specifies is the <em>representation</em> and
/// the <em>trigger</em>, and it stops there.
/// </para>
/// <para>
/// ⚠ <b><see cref="Floor"/> is required rather than a convenience.</b> A Need that fell for ever
/// would be a magnitude trending downward at steady state, which is <c>adr/0006</c> as
/// <c>adr/0003</c> extends it to quantities — the one invariant a long run is written to catch. ***A
/// Household in a city with no food is destitute at some depth and no more destitute after that.***
/// </para>
/// <para>
/// ⚠ <b>A degrade is a RATE PER DAY and a recover is a STEP PER OCCASION, and the asymmetry is
/// deliberate.</b> A Rule that fires is being visited, so a meal is an event; a Rule that is blocked
/// is asleep on its Bin, so a shortage is a <em>state</em> and only a duration can measure it —
/// <c>adr/0053</c>'s finding about the Building, arriving at the Household.
/// </para>
/// <para>
/// <b>Sustenance and Satisfaction get separate rates because <c>04 §1</c> distinguishes them by
/// speed</b>: <em>"Food fails fast and hard"</em> against <em>"Consumer Goods fail slowly and
/// softly"</em>. One shared pair of rates would collapse the crisis chain and the decline chain into
/// one, which is the distinction that section exists to draw.
/// </para>
/// </remarks>
/// <param name="SustenanceDegrade">What a DAY unmet costs. Positive, and a rate.</param>
/// <param name="SustenanceRecover">What one met Sustenance occasion returns. Positive.</param>
/// <param name="SatisfactionDegrade">What a DAY unmet costs. Positive, and a rate.</param>
/// <param name="SatisfactionRecover">What one met Satisfaction occasion returns. Positive.</param>
/// <param name="EducationDegrade">What a DAY without a reachable school costs. Positive, a rate.</param>
/// <param name="EducationRecover">What one attended school run returns. Positive.</param>
/// <param name="HealthDegrade">What a DAY without a reachable clinic costs. Positive, a rate.</param>
/// <param name="HealthRecover">What one attended clinic visit returns. Positive.</param>
/// <param name="Floor">The deepest deficit a Need may reach. Negative, or zero for no Needs.</param>
public readonly record struct NeedRuleset(
    int SustenanceDegrade,
    int SustenanceRecover,
    int SatisfactionDegrade,
    int SatisfactionRecover,
    int EducationDegrade,
    int EducationRecover,
    int HealthDegrade,
    int HealthRecover,
    int Floor)
{
    /// <summary>A Ruleset in which no Household has a Need at all.</summary>
    public static NeedRuleset None => default;

    /// <summary>Whether any Need moves in this city.</summary>
    public bool Runs => Floor < 0;

    /// <summary>
    /// Whether any <em>attended</em> Need moves in this city — <c>adr/0032</c>'s Education and
    /// Health.
    /// </summary>
    /// <remarks>
    /// <b>Asked separately from <see cref="Runs"/> because the two halves have different engines.</b>
    /// A file stating <c>[needs]</c> and declaring no service kind has bought Needs and no attended
    /// ones, and <c>ServiceEngine</c> must stay silent in it rather than sweeping a population whose
    /// answer cannot move. ⚠ <b>It keys on the rates and not on the kinds</b>, because the kinds are
    /// <see cref="Ruleset.ServesAny"/>'s question and a Ruleset can legally have one without the
    /// other.
    /// </remarks>
    public bool Attends => Runs && (EducationDegrade > 0 || HealthDegrade > 0);

    /// <summary>What one failed occasion costs the given Need.</summary>
    public int DegradeOf(Need need) =>
        need == Need.Sustenance ? SustenanceDegrade
        : need == Need.Satisfaction ? SatisfactionDegrade
        : need == Need.Education ? EducationDegrade
        : need == Need.Health ? HealthDegrade
        : 0;

    /// <summary>What one met occasion returns to the given Need.</summary>
    public int RecoverOf(Need need) =>
        need == Need.Sustenance ? SustenanceRecover
        : need == Need.Satisfaction ? SatisfactionRecover
        : need == Need.Education ? EducationRecover
        : need == Need.Health ? HealthRecover
        : 0;
}

/// <summary>
/// The <c>[schooling]</c> table — <b>what a childhood was worth, and how long a degree takes</b>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two records were layered to produce this and neither cites the other.</b>
/// <c>adr/0104</c> reads a Skill Tier off the Education Need the Household accumulated while it had
/// children, at Young Household formation, and never mentions a university.
/// <c>CONTEXT.md</c> → <i>Schooling</i> makes a university <em>"the only route"</em> to Tier 3.
/// ***They layer rather than compete***: childhood sets tier 1 or 2 here, and a university sets 3.
/// <c>adr/0104</c>'s own summary already permits it — <em>"schooling influences both boundaries and
/// gates only the top"</em> — and the number that ADR filed unset moves one level down with the same
/// role, from <em>how well-schooled a childhood must have been to reach tier 3</em> to
/// <em>… to qualify for university</em>.
/// </para>
/// <para>
/// 🔴 <b>The score blends a duration with a depth and neither alone was enough.</b>
/// <see cref="HouseholdTable.Education"/> is clamped to <c>[floor, 0]</c> by
/// <c>RuleEngine.Write</c>, so it saturates: a Household schooled throughout and one schooled only
/// for the last fortnight read identically on the Day its children leave. Attended Days do not
/// saturate and are per <em>child</em>, so two siblings with different school access become two
/// different adults. The depth still earns its 30 because it is the only term that can see a
/// collapse in the final stage.
/// </para>
/// <para>
/// 🔴 <b>Every number here is PROVISIONAL.</b> <c>plans/0045</c> standing order 4 suspends
/// <c>adr/0052</c>, so they are chosen by taste, name no ratifier and open no <c>plans/0002</c> §D
/// row. ***Nothing measured against them ratifies anything.***
/// </para>
/// </remarks>
/// <param name="AttendanceWeightPercent">
/// How much of the score the attendance term carries; the depth term carries the rest.
/// </param>
/// <param name="FullAttendanceDays">Secondary Days that score a full 100 on the attendance term.</param>
/// <param name="PrimaryGateDays">
/// Primary Days below which secondary attendance counts for <b>nothing</b> — the gate.
/// </param>
/// <param name="Tier2Score">
/// The childhood score at or above which an adult forms at Tier 2. It is also the university
/// qualification, because the two are the same claim about the same childhood.
/// </param>
/// <param name="UniversityDays">How many Days In Education lasts before it confers Tier 3.</param>
public readonly record struct SchoolingRuleset(
    int AttendanceWeightPercent,
    int FullAttendanceDays,
    int PrimaryGateDays,
    int Tier2Score,
    int UniversityDays)
{
    /// <summary>A Ruleset in which no childhood is worth anything.</summary>
    public static SchoolingRuleset None => default;

    /// <summary>The level a primary school teaches.</summary>
    public const byte Primary = 1;

    /// <summary>The level a secondary school teaches.</summary>
    public const byte Secondary = 2;

    /// <summary>The level a university teaches, and the only level no child attends.</summary>
    public const byte University = 3;

    /// <summary>The floor every Citizen forms at, and the tier no mechanism may go below.</summary>
    public const byte FloorTier = 1;

    /// <summary>The tier a credential separates from the two below it.</summary>
    public const byte TopTier = 3;

    /// <summary>Whether a childhood is scored in this city at all.</summary>
    public bool Runs => FullAttendanceDays > 0;

    /// <summary>Whether a Household can enrol In Education in this city.</summary>
    public bool Enrols => Runs && UniversityDays > 0;

    /// <summary>
    /// The childhood score, 0–100, from one child's attendance and their Household's ending depth.
    /// </summary>
    /// <remarks>
    /// <b>Both terms are normalised to a share before they are weighted</b>, because a count of Days
    /// and a depth in <c>[floor, 0]</c> are not in the same units and a raw blend of them would be
    /// arithmetic wearing a design's name. The depth term maps the floor to 0 and zero to 100.
    /// </remarks>
    public int Score(long primaryDays, long secondaryDays, int depth, int floor)
    {
        if (!Runs)
        {
            return 0;
        }

        long counted = primaryDays >= PrimaryGateDays ? secondaryDays : 0;
        long attendance = IntegerMath.FloorDiv(counted * 100, FullAttendanceDays);

        if (attendance > 100)
        {
            attendance = 100;
        }

        // A world with no Need floor has no depth term to read, so the attendance term carries the
        // whole score rather than being diluted by a constant.
        long depthShare = floor < 0
            ? IntegerMath.FloorDiv(((long)depth - floor) * 100, -(long)floor)
            : attendance;

        long weight = AttendanceWeightPercent;

        return (int)IntegerMath.FloorDiv(
            (weight * attendance) + ((100 - weight) * depthShare), 100);
    }

    /// <summary>What Skill Tier a childhood scoring <paramref name="score"/> forms at.</summary>
    /// <remarks>
    /// <b>Never <see cref="TopTier"/>.</b> <c>adr/0104</c> keeps the credential a wall: experience
    /// carries 1 → 2 and a university is the only thing that reaches 3.
    /// </remarks>
    public byte TierOf(int score) =>
        Runs && score >= Tier2Score ? (byte)2 : FloorTier;
}

/// <summary>
/// The <c>[market]</c> table — <b>how fast a Pool price is allowed to move</b>
/// (<c>adr/0135</c>, milestone 12 task 6).
/// </summary>
/// <remarks>
/// <para>
/// <b>Two keys, and neither of them is a price.</b> The price itself is never authored — it is
/// <see cref="Ruleset.ImportCeiling"/> on the day a Pool is opened and a damped tâtonnement
/// afterwards. What a designer authors here is the <em>damping</em>: how much of the smoothed
/// consumption rate survives a Day, and how far the price may travel in one recompute.
/// <c>04 §4</c> asks for three properties — damped, local, bounded. <b>Local</b> is the Pool being
/// per-District and is not a number; <b>bounded</b> is <see cref="Ruleset.ImportCeiling"/> and is
/// not a number either; <b>damped</b> is this table, and it is the only one of the three that
/// needed keys.
/// </para>
/// <para>
/// <b>Absence means every trade clears at the ceiling for ever</b>, on
/// <see cref="TrafficRuleset.None"/>'s polarity — a real Ruleset choice rather than a defaulted
/// one, and the city that every file without this table has. <c>adr/0135</c> rejected *"clear every
/// trade at the ceiling"* as this milestone's **shipped** answer, on the ground that a constant
/// price is a price mechanism nobody can tell from an absent one. ⚠ <b>That refusal is about what
/// the milestone ships, not about what a Ruleset may say</b> — the eleven files that state no
/// <c>[market]</c> keep exactly the city they had, which is the thing that makes this key addable
/// at all.
/// </para>
/// <para>
/// ⚠ <b><see cref="Runs"/> keys on the cap and not on the decay, and the reason is that zero decay
/// means something.</b> <see cref="DecayPercent"/> at 0 is *no smoothing* — the rate is the Day's
/// own consumption, which is a legitimate and rather twitchy market. A zero
/// <see cref="MoveCapPercent"/> is different in kind: it says the price may not move, which is
/// exactly the city an omitted table describes. ***A value inside a key's range that duplicates
/// absence is the one that may spell it***, which is <see cref="DistrictRuleset.None"/>'s rule
/// applied to a table where only one of the two keys qualifies.
/// </para>
/// <para>
/// 🔴 <b>Both numbers are UNRATIFIED and <c>plans/0002</c> §D1 holds a row apiece.</b>
/// <c>adr/0135</c> predicted *"two or three"* and it is two: the third — an initial price — does not
/// exist, because a new Pool opens at the ceiling and a Pool nobody trades in stays there, which
/// keeps <c>adr/0045</c>'s ladder ordered from Tick 0 without anybody choosing a seed.
/// ***A number that was going to be needed and then was not is worth saying out loud***, because
/// the alternative is a §D row for a key that never shipped.
/// </para>
/// </remarks>
public readonly record struct MarketRuleset(int DecayPercent, int MoveCapPercent)
{
    /// <summary>A Ruleset whose Pool prices never leave the ceiling.</summary>
    public static MarketRuleset None => default;

    /// <summary>Whether a Pool price moves at all in this city.</summary>
    public bool Runs => MoveCapPercent > 0;

    /// <summary>Whether the Day-boundary recompute falls on this Tick.</summary>
    /// <remarks>
    /// <b>Tick 0 is excluded because no Day has elapsed to consume anything in.</b> The first
    /// recompute would read a rate of zero and keep the seeded price, so it is the same answer
    /// arrived at more expensively — <see cref="DistrictRuleset.RevisitsOn"/>'s exclusion for the
    /// same reason in different words.
    /// </remarks>
    public bool RepricesOn(Ticks tick) =>
        Runs && tick.Raw > 0 && tick.Raw % Ticks.PerDay == 0UL;

    /// <summary>
    /// The consumption rate carried into the next Day.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>An exponential moving average, and the Day is its unit.</b> <paramref name="standing"/>
    /// and the return are both <em>units of the Good per Day</em>; <paramref name="consumed"/> is
    /// what the Day just ended actually drew. ***Naming the units is the point of keeping this
    /// separate from the Day's own bucket*** — an accumulator that decayed in place would be a rate
    /// multiplied by a constant nobody could name, which is <c>plans/0012</c> <b>Cause 5</b> built
    /// rather than quoted.
    /// </para>
    /// <para>
    /// 🔴 <b>It ROUNDS rather than flooring, and that was found by a test rather than reasoned to.</b>
    /// Flooring makes any draw below <c>100 / (100 - DecayPercent)</c> units a Day fold to a standing
    /// rate of <b>zero</b>, which <see cref="Reprice"/> reads as *no trades* — so a Pool genuinely
    /// being drawn from at one unit a Day would have had a frozen price and looked exactly like a Pool
    /// nobody had touched. ⚠ <b>The threshold moves with the DAMPING</b>, so a designer retuning
    /// <see cref="DecayPercent"/> would silently change which markets have prices at all: that is the
    /// *knob that switches the mechanism off while reading as a setting* pattern the loader refuses
    /// three times over, arriving inside the arithmetic where no refusal can reach it.
    /// </para>
    /// <para>
    /// ⚠ <b>What rounding costs is that a rate of 1 never decays back to 0</b>, so *no trades* is only
    /// reachable before a Pool's first ever draw. <b>That is a bounded magnitude and not
    /// <c>adr/0006</c>'s growth</b>, and it is arguably the better city: a Pool that has stopped
    /// selling prices from its cover — which for a stocked one collapses toward nothing — rather than
    /// freezing at whatever it last charged. ***A market that stops clearing is worth less, not the
    /// same.*** ⚠ <b>Whether one unit a Day is fine enough resolution is MEASURABLE and is now
    /// REACHABLE, which it was not when this was written</b> — it needed a world with real consumption
    /// in it <em>and</em> a cover that is not structurally zero, and <c>rulesets/oversupplied.toml</c>
    /// is both as of <c>adr/0171</c>. Still unmeasured, and still filed rather than guessed at
    /// (<c>adr/0043</c>).
    /// </para>
    /// </remarks>
    /// <param name="standing">The rate at the end of the previous Day, in units per Day.</param>
    /// <param name="consumed">What was drawn from the Pool during the Day just ended.</param>
    public long Smooth(long standing, long consumed) =>
        IntegerMath.RoundDiv((standing * DecayPercent) + (consumed * (100 - DecayPercent)), 100);

    /// <summary>
    /// Where a Pool price stands after one Day's recompute.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The tâtonnement, and it is a cover ratio rather than an excess-demand term.</b> The target
    /// is <c>ceiling / cover</c>, where <c>cover</c> is how many Days the standing level would last
    /// at the standing rate. One Day of cover prices at the ceiling; ten Days of cover price at a
    /// tenth of it; an empty Pool prices at the ceiling because there is nothing to undercut it
    /// with. ⚠ <b>Cover below one Day does not price ABOVE the ceiling</b> — the ratio is clamped by
    /// taking <c>max(level, rate)</c> as the denominator, and the ceiling is a ceiling.
    /// </para>
    /// <para>
    /// ⚠ <b>A rate of zero keeps the standing price rather than raising it.</b> No trades is an
    /// absence of information and not evidence of scarcity, and the two are easy to conflate because
    /// both leave <paramref name="consumed"/> at zero. ***A market with no trades in it has nothing
    /// to say about what things are worth.***
    /// </para>
    /// <para>
    /// <b>The floor is zero and a glut really can take a price to nothing</b>, which is decision 4's
    /// answer and task 10's material: a Provider selling into a saturated Pool earns less than it
    /// spent, and bankruptcy is the observable that distinguishes this market from a decorative one.
    /// </para>
    /// </remarks>
    /// <param name="price">Where the price stands now.</param>
    /// <param name="ceiling">The import ceiling for this Good — <see cref="Ruleset.ImportCeiling"/>.</param>
    /// <param name="level">What the Pool holds.</param>
    /// <param name="rate">The smoothed consumption rate, in units per Day.</param>
    public Money Reprice(Money price, Money ceiling, long level, long rate)
    {
        if (!Runs || rate <= 0) return price;

        long cover = level > rate ? level : rate;
        long target = IntegerMath.FloorDiv(ceiling.Raw * rate, cover);
        long cap = IntegerMath.FloorDiv(ceiling.Raw * MoveCapPercent, 100);

        long step = target - price.Raw;
        if (step > cap) step = cap;
        else if (step < -cap) step = -cap;

        long moved = price.Raw + step;

        // ⚠ ZERO IS THE FLOOR ON PURPOSE and a floor of one was tried and reverted. A Provider selling
        // into a saturated market earns less than it spent, and bankruptcy is the observable that
        // tells this market from a decorative one -- plans/0037 decision 4, settled with the user in
        // the room, and PoolPriceTests.A_glut_walks_the_price_to_nothing asserts it.
        //
        // ⚠ A zero price DOES make a buyer's money requirement zero, because RuleEngine.PoolDraw
        // charges the money leg as `amount x price`. That is not repaired here by refusing the zero:
        // it is repaired by World.RingEveryMoneyBin, which drains the money Bins whenever a reprice
        // moves anything, so a buyer whose requirement has changed underneath it is woken rather than
        // left asleep. ***The price is allowed to reach zero; what is not allowed is nobody noticing.***
        if (moved < 0) moved = 0;
        else if (moved > ceiling.Raw) moved = ceiling.Raw;
        return new Money(moved);
    }
}

/// <summary>
/// The <c>[households]</c> table — <b>what a Household is beyond where it lives</b>. Today that is
/// one thing: whether it keeps a car.
/// </summary>
/// <remarks>
/// <para>
/// <b>This is <c>01 §8</c> ledger #3's <em>stated</em> simple assumption, not a stand-in for it.</b>
/// That entry — <i>is car ownership a choice?</i> — has been live and half-answered since session
/// five, which settled the half that matters: <b>ownership is a persistent Household state</b>, with
/// a purchase price and a per-Day running cost. What is still open is only whether it is
/// <em>endogenous</em>, bought when commutes get bad and sold under pressure, and <c>01 §8</c> says
/// of that in its own words: <i>every Household owning a car is the simple assumption… only becomes
/// interesting once transit exists</i>. Transit has no milestone. So an exogenous rate is the design
/// being followed rather than <c>adr/0070</c>'s <i>given X does not exist, should Y compensate</i>.
/// </para>
/// <para>
/// ⚠ <b>Mode choice, as against car ownership, is <em>undesigned</em> and this table is not it.</b>
/// A Household here owns a car or does not, and a Citizen of one that does drives to work. Nobody
/// weighs a walk against a drive on the day, and nothing in the corpus specifies how they would —
/// mode choice appears in no milestone in <c>06</c> <em>and</em> in none of its
/// <i>Mechanisms with no milestone</i> rows, because that inventory's own opening line is
/// <i>every row below is settled by an ADR</i>. ⚠ <b>An inventory of unplaced mechanisms cannot list
/// a mechanism nobody designed</b>, which is why this reached a task before anybody noticed.
/// </para>
/// <para>
/// <b>Ownership is <em>derived from the rate</em> every time it is asked for and is never a column</b>
/// — <c>adr/0068</c>'s rule and <see cref="TripRuleset.TryRung"/>'s, arriving on a fourth axis. A
/// saved bit would be <c>adr/0064</c>'s frozen-at-construction defect: retuning the rate would move
/// the Households created after the reload and leave every standing one carrying the old file's
/// opinion, which makes a key in a hot-reloadable file silently world-creation-fixed. See
/// <c>PurposeTag.CarOwnership</c> for why the draw gives a <em>nested</em> set and therefore why the
/// reload does not churn the city.
/// </para>
/// <para>
/// ⚠ <b>One car per Household, and every working member drives it.</b> A Household of three workers
/// with one car puts three cars on the road here. That is wrong about a city and it is what
/// <c>01 §8</c>'s simple assumption says; a per-Citizen licence or a shared-vehicle constraint is a
/// second mechanism, and inventing one to patch this would be choosing a number for a consumer
/// nobody has designed.
/// </para>
/// </remarks>
/// <param name="CarOwnershipPercent">
/// The share of Households keeping a car, 0–100. <b>Hash-bearing</b>: it decides who drives, which
/// decides what a commute costs, which decides who takes which job.
/// </param>
/// <param name="OpeningBalanceMin">
/// The bottom of the band a Household is endowed from when the populator creates it, inclusive.
/// <b>Hash-bearing.</b> <see cref="Money.Zero"/> with <paramref name="OpeningBalanceMax"/> also zero
/// means the populator endows nobody, which is what every Ruleset written before milestone 10 task 5
/// meant by saying nothing.
/// </param>
/// <param name="OpeningBalanceMax">
/// The top of that band, inclusive. <b>Hash-bearing.</b>
/// </param>
public readonly record struct HouseholdRuleset(
    int CarOwnershipPercent, Money OpeningBalanceMin, Money OpeningBalanceMax)
{
    /// <summary>The whole range a rate may be authored in.</summary>
    public const int MaxPercent = 100;

    /// <summary>Whether the populator endows the Households it creates.</summary>
    public bool Endows => OpeningBalanceMax.Raw > 0;

    /// <summary>
    /// What the Household whose never-reused id is <paramref name="entityId"/> is founded with.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A band rather than one figure, and the band is what makes <c>adr/0115</c>'s instrument
    /// readable at all.</b> That ADR's concern is a percentage that floors to zero on a small balance
    /// and to the stated rate on every other — a <em>distributional</em> artefact. A single opening
    /// figure has no distribution: every Household either floors or none does, so the counter reads
    /// 0% or 100% and says nothing about the city. ***An instrument that measures a spread cannot be
    /// read in a world that has none.***
    /// </para>
    /// <para>
    /// <b>Uniform over the band, with no shape parameter.</b> A real wealth distribution is skewed and
    /// this one is not; a skew is a second decision with a number in it and nothing has measured which
    /// (<c>adr/0052</c>). <c>adr/0101</c>'s triangular Shift draw is the counter-example that shows
    /// what a warrant looks like — it borrowed its shape from inside the mechanism, because a return
    /// is the sum of two uniforms — and there is no such argument here.
    /// </para>
    /// <para>
    /// <b>Drawn on the Household's own id at <see cref="Ticks.Zero"/></b>, which is
    /// <see cref="OwnsCar"/>'s form: it answers <em>what sort of Household is this</em> rather than
    /// <em>what happens now</em>. Unlike ownership it is <em>not</em> re-derived on every read — an
    /// endowment is issued once and then spent, so it is drawn at creation and lives in the balance
    /// Bin afterwards. Retuning the band therefore moves the Households created after the reload and
    /// leaves every standing one holding what it holds, which is correct: money already issued is
    /// money in the world, and a hot reload that redistributed it would be a Ruleset editing history.
    /// </para>
    /// </remarks>
    /// <param name="key">The world seed.</param>
    /// <param name="entityId">The Household's monotonic id — never its slot, which is recycled.</param>
    public Money OpeningBalance(WorldKey key, ulong entityId)
    {
        long span = (OpeningBalanceMax - OpeningBalanceMin).Raw + 1;

        if (span <= 1)
        {
            return OpeningBalanceMin;
        }

        ulong draw = Randomness.Draw(key, entityId, Ticks.Zero, PurposeTag.OpeningBalance);

        return OpeningBalanceMin + new Money((long)(draw % (ulong)span));
    }

    /// <summary>
    /// A Ruleset whose city keeps no cars.
    /// </summary>
    /// <remarks>
    /// <b>Nobody drives is the meaning of omission, and it is not a placeholder.</b> Zero sits inside
    /// the range of legitimate answers, which session F's rule says a placeholder must not — so it is
    /// reached by the <em>absence of the table</em> rather than by a defaulted key, exactly as
    /// <see cref="JobRuleset.None"/> is. A file that states <c>[households]</c> must state the rate.
    /// </remarks>
    public static HouseholdRuleset None => default;

    /// <summary>Whether any Household in this city keeps a car.</summary>
    public bool Runs => CarOwnershipPercent > 0;

    /// <summary>
    /// Whether the Household whose never-reused id is <paramref name="entityId"/> keeps a car.
    /// </summary>
    /// <param name="key">The world seed.</param>
    /// <param name="entityId">The Household's monotonic id — never its slot, which is recycled.</param>
    public bool OwnsCar(WorldKey key, ulong entityId) =>
        Randomness.Draw(key, entityId, Ticks.Zero, PurposeTag.CarOwnership) % MaxPercent
            < (ulong)(uint)CarOwnershipPercent;
}

/// <summary>
/// The <c>[rent]</c> table — <b>whether the city collects rent, and how long arrears may run</b>
/// (<c>plans/money-circulation.md</c> L8, L16).
/// </summary>
/// <remarks>
/// <para>
/// <b>One key, and stating it is what turns the daily charge on.</b> A table whose absence means
/// <em>nothing is charged</em> is <c>[jobs]</c>' and <c>[households]</c>' shape, and the one number
/// in it is the eviction deadline because <em>a charge with no eviction is a debt with no
/// sink</em>. <c>adr/0130</c>'s rule — a collection with an inflow owes a sink, declared together —
/// so the deadline cannot be omitted while rent is charged, and a separate <c>collects</c> flag
/// would be a second way to say what stating the table already says.
/// </para>
/// <para>
/// ⚠ <b>The deadline is what bounds the debt</b>, which is why it is not optional. Unpaid rent
/// accrues on <see cref="Entities.HouseholdTable.RentDebt"/> and
/// <see cref="Entities.BusinessTable.RentDebt"/>; past the deadline the tenancy ends and the debt
/// goes with it. Without the deadline those two columns are <c>adr/0006</c>'s magnitude trending
/// upward at steady state.
/// </para>
/// <para>
/// <b>The loader refuses a deadline shorter than the longest <c>pay_period_days</c></b> (L16).
/// A tenant paid every seven Days is short on six of them, so a deadline of one would evict every
/// weekly-paid Household in the city on its second Day.
/// </para>
/// </remarks>
/// <param name="EvictsAfterDays">
/// How many Days a tenant may owe rent before the tenancy ends.
/// </param>
public readonly record struct RentRuleset(int EvictsAfterDays)
{
    /// <summary>A Ruleset whose city charges no rent.</summary>
    /// <remarks>
    /// <b>Nothing is charged is the meaning of omission</b>, on <see cref="HouseholdRuleset.None"/>'s
    /// rule: every Ruleset written before this table existed meant exactly that by saying nothing, so
    /// omission is behaviour-preserving.
    /// </remarks>
    public static RentRuleset None => default;

    /// <summary>Whether the city charges its tenancies rent each Day.</summary>
    public bool Collects => EvictsAfterDays > 0;
}

/// <summary>
/// The <c>[treasury]</c> table — <b>what the city is founded with</b> (<c>plans/0070</c> row 32).
/// </summary>
/// <remarks>
/// <para>
/// <b>A world-creation number in a hot-reloadable file, and the reload refuses it.</b>
/// <c>World.Adopt</c> compares the incoming balance against the standing one and throws where they
/// differ, on <c>MapLayers.Adopt</c>'s precedent. Re-reading it would mint money into a standing
/// city on every swap — and <see cref="Invariants.Invariant.MoneyIsConserved"/> would stay green,
/// because the issuance is recorded. ***A conservation check cannot report money that came in
/// through the door money comes in by.***
/// </para>
/// <para>
/// ⚠ <b>Absent by default, and that is <c>adr/0116</c> being kept rather than a defaulted zero.</b>
/// That ADR chose an empty opening treasury so <c>02 §4.2</c>'s <em>pays whom it reaches and reports
/// where it stopped</em> branch is reachable on the first sweep, which is what
/// <c>rulesets/levied.toml</c> demonstrates. A defaulted balance would delete that file's
/// demonstration to enable another file's.
/// </para>
/// </remarks>
/// <param name="OpeningBalance">
/// What the treasury holds at world creation. <b>Hash-bearing</b>: it lands in the treasury's Bin
/// and in <c>MoneySupplyTable.Issued</c>, and both are saved and folded.
/// </param>
public readonly record struct TreasuryRuleset(Money OpeningBalance)
{
    /// <summary>
    /// A Ruleset whose city opens broke.
    /// </summary>
    /// <remarks>
    /// <b>An empty treasury is the meaning of omission</b>, on <see cref="JobRuleset.None"/>'s
    /// polarity — and it is also the behaviour every Ruleset had before <c>plans/0070</c> row 32, so
    /// a file that states no <c>[treasury]</c> keeps exactly the city it had.
    /// </remarks>
    public static TreasuryRuleset None => default;
}

/// <summary>
/// The <c>[jobs]</c> table — <b>how a Citizen with no Workplace comes to have one</b>
/// (<c>adr/0081</c>, <c>adr/0017</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Three numbers, and they are <see cref="PlacementRuleset"/>'s three because this is
/// <see cref="PlacementRuleset"/>'s shape</b>: a sampled sweep over a population, looking for
/// something with room. <c>adr/0069</c> is the standing warning that such a pass needs exactly these
/// and that its ADR will predict none of them — so they are named in advance here rather than
/// discovered, and each carries a <c>plans/0002</c> §D row.
/// </para>
/// <para>
/// <b>They are their own table rather than <c>[placement]</c>'s</b>, because a Household looks for a
/// home at a different rate than a person looks for work, and one cadence could not be retuned for
/// either without moving the other. What they share is the <em>derivation</em>: the file states a
/// <b>duration</b> and the engine derives the sample from it (<c>adr/0059</c>), so the mechanism does
/// not silently stop existing as the city grows.
/// </para>
/// <para>
/// <b>There is no search radius here, and that absence is the decision.</b> A candidate has to come
/// from somewhere near home or the commute distribution is S2 R4's uniform draw — the fabricated
/// number this milestone's named risk is about. The box is <b>derived from the Commute Budget and
/// the walking speed</b>: it is what a walk within the Budget can reach, so looking outside it is
/// looking where nothing could be accepted. That is why the loader refuses a <c>[jobs]</c> table in
/// a Ruleset with no <c>commute_budget_minutes</c> — the pass would have no bound, and the bound
/// nobody authored is the one that would have to be invented.
/// </para>
/// </remarks>
/// <param name="Interval">Ticks between passes. Zero means nobody is ever assigned work.</param>
/// <param name="RevisitTicks">How long the pass takes to look at every Citizen once.</param>
/// <param name="Candidates">Places a Citizen looks at per occasion — <c>02 §5.3</c>'s <c>N</c>.</param>
/// <param name="ShiftHoursMin">The shortest working day a Citizen may draw, in in-world hours.</param>
/// <param name="ShiftHoursMax">The longest. <b>Drawn per Citizen, converted to Ticks before the draw
/// so the result is continuous</b> — the band is authored in hours because a designer has a reason for
/// <em>six to ten</em> and none for a range of Ticks (<c>adr/0059</c>), and drawing in the authored
/// unit would quantise every return in the city onto a handful of Ticks.</param>
/// <param name="ArriveEarlyMaxMinutes">
/// How long before their Shift starts a Citizen aims to be there, drawn per Citizen and persisting.
/// <b>What separates a departure from an exact hour mark</b>: departure is
/// <c>start − commute − margin</c>, and on a generated city the commute alone is about four minutes
/// against an eighty-five-Tick hour. <c>adr/0101</c>.
/// </param>
public readonly record struct JobRuleset(
    uint Interval,
    int RevisitTicks,
    int Candidates,
    int ShiftHoursMin,
    int ShiftHoursMax,
    int ArriveEarlyMaxMinutes,
    int WageTier2Percent = 0,
    int WageTier3Percent = 0,
    int ExperiencePerDay = 0,
    int Tier2Experience = 0,
    int UnschooledExperiencePercent = 0,
    int ExperiencePremiumPercent = 0,
    long LabourPerDay = 0,
    int LabourTier2Percent = 0,
    int LabourTier3Percent = 0,
    int LabourExperiencePremiumPercent = 0,
    int DismissedAfterFailedCommuteDays = 0)
{
    /// <summary>A Ruleset whose city assigns nobody to work.</summary>
    public static JobRuleset None => default;

    /// <summary>
    /// Whether a run of failed outbound commutes costs the job, at
    /// <see cref="FailedCommuteDeadline"/>.
    /// </summary>
    public bool DismissesFailedCommuters => DismissedAfterFailedCommuteDays > 0;

    /// <summary>Elapsed time from a Citizen's first failed outbound commute to the dismissal.</summary>
    public Ticks FailedCommuteDeadline =>
        new((ulong)DismissedAfterFailedCommuteDays * Ticks.PerDay);

    public bool GradesLabour => LabourTier2Percent > 0 || LabourTier3Percent > 0;

    public int LabourPercentOf(byte tier) =>
        !GradesLabour ? 100
        : tier >= SchoolingRuleset.TopTier ? LabourTier3Percent
        : tier == 2 ? LabourTier2Percent
        : 100;

    public long LabourPremiumPercent(long experience) =>
        Premium(LabourExperiencePremiumPercent, experience);

    /// <summary>Whether a Citizen's history changes what they are paid in this city.</summary>
    public bool Grades => WageTier2Percent > 0 || WageTier3Percent > 0;

    /// <summary>Whether experience accumulates and promotes in this city.</summary>
    public bool Promotes => ExperiencePerDay > 0 && Tier2Experience > 0;

    /// <summary>
    /// What a Citizen at <paramref name="tier"/> is paid, as a percent of the trade's posted rate.
    /// </summary>
    /// <remarks>
    /// <b>Tier 1 is 100 by construction and is not authored.</b> The posted rate <em>is</em> the
    /// tier 1 rate, so a file states what the two tiers above it are worth relative to it and never
    /// restates the baseline — <c>adr/0059</c>'s shape, one quantity authored and the rest derived.
    /// </remarks>
    public int WagePercentOf(byte tier) =>
        !Grades ? 100
        : tier >= SchoolingRuleset.TopTier ? WageTier3Percent
        : tier == 2 ? WageTier2Percent
        : 100;

    /// <summary>
    /// What one Day worked is worth to a Citizen, given whether their childhood cleared the
    /// schooling cut.
    /// </summary>
    /// <remarks>
    /// <b>The unschooled rate is a RATIO to the schooled one</b>, so the file states one quantity and
    /// this derives the other (<c>adr/0059</c>). <c>adr/0104</c>: a Citizen who missed schooling
    /// still climbs to Tier 2 by working, and <em>takes longer over it</em>.
    /// </remarks>
    public long ExperienceFor(bool schooled) =>
        schooled || UnschooledExperiencePercent <= 0
            ? ExperiencePerDay
            : IntegerMath.FloorDiv((long)ExperiencePerDay * UnschooledExperiencePercent, 100);

    /// <summary>
    /// The premium a Citizen has earned inside their own band, as a percent added to their pay.
    /// </summary>
    /// <remarks>
    /// <b>The design's only source of productivity growth</b> (<c>CONTEXT.md</c> → <i>Skill Tier</i>:
    /// <em>"within a tier, experience is continuous, with a ceiling"</em>). Without it a city of
    /// 10,000 produces the same on Day 100 and Day 5,000. ⚠ <b>Capped at the band ceiling and never
    /// past it</b>, which is what keeps it an intensive margin rather than a second tier ladder.
    /// </remarks>
    public long PremiumPercent(long experience) => Premium(ExperiencePremiumPercent, experience);

    private long Premium(int percent, long experience)
    {
        if (percent <= 0 || Tier2Experience <= 0 || experience <= 0)
        {
            return 0;
        }

        long capped = experience > Tier2Experience ? Tier2Experience : experience;

        return IntegerMath.FloorDiv((long)percent * capped, Tier2Experience);
    }

    /// <summary>
    /// How long <paramref name="id"/> works, in Ticks. Drawn once against the band in force.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This replaced <c>commute_peak_factor</c>, and the replacement <em>retires</em> a number
    /// rather than renaming one</b> (<c>adr/0101</c>). That key authored a departure window and the
    /// engine derived the peak from it; under a Day with a shape the peak is a <em>reading</em> — what
    /// the profile comes out as, given where the jobs are and how long people work. A dial that states
    /// its own answer cannot be ratified by measuring the answer, which is why the old row's ratifier
    /// had to be re-stated twice before it could refute anything.
    /// </para>
    /// <para>
    /// <b>A draw and not a column, because a Shift length is a property of a person.</b> It is a pure
    /// function of the Citizen's monotonic id, the world seed and the band in force, so it costs no
    /// storage, survives a rebuild exactly, and a retuned band reaches the standing city —
    /// <c>adr/0064</c>'s disposition, which is the same one occupancy, the jobs ceiling and car
    /// ownership have. ⚠ <b>The departure offset beside it is <em>not</em> like this and cannot be</b>:
    /// that is what a journey cost when a job was taken, and no function of an id recovers a fact
    /// about a past world. <em>A value drawn once is derivable and a value measured once is not.</em>
    /// </para>
    /// <para>
    /// <b>Uniform across the band, which is the only shape with evidence behind it — and the evening
    /// peak is what will refute it.</b> Nothing in the corpus has measured a distribution of working
    /// hours. A uniform draw over a wide band spreads the evening return over the whole band, so if
    /// the measured profile comes back with an evening that is flat where a city's is peaked, the
    /// answer is a narrower band rather than a shape invented here. That is the ratifier <c>adr/0101</c>
    /// names, and it refutes in a direction that says what to do.
    /// </para>
    /// </remarks>
    /// <param name="key">The world seed, as the draw's first coordinate.</param>
    /// <param name="id">The Citizen's monotonic, never-reused id.</param>
    public Ticks ShiftLengthOf(WorldKey key, ulong id)
    {
        int first = Ticks.AtHour(ShiftHoursMin);
        int last = Ticks.AtHour(ShiftHoursMax);
        int span = last - first + 1;

        if (span < 1)
        {
            return new Ticks((ulong)(uint)Ticks.AtHour(Ticks.HoursPerDay));
        }

        ulong value = Randomness.Draw(key, Randomness.Mix(id), Ticks.Zero, PurposeTag.ShiftLength);

        return new Ticks((ulong)(uint)(first + (int)(value % (ulong)(uint)span)));
    }

    /// <summary>
    /// How far ahead of their Shift <paramref name="id"/> aims to arrive. Drawn once, in Ticks.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The continuous term, and the profile is what asked for it.</b> The first cut of
    /// <c>adr/0101</c> had exactly one continuous quantity in the arithmetic — the commute a Citizen
    /// subtracts from their Shift start — and in a 4,000-Citizen city that is about <b>four
    /// minutes</b> against an hour of <b>85 Ticks</b>. So it could not smear an hourly quantisation
    /// into anything, and the measured morning came out as five near-equal bars: a <em>plateau</em>
    /// with holes either side rather than a peak.
    /// </para>
    /// <para>
    /// <b>It is per Citizen and not per Workplace, and that is the whole reason it broadens
    /// anything.</b> Workplaces genuinely do open on the hour — that texture is wanted and is not
    /// what was wrong — so the spread has to come from the people, as it does in life: some arrive
    /// with a quarter of an hour to spare and some cut it fine. A jitter on the Building would move
    /// the anchor without spreading the staff behind it.
    /// </para>
    /// <para>
    /// ⚠ <b>It does not fill the holes and is not meant to.</b> Nothing departs between 10:00 and
    /// 11:00 because no kind's band starts a Shift then; that is a property of the <em>band</em>, and
    /// widening or shaping it is a separate decision with separate evidence.
    /// </para>
    /// </remarks>
    public Ticks PunctualityOf(WorldKey key, ulong id)
    {
        if (ArriveEarlyMaxMinutes <= 0)
        {
            return Ticks.Zero;
        }

        int span = Ticks.AtMinute(ArriveEarlyMaxMinutes) + 1;
        ulong value = Randomness.Draw(
            key, Randomness.Mix(id), Ticks.Zero, PurposeTag.CommutePunctuality);

        return new Ticks(value % (ulong)(uint)span);
    }

    /// <summary>Whether the assignment pass runs at all.</summary>
    public bool Runs => Interval != 0;

    /// <summary>
    /// How many Citizens one pass considers, given <paramref name="citizens"/> of them.
    /// </summary>
    /// <remarks>
    /// <b>Over the whole population rather than over the unemployed, which is <c>adr/0059</c>'s own
    /// shape rather than <see cref="PlacementRuleset.SampleFor"/>'s.</b> A Zone Rule's revisit period
    /// is how long it takes to look at every <em>Lot</em>, not every vacant one, and this is the same
    /// choice for the same reason: there is no list of the unemployed to draw from, and maintaining
    /// one would be a derived collection whose only consumer is a denominator. A look that lands on
    /// somebody who already works is a look that found nothing, exactly as a look at an occupied Lot
    /// is — and the *considered* flow counts it, so the waste is reported rather than hidden.
    /// </remarks>
    /// <param name="citizens">How many Citizens the city holds.</param>
    public int SampleFor(int citizens)
    {
        if (RevisitTicks < Interval)
        {
            throw new InvalidOperationException(
                $"job assignment has a revisit period of {RevisitTicks} Ticks and an interval of "
                + $"{Interval}. The period is how long the pass takes to look at every Citizen once, "
                + "so it divides; the loader refuses anything below the interval, and this Ruleset "
                + "was not built by it.");
        }

        return (int)IntegerMath.CeilDiv((long)citizens * Interval, RevisitTicks);
    }
}
