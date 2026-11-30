using Borough.Core.Entities;
using Borough.Core.Space;

namespace Borough.Tests.Space;

public sealed class CellSlotMapTests
{
    [Fact]
    public void Add_guards_bounds_and_duplicate_count_and_remove_clears_in_O1()
    {
        var map = new CellSlotMap<DistrictCellTable>();
        Assert.Equal(0, map.Count);
        Assert.Equal(CellSlotMap.NotResident, map.Slot(new Cells(0), new Cells(0)));
        Assert.Equal(CellSlotMap.NotResident, map.Slot(new Cells(-1), new Cells(0)));
        Assert.Equal(CellSlotMap.NotResident, map.Slot(new Cells(CellGrid.WorldCells), new Cells(0)));

        Assert.Throws<ArgumentOutOfRangeException>(() => map.Add(new Cells(-1), new Cells(0), 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => map.Add(new Cells(0), new Cells(CellGrid.WorldCells), 0));

        var east = new Cells(4);
        var north = new Cells(7);
        map.Add(east, north, 0);
        Assert.Equal(1, map.Count);
        Assert.Equal(0, map.Slot(east, north));
        Assert.True(map.Contains(east, north));

        // Overwriting an already-resident Cell does not double-count.
        map.Add(east, north, 5);
        Assert.Equal(1, map.Count);
        Assert.Equal(5, map.Slot(east, north));

        Assert.True(map.Remove(east, north));
        Assert.Equal(0, map.Count);
        Assert.Equal(CellSlotMap.NotResident, map.Slot(east, north));
        Assert.False(map.Remove(east, north));
        Assert.False(map.Remove(new Cells(-1), new Cells(0)));
    }

    [Fact]
    public void Rebuild_reconstructs_map_from_live_rows_only()
    {
        var world = new World(1000);
        var d = world.Districts.Create(new Cells(1), new Cells(1));
        var a = world.DistrictCells.Create(new Cells(1), new Cells(2), d);
        var b = world.DistrictCells.Create(new Cells(3), new Cells(4), d);
        world.DistrictCells.Rows.Free(a);

        var map = new CellSlotMap<DistrictCellTable>();
        map.Add(new Cells(10), new Cells(10), 99);
        map.Rebuild(world.DistrictCells);

        Assert.Equal(1, map.Count);
        Assert.Equal(CellSlotMap.NotResident, map.Slot(new Cells(1), new Cells(2)));
        Assert.Equal(CellSlotMap.NotResident, map.Slot(new Cells(10), new Cells(10)));
        Assert.Equal(world.DistrictCells.Rows.Resolve(b), map.Slot(new Cells(3), new Cells(4)));
    }
}
