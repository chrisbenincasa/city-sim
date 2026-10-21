namespace Borough.Formats;

/// <summary>
/// One authored sentence per Ruleset key, saying what the key <em>does</em>.
/// </summary>
/// <remarks>
/// <para>
/// <b>The one thing in the Ruleset surface that has to be written by a person, and the reason it is
/// a table rather than a document.</b> <c>SchemaDump</c>'s own remark predicted this file and named
/// the trap it walks into: <em>"No key carries a description, and that is a gap rather than a
/// decision. What a key means lives in the Ruleset headers and the loader's doc comments, and
/// neither is attributable to a key mechanically. A description would have to be authored — at which
/// point it is a second copy again."</em>
/// </para>
/// <para>
/// 🔴 <b>What makes it not a second copy is <c>RulesetKeyNoteTests</c> and nothing else.</b> That
/// test builds the key set from <see cref="RulesetLoader.KeySurface"/> and fails in <em>both</em>
/// directions — a key with no note, and a note naming no key. So a reader added to the loader
/// reddens the build until somebody says what it is for, and a reader deleted reddens it until the
/// sentence goes too. ***A hand-authored list that a test holds against the code is not the thing
/// <c>plans/0012</c> Cause 1 is about***: Cause 1 is a copy nothing compares, and every drift it
/// records was invisible at the moment it happened.
/// </para>
/// <para>
/// ⚠ <b>A note says what the key does, never what a good value is.</b> The loader's refusal text
/// already carries the range and says it better, at the moment an author is wrong; the Ruleset
/// headers carry the demonstration; <c>plans/0002</c> §D carries whether a number is ratified. A
/// note that repeated any of those would be the copy this file is trying not to be. Where a value
/// genuinely is the point — a stated zero that is refused, an absence that is a city — the note says
/// what the value <em>means</em> and never what to write.
/// </para>
/// <para>
/// ⚠ <b>Absence is load-bearing and is stated wherever it is not obvious.</b> Most of this surface
/// is optional, and in this loader an omitted table is usually a real city rather than a default —
/// no roads, no Trip model, nobody drives, every trade clears at the ceiling for ever. A reference
/// that listed keys and said nothing about omitting them would describe a language nobody writes.
/// </para>
/// <para>
/// ⚠ <b>The retired keys are deliberately absent</b> — <c>condemn_after</c>, <c>sample</c>,
/// <c>wage</c>, <c>sealing_decay_tau</c> in <c>[layers]</c>, the three
/// <c>adr/0148</c> moved to <c>[[business]]</c>, <c>occupants</c>/<c>jobs</c>/<c>parking</c>/
/// <c>footprint_tiles</c> from <c>plans/0052</c> and <c>plans/0053</c>, and <c>tenanted</c> from
/// <c>plans/0054</c>. They are known to the loader only so it can refuse them by name with a
/// sentence saying where they went. ⚠ <b>Count the <c>RefuseRetired</c> calls rather than trusting a
/// total here</b>: this sentence said <em>eight</em> and named five, which was two slices stale
/// before <c>plans/0054</c> touched it. They are permitted and never offered
/// (<c>RulesetLoader.Reader._retired</c>), they are not in the surface, and a note here would
/// advertise them.
/// </para>
/// </remarks>
public static class RulesetKeyNotes
{
    /// <summary>Every authored note, keyed <c>"&lt;context&gt; &lt;key&gt;"</c>.</summary>
    /// <remarks>
    /// <b>The context is spelled exactly as <c>RulesetLoader.ContextOf</c> spells it</b> — with the
    /// brackets, doubled for an array of tables, and an inline table written as its holder followed
    /// by the key that holds it (<c>[[rule]] inputs</c>). That is what lets the test compare these
    /// against the surface without a translation step, and a translation step is a place for the two
    /// to disagree.
    /// </remarks>
    public static IReadOnlyDictionary<string, string> All => Notes;

    /// <summary>The note for one key, or <c>null</c> where none is authored.</summary>
    public static string? For(string context, string key) =>
        Notes.TryGetValue($"{context} {key}", out string? note) ? note : null;

    private static readonly Dictionary<string, string> Notes = new(StringComparer.Ordinal)
    {
        ["[care] report_days"] = "Reporting window for deaths and missed work; independent of detailed trace retention.",
        ["[care] interval"] = "How often appointments are assigned and providers are discovered.",
        ["[care] routine_days"] = "Time between completed routine visits.",
        ["[care] illness_per_thousand"] = "Daily baseline chance of a generic illness episode.",
        ["[care] health_risk_per_thousand"] = "Additional daily illness chance per point of Household Health deficit.",
        ["[care] initial_severity"] = "Severity at illness onset.",
        ["[care] serious_severity"] = "Severity that prevents work and shopping.",
        ["[care] admission_severity"] = "Severity at which inpatient care is needed.",
        ["[care] recovery_per_day"] = "Natural improvement on a day without deterioration.",
        ["[care] treated_recovery_per_day"] = "Improvement under treatment.",
        ["[care] deterioration_per_day"] = "Severity gained on a day of deterioration.",
        ["[care] deterioration_percent"] = "Daily chance of deterioration without treatment.",
        ["[care] death_severity"] = "Severity at which untreated illness can become fatal.",
        ["[care] death_per_thousand"] = "Daily fatality risk at critical severity, multiplied by illness duration.",
        ["[care] visit_minutes"] = "Duration of an outpatient consultation.",
        ["[care] wait_days"] = "Acceptable routine wait at the habitual clinic.",
        ["[care] urgent_wait_days"] = "Acceptable wait at the habitual clinic for serious illness.",
        ["[care] priority_every_days"] = "Waiting duration that adds one point to appointment priority.",
        ["[care] switch_after_waits"] = "Excessive-wait days before successful fallback can change the habitual clinic.",
        ["[care] known_clinics"] = "Maximum clinics retained in a Household provider list.",
        ["[care] search_candidates"] = "Maximum Buildings examined per clinic discovery pass.",
        ["[care] history_keeps"] = "Maximum care events retained city-wide, including events for deceased Citizens.",
        ["[care] booking_days"] = "The forward appointment calendar horizon.",
        ["[care] floor_tiles_per_treatment"] = "Floor area needed for one simultaneous outpatient treatment.",
        ["[care] floor_tiles_per_bed"] = "Floor area needed for one inpatient bed.",
        ["[school] days"] = "Weekdays on which children attend school.",
        ["[school] bell_earliest_minute"] = "Earliest civil minute for a school bell.",
        ["[school] bell_latest_minute"] = "Latest civil minute for a school bell.",
        ["[school] dismiss_earliest_minute"] = "Earliest civil minute for school dismissal.",
        ["[school] dismiss_latest_minute"] = "Latest civil minute for school dismissal.",
        ["[school] retry_ticks"] = "Delay before retrying an interrupted service return journey.",
        ["[school] history_keeps"] = "Maximum care events retained city-wide, including events for deceased Citizens.",
        ["[[building]] care_days"] = "Weekdays offering outpatient appointments.",
        ["[[building]] care_opens_hour"] = "Civil opening hour for outpatient appointments.",
        ["[[building]] care_closes_hour"] = "Civil closing hour for outpatient appointments.",
        ["[[building]] bed_percent"] = "Share of facility floor area reserved for inpatient beds; the rest supports outpatient treatment.",
        ["[[building]] level"] =
            "Which school level a kind serving education teaches: 1 primary, 2 secondary, 3 "
            + "university. Refused on any kind that does not serve education. Required of an "
            + "education kind exactly where the file also states [schooling]; absent otherwise "
            + "means an undifferentiated school every family matches.",
        // ---- [[resource]] ---------------------------------------------------------------------
        ["[[resource]] name"] =
            "What this Resource is called. Every other table refers to it by this name, and the "
            + "engine never sees the string.",
        ["[[resource]] family"] =
            "Which of the five kinds of thing this is: a good moves as a Shipment on the Road "
            + "Graph and shows up in the traffic, a utility flows along the District adjacency "
            + "graph, money is conserved and does not move at all, labour is worker-time a "
            + "Business's present staff deposit and its own Rules spend as a local input, and a "
            + "service is a Professional Service a provider's Rule makes as a local output and a "
            + "client firm buys from the provider it keeps, through a pool input -- no Bin ever "
            + "holds one. The "
            + "family decides transport and whether a Bin holding it has a ceiling, so there is no "
            + "default. A labour Resource must declare a shelf life, and its Bin is owned by the "
            + "business and states no capacity.",
        ["[[resource]] need"] =
            "Which Household Need this Resource feeds when it is consumed. Only sustenance and "
            + "satisfaction may be named: the other two Needs are fed by travelling to a service "
            + "Building rather than by buying, and are declared with [[building]] serves instead. "
            + "Absent means the Resource feeds no Need, which is the ordinary case.",
        ["[[resource]] shelf_life_cycles"] =
            "How many cycles stock of this Resource stays good, from 1 to 4. At each of its own cycle "
            + "boundaries, a Bin's stock ages by one cycle and stock older than this is discarded. Withdrawals "
            + "take the oldest stock first. State it with shelf_life_cycle_minutes or not at all; "
            + "absent means the Resource never spoils. Money may not spoil.",
        ["[[resource]] shelf_life_cycle_minutes"] =
            "How long one shelf-life cycle lasts, in in-world minutes, from 1 to a year. Each Bin "
            + "ages on its own boundary within the cycle, offset from other Bins so a city's stock "
            + "does not all age on one Tick. Stock deposited just before its Bin's boundary ages a "
            + "full cycle at once.",

        ["[[resource]] storage"] =
            "Utility storage mode, \"none\" or \"reserve\". Required with link_per_crossing, and \"reserve\" requires link_per_crossing. "
            + "A Building may hold a Bin of a delivered Utility only when it is \"reserve\"; an undelivered Utility may keep local Bins. "
            + "The \"fills\" mode arrives with Sewage.",
        ["[[resource]] link_per_crossing"] =
            "Positive Utility link capacity per crossing. Its presence marks the Utility as delivered.",
        ["[[resource]] loss_per_road_tile"] =
            "Nonnegative delivered Utility loss per road tile. It requires link_per_crossing and defaults to zero.",
        ["[[resource]] import_per_connection"] =
            "How much of this delivered Utility one Outside Connection brings into the city per Day, "
            + "in the same units as link_per_crossing. The treasury pays the cheapest [[hinterland]] "
            + "price on the gate's edge for what arrives, and imports cover only what the District "
            + "networks are still short of. It requires link_per_crossing, and it is stated with a "
            + "[[hinterland]] price for the same Utility or not at all.",

        ["[[resource]] reach_minutes"] =
            "How far a buyer may stand from a provider of this service, in free-flow travel "
            + "minutes, from 1 to a day. Only a service has a reach, and it states either this or "
            + "remote. A Hinterland provider is reached from anywhere, so this binds only once the "
            + "city has its own providers.",
        ["[[resource]] remote"] =
            "true for a service delivered at any distance, in place of reach_minutes. Only a service "
            + "may state it, and false is refused: state reach_minutes instead.",

        // ---- [[building]] ---------------------------------------------------------------------
        ["[[building]] name"] =
            "What this kind of Building is called. [[zone_rule]] kind and [[rule]] kind refer to it "
            + "by this name.",
        ["[[building]] houses"] =
            "Whether a HOUSEHOLD may take a tenancy in a Building of this kind. It says whether and "
            + "never how many: the count is the Building's own floor area over [capacity] "
            + "floor_tiles_per_occupant, so two Buildings of one kind on differently-sized ground "
            + "hold different numbers. Households and Businesses share the one ceiling, and this is "
            + "one of the two permissions over it — see premises, which does not follow from this "
            + "one. Absent means no Household may live here, which is what most kinds are.",
        ["[[building]] premises"] =
            "Whether a BUSINESS may take a tenancy in a Building of this kind. houses' other half, "
            + "over the same single ceiling, and it governs both ways a trade arrives: the one this "
            + "kind comes with and one premised out of the unpremised pool. A kind declaring "
            + "business and not this is refused, because the trade would have nowhere to sit. A "
            + "kind declaring both is mixed use — the flats above the shop, competing for the same "
            + "tenancies. Absent means no Business may take premises here.",
        ["[[building]] parked"] =
            "Whether Buildings of this kind carry parking at all. Whether, and never how many: the "
            + "count is the Building's floor area over [capacity] floor_tiles_per_parking_space. It "
            + "exists so that a detached house may carry a driveway where a tower may not — a "
            + "parking minimum is a property of the city, and an exemption from it is a property of "
            + "the kind. Absent means the kind provides none.",
        ["[[building]] rent_per_floor_tile"] =
            "What one floor Tile of a Building of this kind costs a tenant per Day. A tenancy pays "
            + "this for the floor it occupies, times one plus the land value at its Lot, so two "
            + "dwellings of one kind rent for different amounts on different ground. A Business "
            + "occupies its Unit's floor and a Household an equal share of the Building's. Nothing "
            + "charges it: placement skips a dwelling a seeking Household cannot pay for, "
            + "reconsideration moves out a housed Household that falls below it, and the choice "
            + "model weighs what is left. Zero or absent means the kind is free to occupy.",
        ["[[building]] placement_cost"] =
            "What the treasury pays to place a Building of this kind by hand. Absent or zero means "
            + "the placement is free, which is what every kind meant before the key existed. The "
            + "city pays in full or the placement is refused, and the money leaves the money supply "
            + "rather than reaching anybody: construction money buys imported Materials, and there "
            + "is no import path for them to arrive by. Refused in a file that names no money.",
        ["[[building]] arrivals_per_day"] =
            "How many Households a Building of this kind admits from the Outside each Day. Stating "
            + "this is what makes the kind an Outside Connection, so absence means the kind is not "
            + "a gate; a stated zero is refused, because a door that never opens loads clean and "
            + "does nothing.",
        ["[[building]] serves"] =
            "Which Attended Need a Household travelling here satisfies — education or health. "
            + "Stating it is what makes the kind a service Building; absence means it is not one.",
        ["[[building]] business"] =
            "The trade a Building of this kind comes with when it is raised, naming a [[business]]. "
            + "Absent means it comes with none, which is almost every kind that has ever shipped.",
        ["[[building]] condemn_after_days"] =
            "How many Days the premises' own Rules may starve continuously before the Building is "
            + "condemned. Absent means this kind never declines.",
        ["[[building]] tenancy_ends_after_days"] =
            "How many Days a tenant's own Rules may starve continuously before the tenancy ends and "
            + "the tenant is put out. Independent of the premises' threshold: a kind may state "
            + "either, both or neither. Absent means tenancies here never end.",
        ["[[building]] sheds_occupant_after_days"] =
            "How many Days the premises may starve before the Building sheds one Occupant — the "
            + "first rung of decline, below condemnation. Requires condemn_after_days and must be "
            + "strictly shorter than it, or the Building would be abandoned before it could shed "
            + "anything. Absent means the kind sheds nobody on its way down.",
        ["[[building]] abandoned_when_empty_after_days"] =
            "How many Days a Building of this kind may house nobody before the city gives up on it. "
            + "This reads occupancy where condemn_after_days reads failure, so it kills surplus "
            + "stock rather than failing stock. It counts Households and not tenants of any kind, "
            + "so a shop sitting in a dwelling does not keep the clock from starting. Absent means "
            + "a Building of this kind stands empty for ever.",
        ["[[building]] abandoned_after_cut_off_days"] =
            "How many Days a Building of this kind may stand with no road to any Outside Connection "
            + "before the city abandons it. A Building is cut off when no foot or car path joins its "
            + "Access Point to a gate's, or when it has no Access Point. The clock starts at the road "
            + "edit that cuts it off and clears at the edit that reconnects it, and it never runs in "
            + "a world with no Outside Connection. Requires collapses_after_days. Absent means a "
            + "Building of this kind stands cut off for ever.",
        ["[[building]] collapses_after_days"] =
            "How many Days an abandoned Building stands as a shell before it collapses and the Lot "
            + "is clear again. Required of any kind that can be abandoned, because shells with no "
            + "sink are a collection that grows with elapsed time.",
        ["[[building]] bins"] =
            "The stores a Building of this kind carries, one entry per Resource. A Rule's local "
            + "scope draws on these.",
        ["[[building]] bins resource"] =
            "Which Resource this Bin holds, naming a [[resource]]. One Bin per Resource per kind.",
        ["[[building]] bins capacity"] =
            "How much of that Resource the Bin holds when full. Refused on a money Bin, which has no "
            + "physical ceiling — a finite one would mean a seller too rich to be paid.",
        ["[[building]] bins owner"] =
            "Whose Bin this is: the premises', or the tenant's. It is what makes a Rule over this "
            + "Bin the tenant's Rule rather than the Building's, and a tenant's Bins live exactly as "
            + "long as the tenancy. Absent means the premises own it.",
        ["[[building]] bins reserve"] =
            "Sizes this Bin as Days of cover instead of a literal capacity, naming the basket that "
            + "empties it and the profile that says how many Days. Changing what the basket uses "
            + "moves every Bin sized from it. Refused beside capacity, and on a money Bin.",
        ["[[building]] bins reserve profile"] =
            "Which [[reserve]] supplies the Days this Bin holds. Every Bin naming it moves together "
            + "when its Days change.",
        ["[[building]] bins reserve basket"] =
            "Which [[basket]] this Bin empties into, naming the daily use that the Days multiply. "
            + "The basket must name this Bin's Resource and belong to the same owner.",
        ["[[building]] bins reserve days"] =
            "Holds this one Bin for a different number of Days than its profile states. It is an "
            + "exception in Days and not in units, so a change to the basket still moves it; "
            + "removing the key returns the Bin to the profile.",

        // ---- [[basket]] -----------------------------------------------------------------------
        ["[[basket]] name"] =
            "What this basket is called. A Rule's basket and a Bin's reserve name it by this.",
        ["[[basket]] owner"] =
            "Which actor's daily use this describes: the premises, the occupant Household or the "
            + "business tenanting them. A Bin sized from this basket must belong to the same one.",
        ["[[basket]] use_per_day"] =
            "The Goods this basket covers and the whole units one actor uses of each per Day, "
            + "keyed by [[resource]] name. A Rule naming the basket consumes these at that rate "
            + "however often it fires, so a daily quantity need not divide evenly across firings. "
            + "Money is refused here.",

        // ---- [[reserve]] ----------------------------------------------------------------------
        ["[[reserve]] name"] =
            "What this reserve is called. A Bin's reserve profile names it by this.",
        ["[[reserve]] days"] =
            "How many Days of a basket's use a Bin sized from this profile holds. It is the shared "
            + "number; a Bin may state its own days to hold a different span.",

        // ---- [[recipe]] -----------------------------------------------------------------------
        ["[[recipe]] name"] =
            "What this conversion is called. A Rule's recipe names it by this.",
        ["[[recipe]] inputs"] =
            "The Goods each application of this recipe takes, in the same shape a Rule's own inputs "
            + "take. Amounts are per application, so a Rule applying the recipe four times takes "
            + "four times these.",
        ["[[recipe]] inputs resource"] =
            "Which Resource this term draws, naming a [[resource]].",
        ["[[recipe]] inputs amount"] =
            "How much of it one application draws.",
        ["[[recipe]] inputs scope"] =
            "Where the term draws from, as a Rule's own inputs scope does: local, pool or global.",
        ["[[recipe]] outputs"] =
            "The Goods each application of this recipe makes, in the same shape a Rule's own "
            + "outputs take, including map emissions.",
        ["[[recipe]] outputs resource"] =
            "Which Resource this term deposits, naming a [[resource]].",
        ["[[recipe]] outputs amount"] =
            "How much of it one application deposits.",
        ["[[recipe]] outputs scope"] =
            "Where the term deposits, as a Rule's own outputs scope does: local, pool, global or "
            + "map.",

        // ---- [[business]] ---------------------------------------------------------------------
        ["[[business]] name"] =
            "What this trade is called. [[building]] business names it.",
        ["[[business]] shift_start_earliest_hour"] =
            "The earliest hour of the Day a Business of this trade may open, as a whole in-world "
            + "hour. A Workplace draws one start hour and its whole staff share it, so a Citizen "
            + "stores no start hour at all. Required exactly when the trade employs somebody.",
        ["[[business]] shift_start_latest_hour"] =
            "The latest hour a Business of this trade may open. Hour 23 is the ceiling, because this "
            + "is an hour of the Day rather than a duration and hour 24 is the next Day's hour 0.",
        ["[[business]] wage_per_day"] =
            "What one job at this trade pays for one Day worked, as a flat rate. Paired with "
            + "pay_period_days: each is half a mechanism alone. Absent means the trade pays nothing.",
        ["[[business]] work_days"] = "Workdays as a Monday-first weekly bit mask. Absent preserves daily work.",
        ["[[business]] open_days"] = "Shop operating days as a Monday-first weekly bit mask, independent of staffing.",
        ["[[business]] opens_hour"] = "The daily opening hour for shopping purchases.",
        ["[[business]] closes_hour"] = "The daily closing hour; purchases arriving at or after closing fail.",
        ["[shopping] interval"] = "How often each Household considers replenishment, staggered across Ticks.",
        ["[shopping] low_days"] = "Supplies below this many Days of consumption prompt an outing.",
        ["[shopping] target_days"] = "The Days of consumption an outing tries to bring home, bounded by storage and affordability.",
        ["[shopping] severe_need"] = "Sustenance depth at which shopping can delay work and try one extra known shop.",
        ["[shopping] known_shops"] = "The maximum number of remembered providers per Household.",
        ["[shopping] search_candidates"] = "The number of nearby premises sampled when discovering shops, without inspecting stock.",
        ["[shopping] retry_ticks"] = "The delay before retrying an unsuccessful outing or an interrupted return.",
        ["[[business]] pay_period_days"] =
            "How many Days pass between paydays at this trade. One is daily; zero would be a payday "
            + "that never comes round.",

        ["[[business]] goes_bankrupt_after_days_in_arrears"] =
            "How many Days this trade may stay in arrears before it is wound up: the staff are "
            + "dismissed and the premises are left standing and empty. A trade falls into arrears "
            + "on a payday it cannot meet in full and leaves them on a payday it pays wages in full. "
            + "Required on a trade that pays a wage, and refused on one that does not.",
        ["[[business]] pays_owner_above_pay_periods"] =
            "How many pay periods of wages a Business keeps in its till. On a payday that pays "
            + "every worker in full, it pays the rest to its owner. A founded Business's owner is "
            + "the Household that founded it. A Business with no owner draws a housed Household "
            + "at random. Absent means no owner draw. Refused on a trade that pays no wage.",
        ["[[business]] quits_after_days_unpaid"] =
            "How many Days a worker at this trade goes paid short before leaving the job and "
            + "looking for another. Each payday that pays a worker less than they are owed adds "
            + "the pay period; a payday that pays them in full starts the count again. A trade that "
            + "states it also hires only while its till holds one pay period's wages for its staff "
            + "and the new hire. Absent means workers never leave for want of pay. Refused on a trade "
            + "that pays no wage.",
        ["[[business]] requires_tier"] =
            "The lowest Skill Tier this trade will hire, a minimum rather than a band — a Citizen "
            + "above it may still take the post. Absent means it hires anybody.",
        ["[[business]] tuition_per_day"] =
            "What this trade charges a Household In Education, per Day — the private-university "
            + "route to a degree, rationed by what a Household can pay rather than by places. "
            + "Refused unless the file declares a [[building]] serving education at level 3. "
            + "Absent means the trade is not a private university.",
        ["[[business]] opening_grant"] =
            "What the treasury pays into the balance of a Business of this trade that a Zone Rule "
            + "opens. The Money moves from the treasury, so none is created. A Zone Rule opens no "
            + "Business the treasury cannot pay in full, and its Building stands without the trade. "
            + "A Household that founds a Business capitalizes it from [founding] instead, and no "
            + "grant is paid. Absent pays nothing.",

        // ---- [[rule]] -------------------------------------------------------------------------
        ["[[rule]] name"] =
            "What this Rule is called. on_fail names another Rule by this.",
        ["[[rule]] basket"] =
            "Takes this Rule's inputs from a shared [[basket]] instead of listing them, at the "
            + "basket's daily rate. Refused beside inputs or outputs, and requires a fixed apply "
            + "count of one, because a daily quantity is spent once per firing.",
        ["[[rule]] recipe"] =
            "Takes this Rule's inputs and outputs from a shared [[recipe]] instead of listing "
            + "them. Refused beside inputs, outputs or a basket. The recipe's amounts are per "
            + "application, so this Rule's apply count still multiplies them.",
        ["[[rule]] kind"] =
            "Which [[building]] kind this Rule runs on. Whether it is the premises' Rule or its "
            + "tenant's is derived from the Bins its terms reach, never authored.",
        ["[[rule]] rate"] =
            "How often a Rule Instance re-arms, in Ticks — its reschedule interval. Distinct from "
            + "the sweep interval a Zone Rule or a Policy states: a Bin Rule is armed per Building "
            + "on the Event Wheel, not swept over the city.",
        ["[[rule]] apply"] =
            "How many times the Rule's terms are applied on one firing: either a band, or a count "
            + "derived from a Readout. Never both — below a band's minimum is a failure and a "
            + "derived zero is a success, so the two have colliding failure semantics.",
        ["[[rule]] apply min"] =
            "The fewest applications one firing may make. Falling below this is what makes the "
            + "firing a failure.",
        ["[[rule]] apply max"] =
            "The most applications one firing may make. Equal to min is the fixed case rather than a "
            + "second form.",
        ["[[rule]] apply derived"] =
            "The name of a Readout whose value sets the application count, instead of a band. The "
            + "readable set is declared in the simulation rather than in the Ruleset, and a Readout "
            + "must be readable against the entity this Rule hangs off.",
        ["[[rule]] apply percent"] =
            "How many applications one unit of the derived Readout is worth, as a percentage — 100 "
            + "is one application per unit. Only meaningful beside derived.",
        ["[[rule]] inputs"] =
            "What the Rule consumes on each application. A term that cannot be drawn is what makes "
            + "the firing fail, which is what arms the Failure Pressure the decline thresholds read.",
        ["[[rule]] inputs resource"] =
            "Which Resource this term draws, naming a [[resource]].",
        ["[[rule]] inputs amount"] =
            "How much of it one application draws. A Rule that moves nothing is a Rule with no term "
            + "rather than a term of zero.",
        ["[[rule]] inputs scope"] =
            "Where the term draws from: local is this Building's own Bin, pool is the District "
            + "market (a purchase, whose payment is implicit at the prevailing price), and global is "
            + "the treasury, which holds conserved Resources only. A term reaching the tenant's Bins "
            + "from a premises Rule is refused, because crossing an ownership boundary is a trade.",
        ["[[rule]] outputs"] =
            "What the Rule produces on each application, into a Bin or onto a Map Layer.",
        ["[[rule]] outputs resource"] =
            "Which Resource this term deposits, naming a [[resource]].",
        ["[[rule]] outputs amount"] =
            "How much of it one application deposits.",
        ["[[rule]] outputs scope"] =
            "Where the term deposits: local, pool, global, or map. The map scope is write-only, so a "
            + "Rule may emit to a Layer and can never read or wait on one. A service output is local "
            + "and adds to the provider's allowance for the Day rather than to a Bin.",
        ["[[rule]] outputs layer"] =
            "Which Map Layer a map-scoped term emits into. A Layer cell has no capacity, so such a "
            + "term never fails.",
        ["[[rule]] on_fail"] =
            "Another Rule to try when this one's inputs cannot be met — a source ladder over one "
            + "Bin. A Rule named here is a link rather than a head, so it is reached by walking a "
            + "failed chain and is never armed on its own rate.",
        ["[[rule]] fills"] =
            "Which Bin a fallback link is relieving, so a chain can be answered as one mechanism. "
            + "The map scope is refused: nothing ever waits on a Layer, so nothing can rescue a wait "
            + "on one.",
        ["[[rule]] reports"] =
            "The name of the Condition this Rule's failure reports under, which is what the "
            + "diagnosis panel groups by. Absent means the failure is not reported by name.",

        // ---- [[zone_rule]] --------------------------------------------------------------------
        ["[[zone_rule]] name"] =
            "What this Zone Rule is called.",
        ["[[zone_rule]] kind"] =
            "Which [[building]] kind this Rule raises on a Lot it accepts.",
        ["[[zone_rule]] zone"] =
            "Which permission bit a Lot must carry for this Rule to build on it — a bit index, not a "
            + "mask. A bit no zone command can paint is refused, because the Rule would sample Lots "
            + "for ever and build nothing.",
        ["[[zone_rule]] interval"] =
            "How many Ticks between sweeps of this Rule over the city. Distinct from a Bin Rule's "
            + "rate: a Zone Rule sweeps, it is not armed per Lot.",
        ["[[zone_rule]] revisit_ticks"] =
            "How long this Rule takes to look at every Lot once, in Ticks. The sample per trigger is "
            + "derived from this duration rather than authored, so the fraction of the city covered "
            + "per cycle does not shrink as the city grows. The draw is with replacement, so this is "
            + "a rate and not coverage.",
        ["[[zone_rule]] build_threshold_days"] =
            "How much unmet demand, in household-Days, must accumulate in a District before this "
            + "Rule raises a Building there, or opens its trade in a vacant Unit of a standing "
            + "Building of its kind. It is the entry cost for a trade, and today it is the only "
            + "brake on birth. Absent keeps the older predicate, which reads no demand at all.",
        ["[[zone_rule]] cooldown_days"] =
            "How many Days a District waits after raising a Building of this kind before it may "
            + "raise another — what damps the response to the demand signal. Opening a vacant "
            + "Unit neither waits for it nor restarts it. Requires "
            + "build_threshold_days, since a Rule reading no demand has nothing to damp.",
        ["[[zone_rule]] jobless_threshold_days"] =
            "How much waiting, in Citizen-Days, by Citizens who found every post in reach full must "
            + "accumulate in their home District before this Rule raises a Building there or opens "
            + "its trade in a vacant Unit. A second trigger beside build_threshold_days, sharing its "
            + "cooldown. Absent, the Rule does not read joblessness. Requires build_threshold_days.",

        // ---- [[band]] -------------------------------------------------------------------------
        ["[[band]] name"] =
            "What this density band is called.",
        ["[[band]] admits"] =
            "Which permission bits a Lot in this band may keep -- a list of bit indices, not a mask. "
            + "It is a CAP applied by intersection against the Lot's own permission set, so a band "
            + "can only ever take a permission away. Bands are ordered by declaration, least intense "
            + "first, and a band nobody declared admits everything.",

        // ---- [[life_stage]] -------------------------------------------------------------------
        ["[[life_stage]] name"] =
            "What this stage of a Household's life is called. next, childless and children_become "
            + "name a stage by this.",
        ["[[life_stage]] duration_days"] =
            "The fewest Days a Household spends in this stage before its countdown comes due.",
        ["[[life_stage]] spread_days"] =
            "The width of the window the countdown is drawn over, uniform on [duration, duration + "
            + "spread). Zero is a real answer and means every Household in this stage leaves it on "
            + "the same Day — which, for a city whose whole population was created at Tick 0, makes "
            + "the founding generation's echo run for the whole game.",
        ["[[life_stage]] next"] =
            "The stage a Household moves to when its countdown comes due. Absent means the stage is "
            + "terminal, which is the only way to spell that — a stage naming itself is refused.",
        ["[[life_stage]] childless"] =
            "The stage a Household goes to instead when it draws zero children on leaving this one. "
            + "Paired with the child band: each half alone loads clean and does nothing.",
        ["[[life_stage]] children_min"] =
            "The fewest children a Household bears on leaving this stage. Zero is the answer that "
            + "matters, because drawing zero is what routes a Household to the childless stage.",
        ["[[life_stage]] children_max"] =
            "The most it bears. The band is inclusive at both ends; equal ends mean every Household "
            + "bears the same number.",
        ["[[life_stage]] children_become"] =
            "The stage each child forms its own Household in when it leaves home. This is a door "
            + "into the Unplaced Pool, so a Ruleset stating it owes [placement] gives_up_after_days.",
        ["[[life_stage]] adult_age_min_days"] =
            "The youngest age a Citizen carries on becoming an adult in this stage. An age is drawn "
            + "on formation and never advances, so there is no default that is not a guess about a "
            + "population. Zero is unavailable: it is what marks a child.",
        ["[[life_stage]] adult_age_max_days"] =
            "The oldest such age. Required together with the minimum, of any stage a children_become "
            + "names.",
        ["[[life_stage]] centrality_base_percent"] =
            "Where this stage sits on the space-against-centrality axis when it looks for a home — 0 "
            + "wants room, 100 wants the middle of the city. Absent is the neutral value, which is "
            + "the placement this build had before preferences existed.",
        ["[[life_stage]] rent_weight_percent"] =
            "How heavily this stage weighs rent against everything else it wants from a home, as a "
            + "percent of the neutral weight. It scales the rent term in the comparison and is "
            + "never a budget \u2014 what a Household can pay at all is the affordability filter, "
            + "which runs before any scoring. Absent is the neutral weight, which is the placement "
            + "this build had before stages could disagree about price; a world stating "
            + "[immigration] is refused without it, because who presents themselves at a gate turns "
            + "on what they mind paying.",
        ["[[life_stage]] leaving_costs_rent"] =
            "The daily rent a Household in this stage will pay to stay in the city rather than leave "
            + "for a Hinterland when an adult finds every job in reach full. It is added to the "
            + "home's score in that comparison, on top of [placement] moving_costs_rent, so a stage "
            + "with a larger figure leaves later. It is a preference and never a timer. Absent is "
            + "zero. The comparison runs only when [placement] jobs_rent is stated.",
        ["[[life_stage]] centrality_spread_percent"] =
            "The width of the band a Household of this stage draws its own position from, so that a "
            + "stage is a distribution rather than one opinion. Zero means the stage agrees with "
            + "itself completely. The band must fit inside the axis.",
        ["[[life_stage]] school_level"] =
            "Which school level this stage's children attend: 1 primary, 2 secondary. A university "
            + "is refused here — it is attended by a Household In Education, a state and not a "
            + "Life Stage. Absent means this stage's children attend no school.",

        // ---- [[policy]] -----------------------------------------------------------------------
        ["[[policy]] name"] =
            "What this Policy is called. The player's governing panel addresses a Policy by this and "
            + "by nothing else, so an unnamed one is unaddressable rather than addressable by "
            + "position.",
        ["[[policy]] sweeps"] =
            "Which population the Policy runs over: household or business. A third, building, is "
            + "declared in the design and refused here, because a Building population is whichever "
            + "rows a predicate picks and there is no predicate.",
        ["[[policy]] interval"] =
            "How many Ticks between sweeps of this Policy over that population.",
        ["[[policy]] apply"] =
            "How many times the transfer is applied to each member on one sweep: a band, or a count "
            + "derived from a Readout.",
        ["[[policy]] apply min"] =
            "The fewest applications per member.",
        ["[[policy]] apply max"] =
            "The most. Equal to min is the fixed case.",
        ["[[policy]] apply derived"] =
            "The name of a Readout whose value sets the count. It must be readable against the "
            + "population this Policy sweeps — a Readout that only hangs off a Building has no row "
            + "here to read.",
        ["[[policy]] apply percent"] =
            "How many applications one unit of that Readout is worth, as a percentage.",
        ["[[policy]] transfer"] =
            "The movement of money the Policy makes, stated as both ends at once. That is what makes "
            + "it a transfer rather than a term list: the two sides balance inside one atomic Rule.",
        ["[[policy]] transfer from"] =
            "Which side the money leaves — typically local, the swept member's own balance. The pool "
            + "and map scopes are refused, because a pool term is a purchase whose payment is "
            + "implicit and a map cell has no capacity to draw from.",
        ["[[policy]] transfer to"] =
            "Which side it arrives at — typically global, the treasury.",
        ["[[policy]] transfer resource"] =
            "Which Resource moves, naming a [[resource]]. The treasury holds conserved Resources "
            + "only, so a global end means money.",
        ["[[policy]] transfer amount"] =
            "How much moves per application. For a tariff, money per Utility unit received; "
            + "zero switches billing off.",
        ["[[policy]] tool"] =
            "Which of the things a Policy does: transfer, charge, relief, subsidy or tariff. A tariff charges per delivered Utility unit received. A charge takes "
            + "money from a liable payer to the treasury; a relief takes a share off a Business's "
            + "profit tax bill and moves no money anywhere; a subsidy pays out of the treasury "
            + "against a daily funding bound. Absent means transfer -- the unconditional movement a "
            + "Policy was before the catalogue, and what every Policy written without this key is.",
        ["[[policy]] utility"] =
            "The delivered Utility a tariff bills. Only a tariff states this key. Each Utility has "
            + "at most one tariff, paid per unit received by the drawing Household or Business.",
        ["[[policy]] trade"] =
            "Which [[business]] this Policy is aimed at, naming a declared trade. Absent means every "
            + "member of the swept population. It narrows a business sweep, so it is refused beside "
            + "a household one: a Household has no trade, and the key would load clean and narrow "
            + "nothing.",
        ["[[policy]] ceiling"] =
            "The most a subsidy may pay out in one Day, rationed across every claimant at once "
            + "rather than paid in slot order until the money runs out. Only a subsidy has one, and "
            + "a subsidy states it: a grant with no bound is an entitlement. A stated zero is a "
            + "subsidy shipped switched off, which the player raises through the governing panel.",
        ["[[policy]] relief_percent"] =
            "The share of a qualifying Business's profit tax that a relief forgoes. Only a relief "
            + "has one, and a relief states it -- there is no transfer on a relief to carry it. A "
            + "relief can never pay a Business that owes no tax, which is the line between forgoing "
            + "revenue and spending it.",

        // ---- [[terrain]] ----------------------------------------------------------------------
        ["[[terrain]] name"] =
            "Which of the five terrain types this table prices: ordinary, rock, floodplain, marsh or "
            + "thin_soil. The set is closed — this selects a type the generator already places "
            + "rather than declaring one. A file prices all five or none.",
        ["[[terrain]] base_fertility_percent"] =
            "The ceiling this ground's Fertility starts at, as a percentage of fully fertile. 100 is "
            + "the top of the scale rather than a tuning choice.",
        ["[[terrain]] sealing_decay_tau"] =
            "How many scheduled updates this ground takes to shed its Sealing once it is no longer "
            + "built on. Zero means never, which is a real answer and is rock's.",

        // ---- [[hinterland]] -------------------------------------------------------------------
        ["[[hinterland]] edge"] =
            "Which side of the map this Hinterland sits behind — north, south, east or west — shared "
            + "by every Outside Connection on that edge. The edge is what a Hinterland is, so there "
            + "is no default and two Hinterlands may not share one.",
        ["[[hinterland]] emigrant_balance_min"] =
            "The least money a Household arriving from this Hinterland brings with it.",
        ["[[hinterland]] emigrant_balance_max"] =
            "The most. Stated as a band rather than one figure, because a single figure gives every "
            + "arrival the same means.",
        ["[[hinterland]] reachable_jobs"] =
            "Open posts reachable from an Outside home, in the qualified-vacancy units used by arrival "
            + "choice. Non-negative. Absent means zero; without placement.jobs_rent it changes no choice.",
        ["[[hinterland]] export_budget"] =
            "The most this Hinterland pays the city for exports in one Day, from 0 to 2147483647. "
            + "It buys at its prices, the figure it also sells at, and only Goods a city firm made "
            + "and had no room to store. When several Hinterlands price a Good, the highest payer "
            + "with budget left for at least one minimum batch buys it, as many batches as that "
            + "budget covers. Absent or zero buys nothing.",
        ["[[hinterland]] rent"] =
            "What a home costs per Day out here, as a whole tenancy and not a rate per Tile. It is what "
            + "a prospective Household compares against the cost of living in the city, and what a "
            + "Household waiting for somewhere to live compares against every home it is shown. "
            + "Required beside a choice model and refused without one.",
        ["[[hinterland]] centrality_tiles"] =
            "How far from a centre life out here is, in the Tiles the map is measured in. It puts "
            + "the Outside on the same scale a dwelling's walk to the centre is on, so that a "
            + "Household weighing one against the other is measuring both from the same place. "
            + "Required beside a choice model and refused without one.",
        ["[[hinterland]] prices"] =
            "What this Hinterland will sell each Good or service for, one entry each. These are the only "
            + "authored anchor under every price in the design: a District's Pool may charge up to "
            + "the cheapest declared Hinterland price and no more.",
        ["[[hinterland]] prices resource"] =
            "Which Good, service or delivered Utility is being priced, naming a [[resource]]. A "
            + "Utility priced here is imported at an Outside Connection on this edge and states "
            + "import_per_connection. An undelivered utility reaches no network, and money is what "
            + "a price is denominated in rather than a thing that has one, so neither may be.",
        // ---- [[hinterland.population]] --------------------------------------------------------
        ["[[hinterland.population]] stage"] =
            "Which Life Stage every Household of this composition is in, naming a [[life_stage]]. "
            + "The stage decides what the family wants from a home and whether it can carry "
            + "children at all. It is resolved by the stage's authored name rather than by its "
            + "position, so reordering the stages does not repopulate the Outside.",
        ["[[hinterland.population]] adults_by_tier"] =
            "How many of the Household's adults hold each Skill Tier, lowest first. Exactly three "
            + "entries, because the Tiers are a closed set: a shorter list would read as 'the rest "
            + "are zero', which is an author who has forgotten a Tier and an author who meant none "
            + "writing the same thing. A composition with no adult at any Tier is refused.",
        ["[[hinterland.population]] children"] =
            "How many children each Household of this composition carries. The stage must state a "
            + "school_level to carry any, because the level is a property of the stage rather than "
            + "of the child \u2014 children imported into a stage naming no level would arrive "
            + "with nothing to school them.",
        ["[[hinterland.population]] money_band"] =
            "Which third of this Hinterland's emigrant balance range the Households carry, numbered "
            + "from 0 lowest. A band holding no amount is refused: a narrow balance range leaves "
            + "the upper bands empty, and stock in one would be counted, recovered and never "
            + "drawable.",
        ["[[hinterland.population]] households"] =
            "How many Households of this exact composition stand behind the edge at world creation, "
            + "and the count the Outside recovers back to. Zero is legitimate and declares a "
            + "composition the Outside keeps none of but will hold returns in. At least one "
            + "composition somewhere in the world holds a positive count.",

        // ---- [immigration] --------------------------------------------------------------------
        ["[immigration] reconsider_days"] =
            "How often a Household outside weighs the city against the life it already has. It "
            + "counts occasions and is not an arrival rate: what each occasion decides is the "
            + "choice model's answer. Stating the table at all is what turns a counted population "
            + "into a flow, and every arrival in a world without it comes from an Arrive command.",
        ["[immigration] recovery_days"] =
            "How long the Outside takes to return to the resting stock its populations authored, "
            + "from either direction \u2014 below target it adds Households, above target it "
            + "removes them and reports the removal as turnover. Zero freezes the stock both ways, "
            + "which is the world that demonstrates depletion with nothing refilling behind it.",
        ["[immigration] queue_wait_days"] =
            "The longest a Household willing to come waits at a gate whose quota is spent before it "
            + "gives up and goes back to the stock.",
        ["[immigration] queue_reconsider_days"] =
            "How often a Household waiting at a full gate weighs that wait again. It is strictly "
            + "shorter than queue_wait_days: a review at or beyond the wait it reviews never runs, "
            + "because the family's patience expires first.",

        ["[[hinterland]] prices price"] =
            "The import price, which becomes the ceiling on what that Good can cost inside the city. "
            + "Delete the entry to leave a Good unpriced; a price of zero would make it free "
            + "everywhere for ever instead.",

        // ---- [[lattice]] ----------------------------------------------------------------------
        ["[[lattice]] origin_east_tiles"] =
            "How far east of the map's corner this Street lattice starts, in Tiles, on the block "
            + "grid. What a file authors is where a settlement is; its extent and its share of the "
            + "population are derived.",
        ["[[lattice]] origin_north_tiles"] =
            "How far north, on the same grid. Absent [[lattice]] tables altogether mean one lattice "
            + "at the origin corner, and the gap between two origins is the entire content of a "
            + "two-settlement world.",

        // ---- [layers] -------------------------------------------------------------------------
        ["[layers] pollution_period"] =
            "How many Ticks between recomputations of the pollution field.",
        ["[layers] pollution_offset"] =
            "Which Tick of that cycle pollution fires on. It has to sit inside the period, or the "
            + "Layer would never be recomputed at all.",
        ["[layers] pollution_decay_ticks"] =
            "How long a plume takes to fade, as a duration in Ticks. Zero means it never fades. A "
            + "decay shorter than the period it runs at is refused, because it would round to zero "
            + "updates and behave as never while reading as fast.",
        ["[layers] kernel_metres"] =
            "How far an industrial pollution source reaches, in metres — the width of the diffusion "
            + "kernel. Baked into the world at creation and refused on reload.",
        ["[layers] land_value_period"] =
            "How many Ticks between recomputations of the land value field.",
        ["[layers] land_value_offset"] =
            "Which Tick of that cycle land value fires on.",
        ["[layers] land_value_tau"] =
            "The time constant land value moves on — how much momentum it has. A period of 1 is land "
            + "value with no momentum; a tau of 0 is not a time constant, since it divides.",
        ["[layers] sealing_decay_period"] =
            "How many Ticks between recomputations of the Sealing field.",
        ["[layers] sealing_decay_offset"] =
            "Which Tick of that cycle Sealing fires on. How fast each ground actually sheds Sealing "
            + "is per terrain type, on [[terrain]] sealing_decay_tau.",
        ["[layers] woodland_regrowth_period"] =
            "How many Ticks between recomputations of the woodland field.",
        ["[layers] woodland_regrowth_offset"] =
            "Which Tick of that cycle woodland regrowth fires on.",
        ["[layers] woodland_regrowth_days"] =
            "How many Days a Cell cleared of all its forest takes to grow back to what the seed "
            + "laid. Omit the key for a world where forest never returns; zero is refused, because "
            + "it would mean instantly rather than never.",
        ["[layers] noise_range_metres"] =
            "How far a road's noise reaches from it, in metres.",
        ["[layers] noise_intensity_percent"] =
            "How loudly one Vehicle per Tick radiates at one Tile, as a percent. Not a scale: the "
            + "level is logarithmic above unity and linear below it, so this decides which regime "
            + "the city sits in.",
        ["[layers] shoreline_range_metres"] =
            "How far a fouled Water Body reaches from its edge, in metres. A world with no water is "
            + "spelled by omitting [water], not by writing zero here.",
        ["[layers] shoreline_intensity_percent"] =
            "How strongly a completely fouled body radiates at one Tile from its edge, as a percent. "
            + "Its multiplicand is a fill fraction where noise's is an unbounded flow, so the two "
            + "intensities are not comparable.",
        ["[layers] desirability_pollution_percent"] =
            "How much pollution subtracts from desirability, as a weight. Zero removes the term "
            + "rather than defaulting it.",
        ["[layers] desirability_noise_percent"] =
            "How much noise subtracts from desirability. Zero removes the term.",
        ["[layers] desirability_shoreline_percent"] =
            "How much a fouled shoreline subtracts from desirability. Zero removes the term.",
        ["[layers] fertility_pollution_percent"] =
            "How much fully fertile ground a unit of pollution costs, as a percent. It weighs the "
            + "pollution term for every Cell alike rather than per terrain type, which is why it "
            + "lives here and not on [[terrain]]. There is deliberately no sealing counterpart: a "
            + "fully built Cell has no farmland, which pins that coefficient.",

        // ---- [placement] ----------------------------------------------------------------------
        ["[placement] interval"] =
            "How many Ticks between passes that drain the Unplaced Pool into standing dwellings. "
            + "Omitting the whole [placement] table means the pass does not run and nobody is ever "
            + "housed, which is loud rather than quiet — the Pool grows and the Census says so.",
        ["[placement] revisit_ticks"] =
            "How long the placement pass takes to look at everybody waiting in the Pool once, in "
            + "Ticks. The sample per trigger is derived from this, so the fraction of a housing "
            + "queue cleared per cycle does not shrink as the queue grows.",
        ["[placement] candidates"] =
            "How many dwellings one Household looks at on one occasion before waiting for the next. "
            + "A behaviour model rather than a budget: a family that sees three flats and takes the "
            + "first with room is not an optimiser being approximated.",
        ["[placement] move_at_need"] =
            "The Sustenance or Satisfaction deficit at which a continuing shortage can prompt "
            + "a move. Requires reassessment and Needs; each tenancy must endure its own shortage "
            + "long enough to reach this depth. Absent means shortages never prompt moves.",
        ["[placement] reconsider_ticks"] =
            "The duration used to size a sample of housed Households for reassessment, in Ticks; "
            + "sampling is with replacement and does not guarantee coverage. Unaffordable rent "
            + "or an enabled shortage criterion returns a Household to the Unplaced Pool, so the Ruleset "
            + "owes gives_up_after_days. Absent means no reassessment.",
        ["[placement] gives_up_after_days"] =
            "How long a Household keeps looking for a home before it gives up and leaves. Required "
            + "of any Ruleset with a door into the Pool — a gate kind, a reassessment sweep, or a "
            + "life stage whose children leave home — because a Pool with an inflow and no sink "
            + "grows without bound. Absent means nobody ever gives up, which is only coherent in a "
            + "world with no door in it.",

        ["[placement] mu_percent"] =
            "How sharply a Household acts on what it prefers, as a percent, where 100 is the scale "
            + "the choice model is written around. Higher is more decisive and also narrower: an "
            + "option far enough below the best stops being possible rather than becoming "
            + "unlikely. Absent means the best-scoring candidate is taken outright.",
        ["[placement] centrality_tiles_per_unit"] =
            "How far a Household would walk to trade one unit of what it prefers, in Tiles. It is "
            + "what makes distance comparable with rent. Required beside mu_percent and refused "
            + "without it.",
        ["[placement] jobs_rent"] =
            "Daily rent equivalent of ln(1 + qualified vacancies reachable on foot within the Commute "
            + "Budget), shared by all Life Stages. Non-negative; absent or zero disables the arrival "
            + "term. Requires mu_percent and [trips] with commute_budget_minutes. Cheap housing may "
            + "offset zero jobs; no job-access filter is added.",
        ["[placement] rent_per_unit"] =
            "The difference in daily rent worth one unit of what a Household prefers. It is what "
            + "makes rent comparable with distance, and it is a soft trade-off rather than the "
            + "affordability test, which stays a filter. Required beside mu_percent and refused "
            + "without it.",

        ["[placement] moving_costs_rent"] =
            "The daily rent a Household would pay to stay where it is rather than move. It is what "
            + "makes a home it already has worth more to it than the same home would be to a "
            + "stranger, so a marginal improvement elsewhere does not empty the city every time the "
            + "reassessment sweep runs. Zero means moving costs a family nothing. Required beside "
            + "mu_percent and refused without it.",

        // ---- [jobs] ---------------------------------------------------------------------------
        ["[jobs] interval"] =
            "How many Ticks between passes that assign work to Citizens who have none. Omitting the "
            + "whole [jobs] table means nobody is ever assigned work. The table is refused without a "
            + "Commute Budget above it, because the pass has no search radius of its own.",
        ["[jobs] revisit_ticks"] =
            "How long the assignment pass takes to look at every Citizen once, in Ticks.",
        ["[jobs] candidates"] =
            "How many workplaces one Citizen looks at on one occasion. A person who sees three "
            + "places with a vacancy and takes the first one near enough to walk to is satisficing, "
            + "not optimising.",
        ["[jobs] shift_hours_min"] =
            "The shortest working day in this city, in whole in-world hours. It doubles as the gap "
            + "between a Citizen's two journeys, so it must exceed the Commute Budget or somebody "
            + "could still be travelling to work when the roster says they leave it.",
        ["[jobs] shift_hours_max"] =
            "The longest working day. Staff share a start hour and so arrive together; they leave "
            + "spread over this band, which makes it the evening peak's whole width. Equal bounds "
            + "are a control rather than a mistake.",
        ["[jobs] dismissed_after_failed_commute_days"] =
            "How many Days a Citizen's outbound commutes may keep failing before the job is lost. "
            + "The clock starts at the first failed commute, counts days off, and clears on the next "
            + "completed one. Omit it and a failed commute never costs the job.",
        ["[jobs] arrive_early_max_minutes"] =
            "How far ahead of their Shift a Citizen may aim to arrive, in whole in-world minutes. "
            + "Start hours are on the hour, so without this the whole city departs on a handful of "
            + "Ticks and the morning comes out a plateau of equal bars. Zero means everybody cuts it "
            + "fine.",
        ["[jobs] wage_tier_percent"] =
            "What each of the three Skill Tiers is paid, as a percent of the trade's posted rate — "
            + "exactly three entries, the first of which restates the posted rate and can only be "
            + "100. Absent means every tier is paid the same.",
        ["[jobs] experience_per_day"] =
            "What one Day worked is worth toward promotion. Required together with "
            + "tier2_experience: a rate with no ceiling is half a mechanism.",
        ["[jobs] tier2_experience"] =
            "How much accumulated experience promotes a Citizen to Tier 2. Required together with "
            + "experience_per_day.",
        ["[jobs] unschooled_experience_percent"] =
            "What one Day worked is worth to a Citizen who missed schooling, as a percent of the "
            + "schooled rate. Absent means a missed childhood costs nothing on this axis.",
        ["[jobs] experience_premium_percent"] =
            "The premium a Citizen has earned inside their own band at its ceiling, as a percent "
            + "added to their pay — the design's one source of productivity growth within a tier. "
            + "Absent means experience never adds to pay.",
        ["[jobs] labour_per_day"] =
            "What a full Day of continuous work deposits into the Business's labour Bin, before "
            + "grading. It counts elapsed work: each on-duty Tick deposits an equal share, so a "
            + "longer shift deposits more. wage_per_day counts a Day worked instead and pays the "
            + "same for any shift length. Required exactly when a labour Resource is declared.",
        ["[jobs] labour_tier_percent"] =
            "What each of the three Skill Tiers deposits, as a percent of labour_per_day — exactly "
            + "three entries, the first of which can only be 100. Independent of wage_tier_percent, "
            + "because pay and productivity are separate causes. Absent means every tier deposits "
            + "the same.",
        ["[jobs] labour_experience_premium_percent"] =
            "The premium a Citizen has earned inside their own band at its ceiling, as a percent "
            + "added to the labour they deposit. Independent of experience_premium_percent. Absent "
            + "means experience never adds to labour.",

        // ---- [schooling] ------------------------------------------------------------------------
        ["[schooling] attendance_weight_percent"] =
            "How much of the childhood score the attendance term carries; the depth term carries "
            + "the rest.",
        ["[schooling] full_attendance_days"] =
            "Secondary Days that score a full 100 on the attendance term.",
        ["[schooling] primary_gate_days"] =
            "Primary Days below which secondary attendance counts for nothing at all — the gate.",
        ["[schooling] tier2_score"] =
            "The childhood score at or above which an adult forms at Tier 2. Also the university "
            + "qualification, because the two are the same claim about the same childhood.",
        ["[schooling] university_days"] =
            "How many Days In Education confers Tier 3. Required exactly of a file declaring a "
            + "[[building]] serving education; refused of one that declares none.",

        // ---- [roads] --------------------------------------------------------------------------
        ["[roads] block_tiles"] =
            "The Street grid spacing in Tiles — the block. It decides Segment count and therefore "
            + "every routing figure downstream. Omitting the whole [roads] table means the world has "
            + "no roads at all.",
        ["[roads] block_spread_tiles"] =
            "How much wider the wide line of each four-line period is, and how much narrower the "
            + "narrow one — so the lattice comes out with a hierarchy of streets instead of one "
            + "block size everywhere. Absent means the lattice is uniform, which is what every "
            + "other shipped file states. It moves no mean: every period sums to four nominal "
            + "blocks, so the network's grain is unchanged and only its uniformity moves. A world "
            + "stating it may declare only one [[lattice]], at origin 0.",
        ["[roads] arterial_count"] =
            "How many freeform Arterials cross the map. Zero is a city of Streets alone, and "
            + "therefore a city where Severance cannot happen — which is what every city-modelling "
            + "Ruleset states, because an Arterial is a player tool that does not belong in a "
            + "generator.",
        ["[roads] arterial_junction_tiles"] =
            "How many Tiles of Arterial lie between two authored Junction pieces, which is that "
            + "Arterial's Segment length.",
        ["[roads] foot_crossing_every"] =
            "Keep a pedestrian crossing at every nth Street an Arterial severs. Zero means no "
            + "crossings and a network cut in two for anybody on foot.",
        ["[roads] foot_paths_per_thousand_blocks"] =
            "How many blocks in a thousand get a cut-through for pedestrians. The stronger Severance "
            + "lever of the two.",
        ["[roads] street_speed_kph"] =
            "Free-flow speed on a Street, in km/h, converted exactly at load because the library "
            + "holds no metres and no seconds.",
        ["[roads] arterial_speed_kph"] =
            "Free-flow speed on an Arterial.",
        ["[roads] walk_speed_kph"] =
            "Walking speed on foot. It is also what turns the Commute Budget into the box the job "
            + "search draws candidates from.",
        ["[roads] street_capacity_per_hour"] =
            "How many Vehicles an hour a Street carries before the volume-delay function starts "
            + "slowing it.",
        ["[roads] arterial_capacity_per_hour"] =
            "The same for an Arterial.",
        ["[roads] foot_path_capacity_per_hour"] =
            "The same for a foot path.",
        ["[roads] min_segment_length_tiles"] =
            "The shortest Segment a Street lay may leave, including both halves of every Segment "
            + "the new Street splits where it crosses or ends. An edit that would leave a shorter "
            + "one is refused. Absent means one plot width, 2 × block_tiles / lots_per_segment.",
        ["[roads] min_crossing_angle_degrees"] =
            "The shallowest angle, in degrees, at which a new Street may cross or end on an "
            + "existing Segment. A shallower meeting is refused, because it leaves a sliver of "
            + "ground no plot fits. Absent means 30.",
        ["[roads] min_curve_radius_tiles"] =
            "The tightest curve a Street may be laid on, as a radius in Tiles. A tighter curve is "
            + "refused. Straight Streets have no radius and always pass. Absent means half of "
            + "block_tiles.",
        ["[roads] dense_core_percent"] =
            "How far from the town's middle the generator keeps every grid line, in percent of the "
            + "town's radius. The town is the ground the starting population needs, so the core "
            + "grows with the city. Inside it every block is one lattice square. Absent means 0.",
        ["[roads] merged_block_percent"] =
            "The share of 2×2 groups of lattice squares beyond dense_core_percent that the generator "
            + "lays as one block, by leaving out the four Streets inside the group. The share rises "
            + "from 0 at the core's edge to this value at the town's edge, and holds beyond it. "
            + "A merged block carves the building patterns of its own size. A group an Arterial "
            + "crosses never merges. Absent or 0 keeps every grid line.",
        ["[roads] woodland_merge_percent"] =
            "The merge chance a fully wooded 2×2 group adds beyond the dense core, in percent. A "
            + "group half covered adds half. It applies only when merged_block_percent is above 0. "
            + "Absent means 0.",
        ["[roads] upkeep_per_segment_per_day"] =
            "What the treasury pays each Day for every Road Segment, foot paths and Arterials "
            + "included. Absent or zero means roads cost nothing to keep. A treasury that cannot "
            + "pay the whole bill pays what it holds, and the rest is not owed later. The money "
            + "leaves the money supply, because Upkeep buys imported Materials. Refused in a file "
            + "that names no money.",

        // ---- [capacity] -----------------------------------------------------------------------
        ["[housing_construction] preference_persistence_ticks"] =
            "Elapsed Ticks from first to latest qualifying search observation required for preference mismatch; positive. Waiting without observations does not qualify.",
        ["[housing_construction] preference_freshness_ticks"] =
            "Maximum Tick gap between qualifying observations and maximum age at construction; positive. A larger gap restarts the episode. Tune against placement revisit_ticks and sampling coverage.",
        ["[housing_construction] preference_margin_percent"] =
            "Minimum utility gap below the Household's Outside for every affordable available home, in hundredths of a utility unit; 1..10000. Rounded up in Q16.16; neither random rejection nor a minor improvement qualifies.",
        ["[housing_construction] alignment_bonus"] =
            "Added draw weight for matching an immediate standing neighbour's Street wall; 0..1000. Applies only among equally useful arrangements.",
        ["[housing_construction] same_form_bonus"] =
            "Additional weight for the same form at a matching Street wall; 0..alignment_bonus. No permanent founding identity is stored.",
        ["[housing_construction] max_seekers"] =
            "Maximum distinct current unplaced Households assessed; 1..256. Samples are never extrapolated.",
        ["[housing_construction] max_building_slots"] =
            "Complete standing-home coverage budget, including dead Building slots. Exceeding it refuses construction; 1..1048576.",
        ["[housing_construction] max_lot_slots"] =
            "Complete Lot geometry coverage budget, including dead slots. Exceeding it refuses construction; 1..1048576.",
        ["[housing_construction] max_sources"] =
            "Maximum adjacent whole vacant Lots in the local comparison window; 1..16.",
        ["[housing_construction] max_candidates"] =
            "Maximum form/site attempts, including failed checks; 1..64. Compare one or two Buildings, committing only the first.",
        ["[housing_construction] surplus_percent"] =
            "Permitted capacity surplus above distinct uncovered seekers, rounded up, and capped by max_surplus; 0..100.",
        ["[housing_construction] max_surplus"] =
            "Absolute cap on surplus tenancies per proposed arrangement; 0..256. Zero seekers never supports construction.",
        ["[[housing_form]] name"] =
            "Unique authored name for this housing form envelope. Package declarations lower their id to this name.",
        ["[[housing_form]] pattern"] =
            "Built form: 0 Detached, 1 Perimeter, 2 BackToBack, 3 Courtyard, 4 Slab, 5 Tower. Independent of intensity.",
        ["[[housing_form]] min_frontage_tiles"] =
            "Minimum whole-site frontage for this form, in Tiles.",
        ["[[housing_form]] max_frontage_tiles"] =
            "Maximum whole-site frontage for this form, in Tiles. Maximum capacity must be earnable within max_seekers and the surplus bound.",
        ["[[housing_form]] min_depth_tiles"] =
            "Minimum whole-site depth behind its Street, in Tiles.",
        ["[[housing_form]] max_depth_tiles"] =
            "Maximum whole-site depth behind its Street, in Tiles.",
        ["[[housing_form]] storeys"] =
            "Realised storeys of this authored form; 1..255.",
        ["[[housing_form]] setback_tiles"] =
            "Inset on every side of the site, in Tiles; must leave a positive footprint.",
        ["[[housing_form]] weight"] =
            "Relative deterministic draw weight among equally useful first Buildings; 1..1000. Surplus capacity adds no usefulness.",
        ["[land_permissions] max_records"] =
            "Maximum geographic permission records. Provisional default: 1048576; minimum: 8. "
            + "Paint exceeding the final count is refused without mutation. Reload cannot lower this "
            + "below the saved slot high-water mark.",
        ["[capacity] floor_tiles_per_occupant"] =
            "How much floor one tenancy takes, in Tiles. A Building's occupancy is its floor area — "
            + "its footprint on every storey — divided by this, so it varies with the ground the "
            + "Building stands on rather than with its kind. Omitting the whole [capacity] table "
            + "means no Building in the city holds anybody.",
        ["[capacity] floor_tiles_per_job"] =
            "How much floor one job takes, in Tiles. A Business employs its share of its premises' "
            + "floor area divided by this, its share being one of the Building's tenancies — so one "
            + "trade employs differently in a terrace and in a slab. Absent means nobody in this "
            + "city is employed anywhere.",
        ["[capacity] floor_tiles_per_parking_space"] =
            "How much floor a Building must have per parking space it is given, in Tiles. It is a "
            + "parking minimum, which is a property of a city rather than of a building. Absent "
            + "means the city has no parking at all.",
        ["[capacity] floor_tiles_per_place"] =
            "How much floor one attendance a Day takes at a service Building, in Tiles. A school's "
            + "places are its floor area divided by this, so a bigger school teaches more children "
            + "and where the schools stand matters as much as how many there are. It is the one rate "
            + "in this table whose absence means the OPPOSITE of the other three: it is a ceiling "
            + "rather than a supply, so omitting it means no service Building is ever full. It is "
            + "refused in a Ruleset where no kind declares serves, because a ceiling nothing can "
            + "reach would sit there reading as a mechanism this world has.",

        // ---- [lots] ---------------------------------------------------------------------------
        ["[lots] lots_per_segment"] =
            "Number of Addresses per Street Segment used by block-based subdivision and form ranking. Explicit residential frontage controls Detached and Perimeter parcel counts instead.",

        ["[lots] residential_frontage_tiles"] =
            "Target parcel frontage in Tiles for Detached and Perimeter forms. Longer Streets carry more parcels. Fixed at world creation; absence uses the demonstration subdivision.",
        ["[lots] residential_depth_tiles"] =
            "Depth of residential parcels in Tiles, bounded by the available block interior. Fixed at world creation.",
        ["[lots] house_width_tiles"] =
            "Detached house frontage in Tiles, centred inside its parcel. Fixed at world creation.",
        ["[lots] house_depth_tiles"] =
            "Detached house depth in Tiles, centred inside its parcel. Fixed at world creation.",
        ["[lots] house_storeys"] =
            "Detached house height in storeys; the starting height for residential forms with explicit parcel dimensions. Fixed at world creation.",

        ["[lots] street_half_width_tiles"] =
            "Ground reserved on each side of a Street centreline, in Tiles. Footprints clear this "
            + "strip on all four block edges; the shell draws the same Street width. Fixed at world creation.",

        ["[lots] trade_form"] =
            "How trade blocks are laid out. \"car_park_centre\" makes each trade block one Lot with "
            + "a single-storey row of Units at the rear and a surface car park in front, and needs "
            + "the [parking] stall sizes. A centre alone on its block gives up a side strip to three "
            + "pad sites. \"by_band\" draws each trade block's form from its band's tier: a car-park "
            + "centre or a sales yard in the low tier, a shop-house parade, a supermarket, a "
            + "precinct or a market hall in the middle, a shop-house parade or a high-street block in the high tier. It also needs the "
            + "stall sizes. Only world creation lays trade forms out; a block zoned for trade in play "
            + "follows its density band. Omitted, trade blocks follow their density band. Fixed at "
            + "world creation.",
        ["[lots] trade_form_weights"] =
            "How often each trade form is drawn within its tier, relative to the others in that tier, "
            + "as an inline table. An omitted form weighs 1. Needs trade_form = \"by_band\". No weight "
            + "may be negative, and each tier needs a form of positive weight. Fixed at world creation.",
        ["[lots] trade_form_weights car_park_centre"] = "The weight of a car-park centre in the low tier.",
        ["[lots] trade_form_weights sales_yard"] =
            "The weight of a sales yard in the low tier: a block of four Lots, each a shed and a yard "
            + "behind a band of parking.",
        ["[lots] trade_form_weights shop_house_parade"] =
            "The weight of a shop-house parade, in both the middle and the high tier.",
        ["[lots] trade_form_weights supermarket"] = "The weight of a town supermarket in the middle tier.",
        ["[lots] trade_form_weights precinct"] =
            "The weight of a precinct in the middle tier: a whole block of shop rows either side of "
            + "walkways, with a deck behind. On the tier's upper rung it rises to 2 storeys.",
        ["[lots] trade_form_weights market_hall"] =
            "The weight of a market hall in the middle tier: a whole block with a hall of small stalls "
            + "on its south half and a market square on its north. It has no parking.",
        ["[lots] trade_form_weights high_street_block"] = "The weight of a high-street block in the high tier.",

        ["[lots] setback_tiles"] =
            "Maximum independent random inset in Tiles for block-based footprints and explicit Perimeter parcels. Explicit Detached houses use centred house dimensions instead. Reserved Street ground is always excluded.",

        ["[lots] demolition_price_per_tile"] =
            "The land price per Tile of Lot footprint on ground of zero land value, also used to "
            + "price occupied demolition. The price is multiplied by one plus the land value at the "
            + "Lot, so polluted or noisy ground is cheaper to clear and shoreline dearer, and land "
            + "value of minus one or below clears free. The price is shared equally among the evicted "
            + "Households and displaced Businesses. A Building nobody occupies demolishes free. "
            + "Absent or zero means occupied demolition is free. Requires a money Resource.",

        ["[lots] construction_charge_per_floor_tile"] =
            "Money a Household pays outside the city per floor Tile before a Zone Rule builds. "
            + "Either this key or buyer_reserve_per_member enables land sales, even at zero. "
            + "Absent means no construction charge. If both keys are absent, Zone Rules build without a buyer. Requires a money Resource.",

        ["[lots] buyer_reserve_per_member"] =
            "Money per Household member a buyer must keep after paying for land and construction. "
            + "Only its own balance counts, never a Business's till. Either this key or "
            + "construction_charge_per_floor_tile enables land sales, even at zero. Absent means no reserve. Requires a money Resource.",

        ["[lots] city_sale_interval_days"] =
            "Days between the city's offers of the built Lots it holds, at their price: the land "
            + "price plus the construction charge for the floor. Households housed on a Lot are drawn "
            + "first, then any Household, each keeping buyer_reserve_per_member. The price goes to the "
            + "treasury. Absent means the city keeps its Lots. Requires construction_charge_per_floor_tile "
            + "or buyer_reserve_per_member. Between 1 and 65535.",

        ["[lots] storeys_per_rung"] =
            "Step between density rungs. Block-based forms use it in their plot-ratio target; explicit Perimeter parcels add it per rung to house_storeys. Detached houses keep house_storeys.",

        ["[lots] min_tower_podium_storeys"] =
            "Fewest storeys a Tower's podium stands. Each Tower Lot draws its podium from this range on its "
            + "parcel corner, and its storeys are solved against it, so a taller podium buys a shorter "
            + "shaft at the same plot ratio. Absent means 2. At most 12.",

        ["[lots] max_tower_podium_storeys"] =
            "Most storeys a Tower's podium stands. Absent means min_tower_podium_storeys, which takes no "
            + "draw. At most 12.",

        ["[lots] min_plot_depth_tiles"] =
            "The shallowest a new plot may become when it overlaps ground another Lot already holds. "
            + "The plot keeps its frontage and loses depth from the back until it fits. If it still "
            + "overlaps at this depth, it is dropped. Omitted or 0 means an overlapping plot is "
            + "dropped. Otherwise it is more than twice setback_tiles and at most half the block. "
            + "It affects only Lots carved after it changes.",

        ["[lots] block_pattern"] =
            "How a block outside every density band is divided into Lots: \"detached\" leaves "
            + "ground between the back fences, \"perimeter\" fills the block from all four Streets, "
            + "and \"back_to_back\" fills it from two. Omitting it means \"detached\". It affects "
            + "only blocks carved after it changes.",

        ["[lots] pattern_spread"] =
            "How many rungs either side of its band's own rung a block's pattern may be drawn, so a "
            + "density is a mix of forms rather than one form. The band's rung stays the centre of "
            + "what the band means; the draw is on the block's own ground, so a block cleared and "
            + "zoned again is re-carved the same way and a re-plat can still never move a block down "
            + "the ladder. Omitting it means every block takes its band's form exactly.",

        // ---- [trips] --------------------------------------------------------------------------
        ["[trips] crossing_seconds"] =
            "What it costs on foot to reach the other side of a Segment, in in-world seconds. Zero "
            + "is legitimate and means a shop opposite is the shop next door. A road you wait longer "
            + "than an hour to cross is not a Street at all — it is an Arterial, which carries no "
            + "pedestrian Arcs between its Junction pieces.",
        ["[trips] commute_fast_minutes"] =
            "The ceiling on a commute counted as fast, in in-world clock minutes. It grades a "
            + "commute that happens anyway and refuses nothing.",
        ["[trips] commute_moderate_minutes"] =
            "The ceiling on a moderate commute. Above it a commute is unsavoury but still made.",
        ["[trips] commute_budget_minutes"] =
            "How long a journey may take before the person making it gives up — the only rung that "
            + "refuses a Trip. All three rungs are one decision: state every one or none. Omitting "
            + "them is a city whose commutes are never refused for their length and never graded, "
            + "which is the only city whose cost distribution is uncensored.",

        // ---- [households] ---------------------------------------------------------------------
        ["[households] car_ownership_percent"] =
            "What share of Households keeps a car. A Citizen travels in their Household's mode, so "
            + "this is drive everywhere or walk everywhere; mode choice per Trip is a different "
            + "question nothing has designed. Omitting the whole [households] table means nobody "
            + "drives.",
        ["[households] opening_balance_min"] =
            "The least money a Household is created with at world creation.",
        ["[households] opening_balance_max"] =
            "The most. Both ends or neither — one end alone reads either as a fixed endowment or as "
            + "a band reaching down to destitute, and those are different cities. Omitting both "
            + "endows nobody.",

        // ---- [rent] ---------------------------------------------------------------------------
        ["[rent] evicts_after_days"] =
            "How many Days a tenant may owe rent before the tenancy ends — a Household to the "
            + "Unplaced Pool, a Business to the Unpremised Pool. Stating this key is also what "
            + "turns the daily charge on, and then each Day every tenancy pays its kind's "
            + "rent_per_floor_tile over its floor to the Lot's Landowner, or to the treasury while "
            + "the city holds the Lot. A resident Landowner pays none for its own tenancy. A tenant "
            + "short of the rent pays what it holds and owes the rest, later income settles the "
            + "debt first, and this deadline is what bounds the debt. It is refused below the "
            + "longest pay_period_days, because a tenant paid weekly is short between paydays. "
            + "Omitting the whole [rent] table charges nobody.",

        // ---- [treasury] -----------------------------------------------------------------------
        ["[treasury] opening_balance"] =
            "What the treasury holds at world creation, so that the city can spend before any levy "
            + "has been collected. It is read once, when the world is made; a hot reload that "
            + "changes it is refused rather than applied, because re-reading it would mint money "
            + "into a standing city. Omitting the whole [treasury] table is a city that opens with "
            + "nothing, which is the treasury every Ruleset had before it.",

        // ---- [traffic] ------------------------------------------------------------------------
        ["[traffic] alpha_percent"] =
            "How much slower a Segment is at exactly its capacity, as a percentage — the alpha of "
            + "the volume-delay function. Omitting the whole [traffic] table means roads never slow "
            + "down. Note that congestion here is a loop rather than a formula: a slower Vehicle "
            + "dwells longer, and longer dwell is higher volume.",
        ["[traffic] beta"] =
            "The exponent of the volume-delay curve, a small whole number. Below 1 the function is "
            + "not increasing in volume; above 6 a clamped ratio overflows the fixed-point "
            + "arithmetic it is computed in.",
        ["[traffic] clamp_percent"] =
            "The largest volume-over-capacity ratio the function will read, as a percentage. Below "
            + "100 the clamp binds before a Segment is even full; far above it the router is "
            + "comparing noise.",

        // ---- [parking] ------------------------------------------------------------------------
        ["[parking] radius_metres"] =
            "How far a driver will walk from a Car Park to where they were going. Omitting the whole "
            + "[parking] table is a city with no Parking Shed at all; a radius of zero would be a "
            + "city whose Car Parks all exist and none can be reached.",
        ["[parking] shed_keeps"] =
            "How many Car Parks a Building's Parking Shed holds, and therefore how far a query walks "
            + "before it stops. Not redundant with the radius: the cap bounds the work and the "
            + "radius bounds the walk, and they bind in different worlds. A shed is stored for every "
            + "Building at this width, so it is a per-city cost rather than a per-query one.",
        ["[parking] stall_width_centimetres"] =
            "Width of one surface car-park stall, in centimetres. Comes with the other two stall "
            + "sizes; a car-park centre's Car Park holds one car per stall.",
        ["[parking] stall_length_centimetres"] =
            "Length of one surface car-park stall, in centimetres.",
        ["[parking] aisle_width_centimetres"] =
            "Width of a surface car park's driving aisle, in centimetres.",

        // ---- [water] --------------------------------------------------------------------------
        ["[water] sea_level_percent"] =
            "How high the sea stands, as a fraction of the height range this world realised. Delete "
            + "the [water] table for an inland world with no coast; zero would put the sea at the "
            + "lowest Cell, which is a second spelling of the same thing.",
        ["[water] flood_level_percent"] =
            "How high a flood reaches on the same scale, which is what generates the Hazard Region. "
            + "It must stand above the sea — at or below it would describe ground already under "
            + "water. Absent means no floodplain, which is a steep coast and a world.",
        ["[water] carries"] =
            "Which Resource a Water Body's Bin holds, naming a [[resource]]. It must be a utility: a "
            + "body moves its contents along an edge of the water graph with no Vehicle, and a good "
            + "is by definition a Resource whose movement between Districts needs one.",
        ["[water] capacity_per_cell"] =
            "How much one wet Cell of a body holds. A body that held nothing would be an infinite "
            + "sink wearing the opposite spelling.",
        ["[water] outflow_per_exit_per_day"] =
            "How much leaves a body through one exit in a Day — the way out.",
        ["[water] runoff_per_sealed_cell_per_day"] =
            "What a fully sealed Cell sheds into the body it drains to in a Day — the way in. These "
            + "four keys stand or fall together; omit all four for water with no level.",

        // ---- [disasters] ----------------------------------------------------------------------
        ["[disasters] flood_every_days"] =
            "How many Days between floods. All three keys are required together, and the table is "
            + "refused without a [water] flood_level_percent above it — a flood happens on the "
            + "Hazard Region, so a schedule without one is an event with nowhere to occur. No "
            + "severity constant is authored anywhere: the only constants are durations.",
        ["[disasters] flood_rises_over_days"] =
            "How many Days a flood takes to reach its full extent. Without it a flood would inundate "
            + "its whole reach on a single Tick.",
        ["[disasters] flood_recedes_over_days"] =
            "How many Days it takes to drain away again. A lifetime longer than the interval is "
            + "overlapping floods, which is a world and is not refused.",

        // ---- [districts] ----------------------------------------------------------------------
        ["[districts] prominence_percent"] =
            "How far a peak in the field must stand above its saddle before it is a centre of its "
            + "own, as a percentage of its own height. Zero makes every bump a District and the city "
            + "fragments into as many as it has Cells; 100 is a peak rising from nothing. Delete the "
            + "table for a city with no Districts at all.",
        ["[districts] revisit_ticks"] =
            "How often the Districts are re-derived. There is no spelling here for finding them once "
            + "and freezing them.",
        ["[districts] hysteresis_percent"] =
            "How decisively the field must favour a new District before a Cell changes hands, as a "
            + "percentage of the level its own basin reaches it at. Zero would move a Cell on a tie, "
            + "where the answer is a scan order rather than a finding.",
        ["[districts] migrate_cells"] =
            "The most Cells that may change District in one re-evaluation. A bound of none would "
            + "compute the new boundary and then refuse to move to it; a large value is how you say "
            + "undamped.",

        // ---- [market] -------------------------------------------------------------------------
        ["[market] decay_percent"] =
            "How much of the standing consumption rate survives one Day — the smoothing under a "
            + "Pool's price. Zero is allowed and means no smoothing, which is a twitchy market and a "
            + "real one. Omitting the whole [market] table means every trade clears at the import "
            + "ceiling for ever. Neither key here is a price: a Pool opens at the ceiling and moves "
            + "from there, so no seed exists and none is needed.",
        ["[market] move_cap_percent"] =
            "The furthest a price may travel in one Day, as a percentage of the import ceiling. Zero "
            + "would mean it never moves, which is what deleting the table already says.",

        // ---- [income_tax] ---------------------------------------------------------------------
        ["[income_tax] allowance_per_day"] =
            "What a Citizen may earn in one Day before anything is withheld. It reads earnings for "
            + "a Day and never a balance, so a payment covering several Days is attributed across "
            + "them before any band is consulted. Omitting the whole [income_tax] table means no "
            + "income tax is levied at all; a stated zero means the first unit earned is taxed.",
        ["[income_tax] upper_threshold_per_day"] =
            "The Day's earnings at which the upper band starts. Below it the middle rate applies to "
            + "everything above the allowance; at or above it the upper rate applies to the excess. "
            + "Equal to the allowance is a two-band schedule and is legitimate.",
        ["[income_tax] middle_rate_percent"] =
            "The share withheld from earnings between the allowance and the threshold. Marginal, so "
            + "it never reprices what was earned below the allowance.",
        ["[income_tax] upper_rate_percent"] =
            "The share withheld from earnings above the threshold. It may not be below the middle "
            + "rate: both are marginal, so a rate that fell as earnings rose would make take-home "
            + "income step downward at the threshold and a Citizen would keep less for having "
            + "earned more. All four keys here are one decision — state every one or delete the "
            + "table.",

        // ---- [business_tax] -------------------------------------------------------------------
        ["[business_tax] threshold_per_day"] =
            "The Day's profit at which the upper marginal band starts. Profit below it faces the "
            + "lower rate and profit above it the upper rate, so the two bands meet here. It reads "
            + "profit for a Day and never a Business's balance: a Day that made a loss is simply "
            + "untaxed, and nothing is carried forward to the next one. Omitting the whole "
            + "[business_tax] table means no profit is taxed at all.",
        ["[business_tax] lower_rate_percent"] =
            "The share taken from profit below the threshold. There is no separate tax-free band in "
            + "this schedule and no key for one -- writing zero here is how an author gets one, and "
            + "the threshold then acts as the allowance.",
        ["[business_tax] upper_rate_percent"] =
            "The share taken from profit above the threshold. It may not be below the lower rate: "
            + "both are marginal, so a rate that fell as profit rose would make post-tax profit step "
            + "downward at the threshold and a trade would keep less for having earned more. All "
            + "three keys here are one decision \u2014 state every one or delete the table.",

        // ---- [needs] --------------------------------------------------------------------------
        ["[needs] sustenance_degrade"] =
            "How far Sustenance falls on one occasion. Stated as a positive step whose direction "
            + "belongs to the mechanism: a degrade always falls and a recover always rises. Omitting "
            + "the whole [needs] table means no Household in this city has a Need at all.",
        ["[needs] sustenance_recover"] =
            "How far Sustenance rises when a Household is fed.",
        ["[needs] satisfaction_degrade"] =
            "How far Satisfaction falls on one occasion.",
        ["[needs] satisfaction_recover"] =
            "How far Satisfaction rises when the Household buys what feeds it.",
        ["[needs] education_degrade"] =
            "How far Education falls on one occasion. Attended rather than bought, so this pair is "
            + "required exactly of a file declaring a [[building]] that serves education, and "
            + "refused of one that does not — a rate nothing can reach reads on the page as a "
            + "mechanism the world has.",
        ["[needs] education_recover"] =
            "How far Education rises when a Household attends a school.",
        ["[needs] health_degrade"] =
            "How far Health falls on one occasion. Conditional on a kind serving health, exactly as "
            + "education's pair is.",
        ["[needs] health_recover"] =
            "How far Health rises when a Household attends a health service.",
        ["[needs] floor"] =
            "The deepest deficit any Need may reach. A Need is a relative scalar where 0 is ideal, "
            + "so this is negative. It is required because an unbounded magnitude is the thing a "
            + "long run exists to catch.",

        // ---- [founding] -----------------------------------------------------------------------
        ["[founding] founding_band"] =
            "What a Household spends to capitalise a shop, moved from its balance into the "
            + "Business's. At zero every Household could always afford one, so the means test that "
            + "is the whole of the trigger would stop discriminating. There is deliberately no "
            + "demand key: a Household founds on its own means, and a key reading shop count or "
            + "vacancy would be the RCI meter this design refuses.",
        ["[founding] reconsider_ticks"] =
            "How long every Household takes to consider founding once. The founding pass rides "
            + "[placement]'s trigger rather than owning a cadence of its own, so this must be at "
            + "least one such interval long.",
    };
}
