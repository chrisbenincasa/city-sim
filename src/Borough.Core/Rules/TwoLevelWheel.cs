namespace Borough.Core.Rules;

using Borough.Core.Arithmetic;
using Borough.Core.Quantities;
using Borough.Core.Tables;

/// <summary>
/// Bucket storage for a timing wheel tier: either saved (<see cref="SavedWheelBuckets"/>) or
/// derived (<see cref="DerivedWheelBuckets"/>).
/// </summary>
public interface IWheelBuckets
{
    /// <summary>Number of buckets in this tier.</summary>
    int Size { get; }

    /// <summary>True when <paramref name="bucket"/> holds no rows.</summary>
    bool IsEmpty(int bucket);

    /// <summary>Appends <paramref name="slot"/> to <paramref name="bucket"/>.</summary>
    void Append(int bucket, int slot, Span<int> links);

    /// <summary>Removes and returns the first slot in <paramref name="bucket"/>, or <see cref="Rows.NoSlot"/>.</summary>
    int PopFront(int bucket, Span<int> links);

    /// <summary>Unlinks <paramref name="slot"/> from <paramref name="bucket"/> if present.</summary>
    bool Remove(int bucket, int slot, Span<int> links);

    /// <summary>
    /// Drains all slots in <paramref name="bucket"/> into <paramref name="destination"/>, clearing
    /// their <paramref name="links"/> entries. Returns the drained count.
    /// </summary>
    int DrainBucket(int bucket, Span<int> links, ref int[] destination);
}

/// <summary>
/// Wheel bucket storage backed by a saved <see cref="WheelBucketTable"/>. Preserves arrival order.
/// </summary>
public sealed class SavedWheelBuckets : IWheelBuckets
{
    private readonly WheelBucketTable _table;

    /// <param name="table">The saved bucket table.</param>
    public SavedWheelBuckets(WheelBucketTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        _table = table;
    }

    /// <summary>The underlying saved table, for hashing and persistence.</summary>
    public WheelBucketTable Table => _table;

    /// <inheritdoc />
    public int Size => _table.Rows.SlotCount;

    /// <summary>Composes an <see cref="IndexList"/> over this bucket table and a row link column.</summary>
    public IndexList List(Column<int> next) => new(_table.Head, _table.Tail, next);

    /// <inheritdoc />
    public bool IsEmpty(int bucket) => _table.Head[bucket] == 0;

    /// <inheritdoc />
    public void Append(int bucket, int slot, Span<int> links)
    {
        Span<int> head = _table.Head.Span;
        Span<int> tail = _table.Tail.Span;

        links[slot] = 0;

        if (head[bucket] == 0)
        {
            head[bucket] = slot + 1;
        }
        else
        {
            links[tail[bucket] - 1] = slot + 1;
        }

        tail[bucket] = slot + 1;
    }

    /// <inheritdoc />
    public int PopFront(int bucket, Span<int> links)
    {
        Span<int> head = _table.Head.Span;
        Span<int> tail = _table.Tail.Span;

        int encoded = head[bucket];
        if (encoded == 0)
        {
            return Rows.NoSlot;
        }

        int slot = encoded - 1;
        head[bucket] = links[slot];

        if (head[bucket] == 0)
        {
            tail[bucket] = 0;
        }

        links[slot] = 0;
        return slot;
    }

    /// <inheritdoc />
    public bool Remove(int bucket, int slot, Span<int> links)
    {
        Span<int> head = _table.Head.Span;
        Span<int> tail = _table.Tail.Span;

        int encoded = head[bucket];
        int previous = Rows.NoSlot;

        while (encoded != 0)
        {
            int current = encoded - 1;

            if (current == slot)
            {
                if (previous == Rows.NoSlot)
                {
                    head[bucket] = links[slot];
                }
                else
                {
                    links[previous] = links[slot];
                }

                if (tail[bucket] == slot + 1)
                {
                    tail[bucket] = previous == Rows.NoSlot ? 0 : previous + 1;
                }

                links[slot] = 0;
                return true;
            }

            previous = current;
            encoded = links[current];
        }

        return false;
    }

    /// <inheritdoc />
    public int DrainBucket(int bucket, Span<int> links, ref int[] destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        Span<int> head = _table.Head.Span;
        Span<int> tail = _table.Tail.Span;

        int encoded = head[bucket];
        if (encoded == 0)
        {
            return 0;
        }

        head[bucket] = 0;
        tail[bucket] = 0;

        int count = 0;
        while (encoded != 0)
        {
            int slot = encoded - 1;
            encoded = links[slot];
            links[slot] = 0;

            if (count == destination.Length)
            {
                Array.Resize(ref destination, destination.Length == 0 ? 64 : checked(destination.Length * 2));
            }

            destination[count++] = slot;
        }

        return count;
    }
}

/// <summary>
/// Derived wheel bucket storage using flat head/tail arrays and lazy ascending-slot sorting with
/// dirty-bucket tracking so <see cref="Order(Span{int})"/> only visits buckets appended to out of
/// slot order.
/// </summary>
public sealed class DerivedWheelBuckets : IWheelBuckets
{
    private readonly int[] _head;
    private readonly int[] _tail;
    private readonly bool[] _unsorted;
    private readonly int[] _dirty;
    private int _dirtyCount;
    private int[] _scratch = new int[64];

    /// <param name="size">Number of buckets in this tier.</param>
    public DerivedWheelBuckets(int size)
    {
        if (size <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, "wheel size must be positive.");
        }

        _head = new int[size];
        _tail = new int[size];
        _unsorted = new bool[size];
        _dirty = new int[size];
    }

    /// <inheritdoc />
    public int Size => _head.Length;

    /// <inheritdoc />
    public bool IsEmpty(int bucket) => _head[bucket] == 0;

    /// <inheritdoc />
    public void Append(int bucket, int slot, Span<int> links)
    {
        if (_tail[bucket] > slot + 1 && !_unsorted[bucket])
        {
            _unsorted[bucket] = true;
            _dirty[_dirtyCount++] = bucket;
        }

        links[slot] = 0;

        if (_head[bucket] == 0)
        {
            _head[bucket] = slot + 1;
        }
        else
        {
            links[_tail[bucket] - 1] = slot + 1;
        }

        _tail[bucket] = slot + 1;
    }

    /// <inheritdoc />
    public int PopFront(int bucket, Span<int> links)
    {
        if (_unsorted[bucket])
        {
            OrderBucket(bucket, links);
        }

        int encoded = _head[bucket];
        if (encoded == 0)
        {
            return Rows.NoSlot;
        }

        int slot = encoded - 1;
        _head[bucket] = links[slot];

        if (_head[bucket] == 0)
        {
            _tail[bucket] = 0;
        }

        links[slot] = 0;
        return slot;
    }

    /// <inheritdoc />
    public bool Remove(int bucket, int slot, Span<int> links)
    {
        int encoded = _head[bucket];
        int previous = Rows.NoSlot;

        while (encoded != 0)
        {
            int current = encoded - 1;

            if (current == slot)
            {
                if (previous == Rows.NoSlot)
                {
                    _head[bucket] = links[slot];
                }
                else
                {
                    links[previous] = links[slot];
                }

                if (_tail[bucket] == slot + 1)
                {
                    _tail[bucket] = previous == Rows.NoSlot ? 0 : previous + 1;
                }

                links[slot] = 0;
                return true;
            }

            previous = current;
            encoded = links[current];
        }

        return false;
    }

    /// <summary>
    /// Drains all slots in <paramref name="bucket"/> into <paramref name="destination"/> in
    /// ascending slot order, clearing their <paramref name="links"/> entries.
    /// </summary>
    public int DrainBucket(int bucket, Span<int> links, ref int[] destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        int encoded = _head[bucket];
        if (encoded == 0)
        {
            _unsorted[bucket] = false;
            return 0;
        }

        _head[bucket] = 0;
        _tail[bucket] = 0;
        bool needsSort = _unsorted[bucket];
        _unsorted[bucket] = false;

        int count = 0;
        while (encoded != 0)
        {
            int slot = encoded - 1;
            encoded = links[slot];
            links[slot] = 0;

            if (count == destination.Length)
            {
                Array.Resize(ref destination, destination.Length == 0 ? 64 : checked(destination.Length * 2));
            }

            destination[count++] = slot;
        }

        if (needsSort && count > 1)
        {
            destination.AsSpan(0, count).Sort();
        }

        return count;
    }

    /// <summary>Sorts a single bucket into ascending slot order if marked unsorted.</summary>
    public void OrderBucket(int bucket, Span<int> next)
    {
        if (!_unsorted[bucket])
        {
            return;
        }

        _unsorted[bucket] = false;

        int count = 0;
        for (int encoded = _head[bucket]; encoded != 0; encoded = next[encoded - 1])
        {
            if (count == _scratch.Length)
            {
                Array.Resize(ref _scratch, checked(_scratch.Length * 2));
            }

            _scratch[count++] = encoded - 1;
        }

        Span<int> slots = _scratch.AsSpan(0, count);
        slots.Sort();

        for (int i = 0; i < count; i++)
        {
            next[slots[i]] = i + 1 < count ? slots[i + 1] + 1 : 0;
        }

        _head[bucket] = count == 0 ? 0 : slots[0] + 1;
        _tail[bucket] = count == 0 ? 0 : slots[count - 1] + 1;
    }

    /// <summary>Sorts only buckets marked unsorted since the last call, in O(dirty).</summary>
    public void Order(Span<int> next)
    {
        for (int i = 0; i < _dirtyCount; i++)
        {
            OrderBucket(_dirty[i], next);
        }

        _dirtyCount = 0;
    }

    /// <summary>Sorts only buckets marked unsorted since the last call, in O(dirty).</summary>
    public void Order(Column<int> next)
    {
        ArgumentNullException.ThrowIfNull(next);
        Order(next.Span);
    }

    /// <summary>Resets all bucket heads, tails and dirty markers without touching row links.</summary>
    public void ClearHeaders()
    {
        Array.Clear(_head);
        Array.Clear(_tail);
        Array.Clear(_unsorted);
        _dirtyCount = 0;
    }

    /// <summary>Resets all buckets and clears the row link column.</summary>
    public void Clear(Span<int> next)
    {
        ClearHeaders();
        next.Clear();
    }

    /// <summary>Resets all buckets and clears the row link column.</summary>
    public void Clear(Column<int> next)
    {
        ArgumentNullException.ThrowIfNull(next);
        Clear(next.Span);
    }

    /// <summary>Walks <paramref name="bucket"/> in ascending slot order.</summary>
    public IndexListWalk WalkOrdered(int bucket, Column<int> next)
    {
        ArgumentNullException.ThrowIfNull(next);
        OrderBucket(bucket, next.Span);
        return new(next.Span, _head[bucket]);
    }
}

/// <summary>
/// Reusable two-level timing wheel (fine Tick tier + coarse Day tier, honouring <c>adr/0056</c>:
/// one wheel per scheduled table), parameterized over saved or derived bucket storage.
/// </summary>
public sealed class TwoLevelWheel<TBuckets>
    where TBuckets : IWheelBuckets
{
    private readonly TBuckets _fine;
    private readonly TBuckets _coarse;
    private int[] _cascadeScratch = new int[64];

    /// <param name="fine">Fine Tick-resolution bucket tier (period = <see cref="Ticks.PerDay"/>).</param>
    /// <param name="coarse">Coarse Day-resolution bucket tier.</param>
    public TwoLevelWheel(TBuckets fine, TBuckets coarse)
    {
        ArgumentNullException.ThrowIfNull(fine);
        ArgumentNullException.ThrowIfNull(coarse);

        _fine = fine;
        _coarse = coarse;
    }

    /// <summary>The fine bucket tier.</summary>
    public TBuckets Fine => _fine;

    /// <summary>The coarse bucket tier.</summary>
    public TBuckets Coarse => _coarse;

    /// <summary>Fine tier bucket index for <paramref name="tick"/>.</summary>
    public int FineBucketOf(Ticks tick) => (int)(tick.Raw % (ulong)_fine.Size);

    /// <summary>Day index of <paramref name="tick"/>.</summary>
    private static long DayOf(Ticks tick) => IntegerMath.FloorDiv((long)tick.Raw, Ticks.PerDay);

    /// <summary>Coarse tier bucket index for <paramref name="tick"/>'s Day.</summary>
    public int CoarseBucketOf(Ticks tick) => (int)(DayOf(tick) % _coarse.Size);

    /// <summary>
    /// Arms <paramref name="slot"/> choosing tier by <paramref name="delay"/> (below fine period
    /// on fine, otherwise coarse), matching <see cref="EventWheel"/>'s saved contract.
    /// </summary>
    public void ArmByDelay(int slot, Ticks at, uint delay, Span<int> next)
    {
        if (delay < (uint)_fine.Size)
        {
            _fine.Append(FineBucketOf(at), slot, next);
        }
        else
        {
            _coarse.Append(CoarseBucketOf(at), slot, next);
        }
    }

    /// <summary>
    /// Arms <paramref name="slot"/> choosing tier strictly by Day (<c>DayOf(dueTick) &lt;= DayOf(now)</c>
    /// on fine, future Days on coarse), so a derived rebuild at any Tick reproduces the exact same
    /// tier and bucket placement regardless of when the row was armed.
    /// </summary>
    public void ArmByDay(int slot, Ticks now, Ticks dueTick, Span<int> next)
    {
        if (DayOf(dueTick) <= DayOf(now))
        {
            Ticks target = dueTick <= now ? now : dueTick;
            _fine.Append(FineBucketOf(target), slot, next);
        }
        else
        {
            _coarse.Append(CoarseBucketOf(dueTick), slot, next);
        }
    }

    /// <summary>
    /// Unlinks <paramref name="slot"/> armed for <paramref name="dueTick"/> from whichever tier holds it.
    /// </summary>
    public bool Disarm(int slot, Ticks dueTick, Span<int> next) =>
        _fine.Remove(FineBucketOf(dueTick), slot, next)
        || _coarse.Remove(CoarseBucketOf(dueTick), slot, next);

    /// <summary>
    /// Unlinks <paramref name="slot"/> armed with <see cref="ArmByDay"/>, checking the exact bucket
    /// implied by <paramref name="now"/> and <paramref name="dueTick"/>.
    /// </summary>
    public bool DisarmByDay(int slot, Ticks now, Ticks dueTick, Span<int> next)
    {
        if (DayOf(dueTick) <= DayOf(now))
        {
            Ticks target = dueTick <= now ? now : dueTick;
            return _fine.Remove(FineBucketOf(target), slot, next)
                || (dueTick <= now && _fine.Remove(FineBucketOf(dueTick), slot, next));
        }

        return _coarse.Remove(CoarseBucketOf(dueTick), slot, next);
    }

    /// <summary>
    /// Cascades every row in today's coarse bucket onto the fine tier at a Day boundary (saved
    /// wheel semantics where all rows in the coarse bucket are guaranteed due today).
    /// </summary>
    public void CascadeAll(Ticks tick, ReadOnlySpan<Ticks> dueCol, Span<int> next)
    {
        if (tick.Raw % (ulong)Ticks.PerDay != 0UL)
        {
            return;
        }

        int bucket = CoarseBucketOf(tick);
        for (int slot = _coarse.PopFront(bucket, next);
            slot != Rows.NoSlot;
            slot = _coarse.PopFront(bucket, next))
        {
            _fine.Append(FineBucketOf(dueCol[slot]), slot, next);
        }
    }

    /// <summary>
    /// Cascades rows due on or before <paramref name="tick"/>'s Day from today's coarse bucket onto
    /// the fine tier. Rows whose due Day lies a full coarse period or more ahead remain in the
    /// coarse bucket for a future wrap.
    /// </summary>
    public void CascadeDue(Ticks tick, ReadOnlySpan<Ticks> dueCol, Span<int> next)
    {
        if (tick.Raw % (ulong)Ticks.PerDay != 0UL)
        {
            return;
        }

        int bucket = CoarseBucketOf(tick);
        if (_coarse.IsEmpty(bucket))
        {
            return;
        }

        long today = DayOf(tick);
        int count = _coarse.DrainBucket(bucket, next, ref _cascadeScratch);

        for (int i = 0; i < count; i++)
        {
            int slot = _cascadeScratch[i];
            Ticks due = dueCol[slot];

            if (DayOf(due) <= today)
            {
                Ticks target = due <= tick ? tick : due;
                _fine.Append(FineBucketOf(target), slot, next);
            }
            else
            {
                _coarse.Append(bucket, slot, next);
            }
        }
    }

    /// <summary>
    /// Moves any rows still sitting in <paramref name="previousTick"/>'s fine bucket (for example,
    /// rows armed in a phase after the wheel's drain ran) forward to <paramref name="now"/> so they
    /// drain on the next Tick and match a derived rebuild at <paramref name="now"/>.
    /// </summary>
    public void CarryOver(Ticks previousTick, Ticks now, ReadOnlySpan<Ticks> dueCol, Span<int> next)
    {
        int previousBucket = FineBucketOf(previousTick);
        if (_fine.IsEmpty(previousBucket))
        {
            return;
        }

        int count = _fine.DrainBucket(previousBucket, next, ref _cascadeScratch);
        for (int i = 0; i < count; i++)
        {
            int slot = _cascadeScratch[i];
            ArmByDay(slot, now, dueCol[slot], next);
        }
    }

    /// <summary>Pops the next slot due on <paramref name="tick"/>, or <see cref="Rows.NoSlot"/>.</summary>
    public int PopDue(Ticks tick, Span<int> next) => _fine.PopFront(FineBucketOf(tick), next);

    /// <summary>Drains all slots due on <paramref name="tick"/> into <paramref name="destination"/>.</summary>
    public int DrainDue(Ticks tick, Span<int> next, ref int[] destination) =>
        _fine.DrainBucket(FineBucketOf(tick), next, ref destination);
}

/// <summary>
/// Single-tier Day-resolution timing wheel (coarse only, no fine tier or cascade), shared by
/// Day-denominated schedules such as <see cref="LifeStageWheel"/>.
/// </summary>
public sealed class DayWheel<TBuckets>
    where TBuckets : IWheelBuckets
{
    private readonly TBuckets _buckets;

    /// <param name="buckets">The Day bucket storage.</param>
    public DayWheel(TBuckets buckets)
    {
        ArgumentNullException.ThrowIfNull(buckets);
        _buckets = buckets;
    }

    /// <summary>The underlying bucket storage.</summary>
    public TBuckets Buckets => _buckets;

    /// <summary>Bucket index for <paramref name="day"/>.</summary>
    public int BucketOf(long day) => (int)(day % _buckets.Size);

    /// <summary>Appends <paramref name="slot"/> to <paramref name="dueDay"/>'s bucket.</summary>
    public void Arm(int slot, long dueDay, Span<int> next) =>
        _buckets.Append(BucketOf(dueDay), slot, next);

    /// <summary>Pops the next slot due on <paramref name="day"/>, or <see cref="Rows.NoSlot"/>.</summary>
    public int PopDue(long day, Span<int> next) =>
        _buckets.PopFront(BucketOf(day), next);

    /// <summary>Unlinks <paramref name="slot"/> from <paramref name="dueDay"/>'s bucket.</summary>
    public bool Disarm(int slot, long dueDay, Span<int> next) =>
        _buckets.Remove(BucketOf(dueDay), slot, next);
}
