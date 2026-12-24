namespace Borough.Core.Space;

using Borough.Core.Arithmetic;
using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Rules;
using Borough.Core.Tables;

/// <summary>
/// Water-body hydrology: daily runoff from sealed Cells, two-phase drainage along the water graph,
/// and water-body Bin fitting and capacity calculation.
/// </summary>
public sealed class Hydrology
{
    private readonly World _world;
    private long[] _waterOutflow = [];

    public Hydrology(World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        _world = world;
    }

    /// <summary>
    /// Sheds runoff from sealed Cells into the Water Bodies named by their Catchment. <b>Once a Day.</b>
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>It walks the SEALED Cells and not the map.</b> <see cref="LayerCellTable"/> is sparse
    /// and holds a row only where something happened, so this is proportional to the built city rather
    /// than to <see cref="CellGrid.WorldCellCount"/> — the one whole-map sweep this milestone
    /// did not have to take.
    /// </para>
    /// <para>
    /// <b>Index order is hash-bearing</b>, because two Cells shedding into a body that is nearly full
    /// are separated by which one is met first.
    /// </para>
    /// </remarks>
    internal void RunoffIntoWater(Ticks now)
    {
        if (!_world.Rules.Water.HasBin || _world.Rules.Water.RunoffPerSealedCellPerDay <= 0)
        {
            return;
        }

        Rows<LayerCell> cells = _world.Layers.Cells.Rows;

        for (int slot = 0; slot < cells.SlotCount; slot++)
        {
            if (!cells.IsLive(slot))
            {
                continue;
            }

            int sealed_ = _world.Layers.Cells.Sealing[slot];

            if (sealed_ <= 0)
            {
                continue;
            }

            Handle<WaterBody> body =
                _world.Catchment.At(_world.Layers.Cells.East[slot], _world.Layers.Cells.North[slot]);

            if (!_world.Water.Rows.TryResolve(body, out int into)
                || !_world.Bins.Rows.TryResolve(_world.Water.Bin[into], out int bin))
            {
                continue;
            }

            // Scaled by how much of the Cell is paved, so the authored number is a FULLY sealed Cell's
            // shedding and a Cell half built on sheds half of it. FloorDiv rather than a raw divide --
            // BOR0203 -- and it floors to zero below a thirty-second of a Cell, which is a Cell with
            // almost nothing on it and is the right answer.
            long amount = IntegerMath.FloorDiv(
                (long)sealed_ * _world.Rules.Water.RunoffPerSealedCellPerDay, CellGrid.TilesInCell);

            long space = _world.Bins.SpaceAt(bin);
            amount = amount < space ? amount : space;

            if (amount > 0)
            {
                _world.Deposit(_world.Bins.Rows.At(bin), amount, now);
            }
        }
    }

    /// <summary>
    /// Moves every Water Body's contents one step down the water graph. <b>Once a Day.</b>
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>CONTEXT.md</c> → Water Body, <c>adr/0161</c>, milestone 24 task 6b. <b>A body sheds
    /// <c>exits × [water] outflow_per_exit_per_day</c></b>, and the three behaviours that entry
    /// describes fall out with no taxonomy: <em>a pond has no outflow and fills</em> (zero exits), a
    /// body touching the map's edge sheds along its whole boundary, and a landlocked lake spills
    /// through the single rim Cell it overtops.
    /// </para>
    /// <para>
    /// ⚠ <b>TWO PHASES, and the second one is why.</b> Withdrawing and depositing in one walk lets
    /// water cross two graph edges in a single Day whenever the chain happens to run in ascending slot
    /// order — ***a body's drainage speed would depend on the order the generator happened to find
    /// it***, which is a determinism-preserving bug rather than a determinism bug and therefore the
    /// worse kind. Every body's outflow is measured against the level it started the Day with.
    /// </para>
    /// <para>
    /// ⚠ <b>A full downstream backs the water up, and that is the model rather than a guard.</b> The
    /// amount is capped by the receiving Bin's headroom, so what cannot leave stays where it is —
    /// which is what makes <c>CONTEXT.md</c>'s <em>"nothing is an infinite sink"</em> true of a
    /// <em>chain</em> and not only of one body.
    /// </para>
    /// </remarks>
    internal void DrainWaterBodies(Ticks now)
    {
        if (!_world.Rules.Water.HasBin)
        {
            return;
        }

        int slots = _world.Water.Rows.SlotCount;

        if (_waterOutflow.Length < slots)
        {
            _waterOutflow = new long[slots];
        }

        for (int body = 0; body < slots; body++)
        {
            _waterOutflow[body] = 0;

            if (!_world.Water.Rows.IsLive(body)
                || _world.Water.Exits[body] == 0
                || !_world.Bins.Rows.TryResolve(_world.Water.Bin[body], out int bin))
            {
                continue;
            }

            long rate = (long)_world.Water.Exits[body] * _world.Rules.Water.OutflowPerExitPerDay;
            long level = _world.Bins.LevelAt(bin);
            long leaving = level < rate ? level : rate;

            // Capped by where it is going, so a full body downstream backs the water up rather than
            // destroying it. A body draining off the map has no receiver and no cap.
            if (_world.Water.Rows.TryResolve(_world.Water.Downstream[body], out int into)
                && _world.Bins.Rows.TryResolve(_world.Water.Bin[into], out int receiving))
            {
                long space = _world.Bins.SpaceAt(receiving);
                leaving = leaving < space ? leaving : space;
            }

            _waterOutflow[body] = leaving < 0 ? 0 : leaving;
        }

        for (int body = 0; body < slots; body++)
        {
            long leaving = _waterOutflow[body];

            if (leaving == 0 || !_world.Bins.Rows.TryResolve(_world.Water.Bin[body], out int bin))
            {
                continue;
            }

            _world.Withdraw(_world.Bins.Rows.At(bin), leaving, now);

            if (_world.Water.Rows.TryResolve(_world.Water.Downstream[body], out int into)
                && _world.Bins.Rows.TryResolve(_world.Water.Bin[into], out int receiving))
            {
                _world.Deposit(_world.Bins.Rows.At(receiving), leaving, now);
            }
        }
    }

    internal void FitWaterBins()
    {
        if (!_world.Rules.Water.HasBin)
        {
            return;
        }

        for (int slot = 0; slot < _world.Water.Rows.SlotCount; slot++)
        {
            if (!_world.Water.Rows.IsLive(slot) || !_world.Water.Bin[slot].IsNone)
            {
                continue;
            }

            _world.Water.Bin[slot] = _world.Bins.Create(
                BinOwnerKind.WaterBody,
                _world.Rules.Water.Carries,
                WaterCapacity(_world.Water.CellCount[slot]));
        }
    }

    /// <summary>
    /// What a Water Body of this many Cells holds. <b>Saturating rather than wrapping.</b>
    /// </summary>
    /// <remarks>
    /// ⚠ <b>The product is taken in <c>long</c> because it overflows <c>int</c> on a real world.</b>
    /// The largest body measured on <c>coastal.toml</c> is <b>33,435</b> Cells, so any
    /// <c>capacity_per_cell</c> above about 64,000 would wrap — and the loader's ceiling on that key is
    /// well above it, deliberately, because a capacity is a quantity of a Resource and the Resource's
    /// units are the Ruleset's own.
    /// </remarks>
    private long WaterCapacity(int cells) => (long)cells * _world.Rules.Water.CapacityPerCell;

    /// <summary>The ceiling on a Bin known to be a Water Body's, found from the body that owns it.</summary>
    /// <remarks>
    /// ⚠ <b>It searches the bodies rather than reading the Bin, because a Bin cannot name a Water
    /// Body</b> — <see cref="BinTable.Owner"/> is bound to the Building table, which is
    /// <see cref="BinOwnerKind.District"/>'s constraint arriving at a seventh owner. The table is 14
    /// to 64 rows on a measured world, so the walk is not worth an index.
    /// </remarks>
    internal long WaterCapacityOf(int binSlot)
    {
        for (int body = 0; body < _world.Water.Rows.SlotCount; body++)
        {
            if (_world.Water.Rows.IsLive(body)
                && _world.Bins.Rows.TryResolve(_world.Water.Bin[body], out int owned)
                && owned == binSlot)
            {
                return WaterCapacity(_world.Water.CellCount[body]);
            }
        }

        return 0;
    }
}
