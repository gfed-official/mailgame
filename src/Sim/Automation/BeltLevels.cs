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
        internal readonly struct Edge
        {
            public readonly int To;
            public readonly bool Rear;
            public readonly sbyte LevelShift;
            public Edge(int to, bool rear, sbyte levelShift = 0) { To = to; Rear = rear; LevelShift = levelShift; }
        }

        /// <summary>Reusable scratch buffers owned by <see cref="ConstructField"/> to avoid per-solve allocations.</summary>
        internal sealed class Scratch
        {
            public readonly int[] NodeOfEntry;
            public readonly List<(int EntryTile, Construct Built)> Nodes = new List<(int, Construct)>();
            public int[] Delta = Array.Empty<int>();
            public int[] MinIn = Array.Empty<int>();
            public int[] MaxIn = Array.Empty<int>();
            public int[] DefaultIn = Array.Empty<int>();
            public Edge[] OutEdges = Array.Empty<Edge>();
            public byte[] OutCount = Array.Empty<byte>();
            public int[] RemainingIn = Array.Empty<int>();
            public bool[] HasRear = Array.Empty<bool>();
            public int[] MinRear = Array.Empty<int>();
            public bool[] HasSide = Array.Empty<bool>();
            public int[] MinSide = Array.Empty<int>();
            public bool[] Settled = Array.Empty<bool>();
            public int[] InLvl = Array.Empty<int>();
            public readonly Queue<int> Ready = new Queue<int>();

            // Tarjan / SCC scratch (lazily sized only when cycles occur).
            public int[] Disc = Array.Empty<int>();
            public int[] SccOf = Array.Empty<int>();
            public int[] Low = Array.Empty<int>();
            public bool[] OnStack = Array.Empty<bool>();
            public bool[] InScc = Array.Empty<bool>();
            public int[] Rel = Array.Empty<int>();
            public bool[] RelSeen = Array.Empty<bool>();
            public int[] SccMembers = Array.Empty<int>();
            public int[] SccStart = Array.Empty<int>();
            public int[] SccLen = Array.Empty<int>();
            public bool[] HasIn = Array.Empty<bool>();
            public readonly Stack<int> TarjanStack = new Stack<int>();
            public readonly Stack<int> DfsNode = new Stack<int>();
            public readonly Stack<int> DfsEdge = new Stack<int>();
            public readonly Queue<int> Bfs = new Queue<int>();

            public Scratch(int tileCount)
            {
                NodeOfEntry = new int[tileCount];
                Array.Fill(NodeOfEntry, -1);
            }

            public void EnsureNodes(int n)
            {
                if (Delta.Length >= n) return;
                int cap = Math.Max(64, Delta.Length * 2);
                while (cap < n) cap *= 2;
                Delta = new int[cap];
                MinIn = new int[cap];
                MaxIn = new int[cap];
                DefaultIn = new int[cap];
                OutEdges = new Edge[cap * 3];
                OutCount = new byte[cap];
                RemainingIn = new int[cap];
                HasRear = new bool[cap];
                MinRear = new int[cap];
                HasSide = new bool[cap];
                MinSide = new int[cap];
                Settled = new bool[cap];
                InLvl = new int[cap];
            }

            public void EnsureTarjan(int n)
            {
                if (Disc.Length >= n) return;
                int cap = Math.Max(64, Disc.Length * 2);
                while (cap < n) cap *= 2;
                Disc = new int[cap];
                SccOf = new int[cap];
                Low = new int[cap];
                OnStack = new bool[cap];
                InScc = new bool[cap];
                Rel = new int[cap];
                RelSeen = new bool[cap];
                SccMembers = new int[cap];
                SccStart = new int[cap];
                SccLen = new int[cap];
                HasIn = new bool[cap];
            }
        }

        private static readonly Comparison<(int EntryTile, Construct Built)> ByEntryTile =
            (a, b) => a.EntryTile.CompareTo(b.EntryTile);

        /// <summary>Whether <paramref name="c"/> geometrically accepts mail moving in direction <paramref name="dir"/> (0..3).</summary>
        public static bool AcceptsDir(Construct c, int dir) => AcceptsDir(c.Def, c.Rotation, dir);

        /// <summary>Whether a belt construct of <paramref name="def"/> turned <paramref name="rotation"/> accepts mail moving in <paramref name="dir"/>.</summary>
        public static bool AcceptsDir(BuildingDef def, int rotation, int dir)
        {
            int r = rotation & 3;
            return def.Behaviour == BuildingBehaviour.Splitter || def.Ramp ? dir == r : dir != ((r + 2) & 3);
        }

        public static void Solve(WorldMap map, ConstructField field, byte[] inHalf, byte[] outHalf, Scratch scratch)
        {
            Array.Clear(inHalf, 0, inHalf.Length);
            Array.Clear(outHalf, 0, outHalf.Length);
            int cols = map.Cols, rows = map.Rows;
            var tiles = field.Tiles;
            var all = field.AllList;

            // Collect every belt-carrying construct, sorted deterministically by entry tile index.
            var nodes = scratch.Nodes;
            nodes.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                var c = all[i];
                if (!c.Def.Carries) continue;
                int tx = c.Tx, tz = c.Tz;
                if ((uint)tx >= (uint)cols || (uint)tz >= (uint)rows) continue;
                int tile = tz * cols + tx;
                if (tiles[tile] != c) continue;
                nodes.Add((tile, c));
            }
            int n = nodes.Count;
            if (n == 0) return;
            nodes.Sort(ByEntryTile);

            scratch.EnsureNodes(n);
            var nodeOfEntry = scratch.NodeOfEntry;
            var delta = scratch.Delta;
            var minIn = scratch.MinIn;
            var maxIn = scratch.MaxIn;
            var defaultIn = scratch.DefaultIn;
            var outEdges = scratch.OutEdges;
            var outCountArr = scratch.OutCount;
            var remainingIn = scratch.RemainingIn;
            var hasRear = scratch.HasRear;
            var minRear = scratch.MinRear;
            var hasSide = scratch.HasSide;
            var minSide = scratch.MinSide;
            var settled = scratch.Settled;
            var inLvl = scratch.InLvl;

            Array.Clear(remainingIn, 0, n);
            Array.Clear(hasRear, 0, n);
            Array.Clear(hasSide, 0, n);
            Array.Clear(settled, 0, n);

            for (int i = 0; i < n; i++)
            {
                var (entryTile, c) = nodes[i];
                nodeOfEntry[entryTile] = i;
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

            // Geometrically compatible directed edges u -> v (at most 3 per node).
            for (int u = 0; u < n; u++)
            {
                var cu = nodes[u].Built;
                int ox, oz;
                if (cu.Def.Ramp) (ox, oz) = cu.TileAt(cu.Def.Length - 1);
                else { ox = cu.Tx; oz = cu.Tz; }
                byte ec = 0;
                if ((uint)ox < (uint)cols && (uint)oz < (uint)rows && tiles[oz * cols + ox] == cu)
                {
                    int r = cu.Rotation & 3;
                    int outPorts = cu.Def.Behaviour == BuildingBehaviour.Splitter ? 3 : 1;
                    int edgeBase = u * 3;
                    for (int p = 0; p < outPorts; p++)
                    {
                        int dir = p == 0 ? r : p == 1 ? (r + 3) & 3 : (r + 1) & 3;
                        int vx = ox + BeltNetwork.Dirs[dir].Dx;
                        int vz = oz + BeltNetwork.Dirs[dir].Dz;
                        if ((uint)vx >= (uint)cols || (uint)vz >= (uint)rows) continue;
                        int v = nodeOfEntry[vz * cols + vx];
                        if (v < 0 || v == u) continue;
                        var cv = nodes[v].Built;
                        if (!AcceptsDir(cv, dir)) continue;
                        if (!ConstructHeight.TryBeltLevelShift(map, oz * cols + ox, vz * cols + vx, cv.Def, out sbyte shift)) continue;
                        outEdges[edgeBase + ec++] = new Edge(v, dir == (cv.Rotation & 3), shift);
                        remainingIn[v]++;
                    }
                }
                outCountArr[u] = ec;
            }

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
            if ((uint)intakeTx < (uint)cols && (uint)(intakeTz - 1) < (uint)rows)
            {
                int outfeedTile = (intakeTz - 1) * cols + intakeTx;
                int outfeedNode = nodeOfEntry[outfeedTile];
                if (outfeedNode >= 0 && (nodes[outfeedNode].Built.Rotation & 3) == BeltNetwork.OutfeedRotation
                    && (map.Relief == null || ConstructHeight.WithinLogisticsReach(
                        ConstructHeight.GroundPortCm(map, map.PostOffice.IntakeX, map.PostOffice.IntakeZ),
                        ConstructHeight.BeltDeckCm(map, outfeedTile, 0))))
                    Offer(outfeedNode, 0, rear: true);
            }
            for (int i = 0; i < all.Count; i++)
            {
                var c = all[i];
                if (c.Def.Behaviour == BuildingBehaviour.Sorter)
                {
                    int srcCm = map.Relief == null ? 0 : ConstructHeight.LogisticsPortCm(map, c);
                    for (int port = 0; port < SorterNode.Ports; port++)
                    {
                        var (along, across, dir) = SorterNode.Port(port, c.Facing);
                        var (sx, sz) = Construct.TileOf(c.Tx, c.Tz, c.Facing, along, across);
                        int tx = sx + BeltNetwork.Dirs[dir].Dx, tz = sz + BeltNetwork.Dirs[dir].Dz;
                        if ((uint)tx >= (uint)cols || (uint)tz >= (uint)rows) continue;
                        int tile = tz * cols + tx;
                        int v = nodeOfEntry[tile];
                        if (v < 0) continue;
                        var cv = nodes[v].Built;
                        if (!AcceptsDir(cv, dir)) continue;
                        if (map.Relief != null && !ConstructHeight.WithinLogisticsReach(srcCm, ConstructHeight.BeltDeckCm(map, tile, 0))) continue;
                        Offer(v, 0, rear: dir == (cv.Rotation & 3));
                    }
                }
                else if (c.Def.Behaviour == BuildingBehaviour.Inserter || c.Def.PipeRole == PipeRole.Outlet)
                {
                    var (dx, dz) = BeltNetwork.Dirs[c.Facing];
                    int tx = c.Tx + dx * c.Def.Reach, tz = c.Tz + dz * c.Def.Reach;
                    if ((uint)tx >= (uint)cols || (uint)tz >= (uint)rows) continue;
                    int tile = tz * cols + tx;
                    int v = nodeOfEntry[tile];
                    if (v < 0) continue;
                    var cv = nodes[v].Built;
                    if (!AcceptsDir(cv, c.Facing)) continue;
                    if (map.Relief != null && !ConstructHeight.WithinLogisticsReach(
                        ConstructHeight.LogisticsPortCm(map, c), ConstructHeight.BeltDeckCm(map, tile, 0))) continue;
                    Offer(v, 0, rear: c.Facing == (cv.Rotation & 3));
                }
            }

            int settledCount = 0;
            var ready = scratch.Ready;
            ready.Clear();
            for (int i = 0; i < n; i++)
                if (remainingIn[i] == 0) ready.Enqueue(i);

            void PropagateFrom(int u)
            {
                int outL = inLvl[u] + delta[u];
                int edgeBase = u * 3;
                int ec = outCountArr[u];
                for (int k = 0; k < ec; k++)
                {
                    var e = outEdges[edgeBase + k];
                    if (settled[e.To]) continue;
                    Offer(e.To, outL + e.LevelShift, e.Rear);
                    if (--remainingIn[e.To] == 0) ready.Enqueue(e.To);
                }
            }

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
                scratch.EnsureTarjan(n);
                var disc = scratch.Disc;
                var sccOf = scratch.SccOf;
                var low = scratch.Low;
                var onStack = scratch.OnStack;
                var inScc = scratch.InScc;
                var rel = scratch.Rel;
                var relSeen = scratch.RelSeen;
                var sccMembers = scratch.SccMembers;
                var sccStart = scratch.SccStart;
                var sccLen = scratch.SccLen;
                var hasIn = scratch.HasIn;
                var tarjanStack = scratch.TarjanStack;
                var dfsNode = scratch.DfsNode;
                var dfsEdge = scratch.DfsEdge;
                var bfs = scratch.Bfs;

                Array.Clear(disc, 0, n);
                Array.Clear(onStack, 0, n);
                tarjanStack.Clear();
                dfsNode.Clear();
                dfsEdge.Clear();
                int sccCount = 0;
                int memberCount = 0;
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
                        int edgeBase = u * 3;
                        int ec = outCountArr[u];
                        bool descended = false;
                        while (ei < ec)
                        {
                            int w = outEdges[edgeBase + ei++].To;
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
                            // Every SCC is kept in flat CSR storage; source ones are settled below.
                            int sStart = memberCount;
                            while (true)
                            {
                                int w = tarjanStack.Pop();
                                onStack[w] = false;
                                sccMembers[memberCount++] = w;
                                sccOf[w] = sccCount;
                                if (w == u) break;
                            }
                            sccStart[sccCount] = sStart;
                            sccLen[sccCount] = memberCount - sStart;
                            sccCount++;
                        }
                    }
                }

                Array.Clear(hasIn, 0, sccCount);
                for (int u = 0; u < n; u++)
                {
                    if (settled[u]) continue;
                    int edgeBase = u * 3;
                    int ec = outCountArr[u];
                    for (int k = 0; k < ec; k++)
                    {
                        int w = outEdges[edgeBase + k].To;
                        if (!settled[w] && sccOf[w] != sccOf[u]) hasIn[sccOf[w]] = true;
                    }
                }

                for (int ci = 0; ci < sccCount; ci++)
                {
                    if (hasIn[ci]) continue;
                    int sStart = sccStart[ci];
                    int sLen = sccLen[ci];
                    Array.Sort(sccMembers, sStart, sLen);
                    for (int i = 0; i < sLen; i++)
                    {
                        int v = sccMembers[sStart + i];
                        inScc[v] = true;
                        relSeen[v] = false;
                    }

                    int root = sccMembers[sStart];
                    rel[root] = 0;
                    relSeen[root] = true;
                    bfs.Clear();
                    bfs.Enqueue(root);
                    bool consistent = true;
                    while (bfs.Count > 0 && consistent)
                    {
                        int u = bfs.Dequeue();
                        int outRel = rel[u] + delta[u];
                        int edgeBase = u * 3;
                        int ec = outCountArr[u];
                        for (int k = 0; k < ec; k++)
                        {
                            var e = outEdges[edgeBase + k];
                            int w = e.To;
                            if (!inScc[w]) continue;
                            int expected = outRel + e.LevelShift;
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
                        for (int i = 0; i < sLen; i++)
                        {
                            int v = sccMembers[sStart + i];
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
                    for (int i = 0; i < sLen; i++)
                    {
                        int v = sccMembers[sStart + i];
                        settled[v] = true;
                        settledCount++;
                        inLvl[v] = consistent ? baseLevel + rel[v] : defaultIn[v];
                    }
                    for (int i = 0; i < sLen; i++)
                    {
                        int v = sccMembers[sStart + i];
                        inScc[v] = false;
                        PropagateFrom(v);
                    }
                }
            }

            // Write derived half-levels to every tile of every belt construct and clear scratch map entries.
            for (int i = 0; i < n; i++)
            {
                var (entryTile, c) = nodes[i];
                nodeOfEntry[entryTile] = -1;
                int lvl = inLvl[i];
                if (!c.Def.Ramp)
                {
                    byte half = (byte)(2 * lvl);
                    inHalf[entryTile] = half;
                    outHalf[entryTile] = half;
                }
                else
                {
                    bool up = BeltNetwork.RampUp(c);
                    for (int k = 0; k < c.Def.Length; k++)
                    {
                        var (tx, tz) = c.TileAt(k);
                        if ((uint)tx >= (uint)cols || (uint)tz >= (uint)rows) continue;
                        int tile = tz * cols + tx;
                        if (tiles[tile] != c) continue;
                        inHalf[tile] = (byte)(up ? 2 * lvl + k : 2 * lvl - k);
                        outHalf[tile] = (byte)(up ? 2 * lvl + k + 1 : 2 * lvl - k - 1);
                    }
                }
            }
            nodes.Clear();
        }
    }
}
