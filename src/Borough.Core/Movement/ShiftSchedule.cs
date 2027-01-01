using System.Numerics;
using Borough.Core.Arithmetic;
using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Rules;

namespace Borough.Core.Movement;

/// <summary>
/// Shift-window and weekly calendar queries for Citizen work schedules.
/// </summary>
public static class ShiftSchedule
{
    /// <summary>Whether the Ruleset in force runs a weekly/attendance work schedule.</summary>
    public static bool Runs(World world)
    {
        if (world.Rules.Shopping.Runs || world.Rules.Care.Runs) { return true; }
        for (int kind = 1; kind <= world.Rules.BusinessKindCount; kind++)
        {
            if (world.Rules.BusinessKind((byte)kind).WorkDays != 0) { return true; }
        }
        return false;
    }

    /// <summary>Whether <paramref name="citizen"/> is inside one of their scheduled shifts at <paramref name="tick"/>.</summary>
    public static bool OnDuty(World world, int citizen, Ticks tick)
    {
        if (!world.Businesses.Rows.TryResolve(world.Citizens.Workplace[citizen], out int job)
            || !world.Rules.DeclaresBusiness(world.Businesses.Kind[job])) { return false; }
        BusinessKindDefinition trade = world.Rules.BusinessKind(world.Businesses.Kind[job]);
        int start = CommuteRoster.ShiftStartOf(world.Key, world.Businesses.Rows.IdAt(job), trade);
        int phase = (int)(tick.Raw % Ticks.PerDay);
        int elapsed = phase - start;
        if (elapsed < 0) { elapsed += Ticks.PerDay; }
        int weekday = WeeklyHours.DayOf((long)tick.Raw - elapsed);
        int days = trade.WorkDays == 0 ? 127 : trade.WorkDays;
        return (days & IntegerMath.ShiftLeft(1, weekday)) != 0
            && (ulong)elapsed < world.Rules.Jobs.ShiftLengthOf(world.Key, world.Citizens.Rows.IdAt(citizen)).Raw;
    }

    /// <summary>Whether <paramref name="tick"/> lies within <paramref name="citizen"/>'s daily outbound-to-homeward commute window.</summary>
    public static bool AwayTime(World world, int citizen, Ticks tick)
    {
        if (!CommuteRoster.TryPhasesOf(world.Citizens, world.Buildings, world.Businesses, world.Rules,
            world.Key, citizen, out int departure, out int home)) { return false; }
        int phase = (int)(tick.Raw % Ticks.PerDay);
        return departure <= home ? phase >= departure && phase < home : phase >= departure || phase < home;
    }

    /// <summary>Whether <paramref name="citizen"/>'s next shift starting at or after <paramref name="tick"/> falls on a working weekday.</summary>
    public static bool DepartsToday(World world, int citizen, Ticks tick)
    {
        if (!world.Businesses.Rows.TryResolve(world.Citizens.Workplace[citizen], out int job)
            || !world.Rules.DeclaresBusiness(world.Businesses.Kind[job])) { return false; }
        BusinessKindDefinition trade = world.Rules.BusinessKind(world.Businesses.Kind[job]);
        long day = IntegerMath.FloorDiv((long)tick.Raw, Ticks.PerDay);
        int start = CommuteRoster.ShiftStartOf(world.Key, world.Businesses.Rows.IdAt(job), trade);
        if ((int)(tick.Raw % Ticks.PerDay) > start) { day++; }
        int days = trade.WorkDays == 0 ? 127 : trade.WorkDays;
        return (days & IntegerMath.ShiftLeft(1, WeeklyHours.DayOf(day * Ticks.PerDay + start))) != 0;
    }

    /// <summary>
    /// Exact count of Ticks in the half-open interval [<paramref name="from"/>, <paramref name="to"/>)
    /// for which <see cref="OnDuty"/> is true for <paramref name="citizen"/>, in O(1).
    /// </summary>
    public static long CountOnDutyTicks(World world, int citizen, Ticks from, Ticks to)
    {
        if (to.Raw <= from.Raw
            || !world.Businesses.Rows.TryResolve(world.Citizens.Workplace[citizen], out int job)
            || !world.Rules.DeclaresBusiness(world.Businesses.Kind[job]))
        {
            return 0;
        }

        BusinessKindDefinition trade = world.Rules.BusinessKind(world.Businesses.Kind[job]);
        long length = (long)world.Rules.Jobs.ShiftLengthOf(world.Key, world.Citizens.Rows.IdAt(citizen)).Raw;
        if (length <= 0) { return 0; }

        int start = CommuteRoster.ShiftStartOf(world.Key, world.Businesses.Rows.IdAt(job), trade);
        int days = (trade.WorkDays == 0 ? 127 : trade.WorkDays) & 127;
        return CountShiftTicks(start, length, days, (long)from.Raw, (long)to.Raw);
    }

    /// <summary>
    /// Finds the earliest Tick strictly after <paramref name="fromTick"/> at which
    /// <see cref="OnDuty"/> flips value for <paramref name="citizen"/>. Returns <c>false</c> when
    /// <see cref="OnDuty"/> never changes (no workplace, zero-length shift, or 24/7 schedule).
    /// </summary>
    public static bool TryNextShiftFlip(World world, int citizen, Ticks fromTick, out Ticks nextFlip)
    {
        nextFlip = default;
        if (!world.Businesses.Rows.TryResolve(world.Citizens.Workplace[citizen], out int job)
            || !world.Rules.DeclaresBusiness(world.Businesses.Kind[job]))
        {
            return false;
        }

        BusinessKindDefinition trade = world.Rules.BusinessKind(world.Businesses.Kind[job]);
        long length = (long)world.Rules.Jobs.ShiftLengthOf(world.Key, world.Citizens.Rows.IdAt(citizen)).Raw;
        int days = (trade.WorkDays == 0 ? 127 : trade.WorkDays) & 127;
        if (length <= 0 || days == 0) { return false; }

        long effLength = length > Ticks.PerDay ? Ticks.PerDay : length;
        if (effLength >= Ticks.PerDay && days == 127) { return false; }

        int start = CommuteRoster.ShiftStartOf(world.Key, world.Businesses.Rows.IdAt(job), trade);
        long now = (long)fromTick.Raw;
        long d0 = IntegerMath.FloorDiv(now - start, Ticks.PerDay);
        long s0 = d0 * Ticks.PerDay + start;
        long elapsed = now - s0;
        bool onDutyNow = IsWorkDay(days, s0) && elapsed < effLength;

        if (onDutyNow)
        {
            if (effLength < Ticks.PerDay)
            {
                nextFlip = new Ticks((ulong)(s0 + effLength));
                return true;
            }

            long d = d0;
            for (int step = 0; step < 7; step++)
            {
                long nextStart = (d + 1) * Ticks.PerDay + start;
                if (!IsWorkDay(days, nextStart))
                {
                    nextFlip = new Ticks((ulong)nextStart);
                    return true;
                }
                d++;
            }

            return false;
        }

        for (int offset = 1; offset <= 7; offset++)
        {
            long s = (d0 + offset) * Ticks.PerDay + start;
            if (IsWorkDay(days, s))
            {
                nextFlip = new Ticks((ulong)s);
                return true;
            }
        }

        return false;
    }

    internal static long CountShiftTicks(int start, long length, int daysMask, long from, long to)
    {
        int days = daysMask & 127;
        if (to <= from || length <= 0 || days == 0) { return 0; }

        long effLength = length > Ticks.PerDay ? Ticks.PerDay : length;
        const long WeekTicks = 7L * Ticks.PerDay;
        long span = to - from;
        long fullWeeks = IntegerMath.FloorDiv(span, WeekTicks);
        long count = fullWeeks * BitOperations.PopCount((uint)days) * effLength;
        from += fullWeeks * WeekTicks;

        if (from >= to) { return count; }

        long dMin = IntegerMath.FloorDiv(from - start, Ticks.PerDay);
        long dMax = IntegerMath.FloorDiv(to - 1 - start, Ticks.PerDay);

        for (long d = dMin; d <= dMax; d++)
        {
            long s = d * Ticks.PerDay + start;
            if (!IsWorkDay(days, s)) { continue; }
            long lo = s > from ? s : from;
            long hi = s + effLength < to ? s + effLength : to;
            if (hi > lo) { count += hi - lo; }
        }

        return count;
    }

    private static bool IsWorkDay(int daysMask, long shiftStartTick) =>
        (daysMask & IntegerMath.ShiftLeft(1, WeeklyHours.DayOf(shiftStartTick))) != 0;
}
