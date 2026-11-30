using Borough.Core.Entities;
using Borough.Core.Tables;

namespace Borough.Core.Space;

/// <summary>
/// Dense Cell-to-slot residency index over a sparse Cell table.
/// </summary>
/// <typeparam name="TTag">
/// The table type this map indexes, keeping indices for distinct tables statically distinct.
/// </typeparam>
/// <remarks>
/// <para>
/// A flat array over <see cref="CellGrid.WorldCellCount"/> using slot-plus-one encoding so a zeroed
/// array reads as absent rather than slot 0. Derived and rebuilt from the table's saved coordinates
/// (<c>05 §3</c>); off-map queries return <see cref="NotResident"/>.
/// </para>
/// </remarks>
public sealed class CellSlotMap<TTag>
{
    /// <summary>What <see cref="Slot"/> answers for a Cell with no row, including off-map.</summary>
    public const int NotResident = Rows.NoSlot;

    private readonly int[] _slots = new int[CellGrid.WorldCellCount];

    private int _count;

    /// <summary>How many Cells currently have a row in this map.</summary>
    public int Count => _count;

    /// <summary>The slot holding a Cell, or <see cref="NotResident"/> — including off-map.</summary>
    public int Slot(Cells east, Cells north) =>
        CellGrid.Contains(east, north)
            ? _slots[CellGrid.Index(east, north)] - 1
            : NotResident;

    /// <summary>
    /// The slot holding a Cell already resolved to a <see cref="CellGrid.Index"/>, or
    /// <see cref="NotResident"/>.
    /// </summary>
    public int SlotAt(int index) => _slots[index] - 1;

    /// <summary>Whether a Cell currently has a resident row.</summary>
    public bool Contains(Cells east, Cells north) => Slot(east, north) != NotResident;

    /// <summary>Records that a Cell's row sits at <paramref name="slot"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The Cell is off the map.</exception>
    public void Add(Cells east, Cells north, int slot)
    {
        if (!CellGrid.Contains(east, north))
        {
            throw new ArgumentOutOfRangeException(
                nameof(east),
                $"Cell ({east.Raw}, {north.Raw}) is off a {CellGrid.WorldCells}-Cell map.");
        }

        int index = CellGrid.Index(east, north);

        if (_slots[index] == 0)
        {
            _count++;
        }

        _slots[index] = slot + 1;
    }

    /// <summary>Removes a Cell from the map in <c>O(1)</c>. Returns true if it was resident.</summary>
    public bool Remove(Cells east, Cells north)
    {
        if (!CellGrid.Contains(east, north))
        {
            return false;
        }

        int index = CellGrid.Index(east, north);

        if (_slots[index] == 0)
        {
            return false;
        }

        _slots[index] = 0;
        _count--;
        return true;
    }

    /// <summary>Clears all entries from the map.</summary>
    public void Clear()
    {
        Array.Clear(_slots);
        _count = 0;
    }

    /// <summary>Rebuilds the map from a table's live rows and saved coordinates.</summary>
    public void Rebuild(Rows rows, Column<Cells> east, Column<Cells> north)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(east);
        ArgumentNullException.ThrowIfNull(north);

        Clear();

        for (int slot = 0; slot < rows.SlotCount; slot++)
        {
            if (rows.IsLive(slot))
            {
                Add(east[slot], north[slot], slot);
            }
        }
    }
}

/// <summary>
/// Table-specific operations on <see cref="CellSlotMap{TTag}"/> for each sparse Cell table.
/// </summary>
public static class CellSlotMap
{
    /// <summary>What <see cref="CellSlotMap{TTag}.Slot"/> answers for a Cell with no row.</summary>
    public const int NotResident = Rows.NoSlot;

    /// <summary>The slot holding a Map Layer Cell, allocating a row if there is none.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The Cell is off the map.</exception>
    public static int Ensure(
        this CellSlotMap<LayerCellTable> map, LayerCellTable cells, Cells east, Cells north)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(cells);

        if (!CellGrid.Contains(east, north))
        {
            throw new ArgumentOutOfRangeException(
                nameof(east),
                $"Cell ({east.Raw}, {north.Raw}) is off a {CellGrid.WorldCells}-Cell map.");
        }

        int existing = map.Slot(east, north);

        if (existing != NotResident)
        {
            return existing;
        }

        int slot = cells.Rows.Resolve(cells.Create(east, north));
        map.Add(east, north, slot);
        return slot;
    }

    /// <summary>Makes every Cell in a rectangle resident in <paramref name="cells"/>.</summary>
    public static void Ensure(
        this CellSlotMap<LayerCellTable> map, LayerCellTable cells, CellRect rect)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(cells);

        CellRect clamped = rect.Clamp();

        for (int north = clamped.North.Raw; north < clamped.NorthEnd.Raw; north++)
        {
            for (int east = clamped.East.Raw; east < clamped.EastEnd.Raw; east++)
            {
                map.Ensure(cells, new Cells(east), new Cells(north));
            }
        }
    }

    /// <summary>Rebuilds the Map Layer Cell residency index from saved coordinates.</summary>
    public static void Rebuild(this CellSlotMap<LayerCellTable> map, LayerCellTable cells)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(cells);
        map.Rebuild(cells.Rows, cells.East, cells.North);
    }

    /// <summary>The District a Cell belongs to, or <c>default</c> when unowned or off-map.</summary>
    public static Handle<District> Of(
        this CellSlotMap<DistrictCellTable> map, DistrictCellTable cells, Cells east, Cells north)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(cells);

        int slot = map.Slot(east, north);
        return slot == NotResident ? default : cells.District[slot];
    }

    /// <summary>Rebuilds the District Cell residency index from saved coordinates.</summary>
    public static void Rebuild(this CellSlotMap<DistrictCellTable> map, DistrictCellTable cells)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(cells);
        map.Rebuild(cells.Rows, cells.East, cells.North);
    }

    /// <summary>How deep a flood would stand on a Cell, or zero where it would not reach.</summary>
    public static int DepthAt(
        this CellSlotMap<FloodCellTable> map, FloodCellTable cells, Cells east, Cells north)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(cells);

        int slot = map.Slot(east, north);
        return slot == NotResident ? 0 : cells.Depth[slot];
    }

    /// <summary>Rebuilds the Flood Cell residency index from saved coordinates.</summary>
    public static void Rebuild(this CellSlotMap<FloodCellTable> map, FloodCellTable cells)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(cells);
        map.Rebuild(cells.Rows, cells.East, cells.North);
    }

    /// <summary>Whether a Cell is covered by water.</summary>
    public static bool IsWet(this CellSlotMap<WaterCellTable> map, Cells east, Cells north)
    {
        ArgumentNullException.ThrowIfNull(map);
        return map.Slot(east, north) != NotResident;
    }

    /// <summary>The Water Body covering a Cell, or <c>default</c> if it is dry.</summary>
    public static Handle<WaterBody> Of(
        this CellSlotMap<WaterCellTable> map, WaterCellTable cells, Cells east, Cells north)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(cells);

        int slot = map.Slot(east, north);
        return slot == NotResident ? default : cells.Body[slot];
    }

    /// <summary>Rebuilds the Water Cell residency index from saved coordinates.</summary>
    public static void Rebuild(this CellSlotMap<WaterCellTable> map, WaterCellTable cells)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(cells);
        map.Rebuild(cells.Rows, cells.East, cells.North);
    }
}
