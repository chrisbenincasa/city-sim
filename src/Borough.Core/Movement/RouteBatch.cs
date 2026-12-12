using Borough.Core.Quantities;
using Borough.Core.Space;

namespace Borough.Core.Movement;

// Host scratch, never saved or hashed. Workers read the Road Graph and the cache and write only
// their own entries; the coordinator alone stores answers and folds counters, in enqueue order.
internal sealed class RouteBatch
{
    private const int MaxWorkers = 8;
    private const int MinimumParallel = 8;

    private RouteQuery[] _queries = [];
    private RouteWork?[] _works = [];
    private TravelTime[] _cost = [];
    private bool[] _capped = [];
    private bool[] _searched = [];
    private int[][] _arcs = [];
    private int[] _arcCount = [];
    private int[] _relaxed = [];
    private long[] _tally = [];
    private int _count;
    private int _next;

    private readonly WalkScratch[] _scratch = new WalkScratch[MaxWorkers];
    private readonly RouteWork[] _workerTally = new RouteWork[MaxWorkers];
    private readonly ParallelOptions[] _options = new ParallelOptions[MaxWorkers + 1];
    private readonly Action<int> _execute;
    private RoadGraph? _graph;
    private RouteCache? _cache;
    private int _workers;

    // Searches, Settled, Pops, Pushes.
    private const int TallyWidth = 4;

    internal RouteBatch()
    {
        for (int i = 0; i < MaxWorkers; i++)
        {
            _scratch[i] = new WalkScratch();
            _workerTally[i] = new RouteWork();
            _scratch[i].Work = _workerTally[i];
        }

        _execute = Execute;
    }

    internal int Count => _count;
    internal Action<int>? WorkerStarting { get; set; }
    internal Action<int>? WorkerCompleted { get; set; }

    internal void Clear() => _count = 0;

    internal int Add(in RouteQuery query, RouteWork? work)
    {
        if (_count == _queries.Length) { Grow(_count == 0 ? 64 : _count * 2); }
        _queries[_count] = query;
        _works[_count] = work;
        return _count++;
    }

    internal TravelTime CostAt(int index) => _cost[index];

    internal int Run(RoadGraph graph, RouteCache cache, int workers)
    {
        if (_count == 0) { return 0; }

        _graph = graph;
        _cache = cache;
        _workers = workers;
        _next = 0;

        // Scheduling overhead has no useful work to amortize in a tiny batch.
        if (workers == 1 || _count < MinimumParallel) { _execute(0); }
        else { Parallel.For(0, workers, _options[workers] ??= new() { MaxDegreeOfParallelism = workers }, _execute); }

        _graph = null;
        _cache = null;
        return Commit(graph, cache);
    }

    private void Execute(int worker)
    {
        WorkerStarting?.Invoke(worker);
        WalkScratch scratch = _scratch[worker];
        RouteWork tally = _workerTally[worker];

        // Claimed one at a time rather than strided: answers do not depend on which thread computes
        // them, and a car Leg costs far more than the walks beside it.
        for (int i = Interlocked.Increment(ref _next) - 1; i < _count; i = Interlocked.Increment(ref _next) - 1)
        { Answer(i, scratch, tally); }

        WorkerCompleted?.Invoke(worker);
    }

    private void Answer(int i, WalkScratch scratch, RouteWork tally)
    {
        ref readonly RouteQuery query = ref _queries[i];
        _searched[i] = false;
        _arcCount[i] = 0;

        if (!Router.Cacheable(query))
        {
            _cost[i] = Router.Search(_graph!, query, scratch);
            return;
        }

        if (_cache!.TryLookup(_graph!, Router.KeyOf(query), query.Ceiling, query.RecordPath, out _, out TravelTime cached))
        {
            _cost[i] = cached;
            return;
        }

        tally.Reset();
        _cost[i] = Router.Search(_graph!, query, scratch);
        _capped[i] = scratch.Capped;
        _relaxed[i] = scratch.Relaxed;
        if (query.RecordPath) { _arcCount[i] = Router.CopyPath(scratch, ref _arcs[i]); }

        int at = i * TallyWidth;
        _tally[at] = tally.Searches;
        _tally[at + 1] = tally.Settled;
        _tally[at + 2] = tally.Pops;
        _tally[at + 3] = tally.Pushes;
        _searched[i] = true;
    }

    private int Commit(RoadGraph graph, RouteCache cache)
    {
        int searched = 0;

        for (int i = 0; i < _count; i++)
        {
            if (!_searched[i]) { continue; }
            searched++;
            ref readonly RouteQuery query = ref _queries[i];
            cache.Store(graph, Router.KeyOf(query), _cost[i], _capped[i], query.Ceiling,
                _arcs[i].AsSpan(0, _arcCount[i]), query.RecordPath);

            if (_works[i] is not { } work) { continue; }
            int at = i * TallyWidth;

            // The serial pass that reads this answer counts the request; the search is counted here.
            if (_tally[at] > 0)
            {
                work.StartingSearch(graph, query.Mode, query.From, query.To);
                work.FinishedSearch(_relaxed[i]);
            }

            work.Searches += _tally[at];
            work.Settled += _tally[at + 1];
            work.Pops += _tally[at + 2];
            work.Pushes += _tally[at + 3];
        }

        return searched;
    }

    private void Grow(int length)
    {
        int old = _queries.Length;
        Array.Resize(ref _queries, length);
        Array.Resize(ref _works, length);
        Array.Resize(ref _cost, length);
        Array.Resize(ref _capped, length);
        Array.Resize(ref _searched, length);
        Array.Resize(ref _arcs, length);
        Array.Resize(ref _arcCount, length);
        Array.Resize(ref _relaxed, length);
        Array.Resize(ref _tally, length * TallyWidth);
        for (int i = old; i < length; i++) { _arcs[i] = []; }
    }
}
