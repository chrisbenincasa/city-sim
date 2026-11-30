using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Tables;

namespace Borough.Core.Rules;

/// <summary>One net Bin delta planned by a Bin Rule evaluation.</summary>
internal struct TouchedBin
{
    public int Bin;
    public long Delta;
    public int Blame;
    public bool Treasury;

    public TouchedBin(int bin, long delta, int blame, bool treasury)
    {
        Bin = bin;
        Delta = delta;
        Blame = blame;
        Treasury = treasury;
    }
}

/// <summary>Per-Day consumption progress remainder banked on firing.</summary>
internal readonly record struct AccruedProgress(int Bin, int Remainder);

/// <summary>Market row consumption quantity per application.</summary>
internal readonly record struct MarketDraw(int Row, long Amount);

/// <summary>Trader-side legs of one Pool purchase (Good or Service), per application.</summary>
internal readonly record struct TradeRecord(
    int Seller,
    int Stock,
    int Landing,
    long Amount,
    long Payment,
    int Buyer);

/// <summary>A Professional Service contract change chosen during evaluation and committed on fire.</summary>
internal readonly record struct RetainedContract(
    int Business,
    ResourceId Service,
    int Provider,
    int Hinterland);

/// <summary>Office daily service allowance units consumed per application.</summary>
internal readonly record struct SoldAllowanceRecord(int Allowance, long Units);

/// <summary>Office daily service units produced per application.</summary>
internal readonly record struct MadeServiceRecord(ResourceId Service, long Amount);

/// <summary>Delivered Utility demand drawn per application.</summary>
internal readonly record struct DrawnUtilityRecord(int Network, ResourceId Utility, long Amount);

/// <summary>Delivered Utility supply fed per application.</summary>
internal readonly record struct FedUtilityRecord(int Network, long Amount);

/// <summary>Service query dependency recorded so fast Phase 3 detects mid-Tick office production or contract edits.</summary>
internal readonly record struct WatchedServiceRecord(int Business, ResourceId Service, bool Searched);

/// <summary>One candidate office row and its walk cost during <see cref="ServiceContracting.Office"/>.</summary>
internal readonly record struct ReachCandidate(int Row, TravelTime Cost);

/// <summary>Handle locating one committed <see cref="RulePlan"/> inside a worker's <see cref="RulePlanArena"/>.</summary>
internal struct PlanRef
{
    public int Worker;
    public int PlanIndex;

    public PlanRef(int worker, int planIndex)
    {
        Worker = worker;
        PlanIndex = planIndex;
    }
}

/// <summary>
/// Compact execution plan produced during Phase 2 (<see cref="TickPhase.Decide"/>). Holds the
/// verdict and net Bin-delta slice inline (~48 bytes, single cache line); non-Bin payloads
/// (markets, services, utilities, exports, per-Day remainders) live out-of-line in
/// <see cref="RulePlanExtra"/> indexed by <see cref="ExtraIndex"/> (<c>-1</c> when absent).
/// </summary>
internal struct RulePlan
{
    public RuleVerdict Verdict;
    public int TouchedStart;
    public int TouchedCount;
    public int ExtraIndex;
}

/// <summary>Out-of-line payload descriptors for plans that use non-Bin term families or per-Day accrual.</summary>
internal struct RulePlanExtra
{
    public int AccruedStart;
    public int AccruedCount;

    public int BoughtStart;
    public int BoughtCount;

    public int TradeStart;
    public int TradeCount;

    public int RetainedStart;
    public int RetainedCount;

    public int SoldStart;
    public int SoldCount;

    public int MadeStart;
    public int MadeCount;
    public int MadeBusiness;

    public int DrawnStart;
    public int DrawnCount;
    public long DrawnFull;

    public int FedStart;
    public int FedCount;

    public int WatchedServiceStart;
    public int WatchedServiceCount;

    public int ExportHinterland;
    public int ExportBusiness;
    public long ExportPayment;
}

/// <summary>
/// Flat reusable per-worker arena holding all <see cref="RulePlan"/> headers and variable-length
/// term payloads emitted during Phase 2, with zero per-Rule heap allocation.
/// </summary>
internal sealed class RulePlanArena
{
    private RulePlan[] _plans = new RulePlan[64];
    private int _planCount;

    private RulePlanExtra[] _extras = new RulePlanExtra[16];
    private int _extraCount;

    private TouchedBin[] _touched = new TouchedBin[128];
    private int _touchedCount;

    private AccruedProgress[] _accrued = new AccruedProgress[16];
    private int _accruedCount;

    private MarketDraw[] _bought = new MarketDraw[32];
    private int _boughtCount;

    private TradeRecord[] _trades = new TradeRecord[32];
    private int _tradeCount;

    private RetainedContract[] _retained = new RetainedContract[16];
    private int _retainedCount;

    private SoldAllowanceRecord[] _sold = new SoldAllowanceRecord[16];
    private int _soldCount;

    private MadeServiceRecord[] _made = new MadeServiceRecord[16];
    private int _madeCount;

    private DrawnUtilityRecord[] _drawn = new DrawnUtilityRecord[16];
    private int _drawnCount;

    private FedUtilityRecord[] _fed = new FedUtilityRecord[16];
    private int _fedCount;

    private WatchedServiceRecord[] _watchedServices = new WatchedServiceRecord[16];
    private int _watchedServiceCount;

    internal void Reset()
    {
        _planCount = 0;
        _extraCount = 0;
        _touchedCount = 0;
        _accruedCount = 0;
        _boughtCount = 0;
        _tradeCount = 0;
        _retainedCount = 0;
        _soldCount = 0;
        _madeCount = 0;
        _drawnCount = 0;
        _fedCount = 0;
        _watchedServiceCount = 0;
    }

    internal ref readonly RulePlan PlanAt(int index) => ref _plans[index];

    internal ref readonly RulePlanExtra ExtraAt(int index) => ref _extras[index];

    internal ReadOnlySpan<TouchedBin> Touched(in RulePlan plan) =>
        _touched.AsSpan(plan.TouchedStart, plan.TouchedCount);

    internal ReadOnlySpan<AccruedProgress> Accrued(in RulePlanExtra extra) =>
        _accrued.AsSpan(extra.AccruedStart, extra.AccruedCount);

    internal ReadOnlySpan<MarketDraw> Bought(in RulePlanExtra extra) =>
        _bought.AsSpan(extra.BoughtStart, extra.BoughtCount);

    internal ReadOnlySpan<TradeRecord> Trades(in RulePlanExtra extra) =>
        _trades.AsSpan(extra.TradeStart, extra.TradeCount);

    internal ReadOnlySpan<RetainedContract> Retained(in RulePlanExtra extra) =>
        _retained.AsSpan(extra.RetainedStart, extra.RetainedCount);

    internal ReadOnlySpan<SoldAllowanceRecord> Sold(in RulePlanExtra extra) =>
        _sold.AsSpan(extra.SoldStart, extra.SoldCount);

    internal ReadOnlySpan<MadeServiceRecord> Made(in RulePlanExtra extra) =>
        _made.AsSpan(extra.MadeStart, extra.MadeCount);

    internal ReadOnlySpan<DrawnUtilityRecord> Drawn(in RulePlanExtra extra) =>
        _drawn.AsSpan(extra.DrawnStart, extra.DrawnCount);

    internal ReadOnlySpan<FedUtilityRecord> Fed(in RulePlanExtra extra) =>
        _fed.AsSpan(extra.FedStart, extra.FedCount);

    internal ReadOnlySpan<WatchedServiceRecord> WatchedServices(in RulePlanExtra extra) =>
        _watchedServices.AsSpan(extra.WatchedServiceStart, extra.WatchedServiceCount);

    /// <summary>Commits the current evaluation in <paramref name="scratch"/> into this arena.</summary>
    internal int Commit(RuleEvalScratch scratch, RuleVerdict verdict)
    {
        int index = _planCount++;
        Grow(ref _plans, _planCount);

        if (!verdict.Succeeded)
        {
            _plans[index] = new RulePlan
            {
                Verdict = verdict,
                ExtraIndex = -1,
            };
            return index;
        }

        int touchedStart = 0;
        int touchedCount = scratch.TouchedCount;

        if (touchedCount > 0)
        {
            touchedStart = _touchedCount;
            Grow(ref _touched, _touchedCount + touchedCount);
            scratch.TouchedSpan.CopyTo(_touched.AsSpan(_touchedCount));
            _touchedCount += touchedCount;
        }

        bool hasExtra = scratch.AccruedCount > 0
            || scratch.BoughtCount > 0
            || scratch.TradeCount > 0
            || scratch.RetainedCount > 0
            || scratch.SoldCount > 0
            || scratch.MadeCount > 0
            || scratch.DrawnCount > 0
            || scratch.FedCount > 0
            || scratch.WatchedServiceCount > 0
            || scratch.ExportHinterland >= 0;

        int extraIndex = -1;

        if (hasExtra)
        {
            extraIndex = _extraCount++;
            Grow(ref _extras, _extraCount);

            var extra = new RulePlanExtra
            {
                MadeBusiness = scratch.MadeBusiness,
                DrawnFull = scratch.DrawnFull,
                ExportHinterland = scratch.ExportHinterland,
                ExportBusiness = scratch.ExportBusiness,
                ExportPayment = scratch.ExportPayment,
            };

            if (scratch.AccruedCount > 0)
            {
                extra.AccruedStart = _accruedCount;
                extra.AccruedCount = scratch.AccruedCount;
                Grow(ref _accrued, _accruedCount + scratch.AccruedCount);
                scratch.AccruedSpan.CopyTo(_accrued.AsSpan(_accruedCount));
                _accruedCount += scratch.AccruedCount;
            }

            if (scratch.BoughtCount > 0)
            {
                extra.BoughtStart = _boughtCount;
                extra.BoughtCount = scratch.BoughtCount;
                Grow(ref _bought, _boughtCount + scratch.BoughtCount);
                scratch.BoughtSpan.CopyTo(_bought.AsSpan(_boughtCount));
                _boughtCount += scratch.BoughtCount;
            }

            if (scratch.TradeCount > 0)
            {
                extra.TradeStart = _tradeCount;
                extra.TradeCount = scratch.TradeCount;
                Grow(ref _trades, _tradeCount + scratch.TradeCount);
                scratch.TradeSpan.CopyTo(_trades.AsSpan(_tradeCount));
                _tradeCount += scratch.TradeCount;
            }

            if (scratch.RetainedCount > 0)
            {
                extra.RetainedStart = _retainedCount;
                extra.RetainedCount = scratch.RetainedCount;
                Grow(ref _retained, _retainedCount + scratch.RetainedCount);
                scratch.RetainedSpan.CopyTo(_retained.AsSpan(_retainedCount));
                _retainedCount += scratch.RetainedCount;
            }

            if (scratch.SoldCount > 0)
            {
                extra.SoldStart = _soldCount;
                extra.SoldCount = scratch.SoldCount;
                Grow(ref _sold, _soldCount + scratch.SoldCount);
                scratch.SoldSpan.CopyTo(_sold.AsSpan(_soldCount));
                _soldCount += scratch.SoldCount;
            }

            if (scratch.MadeCount > 0)
            {
                extra.MadeStart = _madeCount;
                extra.MadeCount = scratch.MadeCount;
                Grow(ref _made, _madeCount + scratch.MadeCount);
                scratch.MadeSpan.CopyTo(_made.AsSpan(_madeCount));
                _madeCount += scratch.MadeCount;
            }

            if (scratch.DrawnCount > 0)
            {
                extra.DrawnStart = _drawnCount;
                extra.DrawnCount = scratch.DrawnCount;
                Grow(ref _drawn, _drawnCount + scratch.DrawnCount);
                scratch.DrawnSpan.CopyTo(_drawn.AsSpan(_drawnCount));
                _drawnCount += scratch.DrawnCount;
            }

            if (scratch.FedCount > 0)
            {
                extra.FedStart = _fedCount;
                extra.FedCount = scratch.FedCount;
                Grow(ref _fed, _fedCount + scratch.FedCount);
                scratch.FedSpan.CopyTo(_fed.AsSpan(_fedCount));
                _fedCount += scratch.FedCount;
            }

            if (scratch.WatchedServiceCount > 0)
            {
                extra.WatchedServiceStart = _watchedServiceCount;
                extra.WatchedServiceCount = scratch.WatchedServiceCount;
                Grow(ref _watchedServices, _watchedServiceCount + scratch.WatchedServiceCount);
                scratch.WatchedServiceSpan.CopyTo(_watchedServices.AsSpan(_watchedServiceCount));
                _watchedServiceCount += scratch.WatchedServiceCount;
            }

            _extras[extraIndex] = extra;
        }

        _plans[index] = new RulePlan
        {
            Verdict = verdict,
            TouchedStart = touchedStart,
            TouchedCount = touchedCount,
            ExtraIndex = extraIndex,
        };
        return index;
    }

    private static void Grow<T>(ref T[] buffer, int needed)
    {
        if (buffer.Length >= needed)
        {
            return;
        }

        int size = buffer.Length == 0 ? 8 : buffer.Length;

        while (size < needed)
        {
            size *= 2;
        }

        Array.Resize(ref buffer, size);
    }
}

/// <summary>
/// Reusable per-worker evaluation scratch for <see cref="RuleEngine"/> and its five internal term
/// adapters. Never shared across threads; never simulation state.
/// </summary>
internal sealed class RuleEvalScratch
{
    internal TouchedBin[] Touched = new TouchedBin[8];
    internal int TouchedCount;

    internal AccruedProgress[] Accrued = new AccruedProgress[4];
    internal int AccruedCount;

    internal MarketDraw[] Bought = new MarketDraw[4];
    internal int BoughtCount;

    internal TradeRecord[] Trades = new TradeRecord[4];
    internal int TradeCount;

    internal RetainedContract[] Retained = new RetainedContract[4];
    internal int RetainedCount;

    internal SoldAllowanceRecord[] Sold = new SoldAllowanceRecord[4];
    internal int SoldCount;

    internal MadeServiceRecord[] Made = new MadeServiceRecord[4];
    internal int MadeBusiness;
    internal int MadeCount;

    internal DrawnUtilityRecord[] Drawn = new DrawnUtilityRecord[2];
    internal int DrawnCount;

    internal FedUtilityRecord[] Fed = new FedUtilityRecord[2];
    internal int FedCount;

    internal WatchedServiceRecord[] WatchedServices = new WatchedServiceRecord[4];
    internal int WatchedServiceCount;

    internal long DrawnFull;
    internal Ratio Delivered;
    internal long RetainCeiling;

    internal int ExportHinterland;
    internal int ExportBusiness;
    internal long ExportPayment;

    internal readonly WalkScratch ReachWalk = new();
    internal ReachCandidate[] ReachCandidates = new ReachCandidate[8];
    internal int ReachCandidateCount;

    // Per-worker activity counters summed deterministically after parallel Phase 2.
    internal int Evaluations;
    internal int Rungs;

    // Optional per-worker diagnostics mirror when ProviderRouteWork is attached during parallel Decide.
    internal RouteWork? LocalRouteWork;
    internal int[] SettledCounts = [];
    internal int SettledCount;

    internal ReadOnlySpan<TouchedBin> TouchedSpan => Touched.AsSpan(0, TouchedCount);
    internal ReadOnlySpan<AccruedProgress> AccruedSpan => Accrued.AsSpan(0, AccruedCount);
    internal ReadOnlySpan<MarketDraw> BoughtSpan => Bought.AsSpan(0, BoughtCount);
    internal ReadOnlySpan<TradeRecord> TradeSpan => Trades.AsSpan(0, TradeCount);
    internal ReadOnlySpan<RetainedContract> RetainedSpan => Retained.AsSpan(0, RetainedCount);
    internal ReadOnlySpan<SoldAllowanceRecord> SoldSpan => Sold.AsSpan(0, SoldCount);
    internal ReadOnlySpan<MadeServiceRecord> MadeSpan => Made.AsSpan(0, MadeCount);
    internal ReadOnlySpan<DrawnUtilityRecord> DrawnSpan => Drawn.AsSpan(0, DrawnCount);
    internal ReadOnlySpan<FedUtilityRecord> FedSpan => Fed.AsSpan(0, FedCount);
    internal ReadOnlySpan<WatchedServiceRecord> WatchedServiceSpan =>
        WatchedServices.AsSpan(0, WatchedServiceCount);

    internal void ResetForTick()
    {
        Evaluations = 0;
        Rungs = 0;
        SettledCount = 0;
        LocalRouteWork?.Reset();
    }

    internal void ResetForCheck()
    {
        TouchedCount = 0;
        AccruedCount = 0;
        BoughtCount = 0;
        TradeCount = 0;
        RetainedCount = 0;
        SoldCount = 0;
        MadeCount = 0;
        DrawnCount = 0;
        FedCount = 0;
        WatchedServiceCount = 0;
        DrawnFull = 0;
        Delivered = Ratio.One;
        ExportHinterland = -1;
        ExportBusiness = Rows.NoSlot;
        ExportPayment = 0;
        MadeBusiness = Rows.NoSlot;
    }

    internal void AttachLocalRouteWork()
    {
        if (LocalRouteWork is null)
        {
            LocalRouteWork = new RouteWork();
            LocalRouteWork.ObserveFinishedSearchWith(RecordSettled);
        }

        LocalRouteWork.Reset();
        SettledCount = 0;
        ReachWalk.Work = LocalRouteWork;
    }

    private void RecordSettled(int settled)
    {
        Grow(ref SettledCounts, SettledCount + 1);
        SettledCounts[SettledCount++] = settled;
    }

    internal void Touch(int bin, long delta, bool treasury = false) =>
        Touch(bin, delta, bin, treasury);

    internal void Touch(int bin, long delta, int blame, bool treasury = false)
    {
        for (int i = 0; i < TouchedCount; i++)
        {
            if (Touched[i].Bin == bin)
            {
                Touched[i].Delta += delta;
                Touched[i].Treasury |= treasury;
                return;
            }
        }

        Grow(ref Touched, TouchedCount + 1);
        Touched[TouchedCount++] = new TouchedBin(bin, delta, blame, treasury);
    }

    internal int FindAccrued(int bin)
    {
        for (int i = 0; i < AccruedCount; i++)
        {
            if (Accrued[i].Bin == bin)
            {
                return i;
            }
        }

        return -1;
    }

    internal void SetAccrued(int existingIndex, int bin, int remainder)
    {
        if (existingIndex >= 0)
        {
            Accrued[existingIndex] = new AccruedProgress(bin, remainder);
            return;
        }

        Grow(ref Accrued, AccruedCount + 1);
        Accrued[AccruedCount++] = new AccruedProgress(bin, remainder);
    }

    internal void AddBought(int row, long amount)
    {
        Grow(ref Bought, BoughtCount + 1);
        Bought[BoughtCount++] = new MarketDraw(row, amount);
    }

    internal void AddTrade(int seller, int stock, int landing, long amount, long payment, int buyer)
    {
        Grow(ref Trades, TradeCount + 1);
        Trades[TradeCount++] = new TradeRecord(seller, stock, landing, amount, payment, buyer);
    }

    internal void AddRetained(int business, ResourceId service, int provider, int hinterland)
    {
        Grow(ref Retained, RetainedCount + 1);
        Retained[RetainedCount++] = new RetainedContract(business, service, provider, hinterland);
    }

    internal void AddSold(int allowance, long units)
    {
        Grow(ref Sold, SoldCount + 1);
        Sold[SoldCount++] = new SoldAllowanceRecord(allowance, units);
    }

    internal void AddMade(int business, ResourceId service, long amount)
    {
        Grow(ref Made, MadeCount + 1);
        Made[MadeCount++] = new MadeServiceRecord(service, amount);
        MadeBusiness = business;
    }

    internal void AddDrawn(int network, ResourceId utility, long amount)
    {
        Grow(ref Drawn, DrawnCount + 1);
        Drawn[DrawnCount++] = new DrawnUtilityRecord(network, utility, amount);
    }

    internal void AddFed(int network, long amount)
    {
        Grow(ref Fed, FedCount + 1);
        Fed[FedCount++] = new FedUtilityRecord(network, amount);
    }

    internal void AddWatchedService(int business, ResourceId service, bool searched)
    {
        Grow(ref WatchedServices, WatchedServiceCount + 1);
        WatchedServices[WatchedServiceCount++] = new WatchedServiceRecord(business, service, searched);
    }

    internal void AddReachCandidate(int row, TravelTime cost)
    {
        Grow(ref ReachCandidates, ReachCandidateCount + 1);
        ReachCandidates[ReachCandidateCount++] = new ReachCandidate(row, cost);
    }

    internal static void Grow<T>(ref T[] buffer, int needed)
    {
        if (buffer.Length >= needed)
        {
            return;
        }

        int size = buffer.Length == 0 ? 4 : buffer.Length;

        while (size < needed)
        {
            size *= 2;
        }

        Array.Resize(ref buffer, size);
    }
}
