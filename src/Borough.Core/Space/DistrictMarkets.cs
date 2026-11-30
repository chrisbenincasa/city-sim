using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Rules;
using Borough.Core.Tables;

namespace Borough.Core.Space;

/// <summary>
/// One seller in a market row: the Bin holding the stock, and the Business it belongs to.
/// </summary>
/// <remarks>
/// <b>Both, because a purchase settles both legs</b> — the Good leaves the Bin and the money enters
/// the Business's balance, and <c>BinTable.Owner</c> cannot carry the second (<c>adr/0114</c>: it is
/// a <c>Handle&lt;Building&gt;</c> and a Business leaves it unset). ***One seller with two custodians
/// is what <c>adr/0139</c>'s correction refused***, so the pair travels together rather than being
/// looked up twice.
/// </remarks>
/// <param name="Bin">The Bin slot holding the offered stock.</param>
/// <param name="Business">The Business slot that owns it, and is paid.</param>
public readonly record struct Offer(int Bin, int Business);

/// <summary>
/// What a market row's sellers are holding: everything on offer, and the largest single offer.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two numbers, because a market that is not a store answers two different questions and this
/// build answered both with a third quantity that was structurally zero.</b> <c>adr/0139</c> moved
/// the stock out to the sellers and left the Pool's own Bin empty for ever; three call sites went on
/// reading a level off <em>something</em>, and each of them read a different something. See
/// <c>adr/0171</c>, which is the record of what a market's level IS.
/// </para>
/// <para>
/// ⚠ <b><see cref="Held"/> is what the market HOLDS and <see cref="Largest"/> is what it can SERVE,
/// and substituting either for the other is a defect rather than an approximation.</b>
/// <c>RuleEngine.Buy</c> takes a whole batch from ONE seller, so a row whose four sellers hold three
/// units each can serve a batch of three and not a batch of five — the sum says otherwise and would
/// wake a buyer nobody in that market can fill. Pricing is the opposite case: what a District is
/// carrying is the sum, and a market of four small sellers is not scarce.
/// </para>
/// </remarks>
/// <param name="Held">The sum of every seller's stock — the cover a price divides by.</param>
/// <param name="Largest">The biggest single seller's stock — the budget a wake may spend.</param>
public readonly record struct Offered(long Held, long Largest);

/// <summary>
/// Where a purchase looks: a District's market row for a Good, and the sellers standing in it.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two lookups rather than one, because a purchase asks two questions and neither answer was
/// reachable.</b> <c>World.FindDistrictPoolBin</c> is a full walk of the join — fine for opening a
/// Pool and repricing it once a Day, and <see cref="DistrictPoolTable"/>'s own remark says the hot
/// path arrives with the purchase and owes an index. That is the first half. The second half has
/// never existed at all: <c>adr/0139</c> makes a <c>pool</c> term resolve to <em>one seller's Bin</em>
/// and calls a District's sellers <em>"a list"</em>, and there is no path from a District to the
/// Businesses in it — <see cref="DistrictTable"/> has two columns and <c>BusinessTable</c> has no
/// District.
/// </para>
/// <para>
/// <b>⚠ <c>(derived AND rebuilt)</c>, rebuilt whole and lazily, which is <see cref="ZonedLots"/>'s
/// shape and its argument.</b> Membership changes only where a Business's stock Bins change
/// (<c>World.FitBusiness</c> and <c>World.UnfitBusiness</c> are the two chokepoints), where a Pool row
/// is opened or retired, or where the watershed moves a boundary — once a Day, at most
/// <c>[districts] migrate_cells</c> Cells. None of those is the per-Tick churn of a city, so an
/// invalidation flag costs one <c>O(n)</c> pass on the next query rather than one per event.
/// ***Rebuilding whole cannot drift the way incremental maintenance can***, which is the property
/// that matters here: a seller silently missing from a list is a shop nobody can buy from, and no
/// invariant would ever say so.
/// </para>
/// <para>
/// <b>The rebuild is a counting sort, so its order is recoverable from saved state</b> —
/// <see cref="ZonedLots"/>'s own reason. Entries land in ascending Business-slot order within each
/// market row regardless of the order Businesses were created, so a load reproduces this
/// <em>exactly</em>. A seller draw over it is therefore stable across save and reload, which a
/// creation-ordered structure would not be the moment the free list recycled a slot.
/// </para>
/// <para>
/// ⚠ <b>A seller is a Bin and not a Business, and that is forced rather than tidy.</b> A Business may
/// sell several Goods and would need one <c>next</c> per Good to be threaded directly; one Bin is
/// exactly one <c>(Business, Good)</c>, so the Bin is the element whose cardinality matches the
/// question. It is also what a purchase actually wants — <c>adr/0139</c> resolves a term to a Bin.
/// </para>
/// <para>
/// ⚠ <b>Its cost is <em>measurable</em> and this build does not measure it.</b> <c>adr/0139</c> is
/// explicit that the per-firing seller lookup is unmeasured and that <c>adr/0043</c> binds: no
/// document may cite it as decided until a number exists. What is established here is only
/// <em>where</em> the lookup goes. <c>plans/0013</c> owes a row with a <b>measured</b> multiplicand,
/// and the fallback if it does not fit is named in that record — an index on the market row, which is
/// this — rather than a return to a shared store.
/// </para>
/// </remarks>
public sealed class DistrictMarkets
{
    /// <summary>What <see cref="Row"/> answers when a District has no market for a Resource.</summary>
    public const int NoRow = Rows.NoSlot;

    // Slot-plus-one encoded, so a cleared array reads as "no market" rather than as row zero --
    // DistrictResidency's encoding and its reason.
    private int[] _rows = [];

    private int _stride;

    private int[] _starts = [];

    private int[] _cursor = [];

    private int[] _entries = [];

    private int[] _owners = [];

    // The reverse of _entries: which market row a Bin is offered in, slot-plus-one encoded. It is
    // what World.RingMarket asks on every deposit -- a seller's stock Bin does not know its Business
    // (BinTable.Owner is a Building handle and is unset for one), so the walk back would otherwise be
    // over the whole Business table. plans/0044 names this lookup as one the purchase owes.
    private int[] _marketOf = [];

    /// <summary>
    /// A market row's OWN Bin back to its row — the mirror of <see cref="_marketOf"/>, which maps a
    /// <em>seller's</em> Bin.
    /// </summary>
    /// <remarks>
    /// 🔴 <b>The two answer different questions and conflating them cost milestone 26 task 6 an
    /// afternoon.</b> <see cref="_marketOf"/> answers <em>which market is this stock offered in</em>,
    /// which is what a seller's deposit asks. This answers <em>which row is this the Bin of</em>,
    /// which is what a <b>blocked buyer</b> asks — because <c>adr/0167</c> parks a buyer on the market
    /// row's Bin and never on a seller's, so the wait target is the one Bin <see cref="_marketOf"/>
    /// deliberately does not contain. ***A reverse index built for one direction reads as broken from
    /// the other, rather than as absent.***
    /// </remarks>
    private int[] _poolOf = [];

    // Each market row's largest seller stock, and how many sellers hold exactly that much. Kept
    // current by Moved on every level write, so a purchase or a wake reads it without walking the
    // row. The count lets a sale by one of several tied sellers leave the maximum standing.
    private long[] _largest = [];

    private int[] _atLargest = [];

    private bool _stale = true;
    private ulong _version = 1;

    /// <summary>Monotonic version incremented whenever market topology is invalidated.</summary>
    public ulong Version => _version;

    /// <summary>Marks the index out of date. The next query rebuilds it.</summary>
    public void Invalidate()
    {
        _stale = true;
        _version++;
    }

    /// <summary>
    /// The <see cref="DistrictPoolTable"/> row for a District's Good, or <see cref="NoRow"/>.
    /// </summary>
    public int Row(World world, int districtSlot, ResourceId resource)
    {
        ArgumentNullException.ThrowIfNull(world);

        Ensure(world);

        if (districtSlot < 0 || resource.Raw == 0 || resource.Raw >= _stride)
        {
            return NoRow;
        }

        int index = (districtSlot * _stride) + resource.Raw;

        return index < _rows.Length ? _rows[index] - 1 : NoRow;
    }

    /// <summary>How many sellers stand in one market row.</summary>
    public int SellerCount(World world, int poolRow)
    {
        ArgumentNullException.ThrowIfNull(world);

        Ensure(world);

        return poolRow < 0 || poolRow + 1 >= _starts.Length
            ? 0
            : _starts[poolRow + 1] - _starts[poolRow];
    }

    /// <summary>One seller in a market row, by ordinal.</summary>
    public Offer Seller(World world, int poolRow, int ordinal)
    {
        ArgumentNullException.ThrowIfNull(world);

        Ensure(world);

        int start = _starts[poolRow];

        if (ordinal < 0 || ordinal >= _starts[poolRow + 1] - start)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ordinal),
                ordinal,
                "there is no seller at that ordinal in this market row. Ask SellerCount first: an "
                + "empty market is a District nobody sells that Good in, which is a shortage rather "
                + "than an error.");
        }

        return new Offer(_entries[start + ordinal], _owners[start + ordinal]);
    }

    /// <summary>What the sellers standing in one market row are holding.</summary>
    /// <remarks>
    /// <para>
    /// <b>Derived on the ask rather than carried on the row.</b> A seller's Bin moves on every firing,
    /// so a cached total would be a column whose writer is not on the path that changes it — which is
    /// exactly the shape <c>DerivedRebuildAuditTests</c> exists to catch. The walk is bounded by the
    /// sellers in one District's row for one Good, and both callers are rare: a Day-boundary reprice
    /// and a wake.
    /// </para>
    /// <para>
    /// ⚠ <b>An empty row returns zeroes and that is not the same as no row.</b> A District nobody
    /// sells that Good in is a shortage, and <see cref="Offered.Largest"/> of zero is what stops a
    /// wake spending a budget the market has not got.
    /// </para>
    /// </remarks>
    public Offered Stock(World world, int poolRow)
    {
        ArgumentNullException.ThrowIfNull(world);

        Ensure(world);

        if (poolRow < 0 || poolRow + 1 >= _starts.Length)
        {
            return default;
        }

        long held = 0;
        long largest = 0;

        for (int at = _starts[poolRow]; at < _starts[poolRow + 1]; at++)
        {
            long level = world.Bins.LevelAt(_entries[at]);

            held += level;

            if (level > largest)
            {
                largest = level;
            }
        }

        return new Offered(held, largest);
    }

    /// <summary>The largest stock any one seller in a market row holds.</summary>
    /// <remarks>
    /// Equal to <see cref="Stock"/>'s <see cref="Offered.Largest"/>, read in constant time. A buyer
    /// needing more than this cannot be served by anyone in the row.
    /// </remarks>
    public long Largest(World world, int poolRow)
    {
        ArgumentNullException.ThrowIfNull(world);

        Ensure(world);

        return poolRow < 0 || poolRow >= _largest.Length ? 0 : _largest[poolRow];
    }

    /// <summary>Records that a Bin's level moved, keeping its market row's largest stock current.</summary>
    /// <remarks>
    /// Called by every write that can change a seller's level: a deposit, a withdrawal and spoilage.
    /// A stale index is left alone, because the rebuild reads every level afresh.
    /// </remarks>
    public void Moved(World world, int binSlot, long before, long after)
    {
        ArgumentNullException.ThrowIfNull(world);

        if (_stale || binSlot < 0 || binSlot >= _marketOf.Length || before == after)
        {
            return;
        }

        int row = _marketOf[binSlot] - 1;

        if (row < 0)
        {
            return;
        }

        if (after > _largest[row])
        {
            _largest[row] = after;
            _atLargest[row] = 1;
        }
        else if (after == _largest[row])
        {
            _atLargest[row]++;
        }
        else if (before == _largest[row] && --_atLargest[row] == 0)
        {
            Measure(world, row);
        }
    }

    /// <summary>
    /// The market row a Bin is offered in, or <see cref="NoRow"/> if it is nobody's stock.
    /// </summary>
    /// <remarks>
    /// <b>What a deposit asks.</b> <c>adr/0139</c> has a blocked buyer wait on the market row and a
    /// seller's deposit ring it, and a deposit arrives holding one Bin slot and nothing else.
    /// </remarks>
    public int MarketOf(World world, int binSlot)
    {
        ArgumentNullException.ThrowIfNull(world);

        Ensure(world);

        return binSlot >= 0 && binSlot < _marketOf.Length ? _marketOf[binSlot] - 1 : NoRow;
    }

    /// <summary>
    /// The market row a Bin <em>is</em>, or <see cref="NoRow"/> if it is not a Pool's own Bin.
    /// </summary>
    /// <remarks>
    /// <b>What a blocked buyer asks, and it is not <see cref="MarketOf"/>.</b> A Rule short of a
    /// pooled Good waits on the market row's Bin (<c>adr/0167</c>), so reading a wait list back into
    /// <c>(District, Good)</c> goes through here. ⚠ <b>Passing a market Bin to <see cref="MarketOf"/>
    /// returns <see cref="NoRow"/> and looks exactly like <em>nobody is hungry</em></b>, which is how
    /// milestone 26 task 6 measured zero demand in a world with 390 starving Rules.
    /// </remarks>
    public int PoolRowOf(World world, int binSlot)
    {
        ArgumentNullException.ThrowIfNull(world);

        Ensure(world);

        return binSlot >= 0 && binSlot < _poolOf.Length ? _poolOf[binSlot] - 1 : NoRow;
    }

    /// <summary>Rebuilds both lookups from the Pool rows and the Businesses standing in them.</summary>
    public void Rebuild(World world)
    {
        ArgumentNullException.ThrowIfNull(world);

        RebuildRows(world);
        RebuildSellers(world);

        _stale = false;
    }

    private void RebuildRows(World world)
    {
        _stride = world.Rules.ResourceCount + 1;

        int needed = world.Districts.Rows.SlotCount * _stride;

        if (_rows.Length < needed)
        {
            _rows = new int[needed];
        }

        Array.Clear(_rows);

        if (_poolOf.Length < world.Bins.Rows.SlotCount)
        {
            _poolOf = new int[world.Bins.Rows.SlotCount];
        }

        Array.Clear(_poolOf);

        DistrictPoolTable pools = world.DistrictPools;

        for (int row = 0; row < pools.Rows.SlotCount; row++)
        {
            if (!pools.Rows.IsLive(row)
                || !world.Districts.Rows.TryResolve(pools.District[row], out int districtSlot)
                || !world.Bins.Rows.TryResolve(pools.Bin[row], out int bin))
            {
                continue;
            }

            _rows[(districtSlot * _stride) + world.Bins.Resource[bin].Raw] = row + 1;
            _poolOf[bin] = row + 1;
        }
    }

    private void RebuildSellers(World world)
    {
        int buckets = world.DistrictPools.Rows.SlotCount + 1;

        if (_starts.Length < buckets)
        {
            _starts = new int[buckets];
            _cursor = new int[buckets];
        }

        Array.Clear(_starts);

        int businesses = world.Businesses.Rows.SlotCount;
        int total = 0;

        // Counting sort, pass one, counted into starts[row + 1] so the prefix sum below turns the
        // same array into the runs without a second buffer -- ZonedLots' idiom exactly.
        for (int slot = 0; slot < businesses; slot++)
        {
            int districtSlot = DistrictOf(world, slot);

            if (districtSlot < 0)
            {
                continue;
            }

            for (Handle<Bin> at = world.Businesses.BinHead[slot]; !at.IsNone;)
            {
                int bin = world.Bins.Rows.Resolve(at);
                at = world.Bins.OwnerNext[bin];

                int row = OfferedIn(world, districtSlot, bin);

                if (row >= 0)
                {
                    _starts[row + 1]++;
                    total++;
                }
            }
        }

        for (int row = 1; row < buckets; row++)
        {
            _starts[row] += _starts[row - 1];
        }

        if (_entries.Length < total)
        {
            _entries = new int[total];
            _owners = new int[total];
        }

        if (_marketOf.Length < world.Bins.Rows.SlotCount)
        {
            _marketOf = new int[world.Bins.Rows.SlotCount];
        }

        Array.Clear(_marketOf);
        Array.Copy(_starts, _cursor, buckets);

        // Pass two, walking Business slots ascending again, so each run comes out in slot order.
        for (int slot = 0; slot < businesses; slot++)
        {
            int districtSlot = DistrictOf(world, slot);

            if (districtSlot < 0)
            {
                continue;
            }

            for (Handle<Bin> at = world.Businesses.BinHead[slot]; !at.IsNone;)
            {
                int bin = world.Bins.Rows.Resolve(at);
                at = world.Bins.OwnerNext[bin];

                int row = OfferedIn(world, districtSlot, bin);

                if (row >= 0)
                {
                    _owners[_cursor[row]] = slot;
                    _entries[_cursor[row]++] = bin;
                    _marketOf[bin] = row + 1;
                }
            }
        }

        if (_largest.Length < buckets - 1)
        {
            _largest = new long[buckets - 1];
            _atLargest = new int[buckets - 1];
        }

        for (int row = 0; row < buckets - 1; row++)
        {
            Measure(world, row);
        }
    }

    private void Measure(World world, int row)
    {
        long largest = 0;
        int at = 0;

        for (int entry = _starts[row]; entry < _starts[row + 1]; entry++)
        {
            long level = world.Bins.LevelAt(_entries[entry]);

            if (level > largest)
            {
                largest = level;
                at = 1;
            }
            else if (level == largest)
            {
                at++;
            }
        }

        _largest[row] = largest;
        _atLargest[row] = at;
    }

    /// <summary>
    /// The District a Business stands in, or <see cref="Rows.NoSlot"/> if it stands nowhere.
    /// </summary>
    /// <remarks>
    /// <b>Premises, then Lot, then Cell, then the residency index</b> — the chain
    /// <c>RuleEngine.Emit</c> already walks for a Map emission, and the one
    /// <see cref="DistrictResidency.Of"/>'s own remark says a Building's District goes through.
    /// ⚠ <b>An <em>unpremised</em> Business stands in no District and therefore sells nothing</b>
    /// (<c>adr/0142</c>), which is the right answer rather than a gap: its stock was destroyed with
    /// its tenancy and all it holds is its balance.
    /// </remarks>
    private static int DistrictOf(World world, int businessSlot)
    {
        if (!world.Businesses.Rows.IsLive(businessSlot)
            || !world.Buildings.Rows.TryResolve(
                world.Businesses.Building[businessSlot], out int buildingSlot)
            || !world.Lots.Rows.TryResolve(world.Buildings.Lot[buildingSlot], out int lotSlot))
        {
            return Rows.NoSlot;
        }

        Handle<District> district = world.DistrictsInCells.Of(
            world.DistrictCells,
            CellGrid.ToCells(world.Lots.East[lotSlot]),
            CellGrid.ToCells(world.Lots.North[lotSlot]));

        return world.Districts.Rows.TryResolve(district, out int districtSlot)
            ? districtSlot
            : Rows.NoSlot;
    }

    /// <summary>
    /// The market row a Business's Bin is offered in, or <see cref="Rows.NoSlot"/> if it is not stock.
    /// </summary>
    /// <remarks>
    /// <b>A Good the Business itself owns, and nothing else.</b> A balance is conserved and is not
    /// merchandise; an <c>owner = "occupant"</c> Bin belongs to the Household living there and hangs
    /// off <c>HouseholdTable</c> rather than here; a premises Bin is the landlord's. So the test is
    /// the owner kind the Bin was created with plus the Resource's family, and
    /// <c>adr/0139</c>'s <em>"a <c>local</c> output is the Building's to keep, a <c>pool</c> output is
    /// the Building's to sell"</em> needs no third state: ***in this build a Business-owned Good Bin
    /// IS the offer***, which is why <c>rulesets/provisioned.toml</c>'s <c>stock</c> Rule writes
    /// <c>local</c> and its header says so.
    /// </remarks>
    private int OfferedIn(World world, int districtSlot, int bin)
    {
        ResourceId resource = world.Bins.Resource[bin];

        if (world.Bins.OwnerKind[bin] != BinOwnerKind.Business
            || world.Rules.Family(resource) != ResourceFamily.Good)
        {
            return Rows.NoSlot;
        }

        return _rows[(districtSlot * _stride) + resource.Raw] - 1;
    }

    private void Ensure(World world)
    {
        if (_stale)
        {
            Rebuild(world);
        }
    }
}
