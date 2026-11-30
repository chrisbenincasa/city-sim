using Borough.Core.Arithmetic;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Rules;
using Borough.Core.Tables;

namespace Borough.Core.Movement;

/// <summary>
/// Which Citizens leave home on which Tick of the Day, and which leave work. The commute's two
/// daily occasions.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two partitions of the population, and the argument for a partition rather than a schedule
/// survives <c>adr/0101</c> — but it survives for a different reason than the one it was written
/// with, and the difference is the whole of this rewrite.</b> 5b-bis task 5 argued it from a
/// <em>constant</em>: a commute recurs every Day, <see cref="EventWheel.Size"/> is exactly a Day, so a
/// Citizen armed on the Wheel never leaves its bucket and a bucketing on a constant is derivable.
/// That argument turned on the phase being a draw on the Citizen's id, and the phase is not that any
/// more. What holds now is the weaker and sufficient claim: <b>both phases are pure functions of
/// saved state</b> — the Workplace's own id and kind, the Citizen's id, and
/// <see cref="CitizenTable.PlannedCommute"/> — so a rebuild reproduces them exactly and neither is
/// stored.
/// </para>
/// <para>
/// ⚠ <b>The old remark would have stayed true-looking and stopped being load-bearing</b>, which is
/// the failure this corpus keeps meeting: a justification that still reads well after the thing it
/// justified has moved. The Wheel is still not wanted, and it is now <em>closer</em> to being wanted
/// than it was — a Citizen who changed jobs changes both phases, so the buckets are no longer fixed
/// for life. They are still not <em>scheduled</em>, because nothing has to fire to move them; the
/// membership follows the Workplace handle, and re-deriving on a job change is one remove and one add.
/// </para>
/// <para>
/// <b>Two link columns, not one roster read twice.</b> A Citizen is in both partitions at once — out
/// at the Shift start less their planned commute, back at the Shift start plus their Shift length —
/// and one <c>next</c> cannot thread a row into two lists. See
/// <see cref="CitizenTable.CommuteReturnNext"/>.
/// </para>
/// <para>
/// <b>256 KB, flat, and not sized from the population.</b> Four <c>int</c> arrays over a Day of
/// Ticks, plus the two link columns on the Citizen.
/// </para>
/// <para>
/// <b>The phase is not read off the slot, and the reason is unchanged and still binding.</b>
/// <c>SyntheticCity</c> assigns Citizen <c>i</c> to Household <c>i mod H</c> and Household <c>j</c> to
/// Building <c>j mod B</c>, so slot order is a fixed stride through the Building table and anything
/// derived from it sends whole streets to work together for a reason with no cause in the city
/// (<c>02 §8</c> rule 5). The draws below key on <b>monotonic ids</b> throughout.
/// </para>
/// </remarks>
public sealed class CommuteRoster
{
    /// <summary>Slot plus one, so a zeroed array reads as <em>empty</em> rather than as slot 0.</summary>
    private readonly int[] _outHead = new int[Ticks.PerDay];

    private readonly int[] _outTail = new int[Ticks.PerDay];

    private readonly int[] _homeHead = new int[Ticks.PerDay];

    private readonly int[] _homeTail = new int[Ticks.PerDay];

    // Buckets are appended to and sorted into slot order when next walked.
    private readonly bool[] _outUnsorted = new bool[Ticks.PerDay];

    private readonly bool[] _homeUnsorted = new bool[Ticks.PerDay];

    private readonly int[] _dirtyOut = new int[Ticks.PerDay];

    private int _dirtyOutCount;

    private readonly int[] _dirtyHome = new int[Ticks.PerDay];

    private int _dirtyHomeCount;

    private int[] _scratch = new int[64];

    /// <summary>The outbound list. Composed at the call site, never stored.</summary>
    private IndexList Outbound(CitizenTable citizens) =>
        new(_outHead.AsSpan(), _outTail.AsSpan(), citizens.CommuteNext);

    /// <summary>The homeward list.</summary>
    private IndexList Homeward(CitizenTable citizens) =>
        new(_homeHead.AsSpan(), _homeTail.AsSpan(), citizens.CommuteReturnNext);

    /// <summary>
    /// The Tick of the Day the jobs in <paramref name="employerId"/> start at.
    /// </summary>
    /// <remarks>
    /// A stable triangular draw on the Business id, at Tick resolution inside its trade's
    /// clock-hour band. The band may cross the simulation's 05:00 Day boundary.
    /// </remarks>
    /// <param name="key">The world seed, as the draw's first coordinate.</param>
    /// <param name="employerId">The employing Business's monotonic, never-reused id.</param>
    /// <param name="kind">The trade, as the Ruleset in force declares it.</param>
    public static int ShiftStartOf(WorldKey key, ulong employerId, BusinessKindDefinition kind)
    {
        if (kind.ShiftStartLatestHour < kind.ShiftStartEarliestHour)
        {
            return 0;
        }

        int start = Ticks.AtClock(kind.ShiftStartEarliestHour);
        int end = Ticks.AtClock(kind.ShiftStartLatestHour);
        int width = (end - start + Ticks.PerDay) % Ticks.PerDay;
        int span = width + 1;

        ulong first = Randomness.Draw(
            key, Randomness.Mix(employerId), Ticks.Zero, PurposeTag.ShiftStart);
        ulong second = Randomness.Draw(
            key, Randomness.Mix(employerId ^ 0x9E37_79B9_7F4A_7C15UL), Ticks.Zero,
            PurposeTag.ShiftStart);

        int offsets = (int)(first % (ulong)(uint)span) + (int)(second % (ulong)(uint)span);
        return (start + IntegerMath.RoundDiv(offsets, 2)) % Ticks.PerDay;
    }

    /// <summary>
    /// The two Ticks of the Day <paramref name="citizen"/> travels on, if they hold a job at all.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b><c>outbound = start − what the journey cost when the job was taken</c></b>, which is the one
    /// line of this decision that produces a broad peak rather than a spike: somebody who lives
    /// further out leaves earlier, for ever, and nobody authored a spread. <b><c>homeward = start +
    /// their own Shift length</c></b>, which is why the evening is flatter — a Workplace's staff
    /// arrive together and leave apart.
    /// </para>
    /// <para>
    /// <b>Both wrap, and the outbound one is why.</b> A job starting at 00:30 with a forty-minute
    /// commute is left for at 23:50 the previous Day, which is an ordinary night shift and not an
    /// error — so the arithmetic is a floor-mod over the Day rather than a clamp at zero, which would
    /// have quietly piled every such Citizen onto Tick 0.
    /// </para>
    /// <para>
    /// <b>False for a Citizen with no job, a Workplace that no longer resolves, or a kind the Ruleset
    /// has stopped declaring.</b> The third is dereliction: <c>World.TryDeclaredJobs</c> keeps the
    /// workers of an undeclared kind rather than sacking them, and this keeps them out of the roster,
    /// which is the same choice — they hold a job whose hours the Ruleset no longer states.
    /// </para>
    /// </remarks>
    public static bool TryPhasesOf(
        CitizenTable citizens,
        BuildingTable buildings,
        BusinessTable businesses,
        Ruleset rules,
        WorldKey key,
        int citizen,
        out int outbound,
        out int homeward)
    {
        ArgumentNullException.ThrowIfNull(citizens);
        ArgumentNullException.ThrowIfNull(buildings);
        ArgumentNullException.ThrowIfNull(rules);

        outbound = 0;
        homeward = 0;

        if (!rules.Jobs.Runs
            || !businesses.Rows.TryResolve(citizens.Workplace[citizen], out int workplace))
        {
            return false;
        }

        // ⚠ THE SECOND HOP, and it is where an unpremised employer stops. A Business carries its own
        // jobs and shift hours now, but a COMMUTE needs somewhere to go -- so a Citizen employed by a
        // Business with no premises is employed, counted, and rosters no Trip. adr/0146 makes that a
        // real case rather than a corner: a founder is their own Business's first worker, and a
        // founded Business is unpremised until placement tenants it (adr/0147). The reverse
        // transition is new -- a workplace that GAINS a location -- and World.Premise re-rosters.
        if (!buildings.Rows.TryResolve(businesses.Building[workplace], out int premises))
        {
            return false;
        }

        byte kind = businesses.Kind[workplace];

        if (!rules.DeclaresBusiness(kind))
        {
            return false;
        }

        BusinessKindDefinition definition = rules.BusinessKind(kind);

        // ⚠ THE WORLD'S RATE AND NO LONGER THE TRADE'S COUNT. `jobs` was a number on the [[business]];
        // employment now divides the premises' floor area, so *nobody is employed anywhere* is a
        // property of the Ruleset rather than of one trade -- which is what a Ruleset stating no
        // [capacity] floor_tiles_per_job means. The per-Building ceiling is World.HasJob's, and this
        // is the cheap guard in front of it.
        if (rules.Capacity.FloorTilesPerJob <= 0)
        {
            return false;
        }

        ulong id = citizens.Rows.IdAt(citizen);

        // 🔴 HASH-BEARING, and this is the line that moves the whole city. adr/0101 says the Shift
        // start hour belongs to the WORKPLACE, and the Workplace stopped being a Building -- so the
        // draw is keyed on the Business's monotonic id and every Citizen re-rolls. All four golden
        // artefacts re-record. adr/0100: that costs nothing while nobody is carrying a save.
        long start = ShiftStartOf(key, businesses.Rows.IdAt(workplace), definition);
        long planned = (long)citizens.PlannedCommute[citizen].Raw;
        long shift = (long)rules.Jobs.ShiftLengthOf(key, id).Raw;
        long early = (long)rules.Jobs.PunctualityOf(key, id).Raw;

        outbound = WrapIntoDay(start - planned - early);
        homeward = WrapIntoDay(start + shift);
        return true;
    }

    /// <summary>Rebuilds both partitions from saved state and the Ruleset in force.</summary>
    /// <remarks>
    /// <b>Walked in slot order, so every bucket comes out sorted.</b> A maintained bucket is appended
    /// to in hiring order and sorted when <see cref="Departing"/> or <see cref="Returning"/> next walks
    /// it, so both rosters walk the same Citizens in the same order.
    /// </remarks>
    public void Rebuild(
        CitizenTable citizens,
        BuildingTable buildings,
        BusinessTable businesses,
        Ruleset rules,
        WorldKey key)
    {
        ArgumentNullException.ThrowIfNull(citizens);

        Array.Clear(_outHead);
        Array.Clear(_outTail);
        Array.Clear(_homeHead);
        Array.Clear(_homeTail);
        Array.Clear(_outUnsorted);
        Array.Clear(_homeUnsorted);
        _dirtyOutCount = 0;
        _dirtyHomeCount = 0;
        citizens.CommuteNext.Span.Clear();
        citizens.CommuteReturnNext.Span.Clear();
        citizens.CommuteBucket.Span.Clear();

        IndexList outbound = Outbound(citizens);
        IndexList homeward = Homeward(citizens);

        for (int slot = 0; slot < citizens.Rows.SlotCount; slot++)
        {
            if (citizens.Rows.IsLive(slot)
                && TryPhasesOf(
                    citizens, buildings, businesses, rules, key, slot,
                    out int outAt, out int homeAt))
            {
                outbound.Append(outAt, slot);
                homeward.Append(homeAt, slot);
                citizens.CommuteBucket[slot] = Pack(outAt, homeAt);
            }
        }
    }

    /// <summary>Puts a Citizen in both of its buckets.</summary>
    /// <remarks>
    /// <b>Called when a job is taken rather than when a Citizen is born</b>, which is the change
    /// <c>adr/0101</c> makes to this class's contract. A Citizen with no Workplace has no hours, so
    /// the roster holds only the employed — and a roster that held everybody would be a departure
    /// list most of whose entries had nowhere to go.
    /// </remarks>
    public void Add(
        CitizenTable citizens,
        BuildingTable buildings,
        BusinessTable businesses,
        Ruleset rules,
        WorldKey key,
        int citizen)
    {
        ArgumentNullException.ThrowIfNull(citizens);

        if (citizens.CommuteBucket[citizen] != 0)
        {
            throw new InvalidOperationException(
                $"slot {citizen} is already rostered. Rostering it again would link it to itself, and every "
                + "later walk of its bucket would never terminate. Remove it before its job changes.");
        }

        if (TryPhasesOf(citizens, buildings, businesses, rules, key, citizen, out int outAt, out int homeAt))
        {
            Enter(Outbound(citizens), _outTail, _outUnsorted, _dirtyOut, ref _dirtyOutCount, outAt, citizen);
            Enter(Homeward(citizens), _homeTail, _homeUnsorted, _dirtyHome, ref _dirtyHomeCount, homeAt, citizen);
            citizens.CommuteBucket[citizen] = Pack(outAt, homeAt);
        }
    }

    /// <summary>Takes a Citizen out of both buckets, before its row is freed or its job changes.</summary>
    /// <remarks>
    /// <para>
    /// <b>Before the row goes back, because the id is read off it.</b> A Citizen removed after its row
    /// was freed would leave a dangling entry that the next allocation of that slot would find itself
    /// already in — the recycled-slot defect <c>BuildingResidency.Remove</c> carries the same warning
    /// about.
    /// </para>
    /// <para>
    /// ⚠ <b>And before the <em>Workplace handle</em> changes, which is new and is the sharper of the
    /// two.</b> Both phases are computed from the Workplace, so a Citizen whose job is rewritten first
    /// and unrostered second is removed from the buckets its <em>new</em> job names and left for ever
    /// in the ones its old job put it in. The order is remove, rewrite, add — and
    /// <c>EmploymentEngine</c> is the only caller that can get it wrong.
    /// </para>
    /// </remarks>
    public void Remove(CitizenTable citizens, int citizen)
    {
        ArgumentNullException.ThrowIfNull(citizens);

        // ⚠ Read from where the row was PUT, never recomputed from the Workplace. See
        // CitizenTable.CommuteBucket: the handle is severable, so demolition makes a recomputed
        // bucket say `not rostered` and turns this into a silent no-op.
        int packed = citizens.CommuteBucket[citizen];

        if (packed == 0)
        {
            return;
        }

        Outbound(citizens).Remove((packed & 0xFFFF) - 1, citizen);
        Homeward(citizens).Remove(IntegerMath.ShiftRight(packed, 16) - 1, citizen);
        citizens.CommuteBucket[citizen] = 0;
    }

    /// <summary>Two buckets in one <c>int</c>, offset by one so that zero means <em>neither</em>.</summary>
    private static int Pack(int outbound, int homeward) =>
        (outbound + 1) | IntegerMath.ShiftLeft(homeward + 1, 16);

    /// <summary>The Citizens leaving home for work on one Tick of the Day.</summary>
    /// <param name="citizens">The table whose <c>CommuteNext</c> threads the bucket.</param>
    /// <param name="phase">A Tick of the Day, below <see cref="Ticks.PerDay"/>.</param>
    public IndexListWalk Departing(CitizenTable citizens, int phase)
    {
        ArgumentNullException.ThrowIfNull(citizens);

        OrderBucket(citizens.CommuteNext.Span, _outHead, _outTail, _outUnsorted, phase);
        return Outbound(citizens).Walk(phase);
    }

    /// <summary>The Citizens leaving work for home on one Tick of the Day.</summary>
    public IndexListWalk Returning(CitizenTable citizens, int phase)
    {
        ArgumentNullException.ThrowIfNull(citizens);

        OrderBucket(citizens.CommuteReturnNext.Span, _homeHead, _homeTail, _homeUnsorted, phase);
        return Homeward(citizens).Walk(phase);
    }

    private static void Enter(
        IndexList list, int[] tail, bool[] unsorted, int[] dirty, ref int dirtyCount,
        int bucket, int citizen)
    {
        if (tail[bucket] > citizen + 1 && !unsorted[bucket])
        {
            unsorted[bucket] = true;
            dirty[dirtyCount++] = bucket;
        }

        list.Append(bucket, citizen);
    }

    /// <summary>Sorts every bucket appended to out of slot order, in O(dirty).</summary>
    public void Order(CitizenTable citizens)
    {
        ArgumentNullException.ThrowIfNull(citizens);

        Span<int> outbound = citizens.CommuteNext.Span;
        for (int i = 0; i < _dirtyOutCount; i++)
        {
            OrderBucket(outbound, _outHead, _outTail, _outUnsorted, _dirtyOut[i]);
        }

        _dirtyOutCount = 0;

        Span<int> homeward = citizens.CommuteReturnNext.Span;
        for (int i = 0; i < _dirtyHomeCount; i++)
        {
            OrderBucket(homeward, _homeHead, _homeTail, _homeUnsorted, _dirtyHome[i]);
        }

        _dirtyHomeCount = 0;
    }

    private void OrderBucket(Span<int> next, int[] head, int[] tail, bool[] unsorted, int bucket)
    {
        if (!unsorted[bucket]) { return; }
        unsorted[bucket] = false;

        int count = 0;
        for (int encoded = head[bucket]; encoded != 0; encoded = next[encoded - 1])
        {
            if (count == _scratch.Length) { Array.Resize(ref _scratch, checked(_scratch.Length * 2)); }
            _scratch[count++] = encoded - 1;
        }

        Span<int> slots = _scratch.AsSpan(0, count);
        slots.Sort();
        for (int i = 0; i < count; i++) { next[slots[i]] = i + 1 < count ? slots[i + 1] + 1 : 0; }
        head[bucket] = count == 0 ? 0 : slots[0] + 1;
        tail[bucket] = count == 0 ? 0 : slots[count - 1] + 1;
    }

    /// <summary>How many Citizens leave home on one Tick of the Day.</summary>
    public int CountAt(CitizenTable citizens, int phase)
    {
        ArgumentNullException.ThrowIfNull(citizens);

        return Outbound(citizens).Length(phase);
    }

    /// <summary>How many Citizens leave work on one Tick of the Day.</summary>
    public int ReturningCountAt(CitizenTable citizens, int phase)
    {
        ArgumentNullException.ThrowIfNull(citizens);

        return Homeward(citizens).Length(phase);
    }

    /// <summary>
    /// A Tick of the Day, from an offset that may be negative or past midnight.
    /// </summary>
    /// <remarks>
    /// <b>A floor-mod rather than <c>%</c>, because the outbound phase is genuinely negative for an
    /// early shift</b> — C#'s remainder keeps the sign of the numerator, so a Citizen leaving at
    /// 23:50 for a 00:30 start would land on bucket <c>−42</c> and throw. Written through
    /// <see cref="IntegerMath.FloorDiv"/> rather than as a mask, even though a Day is a power of two,
    /// because the mask is correct by a coincidence this file must not depend on.
    /// </remarks>
    private static int WrapIntoDay(long tickOfDay) =>
        (int)(tickOfDay - ((long)Ticks.PerDay * IntegerMath.FloorDiv(tickOfDay, Ticks.PerDay)));
}
