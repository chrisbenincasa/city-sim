using Borough.Core.Arithmetic;
using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Tables;

namespace Borough.Core.Space;

/// <summary>
/// Which Lots stand near a box of Tiles. Explicitly maintained on Lot create, free, and parcel update.
/// </summary>
/// <remarks>
/// <para>
/// A Lot is filed under the Cell holding the south-west corner of its reach: its parcel's bounds
/// joined with its Address Tile. Widening a query south-west by the largest reach filed finds every
/// Lot whose reach meets the query box.
/// </para>
/// <para>
/// Each Cell holds a doubly-linked intrusive list indexed by Lot slot, giving <c>O(1)</c>
/// <see cref="Add"/>, <see cref="Remove"/>, and <see cref="Update"/> with zero stale entries.
/// <see cref="Near"/> is strictly read-only and safe for parallel readers.
/// </para>
/// <para>
/// Derived and rebuilt (<c>05 §3</c>); <see cref="Rebuild"/> recovers it from saved Lot geometry.
/// Callers that depend on deterministic ordering over candidates tie-break or sort by slot.
/// </para>
/// </remarks>
public sealed class LotResidency
{
    // Slot plus one, so a cleared entry reads as empty / absent.
    private readonly int[] _head = new int[CellGrid.WorldCellCount];

    private int[] _prev = new int[64];
    private int[] _next = new int[64];
    // Cell index plus one, so zero means the slot is not currently filed.
    private int[] _cell = new int[64];
    private int _count;
    private int _reach;

    /// <summary>Live Lots currently indexed.</summary>
    public int EntryCount => _count;

    /// <summary>Files every live Lot again, in slot order.</summary>
    public void Rebuild(LotTable lots)
    {
        ArgumentNullException.ThrowIfNull(lots);

        Array.Clear(_head);
        Array.Clear(_prev);
        Array.Clear(_next);
        Array.Clear(_cell);
        _count = 0;
        _reach = 0;

        int slots = lots.Rows.SlotCount;
        if (slots > _cell.Length)
        {
            EnsureCapacity(slots - 1);
        }

        for (int slot = 0; slot < slots; slot++)
        {
            if (lots.Rows.IsLive(slot))
            {
                File(lots, slot);
            }
        }
    }

    /// <summary>
    /// Files a Lot whose parcel and Address are written. If the slot is already filed, moves it to
    /// its current reach Cell.
    /// </summary>
    public void Add(LotTable lots, int slot)
    {
        ArgumentNullException.ThrowIfNull(lots);

        if ((uint)slot < (uint)_cell.Length && _cell[slot] != 0)
        {
            Remove(slot);
        }

        File(lots, slot);
    }

    /// <summary>Re-files a Lot after its parcel or Address changes.</summary>
    public void Update(LotTable lots, int slot) => Add(lots, slot);

    /// <summary>Removes a Lot from the index in <c>O(1)</c>. Idempotent.</summary>
    public void Remove(int slot)
    {
        if ((uint)slot >= (uint)_cell.Length || _cell[slot] == 0)
        {
            return;
        }

        int cell = _cell[slot] - 1;
        int prev = _prev[slot];
        int next = _next[slot];

        if (prev != 0)
        {
            _next[prev - 1] = next;
        }
        else
        {
            _head[cell] = next;
        }

        if (next != 0)
        {
            _prev[next - 1] = prev;
        }

        _prev[slot] = 0;
        _next[slot] = 0;
        _cell[slot] = 0;
        _count--;
    }

    /// <summary>
    /// The live Lots whose reach may meet a closed box of Tiles. Read-only and safe for parallel
    /// readers; returns a superset that callers test against exact geometry.
    /// </summary>
    public Query Near(LotTable lots, long west, long south, long east, long north)
    {
        ArgumentNullException.ThrowIfNull(lots);

        if (_count == 0)
        {
            return new Query(_head, _next, lots.Rows, CellRect.Empty);
        }

        int lowEast = Cell(west - _reach);
        int lowNorth = Cell(south - _reach);
        int highEast = Cell(east);
        int highNorth = Cell(north);
        var area = new CellRect(
            new Cells(lowEast),
            new Cells(lowNorth),
            new Cells(highEast - lowEast + 1),
            new Cells(highNorth - lowNorth + 1));
        return new Query(_head, _next, lots.Rows, area);
    }

    private void File(LotTable lots, int slot)
    {
        Reach(lots, slot, out long west, out long south, out long east, out long north);
        long extent = east - west > north - south ? east - west : north - south;
        if (extent > _reach)
        {
            _reach = (int)extent;
        }

        if (slot >= _cell.Length)
        {
            EnsureCapacity(slot);
        }

        int cell = CellGrid.Index(new Cells(Cell(west)), new Cells(Cell(south)));
        int oldHead = _head[cell];
        _next[slot] = oldHead;
        _prev[slot] = 0;
        if (oldHead != 0)
        {
            _prev[oldHead - 1] = slot + 1;
        }

        _head[cell] = slot + 1;
        _cell[slot] = cell + 1;
        _count++;
    }

    // The parcel's bounds joined with the Address Tile, as a closed box of Tiles.
    private static void Reach(LotTable lots, int slot, out long west, out long south, out long east, out long north)
    {
        west = east = lots.East[slot].Raw;
        south = north = lots.North[slot].Raw;
        LandRectangle bounds = lots.Parcel(slot).Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0) { return; }
        if (bounds.X < west) { west = bounds.X; }
        if (bounds.Y < south) { south = bounds.Y; }
        if ((long)bounds.X + bounds.Width > east) { east = (long)bounds.X + bounds.Width; }
        if ((long)bounds.Y + bounds.Height > north) { north = (long)bounds.Y + bounds.Height; }
    }

    private void EnsureCapacity(int slot)
    {
        int size = _cell.Length;
        while (size <= slot)
        {
            size = checked(size * 2);
        }

        Array.Resize(ref _prev, size);
        Array.Resize(ref _next, size);
        Array.Resize(ref _cell, size);
    }

    private static int Cell(long tile) => tile <= 0 ? 0
        : tile >= CellGrid.WorldTiles ? CellGrid.WorldCells - 1
        : (int)IntegerMath.FloorDiv(tile, CellGrid.TilesPerCell);

    public ref struct Query
    {
        private readonly ReadOnlySpan<int> _head;
        private readonly ReadOnlySpan<int> _next;
        private readonly Rows _rows;
        private readonly CellRect _area;
        private int _east;
        private int _north;
        private int _entry;

        internal Query(ReadOnlySpan<int> head, ReadOnlySpan<int> next, Rows rows, CellRect area)
        {
            _head = head;
            _next = next;
            _rows = rows;
            _area = area;
            _east = area.East.Raw - 1;
            _north = area.North.Raw;
            _entry = 0;
            Current = Rows.NoSlot;
        }

        public readonly Query GetEnumerator() => this;

        public int Current { get; private set; }

        public bool MoveNext()
        {
            if (_area.IsEmpty) { return false; }
            while (true)
            {
                while (_entry != 0)
                {
                    int slot = _entry - 1;
                    _entry = _next[slot];
                    if (_rows.IsLive(slot))
                    {
                        Current = slot;
                        return true;
                    }
                }
                _east++;
                if (_east >= _area.EastEnd.Raw)
                {
                    _east = _area.East.Raw;
                    _north++;
                }
                if (_north >= _area.NorthEnd.Raw) { return false; }
                _entry = _head[CellGrid.Index(new Cells(_east), new Cells(_north))];
            }
        }
    }
}
