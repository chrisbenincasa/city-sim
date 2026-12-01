using Borough.Core.Quantities;
using Borough.Core.Space;

namespace Borough.Core.Movement;

/// <summary>
/// The reusable state of one walk search: tentative costs, a visit stamp, and a binary heap.
/// </summary>
/// <remarks>
/// <para>
/// <b>Arrays beside the search rather than a <c>[Table]</c>, and the test is disposition rather than
/// shape</b> — the same call <see cref="RoadArcs"/> and <c>CellResidency</c> make. This is storage
/// that is never saved and never hashed, so it cannot have the defect <c>BOR0901</c> exists to
/// detect. It is scratch: discarded logically at the start of every query.
/// </para>
/// <para>
/// <b>Grown to the largest graph seen and never shrunk</b>, which is the posture the Rule engine's
/// scratch buffers take. Bounded by the size of the world rather than by elapsed time, so
/// <c>adr/0006</c> is satisfied structurally rather than by an invariant watching it.
/// </para>
/// <para>
/// <b>One instance per caller, never shared across threads.</b> Tick Phase 4 is <em>permitted
/// parallel</em>, and a shared scratch would make the result depend on which thread reached it
/// first — a divergence rather than a race, which is the failure mode <c>adr/0004</c> says is worst
/// because the tools report success.
/// </para>
/// </remarks>
public sealed partial class WalkScratch
{
    public RouteWork? Work { get; set; }

    private TravelTime[] _distance = [];
    private int[] _stamp = [];
    private bool[] _settled = [];

    private TravelTime[] _heapCost = [];
    private int[] _heapNode = [];
    private int _heapCount;

    private int _generation;
    private int _nodes;

    /// <summary>Whether this search is recording predecessors. See <see cref="Begin"/>.</summary>
    private bool _recording;

    /// <summary>The Arc a node was reached by, valid only where the stamp is current.</summary>
    private int[] _via = [];

    /// <summary>The node a node was reached from, or <see cref="NoNode"/> at a seed.</summary>
    /// <remarks>
    /// <b>Both the Arc and the node it came from, rather than the Arc alone.</b> An Arc knows its
    /// target and its Segment but not its source — a node's Arcs are a contiguous slice on the node,
    /// so recovering the source from an Arc index would mean searching the adjacency backwards. Two
    /// arrays is the cheaper half of that trade and it is paid only when recording.
    /// </remarks>
    private int[] _previous = [];

    /// <summary>The end of a path — the seed a walk back through predecessors stops at.</summary>
    public const int NoNode = -1;

    /// <summary>There is no route to read: the node was never settled, or nothing was recorded.</summary>
    /// <remarks>
    /// <b>Distinct from a length of zero, which is a real answer.</b> A seed node is reached by no
    /// Segments at all, and that is the correct route for a journey that begins where it ends.
    /// </remarks>
    public const int NoPath = -1;

    /// <summary>How many nodes the last search relaxed. For a test, and for a cost report.</summary>
    public int Relaxed { get; private set; }

    /// <summary>
    /// Which of <see cref="Search"/>'s two targets the answer came through, or <see cref="NoNode"/>.
    /// </summary>
    /// <remarks>
    /// <b>The route ends somewhere specific and the cost does not say where.</b> A walk leaves its
    /// Segment by either endpoint and enters the destination's by either, so <see cref="Search"/>
    /// returns the cheapest of four combinations — and a caller wanting the path needs to know which
    /// one won before it can walk the predecessors back. A walk never asks; a vehicle does, because
    /// the Segment it arrives on decides which side of the road it parks.
    /// </remarks>
    /// <remarks>
    /// 🔴 ⚠ <b>It is the one thing on this scratch that no generation stamp protects, and it is why
    /// <see cref="Forget"/> exists.</b> Every other reader here — <see cref="CostTo"/>,
    /// <see cref="PathTo"/>, <see cref="ArcsTo"/> — is guarded by <c>_stamp[node] == _generation</c>,
    /// so a query that runs reads nothing an older query wrote. This is a scalar with no node to stamp,
    /// and <see cref="Begin"/> is not where it is cleared, because <b>the failure is a query that never
    /// calls <see cref="Begin"/> at all</b>.
    /// </remarks>
    public int Arrived { get; private set; } = NoNode;

    /// <summary>
    /// Discards the last search's <see cref="Arrived"/>, so a caller that does not search reads
    /// <see cref="NoNode"/> rather than somebody else's destination.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>This closes a defect in which a vehicle drove a route belonging to a different
    /// Traveller.</b> <see cref="WalkRouting.Cost"/> answers five cases without searching — the two
    /// Addresses share a Segment, either Segment is gone, either refuses the mode, or the two sit in
    /// different components — and <see cref="TripEngine"/> reads <see cref="Arrived"/> straight
    /// afterwards to record the drive route. On those five paths it was reading <b>the previous
    /// journey's</b>, and the route it wrote was a real route to the wrong place, complete with the
    /// per-Segment volume that <c>adr/0041</c> attributes along it.
    /// </para>
    /// <para>
    /// ⚠ <b>It presented as a save/reload divergence and is not one.</b> A reloaded world gets a fresh
    /// engine, whose scratch has never searched, so it read <see cref="NoNode"/> and took the correct
    /// branch while the world that had been running took the stale one — which
    /// <c>FactorioTests</c> reported as <c>05 §4</c> invariant 6 failing. ***The simulation was not a
    /// function of the World***, and the save was innocent. The same two-line diagnosis is
    /// <c>plans/0003</c>'s.
    /// </para>
    /// <para>
    /// ⚠ <b>A generation stamp on <see cref="Arrived"/> would NOT have fixed it</b>, which is why this
    /// is a call the caller makes rather than a guard this type can enforce alone: the generation is
    /// bumped by <see cref="Begin"/>, and the whole defect is the path where <see cref="Begin"/> is
    /// never reached, so the stale value and the stale generation would agree.
    /// </para>
    /// </remarks>
    public void Forget()
    {
        Arrived = NoNode;
        Capped = false;
    }

    /// <summary>
    /// Whether the last query answered <see cref="TravelTime.Impassable"/> because every route
    /// costs more than its ceiling, rather than because no route exists.
    /// </summary>
    /// <remarks>
    /// A capped answer is a lower bound, not a cost: the route may exist at a price above the
    /// ceiling. <see cref="Router"/> caches it as one, so a later query with a higher ceiling searches
    /// again instead of reading a refusal it never earned.
    /// </remarks>
    public bool Capped { get; private set; }

    internal void Cap() => Capped = true;

    /// <summary>
    /// Clears the state for a graph of <paramref name="nodeCount"/> nodes.
    /// </summary>
    /// <remarks>
    /// <b>A stamp rather than a clear, which is what keeps a query proportional to the part of the
    /// graph it touches.</b> Zeroing the distance array would make every walk between two
    /// neighbouring Buildings cost a pass over all ~30,000 nodes — turning the cheapest query in the
    /// city into the most expensive one, and doing it invisibly, since the answer would still be
    /// right. Instead each entry records the generation that wrote it, and an entry from an older
    /// generation reads as unvisited.
    /// </remarks>
    public void Begin(int nodeCount, bool recordPath = false)
    {
        if (Work is { } work) { work.Searches++; }
        _recording = recordPath;

        if (recordPath && _via.Length < nodeCount)
        {
            _via = new int[nodeCount];
            _previous = new int[nodeCount];
        }

        if (_distance.Length < nodeCount)
        {
            _distance = new TravelTime[nodeCount];
            _stamp = new int[nodeCount];
            _settled = new bool[nodeCount];
            _heapCost = new TravelTime[nodeCount + 1];
            _heapPriority = new long[nodeCount + 1];
            _heapNode = new int[nodeCount + 1];
        }

        _directed = false;
        _nodes = nodeCount;
        _heapCount = 0;
        Relaxed = 0;

        // The stamps are never cleared, so the counter has to be the thing that cannot collide. At
        // the ceiling the array is wiped once and the count restarts — a cost paid every two billion
        // searches, which is the alternative to a per-query clear and is the reason this is correct
        // rather than merely fast.
        if (_generation == int.MaxValue)
        {
            Array.Clear(_stamp);
            _generation = 0;
        }

        _generation++;
    }

    /// <summary>Opens the search at a node with a starting cost — the walk out to an endpoint.</summary>
    public void Seed(int node, TravelTime cost) => Relax(node, cost, NoNode, NoNode);

    /// <summary>
    /// Runs the search and returns the cheapest total to either destination endpoint, or
    /// <see cref="TravelTime.Impassable"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Destination-directed search uses a consistent lower bound toward both endpoints. Equal-cost
    /// predecessors and arrivals retain Dijkstra's ordering; zero-cost Arcs use Dijkstra directly.
    /// </para>
    /// <para>
    /// <b>The stopping rule is the standard one and is worth stating, because a walk search is
    /// otherwise unbounded on a connected graph.</b> Every Arc cost is non-negative, so once the
    /// cheapest unsettled node already costs at least as much as the best complete answer, nothing
    /// remaining can improve it. Without that the search settles the whole city to answer a question
    /// about two adjacent streets.
    /// </para>
    /// <para>
    /// <b>Ties break on the node slot</b>, which is what makes the result identical across runs. Two
    /// equal-cost frontier nodes are a coin toss the heap would otherwise resolve by insertion order,
    /// and insertion order is a function of the allocation history of the graph.
    /// </para>
    /// </remarks>
    /// <param name="graph">The Road Graph to search.</param>
    /// <param name="mode">Which subgraph to traverse.</param>
    /// <param name="targetA">One endpoint of the destination Segment.</param>
    /// <param name="targetB">The other.</param>
    /// <param name="inA">What it costs to walk in from <paramref name="targetA"/>.</param>
    /// <param name="inB">What it costs to walk in from <paramref name="targetB"/>.</param>
    /// <param name="maxCost">
    /// The most the caller will accept, or <c>null</c> for no ceiling. Any answer above it is
    /// <see cref="TravelTime.Impassable"/> with <see cref="Capped"/> set. Below it the search, its
    /// answer, <see cref="Arrived"/> and the recorded path are identical to the unbounded search,
    /// because the ceiling only stops pops the unbounded stopping rule would also have refused to use.
    /// </param>
    public TravelTime Search(
        RoadGraph graph, TravelMode mode, int targetA, int targetB, TravelTime inA, TravelTime inB,
        TravelTime? maxCost = null)
    {
        ArgumentNullException.ThrowIfNull(graph);

        RoadNodeTable nodes = graph.Nodes;
        RoadArcs arcs = graph.Arcs;

        Direct(graph, mode, targetA, targetB, inA, inB);
        TravelTime best = TravelTime.Impassable;
        TravelTime cheapestEntry = inA < inB ? inA : inB;
        TravelTime ceiling = maxCost ?? TravelTime.Impassable;
        bool cut = false;

        Arrived = NoNode;
        Capped = false;

        while (_heapCount > 0)
        {
            TravelTime cost = _heapCost[0];
            int node = _heapNode[0];
            long priority = _heapPriority[0];

            if (Work is { } popped) { popped.Pops++; }
            PopRoot();

            if (_settled[node])
            {
                continue;
            }

            if (_directed && priority > best.Raw) { break; }

            // A consistent heuristic pops in priority order and never overestimates, so every
            // answer still reachable costs at least this priority.
            if (_directed && priority > ceiling.Raw) { cut = true; break; }
            _settled[node] = true;
            Relaxed++;
            if (Work is { } settled) { settled.Settled++; }

            if (node == targetA && BetterArrival(node, cost + inA, best))
            {
                best = cost + inA;
                Arrived = node;
            }

            if (node == targetB && BetterArrival(node, cost + inB, best))
            {
                best = cost + inB;
                Arrived = node;
            }

            // Nothing still on the frontier can beat what we already hold.
            if (!_directed && !best.IsImpassable && cost + cheapestEntry >= best)
            {
                break;
            }

            if (!_directed && cost + cheapestEntry > ceiling)
            {
                cut = true;
                break;
            }

            int start = nodes.ArcStart[node];
            int count = nodes.ArcCount[node];

            for (int i = start; i < start + count; i++)
            {
                if (!arcs.Admits(i, mode))
                {
                    continue;
                }

                TravelTime step = arcs.TimeFor(i, mode);

                if (step.IsImpassable)
                {
                    continue;
                }

                Relax(arcs.Target[i], cost + step, i, node);
            }
        }

        if (best > ceiling)
        {
            Capped = cut || !best.IsImpassable;
            Arrived = NoNode;
            return TravelTime.Impassable;
        }

        return best;
    }

    /// <summary>
    /// Settles every node reachable from whatever was seeded, in <paramref name="mode"/>, and leaves
    /// the costs behind for <see cref="CostTo"/> to read.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The same search as <see cref="Search"/> with the stopping rule removed, which is exactly
    /// what a matrix row is.</b> A one-to-all fill and a point-to-point query are the same algorithm
    /// differing only in when they are allowed to stop, so this shares the heap, the stamp and the
    /// distance array rather than forking them. Forking would put two Dijkstras in the tree whose
    /// tie-breaks could drift apart, and a tie-break that drifts is a divergence the State Hash would
    /// report long after the edit that caused it.
    /// </para>
    /// <para>
    /// <b>Mode-parameterised where <see cref="Search"/> is foot-only, and the asymmetry is
    /// deliberate.</b> A walk query has one mode by construction; a matrix has a row set per mode it
    /// is asked for. <see cref="RoadArcs"/> already carries both traversal times and a
    /// <see cref="RoadArcs.TimeFor"/>, so this costs a parameter rather than a second graph.
    /// </para>
    /// <para>
    /// <b>An unreachable node is left unsettled and <see cref="CostTo"/> reports it
    /// <see cref="TravelTime.Impassable"/> — which is a fact rather than an estimate.</b> Two
    /// partitions in different components of the mode subgraph produce an Impassable entry, so a
    /// matrix built on this can distinguish <em>too far</em> from <em>no route at all</em>. That
    /// distinction is what keeps <c>03 §3.7</c>'s Severance visible to a consumer that never runs the
    /// walk.
    /// </para>
    /// </remarks>
    /// <param name="graph">The Road Graph to search.</param>
    /// <param name="mode">Which subgraph to traverse.</param>
    /// <param name="ceiling">Optional maximum settled cost, in the same clock as the graph.</param>
    public void SettleAll(RoadGraph graph, TravelMode mode, TravelTime? ceiling = null)
    {
        ArgumentNullException.ThrowIfNull(graph);

        RoadNodeTable nodes = graph.Nodes;
        RoadArcs arcs = graph.Arcs;

        while (_heapCount > 0)
        {
            TravelTime cost = _heapCost[0];
            if (ceiling is { } bound && cost > bound) { break; }
            int node = _heapNode[0];

            if (Work is { } popped) { popped.Pops++; }
            PopRoot();

            if (_settled[node])
            {
                continue;
            }

            _settled[node] = true;
            Relaxed++;
            if (Work is { } settled) { settled.Settled++; }

            int start = nodes.ArcStart[node];
            int count = nodes.ArcCount[node];

            for (int i = start; i < start + count; i++)
            {
                if (!arcs.Admits(i, mode))
                {
                    continue;
                }

                TravelTime step = arcs.TimeFor(i, mode);

                if (step.IsImpassable)
                {
                    continue;
                }

                Relax(arcs.Target[i], cost + step, i, node);
            }
        }
    }

    /// <summary>
    /// What the last search settled a node at, or <see cref="TravelTime.Impassable"/> if it never
    /// reached it.
    /// </summary>
    /// <remarks>
    /// <b>Settled rather than merely relaxed, and the difference is correctness rather than
    /// pedantry.</b> A node on the frontier holds a tentative cost that a later pop may improve, so
    /// reading one mid-search would return a number that is right in form and too large in value.
    /// After <see cref="SettleAll"/> every reachable node is settled, so the distinction is invisible
    /// there — it is stated because this accessor is also readable after <see cref="Search"/>, which
    /// stops early and leaves most of the graph exactly in that state.
    /// </remarks>
    public TravelTime CostTo(int node) =>
        (uint)node < (uint)_nodes && _stamp[node] == _generation && _settled[node]
            ? _distance[node]
            : TravelTime.Impassable;

    /// <summary>
    /// The Segments a settled node was reached by, origin first — <b>the route, recovered after the
    /// fact from the predecessors the search left behind</b>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Recovered rather than accumulated, which is what keeps a route free until somebody asks for
    /// one.</b> Dijkstra already knows the whole tree of cheapest paths by the time it stops; the only
    /// thing needed to read one out is which Arc each node was reached by, and that is one store per
    /// improvement rather than a growing list per frontier node. A per-node path list would be
    /// <c>O(nodes × path length)</c> of copying for an answer exactly one node needs.
    /// </para>
    /// <para>
    /// <b>Segments and not Arcs, because a Segment is what the rest of the simulation is denominated
    /// in.</b> Volume is attributed per Segment (<c>adr/0041</c>), the Epoch that invalidates a route
    /// is per Segment (<c>adr/0012</c>), and an Arc is the directed half of one. The direction is
    /// recoverable from the order of the list, so nothing is lost and the caller stops needing to know
    /// the adjacency exists.
    /// </para>
    /// <para>
    /// <b>A path that does not fit is not written at all, and the length is returned either way.</b> A
    /// truncated route is a <em>different</em> route rather than a partial answer — it ends somewhere
    /// the traveller was only passing through — so a caller that ignored a return value would get a
    /// plausible journey to the wrong place. Measure, then write.
    /// </para>
    /// <para>
    /// ⚠ <b>Only meaningful when <see cref="Begin"/> was told to record.</b> Without it the
    /// predecessor arrays hold whatever a previous recording search left, and the stamp cannot tell
    /// the difference because the stamp is written by the cost side. A caller that forgets gets a
    /// route from another journey — so this returns <see cref="NoPath"/> rather than guessing.
    /// </para>
    /// </remarks>
    /// <param name="arcs">The adjacency the search ran over.</param>
    /// <param name="node">A node the search settled — <see cref="Arrived"/>, usually.</param>
    /// <param name="segments">Where to write the Segment slots. May be empty to measure first.</param>
    /// <returns>
    /// How many Segments the route crosses — <c>0</c> at a seed — or <see cref="NoPath"/> when the
    /// search never settled <paramref name="node"/> or was not recording.
    /// </returns>
    public int PathTo(RoadArcs arcs, int node, Span<int> segments)
    {
        ArgumentNullException.ThrowIfNull(arcs);

        if (!_recording || (uint)node >= (uint)_nodes || _stamp[node] != _generation
            || !_settled[node])
        {
            return NoPath;
        }

        int length = 0;

        for (int cursor = node; _previous[cursor] != NoNode; cursor = _previous[cursor])
        {
            length++;
        }

        if (segments.Length < length)
        {
            return length;
        }

        // Backwards from the destination, written forwards into the span, so the caller reads the
        // route in the order it is travelled.
        int write = length;

        for (int cursor = node; _previous[cursor] != NoNode; cursor = _previous[cursor])
        {
            write--;
            segments[write] = arcs.Segment[_via[cursor]];
        }

        return length;
    }

    /// <summary>
    /// The same route as <see cref="PathTo"/>, as <b>Arc</b> slots rather than Segment slots.
    /// </summary>
    /// <remarks>
    /// <b>An Arc is directed and a Segment is not</b>, which is the whole reason this exists: 5c task 6
    /// attributes volume per direction (<c>adr/0041</c>), so the recorder needs to know which way round
    /// each Segment was crossed and <see cref="PathTo"/> has already thrown that away. The two methods
    /// share one traversal and differ in one array read; they are kept apart rather than merged behind
    /// a flag because a caller wanting a *path* and a caller wanting *directions* are asking different
    /// questions and the span they pass means different things.
    /// </remarks>
    /// <returns>
    /// The number of Arcs, or <see cref="NoPath"/>. When the return exceeds
    /// <paramref name="arcs"/>'s length nothing was written — call again with a span that long.
    /// </returns>
    public int ArcsTo(int node, Span<int> arcs)
    {
        if (!_recording || (uint)node >= (uint)_nodes || _stamp[node] != _generation
            || !_settled[node])
        {
            return NoPath;
        }

        int length = 0;

        for (int cursor = node; _previous[cursor] != NoNode; cursor = _previous[cursor])
        {
            length++;
        }

        if (arcs.Length < length)
        {
            return length;
        }

        int write = length;

        for (int cursor = node; _previous[cursor] != NoNode; cursor = _previous[cursor])
        {
            write--;
            arcs[write] = _via[cursor];
        }

        return length;
    }

    /// <summary>Improves a node's tentative cost, pushing it onto the heap if it moved.</summary>
    private void Relax(int node, TravelTime cost, int arc, int from)
    {
        if (cost.IsImpassable || (uint)node >= (uint)_nodes)
        {
            return;
        }

        bool seen = _stamp[node] == _generation;

        if (seen && (_settled[node] || _distance[node] <= cost))
        {
            // Positive edges put every shortest predecessor before its child. Preserve Dijkstra's
            // first predecessor (distance, then node slot), regardless of heuristic expansion order.
            if (_directed && _recording && !_settled[node] && _distance[node] == cost
                && from != NoNode && _previous[node] != NoNode
                && Precedes(_distance[from], from, _distance[_previous[node]], _previous[node]))
            { _via[node] = arc; _previous[node] = from; }
            return;
        }

        if (!seen)
        {
            _stamp[node] = _generation;
            _settled[node] = false;
        }

        _distance[node] = cost;

        // Only when the caller asked for a path. A predecessor write per relaxation is two array
        // stores on the hot walk path for a record only a vehicle reads, and a walk Leg discards its
        // route by decision rather than by omission (adr/0075). Opt-in rather than a second scratch
        // type, so there is one Dijkstra in the tree and its tie-breaks cannot drift apart.
        if (_recording)
        {
            _via[node] = arc;
            _previous[node] = from;
        }

        Push(cost, node);
    }

    /// <summary>
    /// Pushes an entry. <b>Lazy deletion — an improved node is pushed again and the stale copy is
    /// skipped when it surfaces</b>, which is why the heap is sized for pushes rather than for nodes.
    /// </summary>
    private void Push(TravelTime cost, int node)
    {
        if (_heapCount == _heapCost.Length)
        {
            Array.Resize(ref _heapCost, _heapCost.Length * 2);
            Array.Resize(ref _heapPriority, _heapCost.Length);
            Array.Resize(ref _heapNode, _heapNode.Length * 2);
        }

        long priority = cost.Raw + Heuristic(node);
        int i = _heapCount;
        _heapCount++;
        if (Work is { } pushed) { pushed.Pushes++; }

        while (i > 0)
        {
            int parent = (i - 1) >> 1;

            if (!HeapPrecedes(priority, cost, node, _heapPriority[parent], _heapCost[parent], _heapNode[parent]))
            {
                break;
            }

            _heapPriority[i] = _heapPriority[parent];
            _heapCost[i] = _heapCost[parent];
            _heapNode[i] = _heapNode[parent];
            i = parent;
        }

        _heapPriority[i] = priority;
        _heapCost[i] = cost;
        _heapNode[i] = node;
    }

    private void PopRoot()
    {
        _heapCount--;

        if (_heapCount == 0)
        {
            return;
        }

        SiftDown(0, _heapPriority[_heapCount], _heapCost[_heapCount], _heapNode[_heapCount]);
    }

    private void SiftDown(int i, long priority, TravelTime cost, int node)
    {
        while (true)
        {
            int left = (i << 1) + 1;
            if (left >= _heapCount) { break; }
            int child = left, right = left + 1;
            if (right < _heapCount && HeapPrecedes(_heapPriority[right], _heapCost[right], _heapNode[right],
                _heapPriority[left], _heapCost[left], _heapNode[left])) { child = right; }
            if (!HeapPrecedes(_heapPriority[child], _heapCost[child], _heapNode[child], priority, cost, node)) { break; }
            _heapPriority[i] = _heapPriority[child];
            _heapCost[i] = _heapCost[child]; _heapNode[i] = _heapNode[child]; i = child;
        }
        _heapPriority[i] = priority; _heapCost[i] = cost; _heapNode[i] = node;
    }

    private static bool HeapPrecedes(long lp, TravelTime lc, int ln, long rp, TravelTime rc, int rn) =>
        lp == rp ? Precedes(lc, ln, rc, rn) : lp < rp;

    /// <summary>
    /// The heap order: cheaper first, and <b>the lower node slot when two costs are equal</b>.
    /// </summary>
    /// <remarks>
    /// The tie-break is not a nicety. Equal-cost frontier entries are the common case on a grid of
    /// identical Streets — which is exactly what <c>[roads] block_tiles</c> generates — so without a
    /// total order the settled order would follow insertion order, and two runs building the same
    /// city with different allocation histories would take different routes at the same cost.
    /// </remarks>
    private static bool Precedes(TravelTime leftCost, int leftNode, TravelTime rightCost, int rightNode) =>
        leftCost == rightCost ? leftNode < rightNode : leftCost < rightCost;
}
