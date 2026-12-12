namespace Borough.Core.Tables;

using System.Numerics;

/// <summary>
/// A doubly-linked <see cref="Disposition.Derived"/> intrusive set over a table's <c>prev</c> and
/// <c>next</c> columns, providing O(1) add, remove and membership tests plus lazy ascending-slot
/// ordering.
/// </summary>
/// <remarks>
/// <para>
/// Links encode <c>slot + 1</c> with <c>0</c> meaning empty, matching <see cref="IndexList"/> and
/// <see cref="LinkedIndexList"/> so zeroed columns read as not-a-member.
/// </para>
/// <para>
/// Membership is O(1) via <c>prev[slot] != 0 || _head == slot + 1</c>. Appends mark the set
/// unsorted only when <c>slot</c> arrives below the current tail; removals preserve sorted order.
/// Calling <see cref="Order(Span{int}, Span{int})"/> or <see cref="DrainOrdered(Span{int}, Span{int}, ref int[])"/>
/// restores ascending slot order so the derived links match a <c>RebuildDerived</c> walk.
/// </para>
/// </remarks>
public sealed class DerivedSlotSet
{
    private int _head;
    private int _tail;
    private int _count;
    private bool _unsorted;
    private int[] _scratch = new int[64];

    /// <summary>Number of slots currently in the set.</summary>
    public int Count => _count;

    /// <summary>True when the set holds no slots.</summary>
    public bool IsEmpty => _head == 0;

    /// <summary>True when an out-of-order append has occurred since the last sort or clear.</summary>
    public bool IsUnsorted => _unsorted;

    /// <summary>First slot in the set without removing it, or <see cref="Rows.NoSlot"/>.</summary>
    public int PeekFront() => _head == 0 ? Rows.NoSlot : _head - 1;

    /// <summary>True when <paramref name="slot"/> is currently linked into this set.</summary>
    public bool Contains(int slot, ReadOnlySpan<int> prev) =>
        prev[slot] != 0 || _head == slot + 1;

    /// <summary>True when <paramref name="slot"/> is currently linked into this set.</summary>
    public bool Contains(int slot, Column<int> prev)
    {
        ArgumentNullException.ThrowIfNull(prev);
        return Contains(slot, prev.Span);
    }

    /// <summary>
    /// Appends <paramref name="slot"/> if not already present. Returns whether it was added.
    /// </summary>
    public bool Add(int slot, Span<int> prev, Span<int> next)
    {
        if (Contains(slot, prev))
        {
            return false;
        }

        if (_tail > slot + 1)
        {
            _unsorted = true;
        }

        next[slot] = 0;
        prev[slot] = _tail;

        if (_head == 0)
        {
            _head = slot + 1;
        }
        else
        {
            next[_tail - 1] = slot + 1;
        }

        _tail = slot + 1;
        _count++;
        return true;
    }

    /// <summary>
    /// Appends <paramref name="slot"/> if not already present. Returns whether it was added.
    /// </summary>
    public bool Add(int slot, Column<int> prev, Column<int> next)
    {
        ArgumentNullException.ThrowIfNull(prev);
        ArgumentNullException.ThrowIfNull(next);
        return Add(slot, prev.Span, next.Span);
    }

    /// <summary>
    /// Unlinks <paramref name="slot"/> in O(1) if present. Returns whether it was removed.
    /// </summary>
    public bool Remove(int slot, Span<int> prev, Span<int> next)
    {
        if (!Contains(slot, prev))
        {
            return false;
        }

        int previous = prev[slot];
        int following = next[slot];

        if (previous == 0)
        {
            _head = following;
        }
        else
        {
            next[previous - 1] = following;
        }

        if (following == 0)
        {
            _tail = previous;
        }
        else
        {
            prev[following - 1] = previous;
        }

        prev[slot] = 0;
        next[slot] = 0;
        _count--;

        if (_count <= 1)
        {
            _unsorted = false;
        }

        return true;
    }

    /// <summary>
    /// Unlinks <paramref name="slot"/> in O(1) if present. Returns whether it was removed.
    /// </summary>
    public bool Remove(int slot, Column<int> prev, Column<int> next)
    {
        ArgumentNullException.ThrowIfNull(prev);
        ArgumentNullException.ThrowIfNull(next);
        return Remove(slot, prev.Span, next.Span);
    }

    /// <summary>Removes and returns the first slot, or <see cref="Rows.NoSlot"/> when empty.</summary>
    public int PopFront(Span<int> prev, Span<int> next)
    {
        if (_head == 0)
        {
            return Rows.NoSlot;
        }

        int slot = _head - 1;
        int following = next[slot];
        _head = following;

        if (following == 0)
        {
            _tail = 0;
        }
        else
        {
            prev[following - 1] = 0;
        }

        prev[slot] = 0;
        next[slot] = 0;
        _count--;

        if (_count <= 1)
        {
            _unsorted = false;
        }

        return slot;
    }

    /// <summary>Removes and returns the first slot, or <see cref="Rows.NoSlot"/> when empty.</summary>
    public int PopFront(Column<int> prev, Column<int> next)
    {
        ArgumentNullException.ThrowIfNull(prev);
        ArgumentNullException.ThrowIfNull(next);
        return PopFront(prev.Span, next.Span);
    }

    /// <summary>Clears the header and both link columns.</summary>
    public void Clear(Span<int> prev, Span<int> next)
    {
        prev.Clear();
        next.Clear();
        ResetHeader();
    }

    /// <summary>Clears the header and both link columns.</summary>
    public void Clear(Column<int> prev, Column<int> next)
    {
        ArgumentNullException.ThrowIfNull(prev);
        ArgumentNullException.ThrowIfNull(next);
        Clear(prev.Span, next.Span);
    }

    /// <summary>Resets only the head, tail, count and sort flag (when columns were cleared separately).</summary>
    public void ResetHeader()
    {
        _head = 0;
        _tail = 0;
        _count = 0;
        _unsorted = false;
    }

    /// <summary>
    /// Rethreads the list into ascending slot order if any out-of-order append occurred.
    /// </summary>
    public void Order(Span<int> prev, Span<int> next)
    {
        if (!_unsorted)
        {
            return;
        }

        _unsorted = false;

        if (_count <= 1)
        {
            return;
        }

        if (_scratch.Length < _count)
        {
            int size = _scratch.Length;
            while (size < _count)
            {
                size = checked(size * 2);
            }

            _scratch = new int[size];
        }

        int count = 0;
        for (int encoded = _head; encoded != 0; encoded = next[encoded - 1])
        {
            _scratch[count++] = encoded - 1;
        }

        Span<int> slots = _scratch.AsSpan(0, count);
        slots.Sort();

        for (int i = 0; i < count; i++)
        {
            int slot = slots[i];
            prev[slot] = i > 0 ? slots[i - 1] + 1 : 0;
            next[slot] = i + 1 < count ? slots[i + 1] + 1 : 0;
        }

        _head = count == 0 ? 0 : slots[0] + 1;
        _tail = count == 0 ? 0 : slots[count - 1] + 1;
        _count = count;
    }

    /// <summary>
    /// Rethreads the list into ascending slot order if any out-of-order append occurred.
    /// </summary>
    public void Order(Column<int> prev, Column<int> next)
    {
        ArgumentNullException.ThrowIfNull(prev);
        ArgumentNullException.ThrowIfNull(next);
        Order(prev.Span, next.Span);
    }

    /// <summary>
    /// Ensures ascending slot order and copies all members into <paramref name="destination"/>,
    /// resizing it if needed. Returns the number of slots copied.
    /// </summary>
    public int CopyOrdered(Span<int> prev, Span<int> next, ref int[] destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        if (_head == 0)
        {
            return 0;
        }

        Order(prev, next);

        if (destination.Length < _count)
        {
            int size = destination.Length == 0 ? 64 : destination.Length;
            while (size < _count)
            {
                size = checked(size * 2);
            }

            destination = new int[size];
        }

        int count = 0;
        for (int encoded = _head; encoded != 0; encoded = next[encoded - 1])
        {
            destination[count++] = encoded - 1;
        }

        return count;
    }

    /// <summary>
    /// Ensures ascending slot order and copies all members into <paramref name="destination"/>.
    /// </summary>
    public int CopyOrdered(Column<int> prev, Column<int> next, ref int[] destination)
    {
        ArgumentNullException.ThrowIfNull(prev);
        ArgumentNullException.ThrowIfNull(next);
        return CopyOrdered(prev.Span, next.Span, ref destination);
    }

    /// <summary>
    /// Drains every slot out of the set into <paramref name="destination"/> in ascending slot order,
    /// clearing each slot's <c>prev</c> and <c>next</c> links. Returns the drained count.
    /// </summary>
    public int DrainOrdered(Span<int> prev, Span<int> next, ref int[] destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        if (_head == 0)
        {
            return 0;
        }

        if (destination.Length < _count)
        {
            int size = destination.Length == 0 ? 64 : destination.Length;
            while (size < _count)
            {
                size = checked(size * 2);
            }

            destination = new int[size];
        }

        int count = 0;
        int encoded = _head;
        while (encoded != 0)
        {
            int slot = encoded - 1;
            encoded = next[slot];
            prev[slot] = 0;
            next[slot] = 0;
            destination[count++] = slot;
        }

        bool needsSort = _unsorted;
        ResetHeader();

        if (needsSort && count > 1)
        {
            destination.AsSpan(0, count).Sort();
        }

        return count;
    }

    /// <summary>
    /// Drains every slot out of the set into <paramref name="destination"/> in ascending slot order.
    /// </summary>
    public int DrainOrdered(Column<int> prev, Column<int> next, ref int[] destination)
    {
        ArgumentNullException.ThrowIfNull(prev);
        ArgumentNullException.ThrowIfNull(next);
        return DrainOrdered(prev.Span, next.Span, ref destination);
    }

    /// <summary>Walks the set in its current link order without sorting.</summary>
    public IndexListWalk Walk(Column<int> next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return new(next.Span, _head);
    }

    /// <summary>Ensures ascending slot order and walks the set.</summary>
    public IndexListWalk WalkOrdered(Column<int> prev, Column<int> next)
    {
        ArgumentNullException.ThrowIfNull(prev);
        ArgumentNullException.ThrowIfNull(next);
        Order(prev.Span, next.Span);
        return new(next.Span, _head);
    }
}

/// <summary>
/// Two-level hierarchical bitset (<c>ulong[]</c> leaf + <c>ulong[]</c> 4,096-slot summary) for
/// <see cref="Disposition.Derived"/> active rosters. Provides O(1) add/remove/contains and
/// inherently ascending-slot iteration with zero per-Tick sorting and 64× lower memory than
/// per-row linked columns.
/// </summary>
public sealed class DerivedSlotBitset
{
    private static readonly ulong[] Bit = CreateBits();
    private ulong[] _bits = [];
    private ulong[] _summary = [];
    private int _summaryWords;
    private int _count;

    /// <summary>Number of slots currently set.</summary>
    public int Count => _count;

    /// <summary>True when no slots are set.</summary>
    public bool IsEmpty => _count == 0;

    /// <summary>True when <paramref name="slot"/> is currently set.</summary>
    public bool Contains(int slot)
    {
        if (slot < 0)
        {
            return false;
        }

        int word = slot >> 6;
        return word < _bits.Length && (_bits[word] & Bit[slot & 63]) != 0UL;
    }

    /// <summary>Sets <paramref name="slot"/> if not already present. Returns whether it was added.</summary>
    public bool Add(int slot)
    {
        int word = slot >> 6;
        if (word >= _bits.Length)
        {
            EnsureWords(word + 1);
        }

        ulong mask = Bit[slot & 63];
        ulong before = _bits[word];
        if ((before & mask) != 0UL)
        {
            return false;
        }

        _bits[word] = before | mask;
        int sumWord = word >> 6;
        _summary[sumWord] |= Bit[word & 63];
        if (sumWord >= _summaryWords)
        {
            _summaryWords = sumWord + 1;
        }

        _count++;
        return true;
    }

    /// <summary>Clears <paramref name="slot"/> in O(1) if set. Returns whether it was removed.</summary>
    public bool Remove(int slot)
    {
        if (slot < 0)
        {
            return false;
        }

        int word = slot >> 6;
        if (word >= _bits.Length)
        {
            return false;
        }

        ulong mask = Bit[slot & 63];
        ulong before = _bits[word];
        if ((before & mask) == 0UL)
        {
            return false;
        }

        ulong after = before & ~mask;
        _bits[word] = after;
        if (after == 0UL)
        {
            _summary[word >> 6] &= ~Bit[word & 63];
        }

        _count--;
        return true;
    }

    /// <summary>Clears every set bit in O(active words).</summary>
    public void Clear()
    {
        for (int s = 0; s < _summaryWords; s++)
        {
            ulong sw = _summary[s];
            while (sw != 0UL)
            {
                int bit = BitOperations.TrailingZeroCount(sw);
                _bits[(s << 6) + bit] = 0UL;
                sw &= sw - 1UL;
            }

            _summary[s] = 0UL;
        }

        _summaryWords = 0;
        _count = 0;
    }

    /// <summary>Copies all set slots into <paramref name="destination"/> in strict ascending slot order.</summary>
    public int CopyOrdered(ref int[] destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        if (_count == 0)
        {
            return 0;
        }

        if (destination.Length < _count)
        {
            int size = destination.Length == 0 ? 64 : destination.Length;
            while (size < _count)
            {
                size = checked(size * 2);
            }

            destination = new int[size];
        }

        int written = 0;
        for (int s = 0; s < _summaryWords; s++)
        {
            ulong sw = _summary[s];
            while (sw != 0UL)
            {
                int sBit = BitOperations.TrailingZeroCount(sw);
                int wordIndex = (s << 6) + sBit;
                ulong w = _bits[wordIndex];
                int baseSlot = wordIndex << 6;
                while (w != 0UL)
                {
                    destination[written++] = baseSlot + BitOperations.TrailingZeroCount(w);
                    w &= w - 1UL;
                }

                sw &= sw - 1UL;
            }
        }

        return written;
    }

    /// <summary>Drains all set slots into <paramref name="destination"/> in strict ascending slot order.</summary>
    public int DrainOrdered(ref int[] destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        if (_count == 0)
        {
            return 0;
        }

        if (destination.Length < _count)
        {
            int size = destination.Length == 0 ? 64 : destination.Length;
            while (size < _count)
            {
                size = checked(size * 2);
            }

            destination = new int[size];
        }

        int written = 0;
        for (int s = 0; s < _summaryWords; s++)
        {
            ulong sw = _summary[s];
            if (sw == 0UL)
            {
                continue;
            }

            _summary[s] = 0UL;
            while (sw != 0UL)
            {
                int sBit = BitOperations.TrailingZeroCount(sw);
                int wordIndex = (s << 6) + sBit;
                ulong w = _bits[wordIndex];
                _bits[wordIndex] = 0UL;
                int baseSlot = wordIndex << 6;
                while (w != 0UL)
                {
                    destination[written++] = baseSlot + BitOperations.TrailingZeroCount(w);
                    w &= w - 1UL;
                }

                sw &= sw - 1UL;
            }
        }

        _summaryWords = 0;
        _count = 0;
        return written;
    }

    /// <summary>Zero-allocation enumerator walking all set slots in strict ascending slot order.</summary>
    public DerivedSlotBitsetWalk WalkOrdered() => new(_bits, _summary, _summaryWords);

    private void EnsureWords(int neededWords)
    {
        int words = _bits.Length == 0 ? 64 : _bits.Length;
        while (words < neededWords)
        {
            words = checked(words * 2);
        }

        Array.Resize(ref _bits, words);

        int neededSummary = ((words - 1) >> 6) + 1;
        if (_summary.Length < neededSummary)
        {
            int summaryLen = _summary.Length == 0 ? 4 : _summary.Length;
            while (summaryLen < neededSummary)
            {
                summaryLen = checked(summaryLen * 2);
            }

            Array.Resize(ref _summary, summaryLen);
        }
    }

    private static ulong[] CreateBits()
    {
        ulong[] bits = new ulong[64];
        ulong value = 1UL;
        for (int i = 0; i < 64; i++)
        {
            bits[i] = value;
            value <<= 1;
        }

        return bits;
    }
}

/// <summary>Zero-allocation enumerator for <see cref="DerivedSlotBitset.WalkOrdered"/>.</summary>
public ref struct DerivedSlotBitsetWalk
{
    private readonly ReadOnlySpan<ulong> _bits;
    private readonly ReadOnlySpan<ulong> _summary;
    private readonly int _summaryWords;
    private int _summaryIndex;
    private ulong _summaryWord;
    private int _baseSlot;
    private ulong _leafWord;

    internal DerivedSlotBitsetWalk(ulong[] bits, ulong[] summary, int summaryWords)
    {
        _bits = bits;
        _summary = summary;
        _summaryWords = summaryWords;
        _summaryIndex = 0;
        _summaryWord = 0UL;
        _baseSlot = 0;
        _leafWord = 0UL;
        Current = Rows.NoSlot;
    }

    /// <summary>The current slot.</summary>
    public int Current { get; private set; }

    /// <summary>Enables <c>foreach</c> enumeration.</summary>
    public readonly DerivedSlotBitsetWalk GetEnumerator() => this;

    /// <summary>Advances to the next set slot in ascending slot order.</summary>
    public bool MoveNext()
    {
        while (_leafWord == 0UL)
        {
            while (_summaryWord == 0UL)
            {
                if (_summaryIndex >= _summaryWords)
                {
                    return false;
                }

                _summaryWord = _summary[_summaryIndex++];
            }

            int sBit = BitOperations.TrailingZeroCount(_summaryWord);
            _summaryWord &= _summaryWord - 1UL;
            int wordIndex = ((_summaryIndex - 1) << 6) + sBit;
            _leafWord = _bits[wordIndex];
            _baseSlot = wordIndex << 6;
        }

        int bit = BitOperations.TrailingZeroCount(_leafWord);
        _leafWord &= _leafWord - 1UL;
        Current = _baseSlot + bit;
        return true;
    }
}
