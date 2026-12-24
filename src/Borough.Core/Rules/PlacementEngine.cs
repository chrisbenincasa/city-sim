using Borough.Core.Arithmetic;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Space;
using Borough.Core.Quantities;
using Borough.Core.Tables;

namespace Borough.Core.Rules;

/// <summary>
/// Tick phase 6, ahead of the Zone Rules: the Unplaced Pool draining into vacant declared capacity
/// in Buildings that already stand. <c>02 §5.2</c> step 2, and <c>adr/0069</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Until this existed, <c>World.Place</c> had exactly one caller and it was inside
/// <c>ZoneRuleEngine.Create</c>.</b> Nothing put a Household into a Building that already stood, so
/// the only way to be housed was for somebody to raise you a house — one Household deep, once, at
/// construction. Of <c>02 §5.2</c>'s six steps only step 5 existed, and the missing one was read as a
/// missing *number* by two ledger entries before it was read as a missing *mechanism*.
/// </para>
/// <para>
/// <b>The ordering is the decision.</b> <c>02 §1.1</c> calls the phase ordering the determinism
/// contract, and running ahead of the Zone Rules is what makes their create predicate a statement
/// about **vacancy** rather than about population: a Household still in the Pool when a developer
/// looks is one the standing stock could not house. A developer does not build while there are empty
/// flats. That is strictly stronger than what it replaces — the old predicate read a Pool that
/// construction drained one Household at a time, so a wide sample could build ahead of demand by up
/// to the sample size within one trigger.
/// </para>
/// <para>
/// <see cref="TryHouse"/> filters candidates by affordability before comparing preferences.
/// <see cref="Reassess"/> gives housed Households a way back into the Pool.
/// </para>
/// </remarks>
public sealed class PlacementEngine
{
    private readonly World _world;
    private readonly WorldKey _key;
    private readonly Movement.TripEngine _trips;

    /// <summary>Where the Pool sample is written. Grown to the widest sample, then reused.</summary>
    private int[] _sample = [];

    /// <summary>The Buildings one Household was shown, and what each is worth to it.</summary>
    /// <remarks>
    /// <b>Kept rather than folded away because a distribution needs the whole set.</b> An argmax
    /// carries one slot and one score; 02 section 5.4 normalises over every candidate, so the loop
    /// that used to compare and discard now retains. Grown to <c>[placement] candidates</c> and
    /// reused, which is <see cref="_sample"/>'s arrangement and the same reason.
    /// </remarks>
    private int[] _candidateBuildings = [];

    /// <inheritdoc cref="_candidateBuildings"/>
    private int[] _candidateUtilities = [];

    /// <summary>The sampled origin Lot for each arrival alternative.</summary>
    private int[] _candidateLots = [];

    private int _tickConsidered;
    private int _tickPlaced;
    private int _tickDeparted;
    private int _tickRetired;
    private int _tickFounded;
    private int _tickPremised;
    private int _tickReassessed;
    private int _tickShortageMoves;
    private int _tickPreferredMoves;
    private int _tickDeclined;
    private int _tickLeft;

    private RuleFlow _consideredFlow;
    private RuleFlow _placedFlow;
    private RuleFlow _departedFlow;
    private RuleFlow _leftFlow;
    private RuleFlow _retiredFlow;
    private RuleFlow _foundedFlow;
    private RuleFlow _premisedFlow;
    private RuleFlow _reassessedFlow;
    private RuleFlow _shortageMovesFlow;
    private RuleFlow _preferredMovesFlow;
    private RuleFlow _declinedFlow;

    /// <param name="world">The tables this drains, and the Ruleset it drains under. Not copied.</param>
    /// <param name="key">The world seed, as the draws' first coordinate.</param>
    /// <param name="trips">
    /// Where the move-in Trip is started. <b>Placement owns it because placement is what supplies the
    /// missing endpoint</b> — <c>adr/0129</c>: an arrival joins the Pool at a gate and the Trip
    /// happens when somebody gives it a destination, which is here and nowhere else.
    /// </param>
    public PlacementEngine(World world, WorldKey key, Movement.TripEngine trips)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(trips);

        _world = world;
        _key = key;
        _trips = trips;
    }

    /// <summary>
    /// Where this Household sits on the space-against-centrality axis, from <c>0</c> (wants room) to
    /// <see cref="Fixed.One"/> (wants the middle), <b>fixed for the Household's whole life</b>.
    /// </summary>
    /// <remarks>
    /// Drawn at <see cref="Ticks.Zero"/> against the Household's monotonic id under
    /// <see cref="PurposeTag.CentralityTaste"/>; stage <c>0</c> (or out-of-range) answers
    /// <see cref="Ruleset.CentralityNeutral"/>.
    /// </remarks>
    /// <param name="rules">The Ruleset in force.</param>
    /// <param name="key">The world seed.</param>
    /// <param name="entityId">The Household's monotonic id — never its slot, which is recycled.</param>
    /// <param name="stage">The Household's current Life Stage; <c>0</c> when the world has none.</param>
    public static int CentralityTaste(Ruleset rules, WorldKey key, ulong entityId, byte stage)
    {
        ArgumentNullException.ThrowIfNull(rules);

        if (stage == 0 || stage > rules.LifeStages.Length)
        {
            return Ruleset.CentralityNeutral;
        }

        LifeStageDefinition definition = rules.LifeStages[stage - 1];

        // The position within the stage's range, on [0, Fixed.One). Drawn at Tick zero so it is a
        // property of the Household rather than of the moment it was asked about.
        ulong position = Randomness.Draw(key, entityId, Ticks.Zero, PurposeTag.CentralityTaste)
            % (ulong)Fixed.One;

        // (base + spread * position) as a percent in Q16.16, then percent to fraction. The loader
        // refuses base + spread above 100, so this cannot exceed Fixed.One.
        long scaled = ((long)definition.CentralityBasePercent * Fixed.One)
            + ((long)definition.CentralitySpreadPercent * (long)position);

        return (int)IntegerMath.FloorDiv(scaled, 100);
    }

    /// <summary>
    /// Reads what placement did since the last call, and resets the counters.
    /// </summary>
    /// <remarks>
    /// <b>Two flows rather than one, because the interesting quantity is the gap between them.</b>
    /// *Considered* against *placed* is the housing shortage as a rate: a Pool that is being looked at
    /// and not housed is a city out of dwellings, where a Pool that is not being looked at is a
    /// mechanism that has stopped. A single *placed* counter reads identically in both cases, which is
    /// the shape slice 7 task 9 already found once — <c>evaluations − due</c> — and it is worth not
    /// finding a third time.
    /// </remarks>
    public PlacementActivity Drain()
    {
        var activity = new PlacementActivity(
            _consideredFlow, _placedFlow, _departedFlow, _retiredFlow, _foundedFlow,
            _premisedFlow, _reassessedFlow, _shortageMovesFlow, _preferredMovesFlow,
            _declinedFlow, _leftFlow);

        _consideredFlow = default;
        _placedFlow = default;
        _departedFlow = default;
        _retiredFlow = default;
        _foundedFlow = default;
        _premisedFlow = default;
        _reassessedFlow = default;
        _shortageMovesFlow = default;
        _preferredMovesFlow = default;
        _declinedFlow = default;
        _leftFlow = default;

        return activity;
    }

    /// <summary>
    /// Runs one pass if this Tick's interval divides, housing whom it can.
    /// </summary>
    /// <param name="tick">The Tick being run: the trigger test and the draws' key.</param>
    public void Place(Ticks tick)
    {
        PlacementRuleset placement = _world.Rules.Placement;

        if (!placement.Runs || tick.Raw % placement.Interval != 0)
        {
            CloseTick();
            return;
        }

        int pool = _world.UnplacedPool.Count;

        if (pool == 0)
        {
            // ⚠ NOT a return. The two pools are independent collections that happen to share a
            // trigger, and returning here would make the unpremised sink conditional on there being
            // unhoused HOUSEHOLDS -- so a city that housed everybody would stop retiring shops, and
            // adr/0006's bound would hold only while the other pool was non-empty.
            Reassess(tick);
            Tenant(tick);
            Retire(tick);
            Found(tick);
            CloseTick();
            return;
        }

        Span<int> into = Scratch(placement.SampleFor(pool));
        int drawn = DrawPool(into, tick, pool);

        for (int i = 0; i < drawn; i++)
        {
            _tickConsidered++;

            // The positions were all drawn against the Pool as it stood at the top of the pass, and
            // Place shrinks it -- swapping the last member into the vacated position. So a position
            // may now be past the end (nobody), or may name somebody other than whoever was drawn
            // (the swapped-in member). The first is skipped and the second is accepted: both are
            // still a draw over the Pool, and re-drawing to keep the sample exact would key the
            // second draw off how many earlier ones happened to succeed. Bounding first is not a
            // nicety -- At past the end hands back a default Handle and Resolve throws on it.
            int position = into[i];

            if (position >= _world.UnplacedPool.Count)
            {
                continue;
            }

            Handle<Household> seeker = _world.UnplacedPool.At(position);
            int slot = _world.Households.Rows.Resolve(seeker);

            if (TryHouse(seeker, slot, tick))
            {
                _tickPlaced++;
                continue;
            }

            // Only an actual failed search can contribute evidence. Full bounded coverage keeps
            // an unlucky candidate sample or probabilistic loss from inventing a mismatch.
            if (_world.Rules.HousingConstruction is { } housing && i < housing.MaxSeekers)
            { HousingSearchEvidence.Observe(_world, _key, position, tick); }

            // The bound is tested AFTER the attempt, not before it. A Household past its duration
            // that would have found a home this occasion is housed rather than sent away -- "failed
            // repeatedly, gave up" is the channel's own wording, and giving up in front of an empty
            // dwelling is not that. It also keeps the check off the path of every successful
            // placement, where it could only ever say no.
            if (GivesUp(position, tick))
            {
                _world.Depart(seeker);
                _tickDeparted++;
            }
        }

        Reassess(tick);
        Tenant(tick);
        Retire(tick);
        Found(tick);
        CloseTick();
    }

    /// <summary>
    /// Sends unpremised Businesses past the give-up bound out of the city.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The give-up half of the unpremised pool, and it is no longer the whole of it</b>
    /// (<see href="../../docs/adr/0142-an-unpremised-business-emigrates-so-the-sink-is-the-one-households-already-use.md">adr/0142</see>,
    /// milestone 25 task 5). ⚠ <b>This remark read <em>"a SINK with no source beside it … nothing
    /// tenants a Business … this half has nothing to try"</em> until 2026-08-26</b>, and
    /// <see cref="Tenant"/> — four hundred lines above, in this file — has been tenanting them since
    /// <c>adr/0147</c>. ***The sentence that was wrong is quoted inside the method that made it
    /// wrong***, which is <c>adr/0093</c>'s failure mode at its sharpest: the repair documented itself
    /// and the thing it repaired went on saying the old thing.
    /// </para>
    /// <para>
    /// <b>So it has something to try now, and <see cref="Tenant"/> runs FIRST for that reason</b> — a
    /// Business that could take premises this Tick must not be retired before it is offered any. What
    /// is left here is the bound, asked directly: ***the exit that holds when the city has no room***,
    /// as against tenanting, which is the city cooperating. ⚠ <b>The bound has never fired on a shipped
    /// world</b> — 7,165 premisings against zero give-ups over 131,072 Ticks on
    /// <c>rulesets/founded.toml</c> — so <c>adr/0006</c> rests here on a path nothing exercises.
    /// </para>
    /// <para>
    /// <b>It rides the SAME trigger, the SAME sample derivation and the SAME bound, and every one of
    /// those is a decision not to introduce a number.</b> A second cadence, a second sample rule or a
    /// second duration would each be hash-bearing and owed a ratifier
    /// (<c>adr/0052</c>) — and no world contains a Business to ratify one against, which is
    /// <see href="../../docs/adr/0144-a-tenant-that-loses-its-premises-keeps-only-its-money-and-waits-a-households-wait.md">adr/0144</see>'s
    /// second half arriving as code. ***The shared bound is a declared stand-in, not a claim that the
    /// two patiences are equal.***
    /// </para>
    /// <para>
    /// <b>Sampled rather than swept, which is what keeps it inside <c>adr/0006</c>.</b> The per-member
    /// probability of being drawn is <c>interval ÷ revisit_ticks</c> — constant, independent of the
    /// pool's size, because <see cref="PlacementRuleset.SampleFor"/> scales the sample with the pool —
    /// so the drain rate is proportional to the stock and the pool's <em>size</em> is bounded. ⚠ <b>An
    /// individual Business's wait is not bounded</b>, which is <see cref="GivesUp"/>'s own remark and
    /// the same two-claims distinction: only the first is what <c>adr/0006</c> asks. Sweeping the whole
    /// pool would make the sink <c>O(pool)</c> per trigger, which is <c>02 §10</c>'s frequency sort
    /// answering the question.
    /// </para>
    /// <para>
    /// ⚠ <b>The bound is read from <c>[placement]</c>, so a Ruleset with no gate in it retires
    /// nobody.</b> That is <c>adr/0130</c>'s <em>absent means nobody ever gives up</em> reaching a
    /// second collection — coherent here for the same reason: with nothing creating a Business the
    /// pool has no inflow, and a pool with no inflow needs no sink.
    /// </para>
    /// </remarks>
    private void Retire(Ticks tick)
    {
        int pool = _world.UnpremisedPool.Count;

        if (pool == 0)
        {
            return;
        }

        PlacementRuleset placement = _world.Rules.Placement;
        Span<int> into = Scratch(placement.SampleFor(pool));

        for (int draw = 0; draw < into.Length; draw++)
        {
            ulong entity = Randomness.Mix((ulong)(uint)draw << 32);
            ulong value = Randomness.Draw(_key, entity, tick, PurposeTag.UnpremisedDraw);

            into[draw] = (int)(value % (ulong)(uint)pool);
        }

        for (int i = 0; i < into.Length; i++)
        {
            // Bounded against the CURRENT count for DrawPool's stated reason: the positions were all
            // drawn against the pool as it stood at the top, and Depart shrinks it by swapping the
            // last member into the vacated slot. A position past the end names nobody, and one that
            // now names somebody else is still a draw over the pool.
            int position = into[i];

            if (position >= _world.UnpremisedPool.Count)
            {
                continue;
            }

            if (!GivesUpOnPremises(position, tick))
            {
                continue;
            }

            _world.Depart(_world.UnpremisedPool.At(position));
            _tickRetired++;
        }
    }

    /// <summary>
    /// Whether the unpremised pool member at <paramref name="position"/> has waited out the bound.
    /// </summary>
    /// <remarks>
    /// <b><see cref="GivesUp"/> with a different table, and the shared <c>[placement]</c> duration is
    /// <c>adr/0144</c>'s stand-in.</b> It is not folded into one method taking a span, because the two
    /// <c>Since</c> columns belong to two tables and a shared accessor would be a polymorphic read for
    /// the sake of four lines — <c>adr/0143</c>'s trade at a much smaller scale, and refused the same
    /// way.
    /// </remarks>
    private bool GivesUpOnPremises(int position, Ticks tick)
    {
        PlacementRuleset placement = _world.Rules.Placement;

        if (!placement.GivesUp)
        {
            return false;
        }

        // Widened before subtracting, for GivesUp's reason: Since is an int column and Tick.Raw is a
        // ulong.
        long waited = (long)tick.Raw - _world.UnpremisedPool.Since[position];

        return waited >= placement.GivesUpAfterTicks;
    }

    /// <summary>
    /// Samples live declared housing Buildings in monotonic-id order, independently of future paint.
    /// Full homes cost a look; abandoned shells retain the bounded redraw contract.
    /// </summary>
    private bool TryHouse(Handle<Household> seeker, int slot, Ticks tick)
    {
        int candidates = _world.Rules.Placement.Candidates;
        int lots = _world.HousingBuildings.Count(_world);

        if (lots == 0)
        {
            return false;
        }

        // Keep the existing bounded redraw allowance for abandoned shells. Empty land is not a home
        // and never enters this draw space; construction and destruction invalidate its membership.
        int budget = candidates * 2;

        // Read once, above the loop, and it stays valid for the whole call: the Pool only churns
        // inside Place, which is the last thing this method does. Re-reading it per candidate would
        // be free and correct today, and would silently stop being correct the day anything between
        // here and Place removes a member.
        int position = _world.Households.PoolPosition(slot);

        int looks = 0;

        // adr/0027's taste, turned into a direction and a strength in one expression.
        //
        // The Household's position on the axis runs 0 (wants room) to Fixed.One (wants the middle).
        // `2T - One` re-centres that on zero, so the SIGN says which way this family leans and the
        // MAGNITUDE says how hard. Scoring `distance * weight` and taking the smallest then does
        // both jobs at once: a positive weight is minimised by a small distance, a negative one by a
        // large distance, and the strength scales how much a difference in distance is worth.
        //
        // 🔴 A NEUTRAL HOUSEHOLD WEIGHS EXACTLY ZERO, AND THAT IS LOAD-BEARING RATHER THAN NEAT.
        // Every candidate scores 0, the first one drawn stays `best`, and the family takes the same
        // dwelling the unscored branch would have given it. ***The mechanism is continuous with the
        // behaviour it replaces at the midpoint of the axis***, so `centrality_base_percent = 50` is
        // not a special case anybody had to write -- it falls out of the arithmetic.
        //
        // ⚠ IT IS A COMPARISON AND NEVER A THRESHOLD. Nothing here refuses a dwelling; the family
        // takes the best of what it was shown, which is adr/0017's satisficing and not an optimum.
        // A Household that hates every candidate still moves in, because the alternative is a Pool
        // that fills for a reason no Ruleset authored.
        bool varies = _world.Rules.CentralityVaries;

        byte stage = _world.Households.LifeStage[slot];

        // Arrivals retain the taste identity used before their city Household existed.
        ulong taste = _world.Households.TasteIdentity(slot);
        int rentWeight = _world.Rules.RentWeight(stage);

        // 02 section 5.4 arriving. `chooses` is a SUPERSET of `varies` and not an alternative to it:
        // a file may state a choice model over rent alone, and a file may state a taste axis and no
        // model, in which case the argmin below is the mu -> infinity limit of the model it omits.
        bool chooses = _world.Rules.Placement.Chooses;
        bool scored = varies || chooses;

        long weight = HousingUtility.Taste(_world.Rules, _key, taste, stage);

        // 02 section 5.4's stay-put alternative on the Pool side, and the reason it is position 0
        // rather than a test afterwards: only DIFFERENCES matter in a logit, so "everything I was
        // shown is terrible" is inexpressible until not-moving-in is a row somebody can draw.
        // ⚠ IT IS THE HINTERLAND AND NEVER AN AUTHORED CONSTANT -- adr/0023 rejects a bare
        // `V_outside` by name, because a number nobody can compare against anything is a number no
        // designer, playtester or player can say is too generous.
        int worthOfOutside = 0;
        int outside =
            chooses && TryOutside(position, weight, rentWeight, out worthOfOutside) ? 1 : 0;

        if (chooses)
        {
            Retain(candidates + outside);

            if (outside == 1)
            {
                _candidateBuildings[0] = Rows.NoSlot;
                _candidateUtilities[0] = worthOfOutside;
            }
        }

        int found = outside;
        int best = Rows.NoSlot;
        long bestScore = 0L;

        for (int draw = 0; draw < budget && looks < candidates; draw++)
        {
            // Keyed on the Household's monotonic id rather than its Pool position, so that who a
            // family looks at does not change because somebody ahead of them was housed. ⚠ The
            // ordinal is the DRAW and not the look, because two draws sharing an ordinal would
            // return the same Lot -- so a skipped shell would be redrawn for ever inside its own
            // budget and the redraw would buy nothing. The shift count is constant, which is what
            // keeps BOR0204 quiet.
            ulong entity = Randomness.Mix(
                _world.Households.Rows.IdAt(slot) ^ ((ulong)(uint)draw << 32));

            ulong value = Randomness.Draw(_key, entity, tick, PurposeTag.PlacementCandidate);

            // No liveness test: the draw space holds live Lots only, and a freed Lot invalidates it.
            int lot = _world.HousingBuildings.Nth(
                _world, (int)(value % (ulong)(uint)lots));

            int building = Consider(lot, _world.BalanceOf(seeker), out bool costsALook, out bool shown);

            if (!costsALook)
            {
                continue;
            }

            looks++;

            if (shown)
            {
                _world.UnplacedPool.Considered[position]++;
            }

            if (building == Rows.NoSlot)
            {
                continue;
            }

            // The old accept, and it is still the accept in 27 of the 30 shipped worlds: the first
            // dwelling with room in it, taken without comparison. ⚠ THE EARLY RETURN IS THE PART
            // THAT MATTERS, not the choice -- a Household with no opinion would pick this same
            // Building by score, and would consume the rest of its candidate draws getting there.
            // That is why the gate is CentralityVaries and not the taste of the Household in hand.
            if (!scored)
            {
                // Read BEFORE Place, which is the whole of the ordering constraint here: Place
                // consumes the Pool membership, and UnplacedTable.Leave swaps the last member into
                // the vacated position -- so a gate read afterwards is somebody else's origin, and
                // the Trip it produced would be a legitimate journey between two real Addresses.
                Handle<Building> gate = _world.UnplacedPool.GateAt(position);

                _world.Place(seeker, _world.Buildings.Rows.At(building));
                MoveIn(slot, gate, building, tick);

                return true;
            }

            if (chooses)
            {
                _candidateBuildings[found] = building;
                _candidateUtilities[found] = Utility(lot, building, weight, rentWeight);
                found++;

                continue;
            }

            long score = Distance(lot) * weight;

            if (best == Rows.NoSlot || score < bestScore)
            {
                best = building;
                bestScore = score;
            }
        }

        if (chooses && found > outside)
        {
            // The choice, and the first call Transcendental.Exp has ever had. Keyed on the
            // Household's own id and this Tick, so two families shown the same three dwellings on
            // the same Tick still choose separately -- adr/0005, and the reason the tag is not
            // PlacementCandidate's.
            int taken = Choice.Draw(
                _candidateUtilities.AsSpan(0, found),
                _world.Rules.Placement.Mu,
                Randomness.Draw(
                    _key, _world.Households.Rows.IdAt(slot), tick, PurposeTag.ChoiceDraw));

            best = _candidateBuildings[taken];

            // The family declined every home it was shown and stayed where it was. ⚠ It is NOT a
            // sink and must not become one: `gives_up_after_days` is what bounds the Pool, and a
            // Household that declines this occasion is looking again on the next one.
            if (best == Rows.NoSlot)
            {
                _tickDeclined++;
            }
        }

        if (best == Rows.NoSlot)
        {
            return false;
        }

        // Same ordering constraint as the unscored branch above, and the same reason.
        Handle<Building> chosen = _world.UnplacedPool.GateAt(position);

        _world.Place(seeker, _world.Buildings.Rows.At(best));
        MoveIn(slot, chosen, best, tick);

        return true;
    }

    /// <summary>
    /// What a Household drawing <paramref name="lot"/> was shown, and whether it could live there.
    /// </summary>
    /// <param name="lot">A Lot admitting a dwelling, drawn by the caller.</param>
    /// <param name="purse">
    /// What the looker can pay. <b>A quantity rather than an identity, because a prospect at a gate
    /// is not a Household yet</b> and the filter only ever asked what was in the pocket.
    /// </param>
    /// <param name="costsALook">
    /// False only for a shell. <b>Draws and looks are different things and an abandoned Building is
    /// the reason</b> — <c>adr/0091</c> leaves it standing, <c>World.HasRoom</c> refuses it
    /// unconditionally, so spending a look on one makes <c>candidates</c> mean
    /// <c>candidates × (1 − blight)</c>. Nobody flat-hunting ever viewed a demolition site.
    /// </param>
    /// <param name="shown">
    /// Whether a dwelling was actually put in front of the family. <b>A full one counts and a vacant
    /// Lot does not</b>: <i>considered 20 dwellings</i> is the whole content of a housing shortage,
    /// and counting only the ones with room would read zero in exactly the city it describes.
    /// </param>
    /// <returns>The Building this Household could move into, or <see cref="Rows.NoSlot"/>.</returns>
    /// <remarks>
    /// <b>Shared by the seeker and the mover, which is what makes the two comparable.</b> A housed
    /// Household weighing somewhere else must be shown it on the same terms a Pool member is, or the
    /// stay-put row would be scored against a candidate set nobody else could have drawn.
    /// </remarks>
    private int Consider(int lot, Money purse, out bool costsALook, out bool shown)
    {
        costsALook = true;
        shown = false;

        int building = _world.Lots.BuildingOn(lot);

        if (building != Rows.NoSlot && _world.Buildings.IsAbandoned(building))
        {
            costsALook = false;

            return Rows.NoSlot;
        }

        // Defensive against a stale caller; the standing-housing index never includes empty land.
        if (building == Rows.NoSlot)
        {
            return Rows.NoSlot;
        }

        shown = true;

        // plans/0054 F1: the HOUSEHOLD's question. A free tenancy in a kind that admits only trades
        // is a free tenancy and not a home.
        if (!_world.HasRoomForHousehold(building))
        {
            return Rows.NoSlot;
        }

        // 02 §5.2 step 2b: affordable? A hard filter, not a score. The Household was SHOWN the
        // dwelling, which is a real thing that happens to somebody who cannot afford what they saw.
        // The figure is this tenancy's, so one kind can be affordable on cheap ground and not on
        // dear ground.
        Money rent = RentPricing.HouseholdRent(_world, building);

        return rent.Raw > 0 && purse.Raw < rent.Raw ? Rows.NoSlot : building;
    }

    /// <summary>
    /// Whether somebody standing at <paramref name="gate"/> would rather come in than stay home.
    /// </summary>
    /// <param name="gate">A live Outside Connection, already checked against its daily ceiling.</param>
    /// <param name="ordinal">Which of this occasion's prospects this is.</param>
    /// <param name="tick">The Tick being run.</param>
    /// <remarks>
    /// <para>
    /// <b>adr/0023's first line, made true: there is no immigration rate.</b> What crosses is the
    /// output of the same comparison a resident makes, so <em>interest</em> is emergent and
    /// <c>[[building]] arrivals_per_day</c> goes back to being what a door can physically take.
    /// ***The Ruleset no longer says how many people want to live here; it says what the alternative
    /// costs.***
    /// </para>
    /// <para>
    /// 🔴 <b>A PROSPECT IS ANONYMOUS, AND THAT IS A CHOICE RATHER THAN A SHORTCUT.</b> Its taste
    /// weighs <b>zero</b>, so the comparison runs on rent alone — because rent is what you can see
    /// from outside and a specific address is not. ***Nobody emigrates because they have picked out
    /// a flat.*** Everything particular about the family — its taste, its purse, its home — happens
    /// after it crosses.
    /// </para>
    /// <para>
    /// ⚠ <b>It is the BEST of what it was shown against home, and never the whole set against
    /// home.</b> Comparing a candidate list to one alternative would make <c>[placement]
    /// candidates</c> an immigration knob: more looks would mean more probability mass on this side
    /// whatever the city was like. Satisficing first, then one comparison (<c>adr/0017</c>).
    /// </para>
    /// <para>
    /// ⚠ <b>The purse is drawn on the PROSPECT's id and the Household redraws on its own.</b> A
    /// family that could afford to come is not guaranteed to be the family that arrives, which is
    /// the seam anonymity costs. It is named rather than hidden: the alternative is deciding after
    /// allocation and freeing a Household that has already been endowed.
    /// </para>
    /// </remarks>
    public bool ProspectCrosses(int gate, int ordinal, Ticks tick)
    {
        PlacementRuleset placement = _world.Rules.Placement;

        if (!placement.Chooses
            || !_world.Lots.Rows.TryResolve(_world.Buildings.Lot[gate], out int gateLot)
            || !_world.Rules.TryHinterland(_world.EdgeOf(gateLot), out HinterlandDefinition home))
        {
            return true;
        }

        int lots = _world.HousingBuildings.Count(_world);

        if (lots == 0)
        {
            return false;
        }

        ulong id = Randomness.Mix(
            _world.Buildings.Rows.IdAt(gate) ^ ((ulong)(uint)ordinal << 32));

        Money purse = home.Endows ? home.EmigrantBalance(_key, id) : Money.Zero;

        int best = 0;
        bool anywhere = false;
        int candidates = placement.Candidates;

        for (int draw = 0; draw < candidates * 2 && !anywhere; draw++)
        {
            ulong entity = Randomness.Mix(id ^ ((ulong)(uint)draw << 32));
            ulong value = Randomness.Draw(_key, entity, tick, PurposeTag.PlacementCandidate);

            int lot = _world.HousingBuildings.Nth(
                _world, (int)(value % (ulong)(uint)lots));

            int building = Consider(lot, purse, out _, out _);

            if (building == Rows.NoSlot)
            {
                continue;
            }

            best = Utility(lot, building, 0L, Ruleset.RentNeutralPercent);
            anywhere = true;
        }

        // Nothing here it could live in. It is not a comparison the model can make -- there is no
        // second row -- and 02 section 5.4's own rule says so: a hard constraint is a filter.
        if (!anywhere)
        {
            return false;
        }

        Retain(2);

        Span<int> both = _candidateUtilities.AsSpan(0, 2);

        both[0] = HousingUtility.Saturate(
            -IntegerMath.FloorDiv(home.Rent.Raw * Fixed.One, placement.RentPerUnit));
        both[1] = best;

        return Choice.Draw(both, placement.Mu,
            Randomness.Draw(_key, id, tick, PurposeTag.ChoiceDraw)) == 1;
    }

    /// <summary>
    /// Whether the family in <paramref name="prospect"/> would rather come in than stay where it is.
    /// </summary>
    /// <remarks>
    /// The Outside receives moving friction for an unadmitted prospect. Feasible Buildings
    /// are deduplicated before the draw; willingness does not reserve the chosen dwelling.
    /// </remarks>
    /// <param name="prospect">The family standing at the edge.</param>
    /// <param name="gate">A live Outside Connection on its edge. Without one there is no city to see.</param>
    /// <param name="tick">The Tick being run.</param>
    public bool ProspectCrosses(in ArrivalProspect prospect, Handle<Building> gate, Ticks tick) =>
        Compare(prospect, gate, tick) == ProspectOutcome.Willing;

    /// <inheritdoc cref="ProspectCrosses(in ArrivalProspect, Handle{Building}, Ticks)"/>
    /// <summary>
    /// The same comparison, saying which of the three things happened.
    /// </summary>
    /// <remarks>
    /// Report an empty feasible sample separately from a preference for staying Outside.
    /// </remarks>
    public ProspectOutcome Compare(in ArrivalProspect prospect, Handle<Building> gate, Ticks tick)
    {
        PlacementRuleset placement = _world.Rules.Placement;

        if (!_world.Rules.TryHinterland(prospect.Edge, out HinterlandDefinition home))
        {
            return ProspectOutcome.NoSample;
        }

        int candidates = placement.Candidates;

        Retain((candidates * 2) + 1);

        long weight = HousingUtility.Taste(_world.Rules, _key, prospect.Identity, prospect.Stage);
        int rentWeight = _world.Rules.RentWeight(prospect.Stage);

        // Position zero is the incumbent Outside home, including its moving-friction bonus.
        _candidateBuildings[0] = Rows.NoSlot;
        _candidateUtilities[0] = HousingUtility.Saturate(
            (long)HousingUtility.Worth(
                placement, home.CentralityTiles, weight, home.Rent, rentWeight)
            + HousingUtility.JobsWorth(placement, home.ReachableJobs)
            + placement.StayingPut);

        int found = 1;
        int lots = _world.HousingBuildings.Count(_world);

        // No gate or feasible Lot means no city alternative in this sample.
        if (lots > 0 && _world.Buildings.Rows.TryResolve(gate, out _))
        {
            int budget = candidates * 2;

            for (int draw = 0; draw < budget && found <= candidates; draw++)
            {
                ulong entity = Randomness.Mix(prospect.Identity ^ ((ulong)(uint)draw << 32));
                ulong value = Randomness.Draw(_key, entity, tick, PurposeTag.PlacementCandidate);

                int lot = _world.HousingBuildings.Nth(
                    _world, (int)(value % (ulong)(uint)lots));

                int building = Consider(lot, prospect.Purse, out bool costsALook, out _);

                if (!costsALook || building == Rows.NoSlot || Shown(building, found))
                {
                    continue;
                }

                _candidateBuildings[found] = building;
                _candidateLots[found] = lot;
                _candidateUtilities[found] = Utility(lot, building, weight, rentWeight);
                found++;
            }
        }

        if (_world.Buildings.Rows.TryResolve(gate, out _))
        {
            found = SampleLand(prospect, tick, weight, rentWeight, candidates, found);
        }

        if (found == 1)
        {
            return ProspectOutcome.NoSample;
        }

        PrepareJobs(prospect, found);

        int chosen = Choice.Draw(
            _candidateUtilities.AsSpan(0, found),
            placement.Mu,
            Randomness.Draw(_key, prospect.Identity, tick, PurposeTag.ChoiceDraw));

        return chosen == 0 ? ProspectOutcome.StayedOutside : ProspectOutcome.Willing;
    }

    /// <summary>Prepares sampled Lots, then adds their jobs terms without routing.</summary>
    private void PrepareJobs(in ArrivalProspect prospect, int found)
    {
        PlacementRuleset placement = _world.Rules.Placement;
        if (placement.JobsRent == 0) { return; }

        _world.JobAccess.Prepare(_world, _candidateLots.AsSpan(1, found - 1));
        byte tier = prospect.Composition.AdultsTier3 > 0 ? (byte)3
            : prospect.Composition.AdultsTier2 > 0 ? (byte)2
            : prospect.Composition.AdultsTier1 > 0 ? (byte)1 : (byte)0;
        for (int candidate = 1; candidate < found; candidate++)
        {
            _candidateUtilities[candidate] = HousingUtility.Saturate(
                (long)_candidateUtilities[candidate] + HousingUtility.JobsWorth(
                    placement, _world.JobAccess.Count(_candidateLots[candidate], tier)));
        }
    }

    /// <summary>
    /// Adds up to <paramref name="candidates"/> vacant Lots that a housing Zone Rule would build on,
    /// each valued as the dwelling that Rule builds.
    /// </summary>
    /// <remarks>
    /// A family that prefers unbuilt land to its Outside home comes and waits in the Unplaced Pool,
    /// and housing construction answers it. Without land, a city with no homes attracts nobody.
    /// A Lot is recorded as its complement, so it never matches a Building slot in
    /// <see cref="Shown"/>.
    /// </remarks>
    private int SampleLand(
        in ArrivalProspect prospect, Ticks tick, long weight, int rentWeight, int candidates, int found)
    {
        int slots = _world.Lots.Rows.SlotCount;
        int budget = candidates * 2;
        int added = 0;

        for (int draw = 0; slots > 0 && draw < budget && added < candidates; draw++)
        {
            ulong entity = Randomness.Mix(prospect.Identity ^ ((ulong)(uint)draw << 32));
            ulong value = Randomness.Draw(_key, entity, tick, PurposeTag.ProspectLandCandidate);
            int lot = (int)(value % (ulong)(uint)slots);

            if (!_world.Lots.Rows.IsLive(lot) || !_world.Lots.IsVacant(lot) || Shown(~lot, found))
            {
                continue;
            }

            byte kind = HousingKindFor(lot);

            if (kind == 0)
            {
                continue;
            }

            // An estimate from the ground's own carve geometry, priced at the kind's rate and the
            // land value here. The housing form a Zone Rule raises on the Lot can measure
            // differently, so the dwelling that arrives may charge more or less than this.
            Money rent = RentPricing.TenancyRent(_world, kind, lot, RentPricing.HouseholdFloorOnLot(_world, lot));

            if (rent.Raw > 0 && prospect.Purse.Raw < rent.Raw)
            {
                continue;
            }

            _candidateBuildings[found] = ~lot;
            _candidateLots[found] = lot;
            _candidateUtilities[found] = HousingUtility.Worth(
                _world.Rules.Placement, Distance(lot), weight, rent, rentWeight);
            found++;
            added++;
        }

        return found;
    }

    /// <summary>The housing kind the first Zone Rule admitting this Lot would build, or zero.</summary>
    /// <remarks>
    /// Only Rules that answer the Unplaced Pool count. A market-reading Rule builds for trade and
    /// would not house the family that chose the Lot.
    /// </remarks>
    private byte HousingKindFor(int lot)
    {
        foreach (ZoneRuleDefinition rule in _world.Rules.ZoneRules)
        {
            if (!rule.ReadsDemand
                && _world.Rules.Declares(rule.Kind)
                && _world.Rules.Kind(rule.Kind).Houses
                && _world.ConstructionPermission(lot, rule.Admits) == Space.PermissionRefusal.None)
            {
                return rule.Kind;
            }
        }

        return 0;
    }

    /// <summary>Whether this Building is already in the candidate set.</summary>
    /// <remarks>
    /// Position zero is the Outside alternative and carries no Building.
    /// </remarks>
    private bool Shown(int building, int found)
    {
        for (int candidate = 1; candidate < found; candidate++)
        {
            if (_candidateBuildings[candidate] == building)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// What staying outside is worth to the Household at <paramref name="position"/> in the Pool.
    /// </summary>
    /// <returns>False when this Household has no Hinterland to stay in.</returns>
    /// <remarks>
    /// <para>
    /// <b>Scored by the identical function the dwellings are, which is the whole of adr/0023.</b>
    /// The Outside states a rent and a distance-from-a-centre in the units the city is measured in,
    /// and those go through the same two terms — so the comparison is
    /// <em>this home against that life</em> rather than a threshold somebody chose.
    /// </para>
    /// <para>
    /// ⚠ <b>Three of the Pool's four entry routes have no gate, and those Households get no
    /// row.</b> A family the city generated itself, one a demolition evicted, one that decided to
    /// move — none of them has an Outside to go back to, and inventing one would be the authored
    /// constant adr/0023 refuses. ***A Household with nowhere else to be takes the best of what it
    /// was shown, exactly as before***, and `gives_up_after_days` is still what bounds the Pool.
    /// </para>
    /// <para>
    /// ⚠ <b>The staying-put bonus is NOT added here.</b> <c>moving_costs_rent</c> is what a family
    /// pays to avoid moving out of somewhere it lives, and a Household in the Pool has already
    /// moved — it is standing at a gate with its things. Adding it would charge the same friction
    /// twice on the reassessment path and once on nobody's behalf here.
    /// </para>
    /// </remarks>
    private bool TryOutside(int position, long weight, int rentWeightPercent, out int worth) =>
        HousingUtility.TryOutside(_world, position, weight, rentWeightPercent, out worth);

    /// <summary>Sizes the candidate buffers to one occasion's looks.</summary>
    private void Retain(int candidates)
    {
        if (_candidateBuildings.Length >= candidates)
        {
            return;
        }

        _candidateBuildings = new int[candidates];
        _candidateUtilities = new int[candidates];
        _candidateLots = new int[candidates];
    }

    /// <summary>
    /// What one dwelling is worth to one Household, in 02 section 5.4's utility units.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Two terms, both authored in domain units per utility unit.</b> A Ruleset states how many
    /// Tiles and how much daily rent are worth one unit; nothing anywhere states a coefficient, and
    /// adr/0023's rule is why — a constant that cannot be read off a panel is a balance hazard, and
    /// utility is not a thing anybody sees.
    /// </para>
    /// <para>
    /// ⚠ <b>Rent appears here as well as in the affordability filter, and they are different
    /// questions.</b> <i>Can this family pay at all</i> eliminates a candidate before scoring, which
    /// is 02 section 5.4's <i>hard constraints are filters</i>; <i>is it worth what it costs</i> is
    /// the trade-off against distance and belongs in the sum. Neither substitutes for the other: a
    /// steep negative coefficient would let a rich family buy its way past a rent it cannot afford,
    /// and a filter alone makes every affordable dwelling identically priced.
    /// </para>
    /// <para>
    /// ⚠ <b>The sum is clamped rather than checked.</b> A Ruleset stating a scale of one Tile puts
    /// the far corner of the map past what Q16.16 holds, and the answer there is already known:
    /// <see cref="Choice"/> gives every candidate past the horizon a weight of exactly zero, so a
    /// clamp far beyond it cannot change a choice. An overflow exception would be an arithmetic
    /// failure standing in for a Ruleset nobody would write.
    /// </para>
    /// </remarks>
    private int Utility(int lot, int building, long weight, int rentWeightPercent) =>
        HousingUtility.Worth(
            _world.Rules.Placement,
            Distance(lot),
            weight,
            RentPricing.HouseholdRent(_world, building),
            rentWeightPercent);

    /// <summary>
    /// How far a Lot is from the nearest <c>[[lattice]]</c> origin, in Tiles, <b>walked rather than
    /// flown</b>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Manhattan and not Euclidean, and it is not an approximation to avoid a square root.</b> A
    /// Household reaching the middle of the city goes along Streets, and on a lattice laid in blocks
    /// the sum of the two legs <em>is</em> the trip. A straight-line distance would rate a diagonal
    /// Lot better than the two Lots it is actually as far from the centre as.
    /// </para>
    /// <para>
    /// ⚠ <b>The NEAREST origin, because a city may have more than one centre</b> —
    /// <c>rulesets/twinned.toml</c> ships two, and <c>adr/0134</c>'s watershed exists because the
    /// question <em>which centre is this nearer</em> has a real answer. A Household on the far
    /// lattice measured against the first table would read as hopelessly peripheral in a place it
    /// considers central.
    /// </para>
    /// <para>
    /// 🔴 ⚠ <b>A Ruleset stating no <c>[[lattice]]</c> gets a centre at the map's CORNER, and that
    /// is the branch the only shipped world with an opinion actually takes.</b>
    /// <c>rulesets/choosy.toml</c> is <c>declining.toml</c> plus stages, and neither states
    /// <c>[[lattice]]</c> — only <c>coastal.toml</c> and <c>twinned.toml</c> do — so every measured
    /// number about this mechanism was taken against <c>(0,0)</c>. It matches the generator, which
    /// lays a lattice there when none is authored, so the centre is where the city really is
    /// centred; ***but a reader who assumes the interesting path is the loop below is reading the
    /// wrong half of this method.***
    /// </para>
    /// </remarks>
    private long Distance(int lot) => HousingUtility.Distance(_world, lot);

    /// <summary>
    /// Whether the member at <paramref name="position"/> has been looking longer than it will look.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A duration against a start Tick, which is the whole mechanism</b>
    /// (<see href="../../docs/adr/0130-the-pools-bound-is-a-duration-and-the-unhoused-channel-ships-with-the-gate.md">adr/0130</see>).
    /// The Ruleset states how long a Household keeps looking; how many looks that buys falls out of
    /// the placement cadence and nothing bounds on it. Authored the other way round, retuning
    /// <c>[placement]</c> would silently change how long families wait for a home, which is
    /// <c>adr/0059</c> one level down.
    /// </para>
    /// <para>
    /// ⚠ <b>The bound is measured, not counted, but it is <em>tested</em> on an occasion</b> — so a
    /// Household leaves on its first look after the duration expires rather than on the Tick it
    /// expires.
    /// </para>
    /// <para>
    /// 🔴 ⚠ <b>And the lateness has no upper bound, only an expectation, because
    /// <see cref="DrawPool"/> draws WITH REPLACEMENT.</b> A pass takes <c>sample</c> independent
    /// uniform draws over the Pool and deduplicates nothing, so a revisit period is a <em>rate</em>
    /// and not a coverage guarantee: over one period each member is looked at about once, and about
    /// <c>1/e</c> of them are not looked at at all. An individual Household therefore waits a
    /// geometric number of periods past its duration. ***A revisit period says how often somebody is
    /// looked at on average, and never that everybody has been.***
    /// </para>
    /// <para>
    /// <b><c>adr/0006</c> is satisfied anyway, and by the sample rather than by the bound.</b> The
    /// per-member probability of being drawn is <c>interval ÷ revisit_ticks</c> — a constant,
    /// independent of the Pool's size, because <see cref="PlacementRuleset.SampleFor"/> scales the
    /// sample with the Pool. So the drain rate is proportional to the stock and the Pool's *size* is
    /// bounded even though one Household's *wait* is not. ⚠ <b>Those are two different claims and
    /// only the first is what <c>adr/0006</c> asks.</b> Whether the second one should also hold is
    /// filed rather than decided here — a rotating cursor would buy it, and it is a hash-bearing
    /// change to placement that this task does not own (<c>adr/0073</c>).
    /// </para>
    /// <para>
    /// <b>Sweeping the whole Pool every pass would remove the lag and is refused</b>: it makes the
    /// sink <c>O(pool)</c> per trigger to buy a Household leaving sooner, which is <c>02 §10</c>'s
    /// frequency sort answering the question.
    /// </para>
    /// <para>
    /// <b>Absent means nobody gives up</b>, and the loader guarantees that is only reachable in a
    /// Ruleset with no gate in it — where the Pool has no inflow and <c>adr/0006</c> is satisfied by
    /// the same absence that satisfied it before the gate existed.
    /// </para>
    /// </remarks>
    private bool GivesUp(int position, Ticks tick)
    {
        PlacementRuleset placement = _world.Rules.Placement;

        if (!placement.GivesUp)
        {
            return false;
        }

        // Widened to long before subtracting, because Since is an int column and Tick.Raw is a
        // ulong. int.MaxValue Ticks is about 2,900 in-world years, so the column is not a bound
        // anybody reaches; doing the arithmetic narrow would be a defect waiting on a run nobody
        // makes, which is cheaper to not write than to test for.
        long waited = (long)tick.Raw - _world.UnplacedPool.Since[position];

        return waited >= placement.GivesUpAfterTicks;
    }

    /// <summary>
    /// Sends a newly-housed Household's people from the gate they arrived at to their new home.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This is <c>adr/0023</c>'s arrival Trip, made in the order the build can make it</b>
    /// (<c>adr/0129</c>). A Household that has just been placed is the first moment both endpoints
    /// exist: the gate has been waiting on the Pool membership since it arrived, and the dwelling is
    /// what this pass has only now chosen.
    /// </para>
    /// <para>
    /// <b>A default gate is the ordinary case and produces nothing.</b> Three of the Pool's four
    /// entry routes have no gate — a Household the city generated itself, one evicted by a
    /// demolition, one that decided to move — so most placements in a running city take this branch.
    /// ***An internal move is a real journey and a different one***, and giving it
    /// <see cref="Movement.TripPurpose.Immigration"/> would file re-housing as immigration in every readout
    /// that reads by purpose.
    /// </para>
    /// <para>
    /// <b>One Trip per Citizen rather than one per Household</b>, because <c>adr/0075</c> makes a
    /// Traveller a cursor over a <em>Citizen's</em> journey and there is no such thing as a Household
    /// on the road. It is also what makes the congestion real: a Household of four arriving is four
    /// Vehicles on the network under <c>adr/0098</c>'s per-Household mode, and collapsing them to one
    /// would understate the thing this task exists to produce.
    /// </para>
    /// <para>
    /// ⚠ <b>The Fate is not inspected and the Trip is not retried.</b> A move-in that exceeds the
    /// Commute Budget is <c>adr/0089</c> rather than a failure to handle — the map is sized by how
    /// many Commute Budgets fit across it, so a far gate is outside one by construction — and the
    /// Household is housed either way. ***Placement decides where somebody lives; the Trip records
    /// how they got there.*** Reacting to the Fate would make housing depend on travel, which is the
    /// acceptance model at milestone 16.
    /// </para>
    /// </remarks>
    private void MoveIn(int household, Handle<Building> gate, int dwelling, Ticks tick)
    {
        if (!_world.Rules.Trips.Runs || !_world.Buildings.Rows.TryResolve(gate, out int origin))
        {
            return;
        }

        // Walk rather than follow MemberNext by hand: the column is 1-based, so 0 is the terminator
        // and a raw read is both off by one and unbounded -- 0 passes a >= 0 test, which walks off
        // the end of this Household and into Citizen slot 0's list.
        foreach (int citizen in _world.Members.Walk(household))
        {
            _trips.Start(
                citizen, origin, dwelling, _world.ModeOf(citizen), Movement.TripPurpose.Immigration, tick);
        }
    }

    /// <summary>
    /// Fills <paramref name="into"/> with Pool positions this pass considers.
    /// </summary>
    /// <remarks>
    /// <b>A draw rather than the front of the queue</b>, which is <c>02 §8</c> rule 5 for the reason
    /// <c>World.Place</c> already states: a Pool that does not fully drain is what a housing shortage
    /// <em>is</em>, and under any fixed order the same Households would stay unhoused for the life of
    /// the city with nothing in any readout to explain why. The Pool is dense, so every position is a
    /// live member and nothing is discarded here.
    /// </remarks>
    private int DrawPool(Span<int> into, Ticks tick, int pool)
    {
        for (int draw = 0; draw < into.Length; draw++)
        {
            ulong entity = Randomness.Mix((ulong)(uint)draw << 32);
            ulong value = Randomness.Draw(_key, entity, tick, PurposeTag.PoolDraw);

            into[draw] = (int)(value % (ulong)(uint)pool);
        }

        return into.Length;
    }

    /// <summary>A scratch span of at least <paramref name="length"/>, reused between passes.</summary>
    private Span<int> Scratch(int length)
    {
        if (_sample.Length < length)
        {
            _sample = new int[length];
        }

        return _sample.AsSpan(0, length);
    }

    /// <summary>
    /// Pooled Businesses look for premises, and the ones that find room take them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The middle of the mechanism, and the debt the build named for itself</b> (<c>adr/0147</c>).
    /// <see cref="Retire"/>'s own remark said <em>"nothing tenants a Business … the placement pass
    /// that would is milestone 27's"</em>, and complained that ***this half has nothing to try***
    /// where the Household half tries to house somebody and only then asks whether they gave up.
    /// <b>It has something to try now, and it runs FIRST for that exact reason</b> — a Business that
    /// could take premises this Tick must not be retired before it is offered any.
    /// </para>
    /// <para>
    /// <b>It introduces no number.</b> Same trigger, same sample derivation, same candidate count as
    /// the Household pass — which is <see cref="Retire"/>'s standing argument unchanged: a second
    /// cadence would be hash-bearing and owed a ratifier (<c>adr/0052</c>), and the world that would
    /// ratify one is the world this pass is building. ***A shared cadence is a declared stand-in and
    /// not a claim that the two patiences are equal.***
    /// </para>
    /// <para>
    /// <b>Any Building with room, and that is <c>adr/0147</c> rather than an omission.</b> A Business
    /// carries its own <c>jobs</c> now, so it needs no special kind to sit in — and no shipped Ruleset
    /// declares a workplace kind, which is why <c>jobs</c> sat on <c>dwelling</c> in the first place.
    /// ⚠ <b>The room it takes is a Household's room</b>: <see cref="Entities.World.Tenants"/> counts
    /// both kinds against one ceiling, so ***a city that fills with shops houses fewer people.***
    /// </para>
    /// </remarks>
    private void Tenant(Ticks tick)
    {
        int pool = _world.UnpremisedPool.Count;

        if (pool == 0)
        {
            return;
        }

        int lots = _world.Lots.Rows.SlotCount;

        if (lots == 0)
        {
            return;
        }

        PlacementRuleset placement = _world.Rules.Placement;
        Span<int> into = Scratch(placement.SampleFor(pool));

        for (int draw = 0; draw < into.Length; draw++)
        {
            ulong entity = Randomness.Mix((ulong)(uint)draw << 32);
            ulong value = Randomness.Draw(_key, entity, tick, PurposeTag.PremisesDraw);

            into[draw] = (int)(value % (ulong)(uint)pool);
        }

        for (int i = 0; i < into.Length; i++)
        {
            // Bounded against the CURRENT count for Retire's stated reason: the positions were drawn
            // against the pool as it stood at the top, and Premise shrinks it by swapping the last
            // member into the vacated slot.
            int position = into[i];

            if (position >= _world.UnpremisedPool.Count)
            {
                continue;
            }

            Handle<Business> seeker = _world.UnpremisedPool.At(position);
            int slot = _world.Businesses.Rows.Resolve(seeker);
            ulong id = _world.Businesses.Rows.IdAt(slot);

            for (int look = 0; look < placement.Candidates; look++)
            {
                // Keyed on the Business's monotonic id rather than its pool position, so who a shop
                // looks at does not change because an unrelated Business left the pool ahead of it.
                ulong entity = Randomness.Mix(id ^ ((ulong)(uint)look << 32));
                ulong value = Randomness.Draw(_key, entity, tick, PurposeTag.PremisesCandidate);

                int lot = (int)(value % (ulong)(uint)lots);

                if (!_world.Lots.Rows.IsLive(lot))
                {
                    continue;
                }

                int building = _world.Lots.BuildingOn(lot);

                // The BUSINESS's question, and the other half of plans/0054 F1.
                if (building == Rows.NoSlot || !_world.HasRoomForPremises(building))
                {
                    continue;
                }

                _world.Premise(seeker, _world.Buildings.Rows.At(building));
                _tickPremised++;
                break;
            }
        }
    }

    /// <summary>
    /// Housed Households consider founding a Business, and the ones that can afford it do.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b><c>adr/0145</c>'s founding channel and its amendment's trigger</b> — ***a Household founds
    /// on its own MEANS and never on the city's NEED.*** Nothing here reads how many Businesses exist,
    /// how many premises are vacant or whether anything went unsold: a family with savings opens a
    /// shop, and whether the city needed one is answered afterwards by whether placement finds it
    /// premises. ⚠ <b>A condition that read a shortage would be the RCI meter this design refuses</b>,
    /// however it was spelled.
    /// </para>
    /// <para>
    /// <b>LAST in the pass, after <see cref="Retire"/>, and the order is load-bearing twice.</b>
    /// <see cref="Scratch"/> hands out ONE shared buffer, so the three sampling steps are kept apart
    /// by sequencing rather than by separate arrays — each finishes with its span before the next
    /// asks for one. ⚠ <b>That is a real constraint on this method and it is undocumented at
    /// <see cref="Scratch"/> itself</b>; moving this call earlier would alias a live span. And
    /// semantically: founding before retiring would put brand-new Businesses into the pool that
    /// <see cref="Retire"/> then samples and cannot possibly retire, spending draws on rows whose
    /// clock started this Tick.
    /// </para>
    /// <para>
    /// <b>Drawn over SLOTS rather than over live Households, and the sample is derived from the slot
    /// count to match.</b> Then every live housed Household has probability
    /// <c>interval ÷ reconsider_ticks</c> of being asked, exactly as authored — where deriving the
    /// sample from the live count and rejecting dead slots would silently scale the realised rate by
    /// the live fraction. ⚠ <b>Rejection therefore costs draws and never bias</b>, which is the
    /// property worth having.
    /// </para>
    /// <para>
    /// <b>With replacement, on <c>DrawPool</c>'s precedent</b>: about <c>1/e</c> of Households go
    /// unlooked-at in any period. ***That is a rate and not coverage***, which is the correction
    /// <c>[placement] revisit_ticks</c> already carries and which applies here word for word.
    /// </para>
    /// </remarks>
    private void Found(Ticks tick)
    {
        FoundingRuleset founding = _world.Rules.Founding;

        if (!founding.Runs)
        {
            return;
        }

        // ⚠ CITIZENS AND NOT HOUSEHOLDS as of adr/0146, and the subject is the decision rather than
        // an implementation detail: founding costs a person's labour, and a Household is not a thing
        // that can be occupied. The money still comes from the Household -- a Citizen has no Bin --
        // so the pass draws a person and spends their family's balance.
        int slots = _world.Citizens.Rows.SlotCount;

        if (slots == 0)
        {
            return;
        }

        uint interval = _world.Rules.Placement.Interval;
        int trades = _world.Rules.BusinessKindCount;

        // The loader refuses [founding] in a file declaring no trade, so this is a Ruleset built in
        // code rather than loaded. Returning is right rather than throwing: a pass is not the place
        // to diagnose a malformed Ruleset, and founding nothing is the honest consequence.
        if (trades == 0)
        {
            return;
        }

        Span<byte> foundable = stackalloc byte[trades];
        int choices = 0;

        for (int trade = 1; trade <= trades; trade++)
        {
            if (!_world.Rules.IsServiceTrade((byte)trade)) { foundable[choices++] = (byte)trade; }
        }

        if (choices == 0)
        {
            return;
        }

        Span<int> into = Scratch(founding.SampleFor(slots, interval));

        for (int draw = 0; draw < into.Length; draw++)
        {
            ulong entity = Randomness.Mix((ulong)(uint)draw << 32);
            ulong value = Randomness.Draw(_key, entity, tick, PurposeTag.FoundingDraw);

            into[draw] = (int)(value % (ulong)(uint)slots);
        }

        for (int i = 0; i < into.Length; i++)
        {
            int slot = into[i];

            if (!_world.Citizens.Rows.IsLive(slot))
            {
                continue;
            }

            // plans/0046 stage 4, and it is here for adr/0146's own reason rather than by analogy
            // with the employment pass: that ADR moved the subject of founding from the Household to
            // the CITIZEN because "founding costs a person's labour". A child has none to spend, and
            // the money it would spend is its parents'.
            if (!_world.IsOfWorkingAge(slot))
            {
                continue;
            }

            // UNEMPLOYED, and this is the predicate that makes founding a CHOICE rather than a second
            // unrelated mechanism (adr/0146). The employment pass and this one draw from the same
            // people, and whichever reaches a Citizen first takes them -- neither knows the other
            // exists, which is adr/0017: nobody compares the two and nobody optimises.
            if (_world.Businesses.Rows.IsValid(_world.Citizens.Workplace[slot]))
            {
                continue;
            }

            int householdSlot = _world.Households.Rows.Resolve(_world.Citizens.HouseholdOf[slot]);
            Handle<Household> household = _world.Households.Rows.At(householdSlot);

            // Housed only. An unhoused Household is in the Unplaced Pool looking for somewhere to
            // live, and founding a shop out of that queue would put one Household in two searches at
            // once -- adr/0145's amendment states the restriction and this is it.
            if (!_world.Buildings.Rows.IsValid(_world.Households.Dwelling[householdSlot]))
            {
                continue;
            }

            // THE MEANS TEST, and the whole of the trigger. No shop count, no vacancy, no demand.
            // It reads the HOUSEHOLD's balance because a Citizen owns nothing -- CONTEXT.md puts the
            // money on the Household, and adr/0146 declined to move it for this.
            if (_world.BalanceOf(household).Raw < founding.FoundingBand.Raw)
            {
                continue;
            }

            // Uniform over the trades no service kind hosts, on its own tag -- see PurposeTag.FoundingTrade. Drawn
            // on the CITIZEN's monotonic id rather than the sample index, because this is a decision
            // about a known founder rather than a choice of position: two draws of the same slot in
            // one pass must not open two different trades for one reason and the same trade for
            // another. (It was the Household's id until adr/0146 moved the subject.)
            ulong pick = Randomness.Draw(
                _key,
                Randomness.Mix(_world.Citizens.Rows.IdAt(slot)),
                tick,
                PurposeTag.FoundingTrade);

            byte kind = foundable[(int)(pick % (ulong)(uint)choices)];

            _world.Found(_world.Citizens.Rows.At(slot), kind, founding.FoundingBand, tick);
            _tickFounded++;
        }
    }

    /// <summary>
    /// Checks housed Households for unaffordable rent or continuing shortages.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The first voluntary-move channel, and a Household that leaves is CHOOSING to.</b> Every
    /// other <see cref="World.Unplace"/> call site is the city taking the home away — eviction,
    /// premises emptying, decline, shedding. This one is the Household recognising it cannot
    /// afford where it lives and re-entering the Pool to look for something it can.
    /// </para>
    /// <para>
    /// <b><see cref="Found"/>'s shape exactly: a sampled sweep over the Household table, skipping
    /// those the criterion does not reach.</b> The draw is over all Households and skips unhoused
    /// ones, which is correct rather than wasteful: the Pool is small relative to the population
    /// in a working city, so most draws hit housed Households.
    /// </para>
    /// </remarks>
    private void Reassess(Ticks tick)
    {
        PlacementRuleset placement = _world.Rules.Placement;

        if (!placement.Reconsiders)
        {
            return;
        }

        int slots = _world.Households.Rows.SlotCount;

        if (slots == 0)
        {
            return;
        }

        Span<int> into = Scratch(placement.SampleForReassess(slots, placement.Interval));

        for (int draw = 0; draw < into.Length; draw++)
        {
            ulong entity = Randomness.Mix((ulong)(uint)draw << 32);
            ulong value = Randomness.Draw(_key, entity, tick, PurposeTag.ReassessDraw);

            into[draw] = (int)(value % (ulong)(uint)slots);
        }

        for (int i = 0; i < into.Length; i++)
        {
            int slot = into[i];

            if (!_world.Households.Rows.IsLive(slot))
            {
                continue;
            }

            if (!_world.Buildings.Rows.IsValid(_world.Households.Dwelling[slot]))
            {
                continue;
            }

            int buildingSlot = _world.Buildings.Rows.Resolve(_world.Households.Dwelling[slot]);
            Money rent = RentPricing.HouseholdRent(_world, buildingSlot);

            Handle<Household> household = _world.Households.Rows.At(slot);
            bool pricedOut = rent.Raw > 0 && _world.BalanceOf(household).Raw < rent.Raw;
            bool shortage = !pricedOut && ShortagePromptsMove(household, buildingSlot, tick);

            if (!pricedOut && !shortage && LeavesForWork(slot, buildingSlot, tick))
            {
                continue;
            }

            bool prefers = !pricedOut && !shortage && PrefersSomewhereElse(slot, buildingSlot, tick);

            if (pricedOut || shortage || prefers)
            {
                _world.Unplace(household);
                _tickReassessed++;

                if (shortage)
                {
                    _tickShortageMoves++;
                }

                if (prefers)
                {
                    _tickPreferredMoves++;
                }
            }
        }
    }

    /// <summary>
    /// Whether this housed Household, shown what a seeker would be shown, would rather be elsewhere.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>02 section 5.4's stay-put alternative, and the reason it is not optional.</b> Only utility
    /// DIFFERENCES matter in a logit, so adding a constant to every alternative changes nothing —
    /// which makes <i>everything available is terrible and nobody moves</i> inexpressible until one
    /// row in the comparison is <em>not moving</em>. Here that row is the home the family already
    /// has, scored by the identical function and carrying
    /// <see cref="PlacementRuleset.StayingPut"/> on top.
    /// </para>
    /// <para>
    /// 🔴 <b>Every other reason a Household leaves is a THRESHOLD and this one is a COMPARISON.</b>
    /// Priced out, starved out, evicted, condemned over — each is a line the city crosses on the
    /// family's behalf. ***This is the first time a Household leaves a home it can do better than***,
    /// which is the sentence <c>plans/0045</c> row 16 is titled with and which the threshold-shaped
    /// version of that row could not produce.
    /// </para>
    /// <para>
    /// ⚠ <b>It runs only after the two hard tests have declined to fire</b>, because 02 section 5.4
    /// is categorical that hard constraints are filters and soft trade-offs are utility. A family
    /// that cannot pay its rent leaves whatever it would prefer, and asking it to prefer first would
    /// put a probability in front of an eviction.
    /// </para>
    /// <para>
    /// ⚠ <b>Preferring elsewhere returns the Household to the Pool rather than moving it there.</b>
    /// The Pool is the one door into housing and the demand signal both — a move routed around it is
    /// demand no readout can see — so what this decides is <em>to leave</em>, and where the family
    /// ends up is the next pass's question. ***So a Household can leave a home for a better one and
    /// be housed somewhere worse***, which is a real risk somebody moving takes.
    /// </para>
    /// </remarks>
    private bool PrefersSomewhereElse(int slot, int building, Ticks tick)
    {
        PlacementRuleset placement = _world.Rules.Placement;

        if (!placement.Chooses)
        {
            return false;
        }

        int lots = _world.HousingBuildings.Count(_world);

        if (lots == 0 || !_world.Lots.Rows.TryResolve(_world.Buildings.Lot[building], out int home))
        {
            return false;
        }

        int candidates = placement.Candidates;
        Handle<Household> household = _world.Households.Rows.At(slot);
        ulong id = _world.Households.Rows.IdAt(slot);

        byte stage = _world.Households.LifeStage[slot];
        int rentWeight = _world.Rules.RentWeight(stage);

        long weight = HousingUtility.Taste(
            _world.Rules, _key, _world.Households.TasteIdentity(slot), stage);

        Retain(candidates + 1);

        // Position 0 is the incumbent, so a draw landing there is the family staying. It is not a
        // special case anywhere below: it is scored, weighed and drawn exactly like the others.
        _candidateBuildings[0] = building;
        _candidateUtilities[0] = HousingUtility.Saturate(
            (long)Utility(home, building, weight, rentWeight) + placement.StayingPut);

        int found = 1;
        int budget = candidates * 2;

        for (int draw = 0; draw < budget && found <= candidates; draw++)
        {
            ulong entity = Randomness.Mix(id ^ ((ulong)(uint)draw << 32));
            ulong value = Randomness.Draw(_key, entity, tick, PurposeTag.PlacementCandidate);

            int lot = _world.HousingBuildings.Nth(
                _world, (int)(value % (ulong)(uint)lots));

            int alternative = Consider(
                lot, _world.BalanceOf(household), out bool costsALook, out _);

            if (!costsALook)
            {
                continue;
            }

            // The home the family is already in is not an alternative to itself. Without this a
            // Household could draw its own dwelling, score it WITHOUT the staying-put term, and be
            // recorded as preferring somewhere else when the somewhere else is here.
            if (alternative == Rows.NoSlot || alternative == building)
            {
                continue;
            }

            _candidateBuildings[found] = alternative;
            _candidateUtilities[found] = Utility(lot, alternative, weight, rentWeight);
            found++;
        }

        if (found == 1)
        {
            return false;
        }

        int taken = Choice.Draw(
            _candidateUtilities.AsSpan(0, found),
            placement.Mu,
            Randomness.Draw(_key, id, tick, PurposeTag.ChoiceDraw));

        return taken != 0;
    }

    /// <summary>
    /// Rechecks each housed Household whose jobless member just searched and found nothing, so a
    /// failed occasion is noticed without waiting for the reassessment sample.
    /// </summary>
    /// <param name="households">Households in search order; repeats and departed ones are skipped.</param>
    public void ReconsiderJobless(ReadOnlySpan<Handle<Household>> households, Ticks tick)
    {
        foreach (Handle<Household> household in households)
        {
            if (_world.Households.Rows.TryResolve(household, out int slot)
                && _world.Buildings.Rows.TryResolve(_world.Households.Dwelling[slot], out int building))
            {
                LeavesForWork(slot, building, tick);
            }
        }

        _leftFlow = _leftFlow.Fold(_tickLeft);
        _tickLeft = 0;
    }

    /// <summary>
    /// Whether a housed Household with a jobless adult chooses a Hinterland over its home, and
    /// leaves the city for it if so.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The arrival comparison run from the other side</b> (<c>02 §5.4</c>, <c>adr/0102</c>). The
    /// home carries its qualified reachable jobs, the cost of moving and its Life Stage's
    /// <see cref="LifeStageDefinition.LeavingCostsRent"/>. Each Hinterland carries its own jobs.
    /// The jobless adult is what makes a Household look, and nothing here counts how long it has
    /// looked.
    /// </para>
    /// <para>
    /// ⚠ The tier is the highest among <see cref="World.IsJobless"/> members, because those are the
    /// members the home's jobs failed.
    /// </para>
    /// </remarks>
    private bool LeavesForWork(int slot, int building, Ticks tick)
    {
        PlacementRuleset placement = _world.Rules.Placement;

        if (!placement.Chooses || placement.JobsRent == 0 || !_world.Rules.Immigration.Stated)
        {
            return false;
        }

        byte tier = 0;

        foreach (int member in _world.Members.Walk(slot))
        {
            if (_world.IsJobless(member) && _world.Citizens.SkillTier[member] > tier)
            {
                tier = _world.Citizens.SkillTier[member];
            }
        }

        if (tier == 0 || !_world.Lots.Rows.TryResolve(_world.Buildings.Lot[building], out int home))
        {
            return false;
        }

        byte stage = _world.Households.LifeStage[slot];
        int rentWeight = _world.Rules.RentWeight(stage);
        long weight = HousingUtility.Taste(
            _world.Rules, _key, _world.Households.TasteIdentity(slot), stage);

        Retain(HinterlandTable.Edges + 1);
        _candidateLots[0] = home;
        _world.JobAccess.Prepare(_world, _candidateLots.AsSpan(0, 1));

        _candidateUtilities[0] = HousingUtility.Saturate(
            (long)Utility(home, building, weight, rentWeight)
            + HousingUtility.JobsWorth(placement, _world.JobAccess.Count(home, tier))
            + placement.StayingPut
            + _world.Rules.LeavingCost(stage));

        Span<MapEdge> edges = stackalloc MapEdge[HinterlandTable.Edges + 1];
        int found = 1;

        for (int edge = 0; edge < HinterlandTable.Edges; edge++)
        {
            MapEdge which = HinterlandTable.EdgeAt(edge);

            if (!_world.Rules.TryHinterland(which, out HinterlandDefinition outside))
            {
                continue;
            }

            edges[found] = which;
            _candidateUtilities[found] = HousingUtility.Saturate(
                (long)HousingUtility.Worth(
                    placement, outside.CentralityTiles, weight, outside.Rent, rentWeight)
                + HousingUtility.JobsWorth(placement, outside.ReachableJobs));
            found++;
        }

        if (found == 1)
        {
            return false;
        }

        int taken = Choice.Draw(
            _candidateUtilities.AsSpan(0, found),
            placement.Mu,
            Randomness.Draw(
                _key, _world.Households.Rows.IdAt(slot), tick, PurposeTag.JoblessDeparture));

        if (taken == 0)
        {
            return false;
        }

        _world.Leave(_world.Households.Rows.At(slot), edges[taken]);
        _tickLeft++;
        return true;
    }

    private bool ShortagePromptsMove(Handle<Household> household, int building, Ticks tick)
    {
        int threshold = _world.Rules.Placement.MoveAtNeed;
        NeedRuleset needs = _world.Rules.Needs;
        if (threshold >= 0 || !needs.Runs)
        {
            return false;
        }

        int slot = _world.Households.Rows.Resolve(household);
        if (_world.Households.Sustenance[slot] > threshold
            && _world.Households.Satisfaction[slot] > threshold)
        {
            return false;
        }

        foreach (int instance in _world.BuildingRules.Walk(building))
        {
            if (_world.RuleInstances.Household[instance] != household
                || !_world.RuleInstances.IsStarving(instance))
            {
                continue;
            }

            // Residual hunger survives a move. Only a continuing shortage in this tenancy
            // can trigger another one; newly created Rules start their own shortage clock.
            ulong elapsed = tick.Raw - _world.RuleInstances.StarvedSince[instance].Raw;
            foreach (Term term in _world.Rules.Inputs(_world.RuleInstances.Rule[instance]))
            {
                Need need = _world.Rules.NeedOf(term.Bin.Resource);
                if (need is not (Need.Sustenance or Need.Satisfaction))
                {
                    continue;
                }

                long duration = IntegerMath.CeilDiv(-(long)threshold * Ticks.PerDay, needs.DegradeOf(need));
                if (_world.Households.NeedColumn(need)![slot] <= threshold
                    && elapsed >= (ulong)duration)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Folds this Tick's counts into the flows and resets them.</summary>
    private void CloseTick()
    {
        _consideredFlow = _consideredFlow.Fold(_tickConsidered);
        _placedFlow = _placedFlow.Fold(_tickPlaced);
        _departedFlow = _departedFlow.Fold(_tickDeparted);
        _retiredFlow = _retiredFlow.Fold(_tickRetired);
        _foundedFlow = _foundedFlow.Fold(_tickFounded);
        _premisedFlow = _premisedFlow.Fold(_tickPremised);
        _reassessedFlow = _reassessedFlow.Fold(_tickReassessed);
        _shortageMovesFlow = _shortageMovesFlow.Fold(_tickShortageMoves);
        _preferredMovesFlow = _preferredMovesFlow.Fold(_tickPreferredMoves);
        _declinedFlow = _declinedFlow.Fold(_tickDeclined);
        _leftFlow = _leftFlow.Fold(_tickLeft);

        _tickConsidered = 0;
        _tickPlaced = 0;
        _tickDeparted = 0;
        _tickRetired = 0;
        _tickFounded = 0;
        _tickPremised = 0;
        _tickReassessed = 0;
        _tickShortageMoves = 0;
        _tickPreferredMoves = 0;
        _tickDeclined = 0;
        _tickLeft = 0;
    }
}

/// <summary>What the placement pass did over a Census interval.</summary>
/// <remarks>
/// <b>Three flows, and the third is a different <em>kind</em> of quantity from the first two.</b>
/// `CONTEXT` → Departure: *"Departure rate is a distinct demand signal from Pool size: Pool size is a
/// stock of latent demand, departure rate is a flow measuring how badly the city is failing to convert
/// its own attractiveness into capacity. A city can have a large Pool and be healthy, or a small Pool
/// and be in crisis; only the flow distinguishes them."* Reporting the Pool without this reports the
/// stock and calls it the diagnosis.
/// </remarks>
/// <para>
/// ⚠ <b><see cref="Retired"/> is the fourth and it counts a DIFFERENT POOL.</b> The first three are
/// the Unplaced Pool's — Households — and this one is the unpremised pool's Businesses
/// (<c>adr/0142</c>, milestone 25 task 5). ***They share a pass and they are not summable***: a reader
/// adding Departed to Retired would be adding families to shops. It is here rather than in an activity
/// record of its own because the pass is one pass and splitting the record would imply a second
/// trigger.
/// </para>
/// <param name="Considered">Pool members looked at.</param>
/// <param name="Placed">Of those, the ones that found a dwelling.</param>
/// <param name="Departed">Of those, the ones that gave up and left (<c>adr/0130</c>).</param>
/// <param name="Left">
/// Housed Households that left for a Hinterland after an adult found every job in reach full
/// (<c>adr/0102</c>). ⚠ <b>Not a subset of <paramref name="Considered"/></b>.
/// </param>
/// <param name="Retired">
/// Unpremised <b>Businesses</b> that gave up and emigrated. ⚠ <b>Not a subset of
/// <paramref name="Considered"/></b>, which counts Households.
/// </param>
public readonly record struct PlacementActivity(
    RuleFlow Considered, RuleFlow Placed, RuleFlow Departed, RuleFlow Retired, RuleFlow Founded,
    RuleFlow Premised, RuleFlow Reassessed, RuleFlow ShortageMoves = default,
    RuleFlow PreferredMoves = default, RuleFlow Declined = default, RuleFlow Left = default);
