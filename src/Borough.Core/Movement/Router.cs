using Borough.Core.Quantities;
using Borough.Core.Space;

namespace Borough.Core.Movement;

/// <summary>
/// One journey question: the cost of getting from one Address to another in one mode.
/// </summary>
/// <param name="Mode">How the journey is made.</param>
/// <param name="From">Where it starts.</param>
/// <param name="To">Where it ends.</param>
/// <param name="Crossing">What reaching the other side of a Segment costs a pedestrian.</param>
/// <param name="Ceiling">
/// The most the caller accepts. <see cref="TravelTime.Impassable"/> means no ceiling.
/// </param>
/// <param name="RecordPath">Whether the caller needs the Arcs crossed as well as the cost.</param>
public readonly record struct RouteQuery(
    TravelMode Mode, Address From, Address To, TravelTime Crossing, TravelTime Ceiling, bool RecordPath);

/// <summary>
/// The simulation's single routing seam: every engine's journey question passes through here.
/// </summary>
/// <remarks>
/// <para>
/// <b>An answer is a function of the Road Graph and the whole query, and nothing else.</b> The
/// cache is keyed on every input of <see cref="WalkRouting.Cost"/> and flushed whenever
/// <see cref="RoadGraph.Version"/> moves, so a hit returns the bits a fresh search would. That is
/// what keeps the cache, the batch and the worker count invisible to the State Hash.
/// </para>
/// <para>
/// <b>Batches fill the cache and the serial code reads it.</b> A caller enqueues the queries it is
/// about to ask, <see cref="RunBatch"/> answers the misses on worker threads, and the coordinator
/// stores them in enqueue order. The caller's own serial pass then asks the same questions and hits.
/// Workers only read the cache and the graph, so <c>threads=1</c> and <c>threads=8</c> run the same
/// serial code over the same answers.
/// </para>
/// <para>
/// <b>Serial use only, outside <see cref="RunBatch"/>.</b> One Router serves one World and every
/// engine on it, and engines run one at a time.
/// </para>
/// </remarks>
public sealed class Router
{
    // Sized for a commute batch of 128 Trips of three Legs with room to spare, and for paths across a
    // large city. Host memory only, never saved: 8,192 entries hold about 8 MB of Arc slots.
    private const int CacheEntries = 8192;
    private const int CachePathLimit = 256;

    private readonly RoadGraph _graph;
    private readonly WalkScratch _serial = new();
    private readonly RouteCache _cache =
        new(CacheEntries, CachePathLimit, RouteStaleness.Exact, RouteEviction.Lru);
    private readonly RouteBatch _batch = new();
    private int[] _path = [];
    private int _workerCount = 1;

    /// <param name="graph">The Road Graph every query is asked of.</param>
    public Router(RoadGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        _graph = graph;
    }

    /// <summary>How many threads answer a batch, from 1 to 8. One answers it inline.</summary>
    public int WorkerCount
    {
        get => _workerCount;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 8);
            _workerCount = value;
        }
    }

    /// <summary>The cache, for its counters.</summary>
    public RouteCache Cache => _cache;

    /// <summary>Serial queries answered from the cache.</summary>
    internal long Served { get; private set; }

    /// <summary>Serial queries the cache could not answer, so searched on the calling thread.</summary>
    internal long Searched { get; private set; }

    /// <summary>
    /// The cost of a journey, or <see cref="TravelTime.Impassable"/> when there is no route or every
    /// route costs more than <paramref name="maxCost"/>.
    /// </summary>
    /// <remarks>
    /// Pass a ceiling only where the caller treats a cost above it exactly as it treats no route.
    /// Within the ceiling the answer is the unbounded answer.
    /// </remarks>
    public TravelTime Cost(
        TravelMode mode, Address from, Address to, TravelTime crossing, TravelTime? maxCost = null,
        RouteWork? work = null) =>
        Resolve(new RouteQuery(mode, from, to, crossing, maxCost ?? TravelTime.Impassable, false),
            work, out _);

    /// <summary>The cost of a journey and the Arcs it crosses, origin first.</summary>
    /// <remarks>
    /// <paramref name="arcs"/> is empty when the journey crosses no Arc, including when it has no
    /// route, and stays valid only until the next call on this Router.
    /// </remarks>
    public TravelTime Route(
        TravelMode mode, Address from, Address to, TravelTime crossing, out ReadOnlySpan<int> arcs,
        RouteWork? work = null) =>
        Resolve(new RouteQuery(mode, from, to, crossing, TravelTime.Impassable, true), work, out arcs);

    /// <summary>Empties the batch buffer.</summary>
    internal void BeginBatch() => _batch.Clear();

    /// <summary>Adds a query to the batch; its index reads the answer after <see cref="RunBatch"/>.</summary>
    internal int Enqueue(in RouteQuery query, RouteWork? work = null) => _batch.Add(query, work);

    /// <summary>
    /// Answers every batched query the cache cannot, on <see cref="WorkerCount"/> threads, then
    /// stores the answers and folds their search counters in enqueue order.
    /// </summary>
    /// <returns>How many queries needed a search.</returns>
    internal int RunBatch()
    {
        _cache.Synchronize(_graph);
        return _batch.Run(_graph, _cache, _workerCount);
    }

    /// <summary>A batched query's answer, valid until the next <see cref="BeginBatch"/>.</summary>
    internal TravelTime BatchCost(int index) => _batch.CostAt(index);

    /// <summary>The batch buffer, for tests that need to hold a worker back.</summary>
    internal RouteBatch Batch => _batch;

    private TravelTime Resolve(RouteQuery query, RouteWork? work, out ReadOnlySpan<int> arcs)
    {
        if (!Cacheable(query))
        {
            _serial.Work = work;
            TravelTime direct = Search(_graph, query, _serial);
            arcs = default;
            return direct;
        }

        _cache.Synchronize(_graph);
        RouteKey key = KeyOf(query);

        if (_cache.TryLookup(_graph, key, query.Ceiling, query.RecordPath, out int slot, out TravelTime cost))
        {
            _cache.Touch(slot);
            Served++;
            if (work is not null) { work.Requests++; }
            arcs = query.RecordPath ? _cache.PathAt(slot) : default;
            return cost;
        }

        _cache.CountMiss();
        Searched++;
        _serial.Work = work;
        cost = Search(_graph, query, _serial);
        int length = query.RecordPath ? CopyPath(_serial, ref _path) : 0;
        arcs = _path.AsSpan(0, length);
        _cache.Store(_graph, key, cost, _serial.Capped, query.Ceiling, arcs, query.RecordPath);
        return cost;
    }

    internal static TravelTime Search(RoadGraph graph, in RouteQuery query, WalkScratch scratch) =>
        WalkRouting.Cost(graph, query.Mode, query.From, query.To, query.Crossing, scratch,
            query.RecordPath, query.Ceiling.IsImpassable ? null : query.Ceiling);

    /// <summary>Copies the last search's Arcs into <paramref name="into"/>, growing it, and returns the count.</summary>
    internal static int CopyPath(WalkScratch scratch, ref int[] into)
    {
        int length = scratch.Arrived == WalkScratch.NoNode ? 0 : scratch.ArcsTo(scratch.Arrived, []);
        if (length <= 0) { return 0; }
        if (into.Length < length) { into = new int[length]; }
        scratch.ArcsTo(scratch.Arrived, into);
        return length;
    }

    // Same-Segment journeys are closed form and missing endpoints refuse at once, so neither is
    // worth an entry that could displace a real search.
    internal static bool Cacheable(in RouteQuery query) =>
        query.From.Exists && query.To.Exists && query.From.Segment != query.To.Segment;

    internal static RouteKey KeyOf(in RouteQuery query) => new(
        Pack(query.From),
        Pack(query.To),
        (1UL << 63)
            | ((ulong)(uint)query.Crossing.Raw << 24)
            | ((ulong)query.To.Side << 16)
            | ((ulong)query.From.Side << 8)
            | (byte)query.Mode);

    private static ulong Pack(Address address) =>
        ((ulong)(uint)address.Segment << 32) | (uint)address.Offset.Raw;
}
