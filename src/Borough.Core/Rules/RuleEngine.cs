namespace Borough.Core.Rules;

using Borough.Core.Arithmetic;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Tables;

/// <summary>
/// What one Rule evaluation decided. <b>Not table state</b>, which is what lets Phase 2 produce it.
/// </summary>
/// <remarks>
/// <c>adr/0037</c> makes Phase 2 read-only so that every entity table can be single-buffered, and
/// <c>Simulation.VerifyDecideWritesNothing</c> folds every column to prove it. An intent is a
/// <em>proposal Phase 3 may reject</em>, so it lives outside the tables the guard folds — a phase that
/// could not write its own proposals could not propose anything.
/// </remarks>
public readonly record struct RuleVerdict(
    int Instance,
    RuleId Rule,
    long Applications,
    int Bin,
    Blocking Blocking,
    ConditionId Reported)
{
    /// <summary>
    /// Whether this evaluation succeeded — <b>which is not the same as applying anything.</b>
    /// </summary>
    /// <remarks>
    /// <b>A derived apply count of zero is a success</b> (<c>02 §4.1</c>): it re-arms on its rate,
    /// waits on nothing, and moves nothing, because a Readout is not subscribable and there is no Bin
    /// that could ever wake it. So success is <em>no Bin stopped this</em> rather than
    /// <c>Applications &gt; 0</c>, and reading it the other way would put a zero-count Rule on a wait
    /// list against <see cref="Rows.NoSlot"/> — a Rule asleep on a Bin that does not exist.
    /// </remarks>
    public bool Succeeded => Bin == Rows.NoSlot;

    /// <summary>An evaluation that found every term satisfiable.</summary>
    public static RuleVerdict Fire(int instance, RuleId rule, long applications) =>
        new(instance, rule, applications, Rows.NoSlot, Blocking.Nothing, ConditionId.None);

    /// <summary>An evaluation stopped by one Bin, naming which Bin and in which direction.</summary>
    public static RuleVerdict Stopped(int instance, RuleId rule, int bin, Blocking blocking) =>
        new(instance, rule, 0, bin, blocking, ConditionId.None);
}

/// <summary>
/// One flow counter's readings over an interval: what it totalled, and its largest single Tick.
/// </summary>
public readonly record struct RuleFlow(long Sum, int Peak)
{
    /// <summary>This flow with one Tick's count rolled into it.</summary>
    public RuleFlow Fold(int tick) => new(Sum + tick, tick > Peak ? tick : Peak);
}

/// <summary>
/// What the Rule engine did since the last reading: <c>02 §4</c>'s two counters, and the scheduled
/// load they are read against.
/// </summary>
/// <param name="Due">Rule Instances taken off the Event Wheel.</param>
/// <param name="Evaluations">Evaluations performed — a head, each non-terminal link, each contested re-check.</param>
/// <param name="ChainRungs">Chain rungs descended, the reporting terminal included.</param>
public readonly record struct RuleActivity(
    RuleFlow Due,
    RuleFlow Evaluations,
    RuleFlow ChainRungs);

/// <summary>
/// Bin Rule evaluation and application: Phase 1 collects due instances, Phase 2 evaluates them
/// (serially or in parallel) into flat per-worker <see cref="RulePlan"/> arenas, and Phase 3 settles
/// them in deterministic shuffle order — committing uncontested plans directly in 1× evaluation and
/// falling back to <see cref="Check"/> (and <see cref="Descend"/>) whenever an earlier firing in the
/// same Tick mutated a touched resource (<c>adr/0049</c>).
/// </summary>
public sealed class RuleEngine
{
    private const long Unbounded = long.MaxValue;

    private readonly World _world;
    private readonly WorldKey _key;

    private int[] _due = new int[64];
    private int _dueCount;

    // Parallel-written per-due-slot staging arrays, compacted in deterministic wheel order into
    // _planRefs / _order before Phase 3's shuffle sort.
    private PlanRef[] _slotPlans = new PlanRef[64];
    private ulong[] _slotOrders = new ulong[64];

    private PlanRef[] _planRefs = new PlanRef[64];
    private ulong[] _order = new ulong[64];
    private int _verdictCount;

    // Per-worker evaluation scratch and plan arenas (index 0 is also reused for serial Phase 2 and
    // contested Phase 3 re-checks).
    private int _workers = 1;
    private ParallelOptions _parallelOptions = new() { MaxDegreeOfParallelism = 1 };
    private readonly Action<int> _evaluateWorker;
    private Ticks _parallelTick;
    private int _parallelBaseSize;
    private int _parallelExtra;
    private RuleEvalScratch[] _scratches = [new RuleEvalScratch()];
    private RulePlanArena[] _arenas = [new RulePlanArena()];
    private RouteWork? _providerRouteWork;

    // Phase 3 generation-stamped contention tables (Bin and Market stamps live on World so every
    // Deposit/Withdraw — including BillUtility, PayForExport, and RentAccounts.Settle* — stamps them
    // automatically).
    private int _settleStamp;
    private int[] _allowanceMovedStamp = [];
    private int[] _serviceMovedStamp = [];
    private int[] _contractMovedStamp = [];
    private int[] _hinterlandMovedStamp = [];

    // 02 §4's counters. The first three are the Tick in flight; CloseTick folds them into the second
    // three, which are the interval a Census reading drains.
    private int _tickDue;
    private int _tickEvaluations;
    private int _tickRungs;

    private RuleFlow _dueFlow;
    private RuleFlow _evaluationFlow;
    private RuleFlow _rungFlow;

    /// <summary>Counts the provider choice's reach walks, for the profiler.</summary>
    public RouteWork? ProviderRouteWork
    {
        get => _providerRouteWork;
        set
        {
            _providerRouteWork = value;
            _scratches[0].ReachWalk.Work = value;
        }
    }

    /// <summary>
    /// Phase 2 (<see cref="Evaluate"/>) worker concurrency limit (1..8). Change only between Steps.
    /// Produces bit-identical State Hashes for any worker count.
    /// </summary>
    public int DecideWorkerCount
    {
        get => _workers;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 8);

            if (_workers == value)
            {
                return;
            }

            _workers = value;
            _parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = value };

            if (_scratches.Length < value)
            {
                int old = _scratches.Length;
                Array.Resize(ref _scratches, value);
                Array.Resize(ref _arenas, value);

                for (int i = old; i < value; i++)
                {
                    _scratches[i] = new RuleEvalScratch();
                    _arenas[i] = new RulePlanArena();
                }
            }
        }
    }

    /// <summary>Minimum due count before Phase 2 fans out onto worker threads.</summary>
    internal int ParallelThreshold { get; set; } = 256;

    /// <summary>Optional test hooks fired at the start/end of each parallel Phase 2 worker slice.</summary>
    internal Action<int>? WorkerStarting { get; set; }
    internal Action<int>? WorkerCompleted { get; set; }

    /// <param name="world">The tables this evaluates against. Not copied.</param>
    /// <param name="key">The world seed, for Phase 3's settle order.</param>
    public RuleEngine(World world, WorldKey key)
    {
        ArgumentNullException.ThrowIfNull(world);

        _world = world;
        _key = key;
        _evaluateWorker = EvaluateWorker;
    }

    /// <summary>Reads <c>02 §4</c>'s counters for the interval since the last call, and resets them.</summary>
    public RuleActivity Drain()
    {
        var activity = new RuleActivity(
            _dueFlow, _evaluationFlow, _rungFlow);

        _dueFlow = default;
        _evaluationFlow = default;
        _rungFlow = default;

        return activity;
    }

    /// <summary>Phase 1 — take everything due off the Event Wheel.</summary>
    public void CollectDue(Ticks tick)
    {
        _dueCount = 0;

        int slot = _world.Wheel.PopDue(tick);

        while (slot != Rows.NoSlot)
        {
            Grow(ref _due, _dueCount + 1);
            _due[_dueCount++] = slot;
            slot = _world.Wheel.PopDue(tick);
        }

        _tickDue += _dueCount;

        // Flush on-duty labour for Businesses with a due Rule before Phase 2 (Decide) opens, so
        // read-only Decide sees up-to-date labour Bin levels without mutating world state.
        if (_world.Rules.Jobs.LabourPerDay > 0)
        {
            for (int i = 0; i < _dueCount; i++)
            {
                Handle<Business> business = _world.RuleInstances.Business[_due[i]];
                if (!business.IsNone
                    && _world.Businesses.Rows.TryResolve(business, out int b)
                    && _world.Businesses.OnDutyLabourRate[b] > 0)
                {
                    WorkAccrual.FlushBusinessLabour(_world, b, tick, tick);
                    WorkAccrual.SyncLabourWake(_world, b, tick);
                }
            }
        }

        // Ensure derived market and service-allowance indices are fresh before Phase 2 opens,
        // including for benchmark/test harnesses that invoke CollectDue + Evaluate directly.
        _world.Markets.Ensure(_world);
        _world.ServiceAllowanceIndex.Ensure(_world);
    }

    /// <summary>
    /// Phase 2 — evaluate every due Rule against the Past into per-worker <see cref="RulePlan"/>
    /// arenas, writing nothing to world state (<c>adr/0037</c>).
    /// </summary>
    public void Evaluate(Ticks tick)
    {
        _verdictCount = 0;

        if (_dueCount == 0)
        {
            return;
        }

        Grow(ref _planRefs, _dueCount);
        Grow(ref _order, _dueCount);

        if (_workers == 1 || _dueCount < ParallelThreshold)
        {
            RuleEvalScratch scratch = _scratches[0];
            RulePlanArena arena = _arenas[0];

            scratch.ResetForTick();
            scratch.ReachWalk.Work = _providerRouteWork;
            arena.Reset();

            for (int i = 0; i < _dueCount; i++)
            {
                int instance = _due[i];

                if (ShoppingEngine.IsReplenishment(_world, instance))
                {
                    continue;
                }

                RuleVerdict verdict = Walk(
                    scratch, instance, _world.RuleInstances.Rule[instance], Unbounded);
                int planIndex = arena.Commit(scratch, verdict);

                _planRefs[_verdictCount] = new PlanRef(0, planIndex);
                _order[_verdictCount] = Randomness.Draw(
                    _key, _world.RuleInstances.Rows.IdAt(instance), tick, PurposeTag.RuleSettleOrder);
                _verdictCount++;
            }

            _tickEvaluations += scratch.Evaluations;
            _tickRungs += scratch.Rungs;
            return;
        }

        Grow(ref _slotPlans, _dueCount);
        Grow(ref _slotOrders, _dueCount);

        int activeWorkers = _workers < _dueCount ? _workers : _dueCount;

        if (ParallelThreshold >= 64)
        {
            int bySlice = IntegerMath.FloorDiv(_dueCount, 64);
            if (bySlice < activeWorkers)
            {
                activeWorkers = bySlice < 1 ? 1 : bySlice;
            }
        }

        for (int w = 0; w < activeWorkers; w++)
        {
            _scratches[w].ResetForTick();
            _arenas[w].Reset();

            if (_providerRouteWork is not null)
            {
                _scratches[w].AttachLocalRouteWork();
            }
            else
            {
                _scratches[w].ReachWalk.Work = null;
            }
        }

        _parallelTick = tick;
        _parallelBaseSize = IntegerMath.FloorDiv(_dueCount, activeWorkers);
        _parallelExtra = _dueCount - (_parallelBaseSize * activeWorkers);

        Parallel.For(0, activeWorkers, _parallelOptions, _evaluateWorker);

        // Compact in deterministic wheel order so Span.Sort sees the exact same input sequence
        // regardless of worker count.
        for (int i = 0; i < _dueCount; i++)
        {
            if (_slotPlans[i].Worker < 0)
            {
                continue;
            }

            _planRefs[_verdictCount] = _slotPlans[i];
            _order[_verdictCount] = _slotOrders[i];
            _verdictCount++;
        }

        // Deterministically fold per-worker counters after the parallel loop.
        for (int w = 0; w < activeWorkers; w++)
        {
            RuleEvalScratch scratch = _scratches[w];
            _tickEvaluations += scratch.Evaluations;
            _tickRungs += scratch.Rungs;

            if (_providerRouteWork is not null && scratch.LocalRouteWork is not null)
            {
                _providerRouteWork.Requests += scratch.LocalRouteWork.Requests;
                _providerRouteWork.Searches += scratch.LocalRouteWork.Searches;
                _providerRouteWork.Settled += scratch.LocalRouteWork.Settled;
                _providerRouteWork.Pops += scratch.LocalRouteWork.Pops;
                _providerRouteWork.Pushes += scratch.LocalRouteWork.Pushes;

                for (int s = 0; s < scratch.SettledCount; s++)
                {
                    _providerRouteWork.FinishedSearch(scratch.SettledCounts[s]);
                }
            }
        }
    }

    private void EvaluateWorker(int worker)
    {
        WorkerStarting?.Invoke(worker);

        RuleEvalScratch scratch = _scratches[worker];
        RulePlanArena arena = _arenas[worker];

        int baseSize = _parallelBaseSize;
        int extra = _parallelExtra;
        Ticks tick = _parallelTick;

        int start = (worker * baseSize) + (worker < extra ? worker : extra);
        int count = baseSize + (worker < extra ? 1 : 0);
        int end = start + count;

        for (int i = start; i < end; i++)
        {
            int instance = _due[i];

            if (ShoppingEngine.IsReplenishment(_world, instance))
            {
                _slotPlans[i] = new PlanRef(-1, -1);
                continue;
            }

            RuleVerdict verdict = Walk(
                scratch, instance, _world.RuleInstances.Rule[instance], Unbounded);
            int planIndex = arena.Commit(scratch, verdict);

            _slotPlans[i] = new PlanRef(worker, planIndex);
            _slotOrders[i] = Randomness.Draw(
                _key, _world.RuleInstances.Rows.IdAt(instance), tick, PurposeTag.RuleSettleOrder);
        }

        WorkerCompleted?.Invoke(worker);
    }

    /// <summary>
    /// Phase 3 — settle intents in shuffle order. Uncontested plans commit directly without
    /// re-running <see cref="Check"/>; plans touching any resource mutated earlier in this Tick
    /// fall back to <see cref="Check"/> (clamped to Phase 2's count per <c>adr/0049</c>) and
    /// <see cref="Descend"/> on failure.
    /// </summary>
    public void Apply(Ticks tick)
    {
        _order.AsSpan(0, _verdictCount).Sort(_planRefs.AsSpan(0, _verdictCount));

        BeginSettleStamps();
        RuleEvalScratch recheck = _scratches[0];
        recheck.ReachWalk.Work = _providerRouteWork;

        try
        {
            for (int i = 0; i < _verdictCount; i++)
            {
                PlanRef handle = _planRefs[i];
                RulePlanArena arena = _arenas[handle.Worker];
                ref readonly RulePlan plan = ref arena.PlanAt(handle.PlanIndex);
                RuleVerdict verdict = plan.Verdict;

                if (!verdict.Succeeded)
                {
                    Stop(verdict, tick);
                    continue;
                }

                if (!IsContested(in plan, arena))
                {
                    FirePlan(in plan, arena, tick);
                    continue;
                }

                // Contested: re-check against the Future at the count Phase 2 decided (adr/0049).
                recheck.ResetForTick();
                RuleVerdict rechecked = Check(
                    recheck, verdict.Instance, verdict.Rule, verdict.Applications);

                verdict = rechecked.Succeeded
                    ? rechecked
                    : Descend(recheck, verdict.Instance, _world.Rules.Rule(verdict.Rule).OnFail, rechecked);

                _tickEvaluations += recheck.Evaluations;
                _tickRungs += recheck.Rungs;

                if (verdict.Succeeded)
                {
                    FireScratch(recheck, verdict, tick);
                }
                else
                {
                    Stop(verdict, tick);
                }
            }
        }
        finally
        {
            _world.EndSettle();
        }

        for (int i = 0; i < _dueCount; i++)
        {
            int instance = _due[i];
            if (ShoppingEngine.IsReplenishment(_world, instance))
            {
                _world.Wheel.Arm(instance, tick, (uint)_world.Rules.Shopping.Interval);
            }
        }

        _dueCount = 0;

        CloseTick();
    }

    /// <summary>Rolls what this Tick spent into the interval a reading will drain, and starts the next one.</summary>
    public void CloseTick()
    {
        _dueFlow = _dueFlow.Fold(_tickDue);
        _evaluationFlow = _evaluationFlow.Fold(_tickEvaluations);
        _rungFlow = _rungFlow.Fold(_tickRungs);

        _tickDue = 0;
        _tickEvaluations = 0;
        _tickRungs = 0;
    }

    private void BeginSettleStamps()
    {
        if (_settleStamp == int.MaxValue)
        {
            Array.Clear(_world.BinMovedStamp);
            Array.Clear(_world.MarketMovedStamp);
            Array.Clear(_allowanceMovedStamp);
            Array.Clear(_serviceMovedStamp);
            Array.Clear(_contractMovedStamp);
            Array.Clear(_hinterlandMovedStamp);
            _settleStamp = 1;
        }
        else
        {
            _settleStamp++;
        }

        _world.BeginSettle(_settleStamp);

        EnsureStampArray(ref _allowanceMovedStamp, _world.ServiceAllowances.Rows.SlotCount);
        EnsureStampArray(ref _serviceMovedStamp, _world.Rules.ResourceCount + 1);
        EnsureStampArray(ref _contractMovedStamp, _world.Businesses.Rows.SlotCount);
        EnsureStampArray(ref _hinterlandMovedStamp, _world.Rules.Hinterlands.Length);
    }

    private bool IsContested(in RulePlan plan, RulePlanArena arena)
    {
        int stamp = _settleStamp;
        int[] binStamps = _world.BinMovedStamp;

        ReadOnlySpan<TouchedBin> touched = arena.Touched(in plan);
        for (int i = 0; i < touched.Length; i++)
        {
            int bin = touched[i].Bin;
            if (bin >= 0 && bin < binStamps.Length && binStamps[bin] == stamp)
            {
                return true;
            }
        }

        if (plan.ExtraIndex < 0)
        {
            return false;
        }

        ref readonly RulePlanExtra extra = ref arena.ExtraAt(plan.ExtraIndex);

        ReadOnlySpan<MarketDraw> bought = arena.Bought(in extra);
        if (bought.Length > 0)
        {
            int[] marketStamps = _world.MarketMovedStamp;
            for (int i = 0; i < bought.Length; i++)
            {
                int row = bought[i].Row;
                if (row >= 0 && row < marketStamps.Length && marketStamps[row] == stamp)
                {
                    return true;
                }
            }
        }

        ReadOnlySpan<SoldAllowanceRecord> sold = arena.Sold(in extra);
        for (int i = 0; i < sold.Length; i++)
        {
            int allowance = sold[i].Allowance;
            if (allowance >= 0 && allowance < _allowanceMovedStamp.Length
                && _allowanceMovedStamp[allowance] == stamp)
            {
                return true;
            }
        }

        ReadOnlySpan<WatchedServiceRecord> watched = arena.WatchedServices(in extra);
        for (int i = 0; i < watched.Length; i++)
        {
            ref readonly WatchedServiceRecord entry = ref watched[i];

            if (entry.Searched
                && entry.Service.Raw < _serviceMovedStamp.Length
                && _serviceMovedStamp[entry.Service.Raw] == stamp)
            {
                return true;
            }

            if (entry.Business >= 0
                && entry.Business < _contractMovedStamp.Length
                && _contractMovedStamp[entry.Business] == stamp)
            {
                return true;
            }
        }

        if (extra.ExportHinterland >= 0
            && extra.ExportHinterland < _hinterlandMovedStamp.Length
            && _hinterlandMovedStamp[extra.ExportHinterland] == stamp)
        {
            return true;
        }

        return false;
    }

    /// <summary>Evaluates a Rule and, if it fails, its <c>on_fail</c> chain.</summary>
    private RuleVerdict Walk(RuleEvalScratch scratch, int instance, RuleId head, long ceiling)
    {
        RuleVerdict verdict = Check(scratch, instance, head, ceiling);

        return verdict.Succeeded
            ? verdict
            : Descend(scratch, instance, _world.Rules.Rule(head).OnFail, verdict);
    }

    /// <summary>Walks the rungs below a head that has already failed.</summary>
    private RuleVerdict Descend(
        RuleEvalScratch scratch, int instance, RuleId at, RuleVerdict head)
    {
        while (!at.IsNone)
        {
            scratch.Rungs++;

            RuleDefinition definition = _world.Rules.Rule(at);

            if (definition.IsTerminal)
            {
                return head with { Reported = definition.Reports };
            }

            RuleVerdict link = Check(scratch, instance, at, Unbounded);

            if (link.Succeeded)
            {
                return link;
            }

            at = definition.OnFail;
        }

        return head;
    }

    /// <summary>
    /// Evaluates one Rule Instance at the largest count its Bins allow, leaving its planned terms
    /// in <paramref name="scratch"/>.
    /// </summary>
    private RuleVerdict Check(RuleEvalScratch scratch, int instance, RuleId rule, long ceiling)
    {
        scratch.Evaluations++;

        RuleDefinition definition = _world.Rules.Rule(rule);
        int building = _world.Buildings.Rows.Resolve(_world.RuleInstances.Building[instance]);

        (long floor, long band) = BinTerms.Band(_world, definition, building);

        scratch.ResetForCheck();

        long allowed = band;

        foreach (Term term in _world.Rules.Inputs(rule))
        {
            if (term.Bin.Scope == Scope.Pool)
            {
                if (term.PerDay)
                {
                    throw new InvalidOperationException(
                        $"rule {rule.Raw} states a per-Day quantity on a pool term for Resource "
                        + $"{term.Bin.Resource.Raw}. A purchase settles three deltas against a market "
                        + "row rather than drawing one Bin down, so there is no Bin to carry the "
                        + "remainder. The refusal belongs at load, with a file and a line; it is here "
                        + "because the loader has no such check yet.");
                }

                if (_world.Rules.IsDeliveredUtility(term.Bin.Resource))
                {
                    UtilityDelivery.Draw(_world, scratch, instance, term);
                    continue;
                }

                int unsupplied;

                if (_world.Rules.Family(term.Bin.Resource) == ResourceFamily.Service)
                {
                    unsupplied = ServiceContracting.Retain(
                        _world, _key, scratch, instance, rule, term, floor);

                    if (scratch.RetainCeiling < allowed)
                    {
                        allowed = scratch.RetainCeiling;
                    }
                }
                else
                {
                    unsupplied = MarketTrade.Buy(_world, _key, scratch, instance, rule, term, floor);
                }

                if (unsupplied == MarketTrade.Marketless)
                {
                    return RuleVerdict.Fire(instance, rule, 0);
                }

                if (unsupplied != Rows.NoSlot)
                {
                    return RuleVerdict.Stopped(instance, rule, unsupplied, Blocking.Supply);
                }

                continue;
            }

            int drawn = BinTerms.ResolveBin(_world, instance, term.Bin, rule);

            scratch.Touch(
                drawn,
                -BinTerms.PerFiring(_world, scratch, drawn, term, rule, definition),
                BinTerms.IsTreasuryMoney(_world, term.Bin));
        }

        foreach (Term term in _world.Rules.Outputs(rule))
        {
            if (term.PerDay)
            {
                throw new InvalidOperationException(
                    $"rule {rule.Raw} states a per-Day quantity on an output term for Resource "
                    + $"{term.Bin.Resource.Raw}. The remainder column is consumption progress and a "
                    + "Bin carries one, so production cannot share it. The refusal belongs at load, "
                    + "with a file and a line; it is here because the loader has no such check yet.");
            }

            if (_world.Rules.IsDeliveredUtility(term.Bin.Resource))
            {
                UtilityDelivery.Feed(_world, scratch, instance, term);
                continue;
            }

            if (_world.Rules.Family(term.Bin.Resource) == ResourceFamily.Service)
            {
                ServiceContracting.RecordMade(_world, scratch, instance, rule, term);
                continue;
            }

            scratch.Touch(
                BinTerms.ResolveBin(_world, instance, term.Bin, rule),
                term.Amount,
                BinTerms.IsTreasuryMoney(_world, term.Bin));
        }

        long applications = allowed;
        int shortOfLabour = Rows.NoSlot;

        for (int i = 0; i < scratch.TouchedCount; i++)
        {
            int bin = scratch.Touched[i].Bin;
            long delta = scratch.Touched[i].Delta;
            long level = _world.Bins.LevelAt(bin);

            long affordable;

            if (delta < 0)
            {
                affordable = IntegerMath.FloorDiv(level, -delta);

                if (affordable < floor && BinTerms.IsLabour(_world, bin))
                {
                    if (shortOfLabour == Rows.NoSlot)
                    {
                        shortOfLabour = scratch.Touched[i].Blame;
                    }

                    continue;
                }

                if (affordable < floor)
                {
                    return RuleVerdict.Stopped(instance, rule, scratch.Touched[i].Blame, Blocking.Supply);
                }
            }
            else if (delta > 0)
            {
                long headroom = _world.Bins.CapacityAt(bin) - level;
                affordable = IntegerMath.FloorDiv(headroom, delta);

                if (affordable < floor)
                {
                    affordable = ExportTrade.TryExport(
                        _world, scratch, instance, rule, bin, delta, floor);

                    if (affordable < floor)
                    {
                        return RuleVerdict.Stopped(instance, rule, scratch.Touched[i].Blame, Blocking.Space);
                    }

                    scratch.Touched[i].Delta = 0;
                }
            }
            else
            {
                continue;
            }

            if (affordable < applications)
            {
                applications = affordable;
            }
        }

        if (shortOfLabour != Rows.NoSlot)
        {
            return RuleVerdict.Stopped(instance, rule, shortOfLabour, Blocking.Supply);
        }

        scratch.DrawnFull = applications;

        if (scratch.Delivered != Ratio.One)
        {
            applications = IntegerMath.MulDivFloor(applications, scratch.Delivered.Raw, Fixed.One);
        }

        if (applications > ceiling)
        {
            applications = ceiling;
        }

        for (int i = 0; i < scratch.TouchedCount; i++)
        {
            scratch.Touched[i].Delta *= applications;
        }

        return RuleVerdict.Fire(instance, rule, applications);
    }

    private void FirePlan(in RulePlan plan, RulePlanArena arena, Ticks tick)
    {
        if (plan.ExtraIndex < 0)
        {
            FireBinOnly(plan.Verdict, tick, arena.Touched(in plan));
            return;
        }

        ref readonly RulePlanExtra extra = ref arena.ExtraAt(plan.ExtraIndex);

        FireCore(
            plan.Verdict,
            tick,
            arena.Touched(in plan),
            arena.Accrued(in extra),
            arena.Bought(in extra),
            arena.Trades(in extra),
            arena.Retained(in extra),
            arena.Sold(in extra),
            arena.Made(in extra),
            extra.MadeBusiness,
            arena.Drawn(in extra),
            extra.DrawnFull,
            arena.Fed(in extra),
            extra.ExportHinterland,
            extra.ExportBusiness,
            extra.ExportPayment);
    }

    /// <summary>Fast commit path for uncontested Bin-only Rules with no market, service, utility, export, or per-Day payloads.</summary>
    private void FireBinOnly(RuleVerdict verdict, Ticks tick, ReadOnlySpan<TouchedBin> touched)
    {
        int instance = verdict.Instance;
        RuleId rule = verdict.Rule;
        RuleDefinition definition = _world.Rules.Rule(rule);

        _world.RuleInstances.Reported[instance] = ConditionId.None;
        _world.RuleInstances.StarvedSince[instance] = default;

        BinTerms.ApplyDeltas(_world, instance, touched, tick);

        BinTerms.SettleRent(_world, instance, touched, tick);

        ReadOnlySpan<MapEmission> emissions = _world.Rules.Emissions(rule);
        if (emissions.Length > 0)
        {
            int building = _world.Buildings.Rows.Resolve(_world.RuleInstances.Building[instance]);
            foreach (MapEmission emission in emissions)
            {
                BinTerms.Emit(_world, building, emission, verdict.Applications, tick);
            }
        }

        _world.Wheel.Arm(instance, tick, definition.Rate);
    }

    private void FireScratch(RuleEvalScratch scratch, RuleVerdict verdict, Ticks tick) =>
        FireCore(
            verdict,
            tick,
            scratch.TouchedSpan,
            scratch.AccruedSpan,
            scratch.BoughtSpan,
            scratch.TradeSpan,
            scratch.RetainedSpan,
            scratch.SoldSpan,
            scratch.MadeSpan,
            scratch.MadeBusiness,
            scratch.DrawnSpan,
            scratch.DrawnFull,
            scratch.FedSpan,
            scratch.ExportHinterland,
            scratch.ExportBusiness,
            scratch.ExportPayment);

    /// <summary>Applies a Rule: its net Bin deltas, trades, service allowances, utilities, emissions, and re-arm.</summary>
    private void FireCore(
        RuleVerdict verdict,
        Ticks tick,
        ReadOnlySpan<TouchedBin> touched,
        ReadOnlySpan<AccruedProgress> accrued,
        ReadOnlySpan<MarketDraw> bought,
        ReadOnlySpan<TradeRecord> trades,
        ReadOnlySpan<RetainedContract> retained,
        ReadOnlySpan<SoldAllowanceRecord> sold,
        ReadOnlySpan<MadeServiceRecord> made,
        int madeBusiness,
        ReadOnlySpan<DrawnUtilityRecord> drawn,
        long drawnFull,
        ReadOnlySpan<FedUtilityRecord> fed,
        int exportHinterland,
        int exportBusiness,
        long exportPayment)
    {
        int instance = verdict.Instance;
        RuleId rule = verdict.Rule;
        RuleDefinition definition = _world.Rules.Rule(rule);

        _world.RuleInstances.Reported[instance] = ConditionId.None;
        _world.RuleInstances.StarvedSince[instance] = default;

        // Before the deltas: seller cost-of-goods is a share of what the seller was holding.
        MarketTrade.ApplyTrades(_world, trades, verdict.Applications, tick);

        if (verdict.Applications > 0 && exportHinterland >= 0)
        {
            ExportTrade.ApplyExport(
                _world, exportBusiness, exportHinterland, exportPayment, verdict.Applications, tick);

            if (exportHinterland < _hinterlandMovedStamp.Length)
            {
                _hinterlandMovedStamp[exportHinterland] = _settleStamp;
            }
        }

        if (verdict.Applications > 0)
        {
            for (int i = 0; i < retained.Length; i++)
            {
                ref readonly RetainedContract entry = ref retained[i];
                _world.Contract(
                    entry.Business, entry.Service, entry.Provider, entry.Hinterland, tick);

                if (entry.Business >= 0 && entry.Business < _contractMovedStamp.Length)
                {
                    _contractMovedStamp[entry.Business] = _settleStamp;
                }
            }

            for (int i = 0; i < sold.Length; i++)
            {
                int allowance = sold[i].Allowance;
                _world.SellService(allowance, sold[i].Units * verdict.Applications);

                if (allowance >= 0 && allowance < _allowanceMovedStamp.Length)
                {
                    _allowanceMovedStamp[allowance] = _settleStamp;
                }
            }

            for (int i = 0; i < made.Length; i++)
            {
                ResourceId service = made[i].Service;
                int allowance = _world.MakeService(
                    madeBusiness, service, made[i].Amount * verdict.Applications, tick);

                if (service.Raw < _serviceMovedStamp.Length)
                {
                    _serviceMovedStamp[service.Raw] = _settleStamp;
                }

                EnsureStampArray(ref _allowanceMovedStamp, allowance + 1);
                _allowanceMovedStamp[allowance] = _settleStamp;
            }
        }

        BinTerms.ApplyDeltas(_world, instance, touched, tick);

        MarketTrade.SettleTradeRent(_world, trades, tick);
        BinTerms.SettleRent(_world, instance, touched, tick);

        if (verdict.Applications > 0)
        {
            BinTerms.ApplyAccrued(_world, accrued);
        }

        MarketTrade.ApplyBought(_world, bought, verdict.Applications);

        UtilityDelivery.ApplyDrawn(
            _world, instance, drawn, drawnFull, verdict.Applications, tick);
        UtilityDelivery.ApplyFed(_world, fed, verdict.Applications);

        int building = _world.Buildings.Rows.Resolve(_world.RuleInstances.Building[instance]);

        foreach (MapEmission emission in _world.Rules.Emissions(rule))
        {
            BinTerms.Emit(_world, building, emission, verdict.Applications, tick);
        }

        _world.Wheel.Arm(instance, tick, definition.Rate);
    }

    /// <summary>The <c>DistrictPoolTable</c> row marketing a Resource where a Rule Instance stands.</summary>
    internal static int MarketRow(World world, int instance, ResourceId resource) =>
        MarketTrade.MarketRow(world, instance, resource);

    /// <summary>Deepens every starving Household's Need to the depth its shortage has lasted.</summary>
    public void SweepNeeds(Ticks tick)
    {
        if (!_world.Rules.Needs.Runs || tick.Raw % Ticks.PerDay != 0)
        {
            return;
        }

        for (int instance = 0; instance < _world.RuleInstances.Rows.SlotCount; instance++)
        {
            if (!_world.RuleInstances.Rows.IsLive(instance)
                || !_world.RuleInstances.IsStarving(instance))
            {
                continue;
            }

            RefreshNeed(
                _world, instance, tick.Raw - _world.RuleInstances.StarvedSince[instance].Raw);
        }
    }

    /// <summary>Deepens one Household's Need to the depth its shortage has now lasted.</summary>
    public static void RefreshNeed(World world, int instance, ulong elapsed)
    {
        NeedRuleset needs = world.Rules.Needs;

        if (!needs.Runs)
        {
            return;
        }

        Handle<Household> household = world.RuleInstances.Household[instance];

        if (household.IsNone)
        {
            return;
        }

        int slot = world.Households.Rows.Resolve(household);

        foreach (Term term in world.Rules.Inputs(world.RuleInstances.Rule[instance]))
        {
            Need need = world.Rules.NeedOf(term.Bin.Resource);

            if (need == Need.None)
            {
                continue;
            }

            Column<int>? column = world.Households.NeedColumn(need);

            if (column is null)
            {
                continue;
            }

            long depth = IntegerMath.FloorDiv((long)needs.DegradeOf(need) * (long)elapsed, Ticks.PerDay);
            long target = depth > int.MaxValue ? int.MinValue : -depth;

            if (target < column[slot])
            {
                Write(column, slot, (int)target, needs.Floor);
            }
        }
    }

    /// <summary>Stores a Need, clamped at the ideal above and the Ruleset's floor below.</summary>
    internal static void Write(Column<int> column, int slot, int value, int floor) =>
        BinTerms.WriteNeed(column, slot, value, floor);

    /// <summary>Puts a failed Rule to sleep on the Bin that stopped it.</summary>
    private void Stop(RuleVerdict verdict, Ticks tick)
    {
        _world.RuleInstances.Reported[verdict.Instance] = verdict.Reported;

        if (verdict.Blocking != Blocking.Supply || BinTerms.IsLabour(_world, verdict.Bin))
        {
            _world.RuleInstances.StarvedSince[verdict.Instance] = default;
        }
        else if (!_world.RuleInstances.IsStarving(verdict.Instance))
        {
            _world.RuleInstances.StarvedSince[verdict.Instance] = tick;
        }

        _world.Subscribe(
            _world.RuleInstances.Rows.At(verdict.Instance),
            _world.Bins.Rows.At(verdict.Bin),
            verdict.Blocking);

        _world.Drain(verdict.Bin, verdict.Blocking, tick);

        ReleaseClaims(verdict, tick);
    }

    /// <summary>Drains every other Bin the stopped Rule names, in the direction the Rule would have moved it.</summary>
    private void ReleaseClaims(RuleVerdict verdict, Ticks tick)
    {
        int instance = verdict.Instance;
        RuleId rule = _world.RuleInstances.Rule[instance];
        ReadOnlySpan<Term> inputs = _world.Rules.Inputs(rule);
        ReadOnlySpan<Term> outputs = _world.Rules.Outputs(rule);
        int terms = inputs.Length + outputs.Length;

        for (int position = 0; position < terms; position++)
        {
            int bin = BinTerms.BinAt(_world, instance, rule, inputs, outputs, position);
            Blocking blocking = position < inputs.Length ? Blocking.Supply : Blocking.Space;

            if (bin == Rows.NoSlot || (bin == verdict.Bin && blocking == verdict.Blocking))
            {
                continue;
            }

            bool drained = false;

            for (int earlier = 0; earlier < position; earlier++)
            {
                if (BinTerms.BinAt(_world, instance, rule, inputs, outputs, earlier) == bin
                    && (earlier < inputs.Length ? Blocking.Supply : Blocking.Space) == blocking)
                {
                    drained = true;
                    break;
                }
            }

            if (!drained)
            {
                _world.Drain(bin, blocking, tick);
            }
        }
    }

    /// <summary>What this Rule needs from one named Bin, in one direction, under the Ruleset in force.</summary>
    internal static long Requirement(World world, int instance, int binSlot, Blocking blocking) =>
        BinTerms.Requirement(world, instance, binSlot, blocking);

    /// <summary>
    /// Adds to <paramref name="claims"/>, per Bin slot, what every armed Rule Instance will draw when
    /// it runs — the part of a Bin's level that is already spoken for.
    /// </summary>
    internal static void AccumulateClaims(World world, Blocking blocking, Span<long> claims)
    {
        ArgumentNullException.ThrowIfNull(world);

        RuleInstanceTable instances = world.RuleInstances;

        for (int instance = 0; instance < instances.Rows.SlotCount; instance++)
        {
            if (!instances.Rows.IsLive(instance)
                || instances.Blocked[instance] != Blocking.Nothing
                || instances.NextTick[instance] < world.Tick)
            {
                continue;
            }

            RuleId rule = instances.Rule[instance];

            ReadOnlySpan<Term> inputs = world.Rules.Inputs(rule);
            ReadOnlySpan<Term> outputs = world.Rules.Outputs(rule);

            int terms = inputs.Length + outputs.Length;

            for (int position = 0; position < terms; position++)
            {
                int bin = BinTerms.BinAt(world, instance, rule, inputs, outputs, position);

                if (bin == Rows.NoSlot)
                {
                    continue;
                }

                bool counted = false;

                for (int earlier = 0; earlier < position; earlier++)
                {
                    if (BinTerms.BinAt(world, instance, rule, inputs, outputs, earlier) == bin)
                    {
                        counted = true;
                        break;
                    }
                }

                if (!counted)
                {
                    claims[bin] += Requirement(world, instance, bin, blocking);
                }
            }
        }
    }

    internal readonly record struct RuleTimingInfo(
        uint Rate, Ticks LastRan, bool Succeeded, Blocking Blocked, Ticks StarvedSince, long MissedFirings);

    /// <summary>
    /// Derives a Rule Instance's last run Tick, success state, and missed-firing count from
    /// <see cref="RuleInstanceTable"/>'s Event Wheel / wait-list invariant (<c>adr/0053</c>).
    /// </summary>
    internal static RuleTimingInfo RuleTiming(World world, int instance, Ticks now)
    {
        RuleId id = world.RuleInstances.Rule[instance];
        uint rate = world.Rules.Rule(id).Rate;
        var blocked = (Blocking)world.RuleInstances.Blocked[instance];
        bool succeeded = blocked == Blocking.Nothing;
        Ticks due = world.RuleInstances.NextTick[instance];

        Ticks lastRan = succeeded && due.Raw >= rate
            ? new Ticks(due.Raw - rate)
            : due;

        Ticks starvedSince = world.RuleInstances.StarvedSince[instance];
        long missed = starvedSince.Raw == 0 || rate == 0
            ? 0
            : IntegerMath.FloorDiv((long)(now.Raw - starvedSince.Raw), rate);

        return new RuleTimingInfo(rate, lastRan, succeeded, blocked, starvedSince, missed);
    }

    private static void EnsureStampArray(ref int[] stamps, int needed)
    {
        if (stamps.Length >= needed)
        {
            return;
        }

        int size = stamps.Length == 0 ? 16 : stamps.Length;

        while (size < needed)
        {
            size *= 2;
        }

        Array.Resize(ref stamps, size);
    }

    private static void Grow<T>(ref T[] buffer, int needed)
    {
        if (buffer.Length >= needed)
        {
            return;
        }

        int size = buffer.Length == 0 ? 16 : buffer.Length;

        while (size < needed)
        {
            size *= 2;
        }

        Array.Resize(ref buffer, size);
    }
}
