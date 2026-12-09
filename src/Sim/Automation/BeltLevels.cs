using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim.Automation
{
    /// <summary>
    /// Deterministically computes the height (in half-levels) of every belt-carrying construct in a
    /// <see cref="ConstructField"/> from construct geometry and ground-level anchors (design choice 228).
    /// Shared by <see cref="BeltNetwork"/> and <see cref="Players.PlayerMovement"/> on server and client alike.
    /// </summary>
    internal static class BeltLevels
    {
        private readonly struct Edge
        {
            public readonly int To;
            public readonly bool Rear;
            public Edge(int to, bool rear) { To = to; Rear = rear; }
        }

        /// <summary>Whether <paramref name="c"/> geometrically accepts mail moving in direction <paramref name="dir"/> (0..3).</summary>
        public static bool AcceptsDir(Construct c, int dir) => AcceptsDir(c.Def, c.Rotation, dir);

        /// <summary>Whether a belt construct of <paramref name="def"/> turned <paramref name="rotation"/> accepts mail moving in <paramref name="dir"/>.</summary>
        public static bool AcceptsDir(BuildingDef def, int rotation, int dir)
        {
            int r = rotation & 3;
            return def.Behaviour == BuildingBehaviour.Splitter || def.Ramp ? dir == r : dir != ((r + 2) & 3);
        }

        public static void Solve(WorldMap map, ConstructField field, byte[] inHalf, byte[] outHalf)
        {
            Array.Clear(inHalf, 0, inHalf.Length);
            Array.Clear(outHalf, 0, outHalf.Length);
            int cols = map.Cols;

            // Collect every belt-carrying construct, sorted deterministically by entry tile index.
            var nodes = new List<(int EntryTile, Construct Built)>();
            foreach (var c in field.All)
            {
                if (!BeltNetwork.IsBelt(c)) continue;
                if (!map.InBounds(c.Tx, c.Tz) || field.At(c.Tx, c.Tz) != c) continue;
                nodes.Add((c.Tz * cols + c.Tx, c));
            }
            int n = nodes.Count;
            if (n == 0) return;
            nodes.Sort((a, b) => a.EntryTile.CompareTo(b.EntryTile));

            var nodeOfEntry = new Dictionary<int, int>(n);
            for (int i = 0; i < n; i++) nodeOfEntry[nodes[i].EntryTile] = i;

            var delta = new int[n];
            var minIn = new int[n];
            var maxIn = new int[n];
            var defaultIn = new int[n];
            for (int i = 0; i < n; i++)
            {
                var c = nodes[i].Built;
                if (c.Def.Ramp)
                {
                    bool up = BeltNetwork.RampUp(c);
                    delta[i] = up ? 1 : -1;
                    minIn[i] = up ? 0 : 1;
                    maxIn[i] = up ? BeltNetwork.MaxLevel - 1 : BeltNetwork.MaxLevel;
                    defaultIn[i] = minIn[i];
                }
                else
                {
                    delta[i] = 0;
                    minIn[i] = Math.Clamp(c.Def.Level, 0, BeltNetwork.MaxLevel);
                    maxIn[i] = BeltNetwork.MaxLevel;
                    defaultIn[i] = minIn[i];
                }
            }

            // Geometrically compatible directed edges u -> v.
            var outEdges = new List<Edge>[n];
            for (int i = 0; i < n; i++) outEdges[i] = new List<Edge>(2);
            var remainingIn = new int[n];

            for (int u = 0; u < n; u++)
            {
                var cu = nodes[u].Built;
                var (ox, oz) = cu.Def.Ramp ? cu.TileAt(cu.Def.Length - 1) : (cu.Tx, cu.Tz);
                if (!map.InBounds(ox, oz) || field.At(ox, oz) != cu) continue;
                int r = cu.Rotation & 3;
                int outCount = cu.Def.Behaviour == BuildingBehaviour.Splitter ? 3 : 1;
                for (int p = 0; p < outCount; p++)
                {
                    int dir = p == 0 ? r : p == 1 ? (r + 3) & 3 : (r + 1) & 3;
                    int vx = ox + BeltNetwork.Dirs[dir].Dx;
                    int vz = oz + BeltNetwork.Dirs[dir].Dz;
                    if (!map.InBounds(vx, vz)) continue;
                    int toTile = vz * cols + vx;
                    if (!nodeOfEntry.TryGetValue(toTile, out int v) || v == u) continue;
                    var cv = nodes[v].Built;
                    if (!AcceptsDir(cv, dir)) continue;
                    outEdges[u].Add(new Edge(v, dir == (cv.Rotation & 3)));
                    remainingIn[v]++;
                }
            }

            var hasRear = new bool[n];
            var minRear = new int[n];
            var hasSide = new bool[n];
            var minSide = new int[n];

            void Offer(int v, int level, bool rear)
            {
                if (level < minIn[v] || level > maxIn[v]) return;
                if (rear)
                {
                    if (!hasRear[v] || level < minRear[v]) { hasRear[v] = true; minRear[v] = level; }
                }
                else
                {
                    if (!hasSide[v] || level < minSide[v]) { hasSide[v] = true; minSide[v] = level; }
                }
            }

            bool HasOffer(int v) => hasRear[v] || hasSide[v];
            int BestOffer(int v) => hasRear[v] ? minRear[v] : minSide[v];
            int Resolve(int v) => HasOffer(v) ? BestOffer(v) : defaultIn[v];

            // Ground-level anchors (level 0): Intake outfeed, Address Sorter outputs, Inserters, Pipe Outlets.
            int intakeTx = (int)MathF.Floor(map.PostOffice.IntakeX / SimConstants.TileSize);
            int intakeTz = (int)MathF.Floor(map.PostOffice.IntakeZ / SimConstants.TileSize);
            if (map.InBounds(intakeTx, intakeTz - 1) && nodeOfEntry.TryGetValue((intakeTz - 1) * cols + intakeTx, out int outfeedNode))
            {
                if ((nodes[outfeedNode].Built.Rotation & 3) == BeltNetwork.OutfeedRotation)
                    Offer(outfeedNode, 0, rear: true);
            }
            foreach (var c in field.All)
            {
                if (c.Def.Behaviour == BuildingBehaviour.Sorter)
                {
                    for (int port = 0; port < SorterNode.Ports; port++)
                    {
                        var (along, across, dir) = SorterNode.Port(port, c.Facing);
                        var (sx, sz) = Construct.TileOf(c.Tx, c.Tz, c.Facing, along, across);
                        int tx = sx + BeltNetwork.Dirs[dir].Dx, tz = sz + BeltNetwork.Dirs[dir].Dz;
                        if (!map.InBounds(tx, tz) || !nodeOfEntry.TryGetValue(tz * cols + tx, out int v)) continue;
                        var cv = nodes[v].Built;
                        if (AcceptsDir(cv, dir)) Offer(v, 0, rear: dir == (cv.Rotation & 3));
                    }
                }
                else if (c.Def.Behaviour == BuildingBehaviour.Inserter || c.Def.PipeRole == PipeRole.Outlet)
                {
                    var (dx, dz) = BeltNetwork.Dirs[c.Facing];
                    int tx = c.Tx + dx * c.Def.Reach, tz = c.Tz + dz * c.Def.Reach;
                    if (!map.InBounds(tx, tz) || !nodeOfEntry.TryGetValue(tz * cols + tx, out int v)) continue;
                    var cv = nodes[v].Built;
                    if (AcceptsDir(cv, c.Facing)) Offer(v, 0, rear: c.Facing == (cv.Rotation & 3));
                }
            }

            var settled = new bool[n];
            var inLvl = new int[n];
            int settledCount = 0;
            var ready = new Queue<int>();
            for (int i = 0; i < n; i++)
                if (remainingIn[i] == 0) ready.Enqueue(i);

            void PropagateFrom(int u)
            {
                int outL = inLvl[u] + delta[u];
                var edges = outEdges[u];
                for (int k = 0; k < edges.Count; k++)
                {
                    var e = edges[k];
                    if (settled[e.To]) continue;
                    Offer(e.To, outL, e.Rear);
                    if (--remainingIn[e.To] == 0) ready.Enqueue(e.To);
                }
            }

            int[]? disc = null, low = null, rel = null, sccOf = null;
            bool[]? onStack = null, inScc = null, relSeen = null;
            Stack<int>? tarjanStack = null, dfsNode = null, dfsEdge = null;
            List<int>? sccNodes = null;
            Queue<int>? bfs = null;

            while (settledCount < n)
            {
                // Step 1: Kahn topological propagation for every node whose predecessors are settled.
                while (ready.Count > 0)
                {
                    int v = ready.Dequeue();
                    if (settled[v]) continue;
                    settled[v] = true;
                    settledCount++;
                    inLvl[v] = Resolve(v);
                    PropagateFrom(v);
                }
                if (settledCount >= n) break;

                // Step 2: Break into a cycle that already has a valid external offer (lowest level, then rear, then tile order).
                int bestV = -1, bestLevel = int.MaxValue;
                bool bestRear = false;
                for (int v = 0; v < n; v++)
                {
                    if (settled[v] || !HasOffer(v)) continue;
                    int lvl = BestOffer(v);
                    bool rear = hasRear[v];
                    if (bestV < 0 || lvl < bestLevel || (lvl == bestLevel && rear && !bestRear))
                    {
                        bestV = v;
                        bestLevel = lvl;
                        bestRear = rear;
                    }
                }
                if (bestV >= 0)
                {
                    settled[bestV] = true;
                    settledCount++;
                    inLvl[bestV] = bestLevel;
                    PropagateFrom(bestV);
                    continue;
                }

                // Step 3: Isolated unsettled cycle(s) with no external offer; find every source SCC in one iterative Tarjan pass
                // (a source SCC has no edge in from an unsettled node, so settling one never changes another).
                disc ??= new int[n];
                sccOf ??= new int[n];
                low ??= new int[n];
                onStack ??= new bool[n];
                inScc ??= new bool[n];
                rel ??= new int[n];
                relSeen ??= new bool[n];
                tarjanStack ??= new Stack<int>();
                dfsNode ??= new Stack<int>();
                dfsEdge ??= new Stack<int>();
                sccNodes ??= new List<int>();
                bfs ??= new Queue<int>();

                Array.Clear(disc, 0, n);
                Array.Clear(onStack, 0, n);
                tarjanStack.Clear();
                dfsNode.Clear();
                dfsEdge.Clear();
                var sccs = new List<List<int>>();
                int timer = 0;

                for (int start = 0; start < n; start++)
                {
                    if (settled[start] || disc[start] != 0) continue;
                    disc[start] = low[start] = ++timer;
                    tarjanStack.Push(start);
                    onStack[start] = true;
                    dfsNode.Push(start);
                    dfsEdge.Push(0);
                    while (dfsNode.Count > 0)
                    {
                        int u = dfsNode.Peek();
                        int ei = dfsEdge.Pop();
                        var edges = outEdges[u];
                        bool descended = false;
                        while (ei < edges.Count)
                        {
                            int w = edges[ei++].To;
                            if (settled[w]) continue;
                            if (disc[w] == 0)
                            {
                                dfsEdge.Push(ei);
                                disc[w] = low[w] = ++timer;
                                tarjanStack.Push(w);
                                onStack[w] = true;
                                dfsNode.Push(w);
                                dfsEdge.Push(0);
                                descended = true;
                                break;
                            }
                            if (onStack[w] && disc[w] < low[u]) low[u] = disc[w];
                        }
                        if (descended) continue;
                        dfsNode.Pop();
                        if (dfsNode.Count > 0)
                        {
                            int p = dfsNode.Peek();
                            if (low[u] < low[p]) low[p] = low[u];
                        }
                        if (low[u] == disc[u])
                        {
                            // Every SCC is kept; the source ones (no edge in from another unsettled SCC) are settled below.
                            var comp = new List<int>();
                            while (true)
                            {
                                int w = tarjanStack.Pop();
                                onStack[w] = false;
                                comp.Add(w);
                                sccOf[w] = sccs.Count;
                                if (w == u) break;
                            }
                            sccs.Add(comp);
                        }
                    }
                }

                var hasIn = new bool[sccs.Count];
                for (int u = 0; u < n; u++)
                {
                    if (settled[u]) continue;
                    var edges = outEdges[u];
                    for (int k = 0; k < edges.Count; k++)
                    {
                        int w = edges[k].To;
                        if (!settled[w] && sccOf[w] != sccOf[u]) hasIn[sccOf[w]] = true;
                    }
                }

                for (int ci = 0; ci < sccs.Count; ci++)
                {
                    if (hasIn[ci]) continue;
                    sccNodes = sccs[ci];
                    sccNodes.Sort();
                    for (int i = 0; i < sccNodes.Count; i++)
                    {
                        int v = sccNodes[i];
                        inScc[v] = true;
                        relSeen[v] = false;
                    }

                    int root = sccNodes[0];
                    rel[root] = 0;
                    relSeen[root] = true;
                    bfs.Clear();
                    bfs.Enqueue(root);
                    bool consistent = true;
                    while (bfs.Count > 0 && consistent)
                    {
                        int u = bfs.Dequeue();
                        int expected = rel[u] + delta[u];
                        var edges = outEdges[u];
                        for (int k = 0; k < edges.Count; k++)
                        {
                            int w = edges[k].To;
                            if (!inScc[w]) continue;
                            if (!relSeen[w])
                            {
                                relSeen[w] = true;
                                rel[w] = expected;
                                bfs.Enqueue(w);
                            }
                            else if (rel[w] != expected)
                            {
                                consistent = false;
                                break;
                            }
                        }
                    }

                    int baseLevel = 0;
                    if (consistent)
                    {
                        int baseMin = int.MinValue, baseMax = int.MaxValue;
                        for (int i = 0; i < sccNodes.Count; i++)
                        {
                            int v = sccNodes[i];
                            if (!relSeen[v]) { consistent = false; break; }
                            int lo = minIn[v] - rel[v];
                            int hi = maxIn[v] - rel[v];
                            if (lo > baseMin) baseMin = lo;
                            if (hi < baseMax) baseMax = hi;
                        }
                        if (baseMin > baseMax) consistent = false;
                        else baseLevel = baseMin;
                    }

                    // Settle every node in the source SCC before propagating offers outward.
                    for (int i = 0; i < sccNodes.Count; i++)
                    {
                        int v = sccNodes[i];
                        settled[v] = true;
                        settledCount++;
                        inLvl[v] = consistent ? baseLevel + rel[v] : defaultIn[v];
                    }
                    for (int i = 0; i < sccNodes.Count; i++)
                    {
                        int v = sccNodes[i];
                        inScc[v] = false;
                        PropagateFrom(v);
                    }
                }
            }

            // Write derived half-levels to every tile of every belt construct.
            for (int i = 0; i < n; i++)
            {
                var c = nodes[i].Built;
                int lvl = inLvl[i];
                if (!c.Def.Ramp)
                {
                    byte half = (byte)(2 * lvl);
                    int tile = nodes[i].EntryTile;
                    inHalf[tile] = half;
                    outHalf[tile] = half;
                }
                else
                {
                    bool up = BeltNetwork.RampUp(c);
                    for (int k = 0; k < c.Def.Length; k++)
                    {
                        var (tx, tz) = c.TileAt(k);
                        if (!map.InBounds(tx, tz) || field.At(tx, tz) != c) continue;
                        int tile = tz * cols + tx;
                        inHalf[tile] = (byte)(up ? 2 * lvl + k : 2 * lvl - k);
                        outHalf[tile] = (byte)(up ? 2 * lvl + k + 1 : 2 * lvl - k - 1);
                    }
                }
            }
        }
    }
}
