using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Core;

namespace PerformativeMail.Sim.World
{
    /// <summary>
    /// Breadth-first tile path for bots and enemies. 8-way, never cutting a corner; waypoints are
    /// tile centres. It keeps to tiles a walker can cross without touching a house or a solid prop
    /// (<see cref="WorldMap.IsNavBlocked"/>) nor anything the carriers built; only the tiles it
    /// starts and ends on may be such.
    /// </summary>
    public static class TilePathfinder
    {
        /// <summary>Bit flags stored per tile in the padded nav mask grid.</summary>
        internal const byte MaskNav = 1 << 0;
        internal const byte MaskSolid = 1 << 1;
        internal const byte MaskJoins = 1 << 2;
        internal const byte MaskGate = 1 << 3;
        internal const byte MaskGateJoins = 1 << 4;
        internal const byte MaskAnyConstruct = MaskSolid | MaskJoins | MaskGate | MaskGateJoins;

        internal static byte BlockMask(bool carrier, bool jumper, bool ignoreBuilt)
        {
            if (ignoreBuilt) return MaskNav;
            byte mask = MaskNav | MaskSolid;
            if (!jumper) mask |= MaskJoins;
            if (!carrier) mask |= MaskGate;
            if (!carrier && !jumper) mask |= MaskGateJoins;
            return mask;
        }

        /// <summary>Working memory a frequent caller keeps, so that a search allocates nothing.</summary>
        public sealed class Scratch
        {
            internal const int ComponentSlots = 5;
            internal const int PathCacheSlots = 128;
            internal const int PathPoolCapacity = 16384;

            internal struct ComponentSlot
            {
                public WorldMap? Map;
                public ConstructField? Constructs;
                public int MapVersion;
                public int Version;
                public ushort[]? Comp;
                public bool Valid;
            }

            internal struct PathCacheEntry
            {
                public WorldMap? Map;
                public ConstructField? Constructs;
                public int MapVersion;
                public int NavVersion;
                public int StartP;
                public int GoalP;
                public int Offset;
                public int Count;
                public int Epoch;
                public byte BlockMask;
                public bool Found;
                public bool Valid;
            }

            internal int[] CameFrom = Array.Empty<int>();
            internal ushort[] Visited = Array.Empty<ushort>();
            internal int[] Queue = Array.Empty<int>();
            internal byte[] FallbackNavMask = Array.Empty<byte>();
            internal readonly ComponentSlot[] Components = new ComponentSlot[ComponentSlots];
            internal PathCacheEntry[]? PathCache;
            internal (float X, float Z)[]? PathPool;
            internal int PathPoolCursor;
            internal int PathPoolEpoch = 1;
            internal int Generation;

            internal void EnsureCapacity(int cols, int rows, bool preallocCaches = false)
            {
                int paddedLen = (cols + 2) * (rows + 2);
                int mapTiles = cols * rows;
                if (CameFrom.Length < paddedLen) CameFrom = new int[paddedLen];
                if (Visited.Length < paddedLen) Visited = new ushort[paddedLen];
                if (Queue.Length < mapTiles) Queue = new int[mapTiles];
                if (preallocCaches)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        if (Components[i].Comp == null || Components[i].Comp!.Length < paddedLen)
                        {
                            Components[i].Comp = new ushort[paddedLen];
                            Components[i].Valid = false;
                        }
                    }
                    EnsurePathCache();
                }
            }

            internal void EnsurePathCache()
            {
                if (PathCache == null) PathCache = new PathCacheEntry[PathCacheSlots];
                if (PathPool == null) PathPool = new (float X, float Z)[PathPoolCapacity];
            }
        }

        private const int ComponentBuildThreshold = 256;

        private static readonly (int Dx, int Dz)[] Steps =
        {
            (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1),
        };

        /// <summary>
        /// Fills <paramref name="path"/> with world-space waypoints from start to goal. False if
        /// unreachable. A <paramref name="carrier"/> goes through gates; a raider does not.
        /// </summary>
        public static bool Find(WorldMap map, float fromX, float fromZ, float toX, float toZ, List<(float X, float Z)> path, Scratch? scratch = null,
            ConstructField? constructs = null, bool carrier = false, bool jumper = false, bool ignoreBuilt = false)
        {
            path.Clear();
            const float tile = SimConstants.TileSize;
            int sx = (int)MathF.Floor(fromX / tile), sz = (int)MathF.Floor(fromZ / tile);
            int gx = (int)MathF.Floor(toX / tile), gz = (int)MathF.Floor(toZ / tile);
            if (map.IsSolid(sx, sz) || map.IsSolid(gx, gz)) return false;

            if (sx == gx && sz == gz)
            {
                path.Add((toX, toZ));
                return true;
            }

            bool reusableScratch = scratch != null;
            scratch ??= new Scratch();
            int cols = map.Cols, rows = map.Rows;
            int stride = cols + 2;
            int paddedLen = stride * (rows + 2);
            scratch.EnsureCapacity(cols, rows);

            byte[] navMask;
            int blockMask;
            bool useCache;
            int compSlotIdx = 0;
            int compVersion = 0;
            int mapVersion = map.NavVersion;
            if (constructs != null && ReferenceEquals(constructs.Map, map))
            {
                navMask = constructs.GetNavMask();
                bool hasSolid = constructs.HasSolidConstructs;
                if (ignoreBuilt || !hasSolid)
                {
                    blockMask = MaskNav;
                    compSlotIdx = 0;
                    compVersion = constructs.NavOnlyVersion;
                }
                else
                {
                    blockMask = BlockMask(carrier, jumper, ignoreBuilt: false);
                    compSlotIdx = 1 + (carrier ? 2 : 0) + (jumper ? 1 : 0);
                    compVersion = constructs.NavMaskVersion;
                }
                useCache = reusableScratch;
            }
            else if (constructs != null)
            {
                navMask = BuildFallbackMask(map, constructs, carrier, jumper, ignoreBuilt, scratch, paddedLen);
                blockMask = MaskNav;
                useCache = false;
            }
            else if (map.PaddedNavMask.Length == paddedLen)
            {
                navMask = map.PaddedNavMask;
                blockMask = MaskNav;
                compSlotIdx = 0;
                compVersion = 0;
                useCache = reusableScratch;
            }
            else
            {
                navMask = BuildFallbackMask(map, null, false, false, true, scratch, paddedLen);
                blockMask = MaskNav;
                useCache = false;
            }

            int startP = (sz + 1) * stride + (sx + 1);
            int goalP = (gz + 1) * stride + (gx + 1);

            // Pure memoization of identical (map, constructs, navVersion, blockMask, startTile, goalTile) searches.
            int pathCacheIdx = 0;
            if (useCache)
            {
                scratch.EnsurePathCache();
                uint h = (uint)startP * 2654435761u ^ (uint)goalP * 2246822519u ^ (uint)blockMask * 3266489917u;
                pathCacheIdx = (int)((h ^ (h >> 16)) & (Scratch.PathCacheSlots - 1));
                ref var entry = ref scratch.PathCache![pathCacheIdx];
                if (entry.Valid
                    && entry.Epoch == scratch.PathPoolEpoch
                    && entry.StartP == startP
                    && entry.GoalP == goalP
                    && entry.BlockMask == blockMask
                    && entry.MapVersion == mapVersion
                    && entry.NavVersion == compVersion
                    && ReferenceEquals(entry.Map, map)
                    && ReferenceEquals(entry.Constructs, constructs))
                {
                    if (!entry.Found) return false;
                    var pool = scratch.PathPool!;
                    int offset = entry.Offset, count = entry.Count;
                    for (int i = 0; i < count; i++) path.Add(pool[offset + i]);
                    path.Add((toX, toZ));
                    return true;
                }
            }

            // Fast O(1) unreachable rejection via cached 4-way connected components of open tiles.
            // Because 8-way no-corner-cutting diagonal moves require both shared orthogonal neighbours to be open,
            // 8-way connectivity on open tiles is identical to 4-way connectivity. For non-adjacent start/goal,
            // a valid path exists iff an open start/start-cardinal tile shares a component with an open goal/goal-cardinal tile.
            bool compValid = false;
            if (useCache)
            {
                ref var slot = ref scratch.Components[compSlotIdx];
                compValid = slot.Valid
                    && ReferenceEquals(slot.Map, map)
                    && ReferenceEquals(slot.Constructs, constructs)
                    && slot.MapVersion == mapVersion
                    && slot.Version == compVersion
                    && slot.Comp != null
                    && slot.Comp.Length >= paddedLen;
                if (compValid && (Math.Abs(gx - sx) > 1 || Math.Abs(gz - sz) > 1))
                {
                    var comp = slot.Comp!;
                    ushort sc = comp[startP];
                    ushort gc = comp[goalP];
                    if (sc != 0 && gc != 0)
                    {
                        if (sc != gc) return false;
                    }
                    else if (!ComponentsConnect(comp, startP, goalP, stride, sc, gc))
                    {
                        return false;
                    }
                }
            }

            var visited = scratch.Visited;
            int genInt = scratch.Generation + 1;
            if (genInt > ushort.MaxValue)
            {
                Array.Clear(visited, 0, visited.Length);
                genInt = 1;
            }
            scratch.Generation = genInt;
            ushort gen = (ushort)genInt;

            var cameFrom = scratch.CameFrom;
            var queue = scratch.Queue;

            int head = 0, tail = 0;
            queue[tail++] = startP;
            visited[startP] = gen;
            cameFrom[startP] = startP;
            bool found = false;

            // Unrolled 8-way BFS in exact Steps order: (+1,0), (-1,0), (0,+1), (0,-1), (+1,+1), (+1,-1), (-1,+1), (-1,-1).
            while (head < tail)
            {
                int cur = queue[head++];

                int n0 = cur + 1;
                bool eOpen = (navMask[n0] & blockMask) == 0;
                if ((eOpen || n0 == goalP) && visited[n0] != gen)
                {
                    visited[n0] = gen;
                    cameFrom[n0] = cur;
                    if (n0 == goalP) { found = true; break; }
                    queue[tail++] = n0;
                }

                int n1 = cur - 1;
                bool wOpen = (navMask[n1] & blockMask) == 0;
                if ((wOpen || n1 == goalP) && visited[n1] != gen)
                {
                    visited[n1] = gen;
                    cameFrom[n1] = cur;
                    if (n1 == goalP) { found = true; break; }
                    queue[tail++] = n1;
                }

                int n2 = cur + stride;
                bool sOpen = (navMask[n2] & blockMask) == 0;
                if ((sOpen || n2 == goalP) && visited[n2] != gen)
                {
                    visited[n2] = gen;
                    cameFrom[n2] = cur;
                    if (n2 == goalP) { found = true; break; }
                    queue[tail++] = n2;
                }

                int n3 = cur - stride;
                bool nOpen = (navMask[n3] & blockMask) == 0;
                if ((nOpen || n3 == goalP) && visited[n3] != gen)
                {
                    visited[n3] = gen;
                    cameFrom[n3] = cur;
                    if (n3 == goalP) { found = true; break; }
                    queue[tail++] = n3;
                }

                if (eOpen)
                {
                    if (sOpen)
                    {
                        int n4 = n2 + 1;
                        if (visited[n4] != gen && ((navMask[n4] & blockMask) == 0 || n4 == goalP))
                        {
                            visited[n4] = gen;
                            cameFrom[n4] = cur;
                            if (n4 == goalP) { found = true; break; }
                            queue[tail++] = n4;
                        }
                    }
                    if (nOpen)
                    {
                        int n5 = n3 + 1;
                        if (visited[n5] != gen && ((navMask[n5] & blockMask) == 0 || n5 == goalP))
                        {
                            visited[n5] = gen;
                            cameFrom[n5] = cur;
                            if (n5 == goalP) { found = true; break; }
                            queue[tail++] = n5;
                        }
                    }
                }

                if (wOpen)
                {
                    if (sOpen)
                    {
                        int n6 = n2 - 1;
                        if (visited[n6] != gen && ((navMask[n6] & blockMask) == 0 || n6 == goalP))
                        {
                            visited[n6] = gen;
                            cameFrom[n6] = cur;
                            if (n6 == goalP) { found = true; break; }
                            queue[tail++] = n6;
                        }
                    }
                    if (nOpen)
                    {
                        int n7 = n3 - 1;
                        if (visited[n7] != gen && ((navMask[n7] & blockMask) == 0 || n7 == goalP))
                        {
                            visited[n7] = gen;
                            cameFrom[n7] = cur;
                            if (n7 == goalP) { found = true; break; }
                            queue[tail++] = n7;
                        }
                    }
                }
            }
            if (!found)
            {
                if (useCache)
                {
                    ref var entry = ref scratch.PathCache![pathCacheIdx];
                    entry.Map = map;
                    entry.Constructs = constructs;
                    entry.MapVersion = mapVersion;
                    entry.NavVersion = compVersion;
                    entry.StartP = startP;
                    entry.GoalP = goalP;
                    entry.Offset = 0;
                    entry.Count = 0;
                    entry.Epoch = scratch.PathPoolEpoch;
                    entry.BlockMask = (byte)blockMask;
                    entry.Found = false;
                    entry.Valid = true;

                    if (!compValid && tail >= ComponentBuildThreshold)
                    {
                        ref var slot = ref scratch.Components[compSlotIdx];
                        if (slot.Comp == null || slot.Comp.Length < paddedLen) slot.Comp = new ushort[paddedLen];
                        slot.Map = map;
                        slot.Constructs = constructs;
                        slot.MapVersion = mapVersion;
                        slot.Version = compVersion;
                        slot.Valid = BuildComponents(navMask, blockMask, cols, rows, slot.Comp, queue);
                    }
                }
                return false;
            }

            for (int cur = goalP; cur != startP; cur = cameFrom[cur])
            {
                int cz = cur / stride - 1;
                int cx = cur - (cz + 1) * stride - 1;
                path.Add(((cx + 0.5f) * tile, (cz + 0.5f) * tile));
            }
            path.Reverse();
            // Finish on the exact goal point rather than the centre of its tile.
            if (path.Count > 0) path[path.Count - 1] = (toX, toZ);
            else path.Add((toX, toZ));

            if (useCache)
            {
                int interCount = path.Count - 1;
                var pool = scratch.PathPool!;
                if (interCount <= pool.Length)
                {
                    if (scratch.PathPoolCursor + interCount > pool.Length)
                    {
                        scratch.PathPoolCursor = 0;
                        if (++scratch.PathPoolEpoch == 0)
                        {
                            Array.Clear(scratch.PathCache!, 0, scratch.PathCache!.Length);
                            scratch.PathPoolEpoch = 1;
                        }
                    }
                    int offset = scratch.PathPoolCursor;
                    for (int i = 0; i < interCount; i++) pool[offset + i] = path[i];
                    scratch.PathPoolCursor = offset + interCount;
                    ref var entry = ref scratch.PathCache![pathCacheIdx];
                    entry.Map = map;
                    entry.Constructs = constructs;
                    entry.MapVersion = mapVersion;
                    entry.NavVersion = compVersion;
                    entry.StartP = startP;
                    entry.GoalP = goalP;
                    entry.Offset = offset;
                    entry.Count = interCount;
                    entry.Epoch = scratch.PathPoolEpoch;
                    entry.BlockMask = (byte)blockMask;
                    entry.Found = true;
                    entry.Valid = true;
                }
            }
            return true;
        }

        private static bool ComponentsConnect(ushort[] comp, int startP, int goalP, int stride, ushort sc, ushort gc)
        {
            if (sc != 0)
                return comp[goalP + 1] == sc || comp[goalP - 1] == sc || comp[goalP + stride] == sc || comp[goalP - stride] == sc;
            if (gc != 0)
                return comp[startP + 1] == gc || comp[startP - 1] == gc || comp[startP + stride] == gc || comp[startP - stride] == gc;
            ushort g0 = comp[goalP + 1], g1 = comp[goalP - 1], g2 = comp[goalP + stride], g3 = comp[goalP - stride];
            if ((g0 | g1 | g2 | g3) == 0) return false;
            ushort s = comp[startP + 1];
            if (s != 0 && (s == g0 || s == g1 || s == g2 || s == g3)) return true;
            s = comp[startP - 1];
            if (s != 0 && (s == g0 || s == g1 || s == g2 || s == g3)) return true;
            s = comp[startP + stride];
            if (s != 0 && (s == g0 || s == g1 || s == g2 || s == g3)) return true;
            s = comp[startP - stride];
            return s != 0 && (s == g0 || s == g1 || s == g2 || s == g3);
        }

        private static bool BuildComponents(byte[] navMask, int blockMask, int cols, int rows, ushort[] comp, int[] queue)
        {
            int stride = cols + 2;
            int paddedLen = stride * (rows + 2);
            Array.Clear(comp, 0, paddedLen);
            int nextId = 0;
            for (int tz = 0; tz < rows; tz++)
            {
                int rowStart = (tz + 1) * stride + 1;
                int rowEnd = rowStart + cols;
                for (int p = rowStart; p < rowEnd; p++)
                {
                    if (comp[p] != 0 || (navMask[p] & blockMask) != 0) continue;
                    if (++nextId > ushort.MaxValue) return false;
                    ushort id = (ushort)nextId;
                    comp[p] = id;
                    int head = 0, tail = 0;
                    queue[tail++] = p;
                    while (head < tail)
                    {
                        int cur = queue[head++];
                        int n0 = cur + 1;
                        if (comp[n0] == 0 && (navMask[n0] & blockMask) == 0) { comp[n0] = id; queue[tail++] = n0; }
                        int n1 = cur - 1;
                        if (comp[n1] == 0 && (navMask[n1] & blockMask) == 0) { comp[n1] = id; queue[tail++] = n1; }
                        int n2 = cur + stride;
                        if (comp[n2] == 0 && (navMask[n2] & blockMask) == 0) { comp[n2] = id; queue[tail++] = n2; }
                        int n3 = cur - stride;
                        if (comp[n3] == 0 && (navMask[n3] & blockMask) == 0) { comp[n3] = id; queue[tail++] = n3; }
                    }
                }
            }
            return true;
        }

        private static byte[] BuildFallbackMask(WorldMap map, ConstructField? constructs, bool carrier, bool jumper, bool ignoreBuilt, Scratch scratch, int paddedLen)
        {
            if (scratch.FallbackNavMask.Length < paddedLen) scratch.FallbackNavMask = new byte[paddedLen];
            var mask = scratch.FallbackNavMask;
            for (int i = 0; i < paddedLen; i++) mask[i] = MaskNav;
            int cols = map.Cols, rows = map.Rows, stride = cols + 2;
            for (int tz = 0; tz < rows; tz++)
            {
                int dstRow = (tz + 1) * stride + 1;
                for (int tx = 0; tx < cols; tx++)
                    mask[dstRow + tx] = Blocked(map, constructs, tx, tz, carrier, jumper, ignoreBuilt) ? MaskNav : (byte)0;
            }
            return mask;
        }

        /// <summary>
        /// Every tile a walk from the point reaches, by <see cref="Find"/>'s rules (no constructs): what a search from any
        /// open tile back to the point would find, for many such questions at the cost of one search.
        /// </summary>
        public static bool[] Reach(WorldMap map, float fromX, float fromZ)
        {
            const float tile = SimConstants.TileSize;
            int cols = map.Cols;
            var reached = new bool[map.Cols * map.Rows];
            int sx = (int)MathF.Floor(fromX / tile), sz = (int)MathF.Floor(fromZ / tile);
            if (map.IsSolid(sx, sz)) return reached;
            var queue = new Queue<int>();
            int start = sz * cols + sx;
            reached[start] = true;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                int cx = cur % cols, cz = cur / cols;
                foreach (var (dx, dz) in Steps)
                {
                    int nx = cx + dx, nz = cz + dz;
                    if (Blocked(map, null, nx, nz, false, false)) continue;
                    if (dx != 0 && dz != 0 && (Blocked(map, null, cx + dx, cz, false, false) || Blocked(map, null, cx, cz + dz, false, false))) continue;
                    int next = nz * cols + nx;
                    if (reached[next]) continue;
                    reached[next] = true;
                    queue.Enqueue(next);
                }
            }
            return reached;
        }

        private static bool Blocked(WorldMap map, ConstructField? constructs, int tx, int tz, bool carrier, bool jumper, bool ignoreBuilt = false) =>
            (constructs != null ? constructs.NavBlocked(tx, tz) : map.IsNavBlocked(tx, tz))
            || (!ignoreBuilt && constructs != null && constructs.Blocks(tx, tz, carrier, jumper));
    }
}
