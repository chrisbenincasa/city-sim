namespace Borough.Core.Entities;

using Borough.Core.Instruments;
using Borough.Core.Quantities;
using Borough.Core.Rules;
using Borough.Core.Tables;

/// <summary>The mechanism that moved a unit of Money, as <see cref="MoneySettlement"/> counts it.</summary>
/// <remarks>
/// The first fourteen members cross the treasury's edge and map one to one onto
/// <see cref="TreasuryFlows"/>. The rest move money between members, or across the Outside's edge
/// without touching the treasury.
/// </remarks>
public enum MoneyChannel : byte
{
    /// <summary>Citizen income tax withheld at a payday.</summary>
    IncomeTax,

    /// <summary>Profit tax taken off Businesses' tills at the Day boundary.</summary>
    ProfitTax,

    /// <summary>A <c>[[policy]]</c> transfer or charge into the treasury.</summary>
    PolicyToTreasury,

    /// <summary>A Bin Rule output naming <c>global</c>.</summary>
    RuleToTreasury,

    /// <summary>Rent paid to the city as Landowner.</summary>
    RentToTreasury,

    /// <summary>A Utility tariff paid when a drawing Rule fires.</summary>
    UtilityTariff,

    /// <summary>A <c>[[policy]]</c> transfer out of the treasury.</summary>
    PolicyFromTreasury,

    /// <summary>A Bin Rule input naming <c>global</c>.</summary>
    RuleFromTreasury,

    /// <summary>A subsidy award.</summary>
    Subsidy,

    /// <summary>A service Building's <c>placement_cost</c>, paid to the Outside.</summary>
    PlacementSpend,

    /// <summary>Road Upkeep, paid to the Outside.</summary>
    UpkeepSpend,

    /// <summary>A demolition's price, paid to the displaced.</summary>
    DemolitionCompensation,

    /// <summary>A zone-raised Business's <c>opening_grant</c>.</summary>
    OpeningGrant,

    /// <summary>Delivered Utility units imported at an Outside Connection.</summary>
    UtilityImport,

    /// <summary>A Hinterland paying a Business for exported Goods.</summary>
    ExportProceeds,

    /// <summary>A Bin Rule buying Goods or a service from a Hinterland.</summary>
    Import,

    /// <summary>A Lot's land price, paid by the buyer to the seller or the treasury.</summary>
    LandSale,

    /// <summary>A construction charge, paid to the Outside.</summary>
    ConstructionCharge,

    /// <summary>A wage, net of income tax.</summary>
    Wage,

    /// <summary>An owner's draw on a Business's surplus.</summary>
    OwnerDraw,

    /// <summary>A Household buying Goods over the counter.</summary>
    Trade,

    /// <summary>Tuition paid to a school.</summary>
    Tuition,

    /// <summary>Rent paid to a private Landowner.</summary>
    Rent,

    /// <summary>A <c>[[policy]]</c> transfer that names neither side <c>global</c>.</summary>
    PolicyTransfer,

    /// <summary>A parent Household's share passed to a departing child's.</summary>
    Endowment,

    /// <summary>A dissolving Household's balance passed to the treasury.</summary>
    Estate,

    /// <summary>A Household's band paid into a Business it founds.</summary>
    BusinessFounding,

    /// <summary>Money issued at founding: the treasury's opening balance and a founding endowment.</summary>
    Issuance,

    /// <summary>The balance an arriving Household carries in.</summary>
    Arrival,

    /// <summary>The balance a departing Household or Business carries out.</summary>
    Departure,

    /// <summary>A bankrupt Business's till, written off.</summary>
    BankruptcyWriteOff,

    /// <summary>A razed Business's till, written off.</summary>
    RazeWriteOff,

    /// <summary>The number of channels. Not a channel.</summary>
    Count,
}

/// <summary>
/// Whose rent arrears a credit settles, if anyone's (<c>L16</c>: arrears are settled where income
/// lands).
/// </summary>
public readonly record struct ArrearsPayer
{
    private ArrearsPayer(BinOwnerKind kind, int slot)
    {
        Kind = kind;
        Slot = slot;
    }

    /// <summary>Settle nobody's arrears.</summary>
    public static ArrearsPayer None => default;

    /// <summary><see cref="BinOwnerKind.Household"/>, <see cref="BinOwnerKind.Business"/> or none.</summary>
    public BinOwnerKind Kind { get; }

    /// <summary>The payer's row in its own table.</summary>
    public int Slot { get; }

    /// <summary>Settles a Household's arrears.</summary>
    public static ArrearsPayer Household(int slot) => new(BinOwnerKind.Household, slot);

    /// <summary>Settles a Business's arrears.</summary>
    public static ArrearsPayer Business(int slot) => new(BinOwnerKind.Business, slot);
}

/// <summary>
/// A reader's position in <see cref="MoneySettlement"/>'s flow accounting. The default value is
/// unopened, and the first read opens it.
/// </summary>
public struct TreasuryFlowCursor
{
    /// <summary>One more than the reader's index; zero means unopened.</summary>
    internal int Reader;

    /// <summary>Whether a read has opened this cursor.</summary>
    public readonly bool IsOpen => Reader != 0;
}

/// <summary>
/// Every movement of Money between Bins, across the Outside's edge, and off the books. The sole
/// writer of <see cref="MoneySupplyTable.Issued"/>.
/// </summary>
/// <remarks>
/// <para>
/// Each entry point keeps the exact sequence of <see cref="World.Withdraw"/> and
/// <see cref="World.Deposit"/> calls its callers made by hand. Both drain wait lists, so splitting or
/// merging them would change who wakes and move the State Hash.
/// </para>
/// <para>
/// The flow accounting is not simulation state. It is neither saved nor hashed, and nothing in a
/// Tick reads it. Amounts accumulate per channel into an open Tick, which closes when a later Tick
/// records or when <see cref="CloseTick"/> runs at the end of <c>Simulation.Step</c>. Each reader
/// holds a cursor and sees the sum and the busiest Tick since its own last read, so two readers
/// never take each other's flows. Storage is fixed by the channel count and the number of readers
/// opened (<c>adr/0006</c>).
/// </para>
/// </remarks>
public sealed class MoneySettlement
{
    private const int Channels = (int)MoneyChannel.Count;

    private readonly World _world;

    private readonly long[] _closed = new long[Channels];
    private readonly long[] _open = new long[Channels];
    private readonly long[] _peakEver = new long[Channels];
    private Ticks _openTick;

    private long[] _readerBase = [];
    private long[] _readerPeak = [];
    private long[] _readerTaken = [];
    private int _readers;

    internal MoneySettlement(World world)
    {
        _world = world;
    }

    /// <summary>Everything moved through <paramref name="channel"/> since the world was built.</summary>
    public long Cumulative(MoneyChannel channel) => _closed[(int)channel] + _open[(int)channel];

    /// <summary>Moves Money from one Bin to another: withdraw, deposit, record, then settle.</summary>
    /// <param name="from">The paying Bin.</param>
    /// <param name="to">The receiving Bin.</param>
    /// <param name="amount">The amount. Zero still drains both wait lists.</param>
    /// <param name="channel">The mechanism.</param>
    /// <param name="tick">The Tick being run.</param>
    /// <param name="settle">Whose arrears the credit settles.</param>
    internal void Transfer(
        Handle<Bin> from, Handle<Bin> to, long amount, MoneyChannel channel, Ticks tick,
        ArrearsPayer settle = default)
    {
        _world.Withdraw(from, amount, tick);
        _world.Deposit(to, amount, tick);
        Record(channel, amount, tick);
        Settle(settle, tick);
    }

    /// <summary>
    /// Moves one debit against two credits that sum to it: the payee's net and a levy into
    /// <paramref name="levyBin"/>.
    /// </summary>
    /// <remarks>
    /// The levy's deposit is skipped when the levy is zero. The payee's deposit is not, even at zero.
    /// </remarks>
    internal void TransferWithLevy(
        Handle<Bin> from, Handle<Bin> to, long gross, MoneyChannel channel,
        Handle<Bin> levyBin, long levy, MoneyChannel levyChannel, Ticks tick)
    {
        _world.Withdraw(from, gross, tick);
        _world.Deposit(to, gross - levy, tick);
        Record(channel, gross - levy, tick);

        if (levy > 0)
        {
            _world.Deposit(levyBin, levy, tick);
            Record(levyChannel, levy, tick);
        }
    }

    /// <summary>Pays the Outside from a Bin, taking the amount out of the money supply.</summary>
    internal void PayOutside(Handle<Bin> from, long amount, MoneyChannel channel, Ticks tick)
    {
        _world.Withdraw(from, amount, tick);
        _world.MoneySupply.Issued[MoneySupplyTable.Slot] -= new Money(amount);
        Record(channel, amount, tick);
    }

    /// <summary>
    /// Takes Money paid to the Outside out of the money supply, where the paying Bin moves through
    /// the caller's own <see cref="World.Withdraw"/>.
    /// </summary>
    /// <remarks>
    /// A Bin Rule settles every term's Bin in one pass, so its import's withdrawal is one delta
    /// among the Rule's others and cannot be paired with this call.
    /// </remarks>
    internal void LeaveOutside(long amount, MoneyChannel channel, Ticks tick)
    {
        _world.MoneySupply.Issued[MoneySupplyTable.Slot] -= new Money(amount);
        Record(channel, amount, tick);
    }

    /// <summary>Receives Money from the Outside into a Bin, issuing it into the money supply.</summary>
    internal void ReceiveOutside(
        Handle<Bin> to, long amount, MoneyChannel channel, Ticks tick, ArrearsPayer settle = default)
    {
        _world.Deposit(to, amount, tick);
        _world.MoneySupply.Issued[MoneySupplyTable.Slot] += new Money(amount);
        Record(channel, amount, tick);
        Settle(settle, tick);
    }

    /// <summary>
    /// Takes a Bin's whole level out of the money supply, leaving the Bin untouched for the caller to
    /// free.
    /// </summary>
    /// <remarks>
    /// The caller must call this before freeing the Bin, because a freed row reads zero.
    /// </remarks>
    /// <returns>The amount written off.</returns>
    internal long WriteOff(int binSlot, MoneyChannel channel, Ticks tick)
    {
        long level = _world.Bins.LevelAt(binSlot);

        _world.MoneySupply.Issued[MoneySupplyTable.Slot] -= new Money(level);
        Record(channel, level, tick);

        return level;
    }

    /// <summary>
    /// Counts Money that a caller moved through its own <see cref="World.Withdraw"/> and
    /// <see cref="World.Deposit"/> calls, where one call per transfer cannot express the moves.
    /// </summary>
    internal void Record(MoneyChannel channel, long amount, Ticks tick)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);

        if (tick != _openTick)
        {
            CloseTick();
            _openTick = tick;
        }

        _open[(int)channel] += amount;
    }

    /// <summary>Closes the open Tick, folding its amounts into every reader's interval.</summary>
    /// <remarks>Closing twice with nothing recorded between is closing once.</remarks>
    internal void CloseTick()
    {
        for (int channel = 0; channel < Channels; channel++)
        {
            long amount = _open[channel];

            for (int reader = 0; reader < _readers; reader++)
            {
                int at = (reader * Channels) + channel;
                long unread = amount - _readerTaken[at];

                if (unread > _readerPeak[at])
                {
                    _readerPeak[at] = unread;
                }

                _readerTaken[at] = 0;
            }

            if (amount == 0)
            {
                continue;
            }

            _closed[channel] += amount;
            _open[channel] = 0;

            if (amount > _peakEver[channel])
            {
                _peakEver[channel] = amount;
            }
        }
    }

    /// <summary>
    /// Reads every channel's flow since this cursor's last read, opening the cursor if it is new.
    /// </summary>
    /// <remarks>
    /// A new cursor reads everything since the world was built. A read part-way through a Tick
    /// includes what that Tick has moved so far, and the rest arrives on the next read.
    /// </remarks>
    /// <param name="cursor">The reader's position, advanced by the read.</param>
    /// <param name="flows">One entry per <see cref="MoneyChannel"/>.</param>
    public void Read(ref TreasuryFlowCursor cursor, Span<MoneyFlow> flows)
    {
        if (flows.Length < Channels)
        {
            throw new ArgumentException(
                $"a read fills {Channels} channels and was given room for {flows.Length}.",
                nameof(flows));
        }

        if (cursor.Reader == 0 || cursor.Reader > _readers)
        {
            cursor.Reader = Open();
        }

        int first = (cursor.Reader - 1) * Channels;

        for (int channel = 0; channel < Channels; channel++)
        {
            int at = first + channel;
            long total = _closed[channel] + _open[channel];
            long unread = _open[channel] - _readerTaken[at];
            long peak = unread > _readerPeak[at] ? unread : _readerPeak[at];

            flows[channel] = new MoneyFlow(total - _readerBase[at], peak);

            _readerBase[at] = total;
            _readerPeak[at] = 0;
            _readerTaken[at] = _open[channel];
        }
    }

    /// <summary>Reads the treasury's fourteen channels since this cursor's last read.</summary>
    public TreasuryFlows ReadTreasury(ref TreasuryFlowCursor cursor)
    {
        Span<MoneyFlow> flows = stackalloc MoneyFlow[Channels];

        Read(ref cursor, flows);

        return new TreasuryFlows(
            flows[(int)MoneyChannel.IncomeTax].Sum,
            flows[(int)MoneyChannel.ProfitTax].Sum,
            flows[(int)MoneyChannel.PolicyToTreasury].Sum,
            flows[(int)MoneyChannel.RuleToTreasury].Sum,
            flows[(int)MoneyChannel.RentToTreasury].Sum,
            flows[(int)MoneyChannel.PolicyFromTreasury].Sum,
            flows[(int)MoneyChannel.RuleFromTreasury].Sum,
            flows[(int)MoneyChannel.Subsidy].Sum,
            flows[(int)MoneyChannel.PlacementSpend].Sum,
            flows[(int)MoneyChannel.UpkeepSpend].Sum,
            flows[(int)MoneyChannel.DemolitionCompensation].Sum,
            flows[(int)MoneyChannel.OpeningGrant].Sum,
            flows[(int)MoneyChannel.UtilityImport].Sum,
            flows[(int)MoneyChannel.UtilityTariff].Sum);
    }

    private int Open()
    {
        int reader = _readers++;
        int size = _readers * Channels;

        Array.Resize(ref _readerBase, size);
        Array.Resize(ref _readerPeak, size);
        Array.Resize(ref _readerTaken, size);

        Array.Copy(_peakEver, 0, _readerPeak, reader * Channels, Channels);

        return reader + 1;
    }

    private void Settle(ArrearsPayer settle, Ticks tick)
    {
        if (settle.Kind == BinOwnerKind.Household)
        {
            _world.Arrears.SettleHousehold(settle.Slot, tick);
        }
        else if (settle.Kind == BinOwnerKind.Business)
        {
            _world.Arrears.SettleBusiness(settle.Slot, tick);
        }
    }
}
