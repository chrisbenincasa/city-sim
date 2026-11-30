using Borough.Core.Arithmetic;
using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Space;

namespace Borough.Tests.Space;

/// <summary>
/// The explicitly maintained Lot spatial index behind <see cref="LotSubdivider"/> and spatial queries.
/// </summary>
public sealed class LotResidencyTests
{
    [Fact]
    public void A_lot_crossing_a_cell_edge_is_found_from_the_next_cell()
    {
        var world = new World(1000);
        int lot = Lot(world, east: 28, north: 4, wide: 8);
        Lot(world, east: 200, north: 200, wide: 4);

        Assert.Equal([lot], Near(world, 34, 4, 35, 5));
    }

    [Fact]
    public void Near_is_read_only_and_does_not_lazily_rebuild_unregistered_lots()
    {
        var world = new World(1000);
        _ = world.Lots.Create(new Tiles(10), new Tiles(10), LotTable.Housing,
            wide: new Tiles(4), deep: new Tiles(4));

        Assert.Equal(0, world.LotsInCells.EntryCount);
        Assert.Empty(Near(world, 12, 12, 13, 13));
        Assert.Equal(0, world.LotsInCells.EntryCount);

        world.LotsInCells.Rebuild(world.Lots);
        Assert.Equal(1, world.LotsInCells.EntryCount);
        Assert.Equal([0], Near(world, 12, 12, 13, 13));
    }

    [Fact]
    public void Remove_and_update_maintain_entries_in_O1_without_stale_growth()
    {
        var world = new World(1000);
        int first = Lot(world, east: 10, north: 10, wide: 4);
        Assert.Equal(1, world.LotsInCells.EntryCount);

        world.Lots.ParcelEastQ16[first] = Fixed.FromInt(80);
        world.Lots.ParcelNorthQ16[first] = Fixed.FromInt(80);
        world.Lots.East[first] = new Tiles(80);
        world.Lots.North[first] = new Tiles(80);
        world.LotsInCells.Update(world.Lots, first);

        Assert.Equal(1, world.LotsInCells.EntryCount);
        Assert.Empty(Near(world, 10, 10, 14, 14));
        Assert.Equal([first], Near(world, 80, 80, 84, 84));

        world.LotsInCells.Remove(first);
        world.Lots.Rows.Free(world.Lots.Rows.At(first));
        Assert.Equal(0, world.LotsInCells.EntryCount);
        Assert.Empty(Near(world, 80, 80, 84, 84));

        int second = Lot(world, east: 12, north: 12, wide: 4);
        Assert.Equal(first, second);
        Assert.Equal(1, world.LotsInCells.EntryCount);
        Assert.Equal([second], Near(world, 10, 10, 16, 16));
    }

    [Fact]
    public void Repeated_add_and_remove_keeps_entry_count_exact()
    {
        var world = new World(1000);
        Lot(world, east: 0, north: 0, wide: 4);
        for (int i = 0; i < 1000; i++)
        {
            int lot = Lot(world, east: 40, north: 40, wide: 4);
            world.LotsInCells.Remove(lot);
            world.Lots.Rows.Free(world.Lots.Rows.At(lot));
        }

        Assert.Equal(1, world.LotsInCells.EntryCount);
        Assert.Empty(Near(world, 40, 40, 44, 44));
    }

    [Fact]
    public void A_rebuild_answers_as_the_maintained_index_did()
    {
        var world = new World(1000);
        Lot(world, east: 5, north: 5, wide: 30);
        Lot(world, east: 70, north: 5, wide: 6);
        int freed = Lot(world, east: 90, north: 90, wide: 6);
        world.LotsInCells.Remove(freed);
        world.Lots.Rows.Free(world.Lots.Rows.At(freed));
        int[] maintained = Near(world, 0, 0, 120, 120);

        world.LotsInCells.Rebuild(world.Lots);

        Assert.Equal(maintained, Near(world, 0, 0, 120, 120));
    }

    private static int Lot(World world, int east, int north, int wide)
    {
        int slot = world.Lots.Rows.Resolve(world.Lots.Create(new Tiles(east), new Tiles(north), LotTable.Housing,
            wide: new Tiles(wide), deep: new Tiles(4)));
        world.LotsInCells.Add(world.Lots, slot);
        return slot;
    }

    private static int[] Near(World world, long west, long south, long east, long north)
    {
        var found = new List<int>();
        foreach (int slot in world.LotsInCells.Near(world.Lots, west, south, east, north)) { found.Add(slot); }
        found.Sort();
        return [.. found];
    }
}
