using Borough.Core.Arithmetic;
using Borough.Core.Entities;
using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Tables;

namespace Borough.Core.Rules;

/// <summary>
/// Wage grading, labour grading, and event-driven attendance accrual for Citizens and Businesses.
/// </summary>
public static class WorkAccrual
{
    /// <summary>Whether build-time payroll stage attribution hooks are compiled in.</summary>
    public static bool PayrollAttributionEnabled =>
#if PAYROLL_ATTRIBUTION
        true;
#else
        false;
#endif

    /// <summary>
    /// What one Day of this Citizen's work is worth: the trade's posted rate, graded by Skill Tier
    /// and by the experience they have earned inside their own band.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The trade still posts ONE rate and this is what a person is worth against it.</b> Before
    /// this, every worker at a trade earned identically and a Citizen's history bought them nothing —
    /// ***a labour market with one kind of labour is a payroll rather than a market***.
    /// </para>
    /// <para>
    /// <b>Two factors and they are different things.</b> The tier percentage is a <em>category</em>
    /// premium: what a credential is worth, and it steps. The experience premium is
    /// <em>continuous with a ceiling</em> and is the design's only source of productivity growth
    /// (<c>CONTEXT.md</c> → <i>Skill Tier</i>) — without it a city of 10,000 produces the same on Day
    /// 100 and Day 5,000.
    /// </para>
    /// <para>
    /// ⚠ <b>It is NOT <c>adr/0026</c>'s posted wage.</b> That ADR has a Business post a rate and move
    /// it by its own fill rate — a price that clears. This grades a flat declared rate by who is
    /// standing in the post, and when the posted wage ships this grading is what it multiplies.
    /// </para>
    /// </remarks>
    public static long Graded(World world, int citizen, long posted)
    {
        JobRuleset jobs = world.Rules.Jobs;

        if (posted <= 0 || (!jobs.Grades && jobs.ExperiencePremiumPercent <= 0))
        {
            return posted;
        }

        long graded = IntegerMath.FloorDiv(
            posted * jobs.WagePercentOf(world.Citizens.SkillTier[citizen]), 100);

        long premium = jobs.PremiumPercent(world.Citizens.Experience[citizen]);

        return premium <= 0 ? graded : IntegerMath.FloorDiv(graded * (100 + premium), 100);
    }

    /// <summary>
    /// What one Day of this Citizen's continuous work deposits as labour: <c>labour_per_day</c>,
    /// graded by Skill Tier and experience on percentages of its own.
    /// </summary>
    public static long LabourGraded(World world, int citizen)
    {
        JobRuleset jobs = world.Rules.Jobs;
        long graded = IntegerMath.FloorDiv(
            jobs.LabourPerDay * jobs.LabourPercentOf(world.Citizens.SkillTier[citizen]), 100);
        long premium = jobs.LabourPremiumPercent(world.Citizens.Experience[citizen]);

        return premium <= 0 ? graded : IntegerMath.FloorDiv(graded * (100 + premium), 100);
    }

    /// <summary>
    /// Settles <paramref name="citizen"/>'s accrued wages over [<c>ShiftAccruedAt - 1</c>,
    /// <paramref name="upToExclusive"/>) and advances <see cref="CitizenTable.ShiftAccruedAt"/>.
    /// </summary>
    public static void FlushCitizenWage(World world, int citizen, Ticks upToExclusive)
    {
        Ticks stamped = world.Citizens.ShiftAccruedAt[citizen];
        if (stamped.Raw == 0) { return; }

        if (!ShiftSchedule.Runs(world))
        {
            world.Citizens.ShiftAccruedAt[citizen] = default;
            return;
        }

        if (!world.Businesses.Rows.TryResolve(world.Citizens.Workplace[citizen], out int job)
            || !world.Rules.DeclaresBusiness(world.Businesses.Kind[job]))
        {
            world.Citizens.ShiftAccruedAt[citizen] = default;
            return;
        }

        Ticks from = new(stamped.Raw - 1);
        if (upToExclusive <= from) { return; }

        world.Citizens.ShiftAccruedAt[citizen] = new Ticks(upToExclusive.Raw + 1);
        long onDutyTicks = ShiftSchedule.CountOnDutyTicks(world, citizen, from, upToExclusive);
        if (onDutyTicks > 0)
        {
            AccrueWageTicks(world, citizen, job, onDutyTicks);
        }
    }

    /// <summary>
    /// Flushes any accrued on-duty labour for <paramref name="business"/> up to
    /// <paramref name="upToExclusive"/> and deposits whole units into its labour Bin.
    /// </summary>
    public static void FlushBusinessLabour(
        World world, int business, Ticks upToExclusive, Ticks depositTick)
    {
        long rate = world.Businesses.OnDutyLabourRate[business];
        Ticks stamped = world.Businesses.LabourAccruedAt[business];
        if (rate <= 0 || stamped.Raw == 0) { return; }

        Ticks from = new(stamped.Raw - 1);
        if (upToExclusive <= from) { return; }

        world.Businesses.LabourAccruedAt[business] = new Ticks(upToExclusive.Raw + 1);

        Handle<Bin> bin = world.LabourBinOf(business);
        if (bin.IsNone) { return; }

        long elapsed = (long)(upToExclusive.Raw - from.Raw);
        long fullDays = IntegerMath.FloorDiv(elapsed, Ticks.PerDay);
        long remTicks = elapsed - fullDays * Ticks.PerDay;
        long scaled = world.Businesses.LabourRemainder[business] + remTicks * rate;
        long remWhole = IntegerMath.FloorDiv(scaled, Ticks.PerDay);
        world.Businesses.LabourRemainder[business] = scaled - remWhole * Ticks.PerDay;
        long whole = fullDays * rate + remWhole;

        if (whole > 0)
        {
            world.Deposit(bin, whole, depositTick);
        }
    }

    /// <summary>
    /// End-of-Move step: drains due labour-waiter wakes for <paramref name="tick"/> and shift-edge
    /// transitions for <paramref name="tick"/> + 1. Zero per-Tick scan of Citizens or Businesses.
    /// </summary>
    public static void StepMove(World world, Ticks tick)
#if PAYROLL_ATTRIBUTION
        => StepMoveMeasured(world, tick, null);

    public static void StepMoveMeasured(World world, Ticks tick, Action<PayrollStage>? observe)
#endif
    {
        Ticks nextTick = new(tick.Raw + 1);
        world.MarkMoveAccrued(tick);

#if PAYROLL_ATTRIBUTION
        observe?.Invoke(PayrollStage.Begin);
#endif
        if (world.Rules.Jobs.LabourPerDay > 0)
        {
            // 1. Drain Businesses whose labour Bin now has enough accrued labour to wake a sleeping Rule.
            // LabourWakeAt stores the exclusive accrual horizon (tick + 1, always >= 1 when armed)
            // so Tick 0 never collides with the 0 unarmed sentinel, matching ShiftEdgeWheel below.
            world.LabourWakeWheel.CascadeDue(
                nextTick, world.Businesses.LabourWakeAt.Span, world.Businesses.LabourWakeNext.Span);
            int wakeCount = world.DrainLabourWake(nextTick);

            for (int i = 0; i < wakeCount; i++)
            {
                int business = world.LabourWakeScratch[i];
                Ticks due = world.Businesses.LabourWakeAt[business];
                world.Businesses.LabourWakeAt[business] = default;

                if (!world.Businesses.Rows.IsLive(business)
                    || world.Businesses.OnDutyLabourRate[business] <= 0)
                {
                    continue;
                }

                if (due > nextTick)
                {
                    world.Businesses.LabourWakeAt[business] = due;
                    world.LabourWakeWheel.ArmByDay(
                        business, nextTick, due, world.Businesses.LabourWakeNext.Span);
                    continue;
                }

                FlushBusinessLabour(world, business, nextTick, tick);
                SyncLabourWake(world, business, nextTick);
            }

            // 2. Drain Citizens whose OnDuty status flips between `tick` and `nextTick`.
            // Cascade Day boundaries ahead of DrainDue so shifts starting/ending at Tick 0 of the
            // next Day transition before Phase 6 and before the Save boundary at `nextTick`.
            world.ShiftEdgeWheel.CascadeDue(
                nextTick, world.Citizens.ShiftEdgeAt.Span, world.Citizens.ShiftEdgeNext.Span);
            int edgeCount = world.DrainShiftEdges(nextTick);

            for (int i = 0; i < edgeCount; i++)
            {
                int citizen = world.ShiftEdgeScratch[i];
                Ticks due = world.Citizens.ShiftEdgeAt[citizen];
                world.Citizens.ShiftEdgeAt[citizen] = default;

                if (!world.Citizens.Rows.IsLive(citizen)) { continue; }

                if (due > nextTick)
                {
                    world.Citizens.ShiftEdgeAt[citizen] = due;
                    world.ShiftEdgeWheel.ArmByDay(
                        citizen, nextTick, due, world.Citizens.ShiftEdgeNext.Span);
                    continue;
                }

                SyncCitizenLabour(world, citizen, nextTick, tick);
            }
        }
#if PAYROLL_ATTRIBUTION
        observe?.Invoke(PayrollStage.End);
#endif
    }

    /// <summary>Reacts to a Citizen entering or leaving <see cref="CitizenActivity.AtWork"/>.</summary>
    internal static void OnCitizenActivityChanged(
        World world, int citizen, CitizenActivity previous, CitizenActivity current)
    {
        if (previous == current) { return; }

        Ticks horizon = world.CurrentAccrualHorizon;
        if (previous != CitizenActivity.AtWork && current == CitizenActivity.AtWork)
        {
            StartCitizenWage(world, citizen, horizon);
            SyncCitizenLabour(world, citizen, horizon, world.Tick);
        }
        else if (previous == CitizenActivity.AtWork && current != CitizenActivity.AtWork)
        {
            StopCitizenWage(world, citizen, horizon);
            SyncCitizenLabour(world, citizen, horizon, world.Tick);
        }
    }

    /// <summary>Reacts to a Citizen crossing the <see cref="CivicEngine.TooIllToWork"/> threshold.</summary>
    internal static void OnCitizenIllnessThreshold(World world, int citizen, bool nowTooIll)
    {
        Ticks horizon = world.CurrentAccrualHorizon;
        if (nowTooIll)
        {
            StopCitizenWage(world, citizen, horizon);
            SyncCitizenLabour(world, citizen, horizon, world.Tick);
        }
        else if ((CitizenActivity)world.Citizens.Activity[citizen] == CitizenActivity.AtWork)
        {
            StartCitizenWage(world, citizen, horizon);
            SyncCitizenLabour(world, citizen, horizon, world.Tick);
        }
    }

    /// <summary>
    /// Flushes wages and employer labour for <paramref name="citizen"/> BEFORE their
    /// <see cref="CitizenTable.Experience"/> or <see cref="CitizenTable.SkillTier"/> mutates.
    /// </summary>
    internal static void BeforeSkillOrExperienceChange(World world, int citizen)
    {
        Ticks horizon = world.CurrentAccrualHorizon;
        if (world.Citizens.ShiftAccruedAt[citizen].Raw != 0)
        {
            FlushCitizenWage(world, citizen, horizon);
        }

        if (world.Citizens.LabourCountedRate[citizen] != 0
            && world.Businesses.Rows.TryResolve(world.Citizens.Workplace[citizen], out int job))
        {
            FlushBusinessLabour(world, job, horizon, world.Tick);
        }
    }

    /// <summary>
    /// Updates employer <see cref="BusinessTable.OnDutyLabourRate"/> AFTER
    /// <see cref="CitizenTable.Experience"/> or <see cref="CitizenTable.SkillTier"/> mutated.
    /// </summary>
    internal static void AfterSkillOrExperienceChange(World world, int citizen)
    {
        long oldRate = world.Citizens.LabourCountedRate[citizen];
        if (oldRate == 0) { return; }

        if (!world.Businesses.Rows.TryResolve(world.Citizens.Workplace[citizen], out int job))
        {
            world.Citizens.LabourCountedRate[citizen] = 0;
            return;
        }

        long newRate = LabourGraded(world, citizen);
        if (newRate == oldRate) { return; }

        long businessRate = world.Businesses.OnDutyLabourRate[job] + (newRate - oldRate);
        if (businessRate < 0) { businessRate = 0; }
        world.Businesses.OnDutyLabourRate[job] = businessRate;
        world.Citizens.LabourCountedRate[citizen] = newRate;

        Ticks horizon = world.CurrentAccrualHorizon;
        if (businessRate == 0)
        {
            world.Businesses.LabourAccruedAt[job] = default;
        }
        else if (world.Businesses.LabourAccruedAt[job].Raw == 0)
        {
            world.Businesses.LabourAccruedAt[job] = new Ticks(horizon.Raw + 1);
        }

        SyncLabourWake(world, job, horizon);
    }

    /// <summary>
    /// Detaches <paramref name="citizen"/> from their current employer's labour rate and wage
    /// accrual BEFORE their Workplace handle is cleared or their row is freed.
    /// </summary>
    internal static void DetachCitizen(World world, int citizen, bool flushWages)
    {
        Ticks horizon = world.CurrentAccrualHorizon;
        if (flushWages)
        {
            StopCitizenWage(world, citizen, horizon);
        }
        else
        {
            world.Citizens.ShiftAccruedAt[citizen] = default;
        }

        DisarmShiftEdge(world, citizen, horizon);

        long oldRate = world.Citizens.LabourCountedRate[citizen];
        if (oldRate == 0) { return; }

        world.Citizens.LabourCountedRate[citizen] = 0;
        if (!world.Businesses.Rows.TryResolve(world.Citizens.Workplace[citizen], out int job))
        {
            return;
        }

        FlushBusinessLabour(world, job, horizon, world.Tick);
        long newRate = world.Businesses.OnDutyLabourRate[job] - oldRate;
        if (newRate < 0) { newRate = 0; }
        world.Businesses.OnDutyLabourRate[job] = newRate;

        if (newRate == 0)
        {
            world.Businesses.LabourAccruedAt[job] = default;
        }

        SyncLabourWake(world, job, horizon);
    }

    /// <summary>Starts wage and labour tracking after a Citizen's Workplace was set while already <c>AtWork</c>.</summary>
    internal static void OnCitizenEmployed(World world, int citizen)
    {
        if ((CitizenActivity)world.Citizens.Activity[citizen] != CitizenActivity.AtWork)
        {
            world.Citizens.ShiftAccruedAt[citizen] = default;
            return;
        }

        Ticks horizon = world.CurrentAccrualHorizon;
        StartCitizenWage(world, citizen, horizon);
        SyncCitizenLabour(world, citizen, horizon, world.Tick);
    }

    /// <summary>
    /// Clears a Business's labour accrual state and detaches all its workers' labour tracking
    /// BEFORE its labour Bin is freed or its premises are removed.
    /// </summary>
    internal static void ClearBusinessLabour(World world, int business, bool flushWorkersWages)
    {
        Ticks horizon = world.CurrentAccrualHorizon;
        DisarmLabourWake(world, business, horizon);

        foreach (int worker in world.Workers.Walk(business))
        {
            if (flushWorkersWages)
            {
                StopCitizenWage(world, worker, horizon);
            }

            DisarmShiftEdge(world, worker, horizon);
            world.Citizens.LabourCountedRate[worker] = 0;
        }

        world.Businesses.OnDutyLabourRate[business] = 0;
        world.Businesses.LabourAccruedAt[business] = default;
        world.Businesses.LabourRemainder[business] = 0;
    }

    /// <summary>Re-syncs labour tracking for any workers already <c>AtWork</c> when a Business gains premises.</summary>
    internal static void OnBusinessPremised(World world, int business)
    {
        if (world.Rules.Jobs.LabourPerDay <= 0 || world.LabourBinOf(business).IsNone) { return; }

        Ticks horizon = world.CurrentAccrualHorizon;
        foreach (int worker in world.Workers.Walk(business))
        {
            if ((CitizenActivity)world.Citizens.Activity[worker] == CitizenActivity.AtWork)
            {
                SyncCitizenLabour(world, worker, horizon, world.Tick);
            }
        }
    }

    /// <summary>Flushes all open Citizen wages and Business labour under the current Ruleset prior to <see cref="World.Adopt"/>.</summary>
    internal static void FlushBeforeAdopt(World world, Ticks now)
    {
        if (ShiftSchedule.Runs(world))
        {
            for (int c = 0; c < world.Citizens.Rows.SlotCount; c++)
            {
                if (world.Citizens.Rows.IsLive(c) && world.Citizens.ShiftAccruedAt[c].Raw != 0)
                {
                    FlushCitizenWage(world, c, now);
                }
            }
        }

        if (world.Rules.Jobs.LabourPerDay > 0)
        {
            for (int b = 0; b < world.Businesses.Rows.SlotCount; b++)
            {
                if (world.Businesses.Rows.IsLive(b) && world.Businesses.OnDutyLabourRate[b] > 0)
                {
                    FlushBusinessLabour(world, b, now, now);
                }
            }
        }
    }

    /// <summary>Re-initialises saved <c>ShiftAccruedAt</c>/<c>LabourAccruedAt</c> and derived wheels after <see cref="World.Adopt"/>.</summary>
    internal static void ResetAfterAdopt(World world, Ticks now)
    {
        bool runs = ShiftSchedule.Runs(world);
        for (int c = 0; c < world.Citizens.Rows.SlotCount; c++)
        {
            if (!world.Citizens.Rows.IsLive(c)) { continue; }

            if (runs
                && (CitizenActivity)world.Citizens.Activity[c] == CitizenActivity.AtWork
                && !CivicEngine.TooIllToWork(world, c)
                && world.Businesses.Rows.TryResolve(world.Citizens.Workplace[c], out int job)
                && world.Rules.DeclaresBusiness(world.Businesses.Kind[job]))
            {
                world.Citizens.ShiftAccruedAt[c] = new Ticks(now.Raw + 1);
            }
            else
            {
                world.Citizens.ShiftAccruedAt[c] = default;
            }
        }

        RebuildLabourDerived(world, now, updateAccruedAt: true);
    }

    /// <summary>Rebuilds all derived labour columns and wheels strictly from saved state at <paramref name="now"/>.</summary>
    internal static void RebuildLabourDerived(World world, Ticks now, bool updateAccruedAt = false)
    {
        world.Citizens.LabourCountedRate.Span.Clear();
        world.Citizens.ShiftEdgeAt.Span.Clear();
        world.ShiftEdgeWheel.Fine.Clear(world.Citizens.ShiftEdgeNext);
        world.ShiftEdgeWheel.Coarse.ClearHeaders();

        world.Businesses.OnDutyLabourRate.Span.Clear();
        world.Businesses.LabourWakeAt.Span.Clear();
        world.LabourWakeWheel.Fine.Clear(world.Businesses.LabourWakeNext);
        world.LabourWakeWheel.Coarse.ClearHeaders();

        if (world.Rules.Jobs.LabourPerDay <= 0)
        {
            if (updateAccruedAt)
            {
                world.Businesses.LabourAccruedAt.Span.Clear();
            }

            return;
        }

        for (int c = 0; c < world.Citizens.Rows.SlotCount; c++)
        {
            if (!world.Citizens.Rows.IsLive(c)
                || (CitizenActivity)world.Citizens.Activity[c] != CitizenActivity.AtWork
                || CivicEngine.TooIllToWork(world, c)
                || !world.Businesses.Rows.TryResolve(world.Citizens.Workplace[c], out int job)
                || !world.Rules.DeclaresBusiness(world.Businesses.Kind[job])
                || world.LabourBinOf(job).IsNone)
            {
                continue;
            }

            if (ShiftSchedule.OnDuty(world, c, now))
            {
                long rate = LabourGraded(world, c);
                world.Citizens.LabourCountedRate[c] = rate;
                world.Businesses.OnDutyLabourRate[job] += rate;
            }

            if (ShiftSchedule.TryNextShiftFlip(world, c, now, out Ticks nextFlip))
            {
                world.Citizens.ShiftEdgeAt[c] = nextFlip;
                world.ShiftEdgeWheel.ArmByDay(c, now, nextFlip, world.Citizens.ShiftEdgeNext.Span);
            }
        }

        for (int b = 0; b < world.Businesses.Rows.SlotCount; b++)
        {
            if (!world.Businesses.Rows.IsLive(b)) { continue; }

            long rate = world.Businesses.OnDutyLabourRate[b];
            if (updateAccruedAt)
            {
                world.Businesses.LabourAccruedAt[b] = rate > 0 ? new Ticks(now.Raw + 1) : default;
            }

            if (rate > 0)
            {
                SyncLabourWake(world, b, now);
            }
        }
    }

    /// <summary>Synchronises one Citizen's labour contribution and shift-edge wheel entry at <paramref name="horizon"/>.</summary>
    internal static void SyncCitizenLabour(World world, int citizen, Ticks horizon, Ticks depositTick)
    {
        DisarmShiftEdge(world, citizen, horizon);

        int job = Rows.NoSlot;
        bool hasJob = world.Businesses.Rows.TryResolve(world.Citizens.Workplace[citizen], out job)
            && world.Rules.DeclaresBusiness(world.Businesses.Kind[job]);

        bool eligible = world.Rules.Jobs.LabourPerDay > 0
            && world.Citizens.Rows.IsLive(citizen)
            && (CitizenActivity)world.Citizens.Activity[citizen] == CitizenActivity.AtWork
            && !CivicEngine.TooIllToWork(world, citizen)
            && hasJob
            && !world.LabourBinOf(job).IsNone;

        long oldRate = world.Citizens.LabourCountedRate[citizen];
        long newRate = eligible && ShiftSchedule.OnDuty(world, citizen, horizon)
            ? LabourGraded(world, citizen)
            : 0;

        if (oldRate != newRate)
        {
            if (hasJob)
            {
                FlushBusinessLabour(world, job, horizon, depositTick);
                long businessRate = world.Businesses.OnDutyLabourRate[job] + (newRate - oldRate);
                if (businessRate < 0) { businessRate = 0; }
                world.Businesses.OnDutyLabourRate[job] = businessRate;
                world.Citizens.LabourCountedRate[citizen] = newRate;

                if (businessRate > 0)
                {
                    if (world.Businesses.LabourAccruedAt[job].Raw == 0)
                    {
                        world.Businesses.LabourAccruedAt[job] = new Ticks(horizon.Raw + 1);
                    }
                }
                else
                {
                    world.Businesses.LabourAccruedAt[job] = default;
                }

                SyncLabourWake(world, job, horizon);
            }
            else
            {
                world.Citizens.LabourCountedRate[citizen] = 0;
            }
        }

        if (eligible && ShiftSchedule.TryNextShiftFlip(world, citizen, horizon, out Ticks nextFlip))
        {
            world.Citizens.ShiftEdgeAt[citizen] = nextFlip;
            world.ShiftEdgeWheel.ArmByDay(citizen, horizon, nextFlip, world.Citizens.ShiftEdgeNext.Span);
        }
    }

    /// <summary>Recomputes and arms/disarms <paramref name="business"/> on <see cref="World.LabourWakeWheel"/>.</summary>
    internal static void SyncLabourWake(World world, int business, Ticks minTick)
    {
        DisarmLabourWake(world, business, minTick);

        long rate = world.Businesses.OnDutyLabourRate[business];
        Ticks stamped = world.Businesses.LabourAccruedAt[business];
        if (rate <= 0 || stamped.Raw == 0) { return; }

        Handle<Bin> binHandle = world.LabourBinOf(business);
        if (binHandle.IsNone) { return; }

        int bin = world.Bins.Rows.Resolve(binHandle);
        if (world.Bins.SupplyHead[bin] == 0) { return; }

        long level = world.Bins.LevelAt(bin);
        long minNeed = long.MaxValue;
        foreach (int waiter in world.SupplyWaiters.Walk(bin))
        {
            long req = BinTerms.Requirement(world, waiter, bin, Blocking.Supply);
            long deficit = req - level;
            if (deficit < 1) { deficit = 1; }
            if (deficit < minNeed) { minNeed = deficit; }
        }

        if (minNeed == long.MaxValue || minNeed > IntegerMath.FloorDiv(long.MaxValue, Ticks.PerDay)) { return; }

        long from = (long)(stamped.Raw - 1);
        long rem = world.Businesses.LabourRemainder[business];
        long neededScaled = minNeed * Ticks.PerDay - rem;
        long dt = neededScaled <= 0 ? 1 : IntegerMath.CeilDiv(neededScaled, rate);
        long wakeRaw = from + dt;
        long minWake = (long)minTick.Raw + 1;
        if (wakeRaw < minWake) { wakeRaw = minWake; }

        var wakeAt = new Ticks((ulong)wakeRaw);
        world.Businesses.LabourWakeAt[business] = wakeAt;
        world.LabourWakeWheel.ArmByDay(business, minTick, wakeAt, world.Businesses.LabourWakeNext.Span);
    }

    private static void StartCitizenWage(World world, int citizen, Ticks at)
    {
        if (ShiftSchedule.Runs(world)
            && world.Citizens.Rows.IsLive(citizen)
            && !CivicEngine.TooIllToWork(world, citizen)
            && world.Businesses.Rows.TryResolve(world.Citizens.Workplace[citizen], out int job)
            && world.Rules.DeclaresBusiness(world.Businesses.Kind[job]))
        {
            world.Citizens.ShiftAccruedAt[citizen] = new Ticks(at.Raw + 1);
        }
        else
        {
            world.Citizens.ShiftAccruedAt[citizen] = default;
        }
    }

    private static void StopCitizenWage(World world, int citizen, Ticks upToExclusive)
    {
        FlushCitizenWage(world, citizen, upToExclusive);
        world.Citizens.ShiftAccruedAt[citizen] = default;
    }

    private static void AccrueWageTicks(World world, int citizen, int job, long ticks)
    {
        BusinessKindDefinition trade = world.Rules.BusinessKind(world.Businesses.Kind[job]);
        long length = (long)world.Rules.Jobs.ShiftLengthOf(world.Key, world.Citizens.Rows.IdAt(citizen)).Raw;
        if (length <= 0 || ticks <= 0) { return; }

        long rate = Graded(world, citizen, trade.WagePerDay);
        if (rate <= 0) { return; }

        long fullShifts = IntegerMath.FloorDiv(ticks, length);
        long remTicks = ticks - fullShifts * length;
        long scaled = world.Citizens.WageRemainder[citizen] + remTicks * rate;
        long remWhole = IntegerMath.FloorDiv(scaled, length);
        world.Citizens.WageRemainder[citizen] = scaled - remWhole * length;

        long cap = rate * trade.PayPeriodDays;
        if (fullShifts >= trade.PayPeriodDays)
        {
            world.Citizens.EarnedWage[citizen] = cap;
            return;
        }

        long earned = world.Citizens.EarnedWage[citizen] + fullShifts * rate + remWhole;
        world.Citizens.EarnedWage[citizen] = earned > cap ? cap : earned;
    }

    private static void DisarmShiftEdge(World world, int citizen, Ticks now)
    {
        Ticks due = world.Citizens.ShiftEdgeAt[citizen];
        if (due.Raw == 0) { return; }

        world.Citizens.ShiftEdgeAt[citizen] = default;
        Span<int> next = world.Citizens.ShiftEdgeNext.Span;
        if (!world.ShiftEdgeWheel.DisarmByDay(citizen, now, due, next))
        {
            world.ShiftEdgeWheel.Disarm(citizen, due, next);
        }
    }

    private static void DisarmLabourWake(World world, int business, Ticks now)
    {
        Ticks due = world.Businesses.LabourWakeAt[business];
        if (due.Raw == 0) { return; }

        world.Businesses.LabourWakeAt[business] = default;
        Span<int> next = world.Businesses.LabourWakeNext.Span;
        if (!world.LabourWakeWheel.DisarmByDay(business, now, due, next))
        {
            world.LabourWakeWheel.Disarm(business, due, next);
        }
    }
}

/// <summary>Optional payroll attribution stages when compiled with <c>PAYROLL_ATTRIBUTION</c>.</summary>
public enum PayrollStage : byte { Begin, ScheduleBegin, ScheduleEnd, WageBegin, WageEnd, End }
