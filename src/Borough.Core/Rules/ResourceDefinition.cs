namespace Borough.Core.Rules;

using Borough.Core.Arithmetic;
using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Space;
using Borough.Core.Tables;

/// <summary>
/// Which family a Resource belongs to. <c>CONTEXT</c> → Resource's one boolean, grown to three.
/// </summary>
/// <remarks>
/// <para>
/// <b>The family is the axis every exception to <em>"it's a Good"</em> turned out to lie on</b>, and
/// it decides three unlike things: how the Resource moves between Districts, whether its Bin has a
/// ceiling, and — once Utilities exist — whether its Bin carries over between periods.
/// </para>
/// <para>
/// <b>The player never sees this word.</b> <c>CONTEXT</c> → Resource is explicit that Resource is a
/// mechanism-level term and the player sees the families by their own names, because a food chain and
/// a power grid are different things to think about even when they are the same thing to compute.
/// </para>
/// </remarks>
public enum ResourceFamily : byte
{
    /// <summary>Not declared. A Ruleset carrying this failed to load.</summary>
    None = 0,

    /// <summary>Moves between Districts as a Shipment — a Vehicle, on the Road Graph, in the traffic.</summary>
    Good = 1,

    /// <summary>Flows along the District adjacency graph. No Vehicle, no congestion.</summary>
    Utility = 2,

    /// <summary>
    /// A conserved stock that flows without transport, and the only Resource with no inter-District
    /// movement at all.
    /// </summary>
    /// <remarks>
    /// <b>Conserved means never created or destroyed inside the city</b> (<c>adr/0024</c>), the
    /// Outside Connection being its only source and sink. That is a property no other family has —
    /// flour legitimately becomes bread — and it is why the loader refuses a Rule whose money terms do
    /// not balance. Its Bin is <b>unbounded</b>: no physical ceiling exists, and a finite one would
    /// mean a Business too full of money to be paid.
    /// </remarks>
    Money = 3,

    /// <summary>
    /// Worker-time at a Business's premises, deposited by present workers and spent by its Rules.
    /// </summary>
    /// <remarks>
    /// It never moves, is never traded and has no market. Its Bin is unbounded, because a
    /// Business's posts already cap how many workers deposit, and it must declare a shelf life,
    /// which is the only thing that bounds it (<c>plans/private-production-and-labour.md</c>).
    /// </remarks>
    Labour = 4,

    /// <summary>
    /// A Professional Service: made from labour and delivered without a Vehicle.
    /// </summary>
    /// <remarks>
    /// It is never stocked, so no Bin holds it. A firm buys it through a <c>pool</c> input from the
    /// provider it keeps under contract (<c>adr/0179</c>), and the buyer must stand within the
    /// service's reach of that provider.
    /// </remarks>
    Service = 5,
}

/// <summary>
/// How far a buyer may stand from a Professional Service provider, in free-flow minutes.
/// </summary>
/// <remarks>
/// <c>default</c> is no reach, which every non-service Resource has.
/// </remarks>
public readonly record struct ServiceReach(int Minutes)
{
    /// <summary>A remotely delivered service, which reaches any distance.</summary>
    public static ServiceReach Unlimited => new(int.MaxValue);

    /// <summary>Whether this reach covers any distance.</summary>
    public bool IsUnlimited => Minutes == int.MaxValue;
}

/// <summary>
/// How long a Resource keeps before it spoils: <see cref="Cycles"/> cycles of
/// <see cref="CycleTicks"/> each.
/// </summary>
/// <remarks>
/// A unit deposited during a cycle spoils at the boundary <see cref="Cycles"/> boundaries later, so it
/// lives between <c>Cycles − 1</c> and <c>Cycles</c> whole cycles. The error is one cycle, a constant
/// fraction of the shelf life. <c>default</c> means the Resource keeps for ever.
/// <para>
/// Each block of <see cref="StaggerRows"/> adjacent expiry rows is offset one Tick from the block before
/// it, so a city's rows age on different Ticks and no single Tick carries the whole sweep. Blocks keep
/// each Tick's walk sequential in memory. Slots are saved state, so the offset survives a reload.
/// </para>
/// </remarks>
public readonly record struct ShelfLife(ulong CycleTicks, int Cycles)
{
    /// <summary>The most cycles a Resource may declare. Every expiring Bin stores this many buckets.</summary>
    public const int MaxCycles = 4;

    /// <summary>How many adjacent expiry rows share one boundary Tick.</summary>
    public const int StaggerRows = 64;

    /// <summary>Whether the Resource spoils at all.</summary>
    public bool Expires => Cycles > 0;

    /// <summary>Whether <paramref name="tick"/> is a cycle boundary for the expiry row in <paramref name="row"/>.</summary>
    public bool IsBoundary(Ticks tick, int row) => Expires && tick.Raw % CycleTicks == Phase(row);

    /// <summary>The Tick within each cycle on which the expiry row in <paramref name="row"/> ages.</summary>
    public ulong Phase(int row) => (ulong)IntegerMath.FloorDiv(row, StaggerRows) % CycleTicks;
}

/// <summary>
/// Everything a single <c>[[resource]]</c> declaration states, held together in one record indexed
/// by <c>ResourceId.Raw - 1</c>.
/// </summary>
/// <summary>Whether a Utility keeps stock between Days.</summary>
public enum UtilityStorage : byte
{
    None = 0,
    Reserve = 1,
}

/// <param name="Family">Whether this Resource is a Good, Money, a Service, a Utility, or Labour.</param>
/// <param name="Need">Which Need this Resource feeds, or <see cref="Need.None"/>.</param>
/// <param name="Reach">How far this service reaches, or <c>default</c> when not a service.</param>
/// <param name="Storage">Whether a delivered Utility keeps a reserve between Days.</param>
/// <param name="LinkPerCrossing">Delivered Utility link capacity per road crossing, or zero.</param>
/// <param name="LossPerRoadTile">Delivered Utility loss per road Tile, or zero.</param>
/// <param name="ImportPerConnection">Maximum daily import per Outside Connection, or zero.</param>
/// <param name="ShelfLife">How long stock keeps before spoiling, or <c>default</c> when eternal.</param>
/// <param name="Key">Content hash of the authored name for reload identity, or zero when positional.</param>
public readonly record struct ResourceDefinition(
    ResourceFamily Family,
    Need Need = Need.None,
    ServiceReach Reach = default,
    UtilityStorage Storage = UtilityStorage.None,
    int LinkPerCrossing = 0,
    int LossPerRoadTile = 0,
    int ImportPerConnection = 0,
    ShelfLife ShelfLife = default,
    ulong Key = 0)
{
    /// <summary>Whether this Resource is a Utility delivered over a road network.</summary>
    public bool IsDeliveredUtility => LinkPerCrossing > 0;
}
