using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Core;

namespace PerformativeMail.Sim.World
{
    /// <summary>
    /// Breadth-first tile path for bots and enemies. 8-way, never cutting a corner; waypoints are
    /// tile centres. It keeps to tiles a walker can cross without touching a house or a solid prop
    /// (<see cref="WorldMap.IsNavBlocked"/>), anything the carriers built, cliff tiles
    /// (<see cref="WorldMap.IsCliff"/>), or orthogonal terrain edges whose tile-centre height delta
    /// exceeds <see cref="WalkerMaxStepCm"/>. Only the start and goal tiles may be nav-blocked; a goal
    /// tile that is a cliff is unreachable unless it is also the start tile.
    /// </summary>
    public static class TilePathfinder
    {
        /// <summary>
        /// Maximum passable tile-centre height difference in centimetres between orthogonally adjacent
        /// tiles (35° over a 2 m tile, matching <see cref="IslandTerrain.CliffSlopeCm"/> = 140 cm).
        /// Smooth slopes up to 35° (tile-centre rise &lt;= 140 cm) are passable; edges with
        /// <c>|centerH(A) - centerH(B)| &gt; WalkerMaxStepCm</c> are blocked symmetrically, and cliff
        /// tiles (<see cref="WorldMap.IsCliff"/>) are blocked.
        /// </summary>
        public const int WalkerMaxStepCm = IslandTerrain.CliffSlopeCm;

        /// <summary>Bit flags stored per tile in the padded nav mask grid.</summary>
        internal const byte MaskNav = 1 << 0;
        internal const byte MaskSolid = 1 << 1;
        internal const byte MaskJoins = 1 << 2;
        internal const byte MaskGate = 1 << 3;
        internal const byte MaskGateJoins = 1 << 4;
        internal const byte MaskAnyConstruct = MaskSolid | MaskJoins | MaskGate | MaskGateJoins;

        /// <summary>
        /// Bit flags stored per tile in <see cref="WorldMap.PaddedTerrainMask"/>: four symmetric
        /// blocked-edge bits (one per cardinal direction) plus a per-tile cliff bit.
        /// </summary>
        internal const byte TerrainBlockE = 1 << 0;
        internal const byte TerrainBlockW = 1 << 1;
        internal const byte TerrainBlockS = 1 << 2;
        internal const byte TerrainBlockN = 1 << 3;
        internal const byte TerrainCliff = 1 << 4;
        internal const byte TerrainBlockAll = TerrainBlockE | TerrainBlockW | TerrainBlockS | TerrainBlockN | TerrainCliff;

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
                public int TerrainVersion;
                public int Version;
                public ushort[]? Comp;
                public bool Valid;
            }

            internal struct PathCacheEntry
            {
                public WorldMap? Map;
                public ConstructField? Constructs;
                public int MapVersion;
                public int TerrainVersion;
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

            int cols = map.Cols, rows = map.Rows;
            int stride = cols + 2;
            int paddedLen = stride * (rows + 2);
            int startP = (sz + 1) * stride + (sx + 1);
            int goalP = (gz + 1) * stride + (gx + 1);

            bool hasTerrain = map.HasTerrainBlocks;
            byte[]? terrainMask = hasTerrain ? map.PaddedTerrainMask : null;
            // A goal tile that is a cliff is unreachable (unless it is the start tile, handled above).
            if (hasTerrain && (terrainMask![goalP] & TerrainCliff) != 0) return false;

            bool reusableScratch = scratch != null;
            scratch ??= new Scratch();
            scratch.EnsureCapacity(cols, rows);

            byte[] navMask;
            int blockMask;
            bool useCache;
            int compSlotIdx = 0;
            int compVersion = 0;
            int mapVersion = map.NavVersion;
            int terrainVersion = map.TerrainVersion;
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

            // Pure memoization of identical (map, constructs, navVersion, terrainVersion, blockMask, startTile, goalTile) searches.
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
                    && entry.TerrainVersion == terrainVersion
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
            // Because 8-way no-corner-cutting diagonal moves require both shared orthogonal neighbours to be open
            // and all four edges around the 2x2 corner to be open (and terrain edge blocks are symmetric),
            // 8-way connectivity on open non-cliff tiles is identical to 4-way connectivity. For non-adjacent start/goal,
            // a valid path exists iff an open start/start-cardinal tile (via open edge) shares a component with an open
            // goal/goal-cardinal tile (via open edge).
            bool compValid = false;
            if (useCache)
            {
                ref var slot = ref scratch.Components[compSlotIdx];
                compValid = slot.Valid
                    && ReferenceEquals(slot.Map, map)
                    && ReferenceEquals(slot.Constructs, constructs)
                    && slot.MapVersion == mapVersion
                    && slot.TerrainVersion == terrainVersion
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
                    else if (!(hasTerrain
                        ? ComponentsConnectTerrain(comp, terrainMask!, startP, goalP, stride, sc, gc)
                        : ComponentsConnect(comp, startP, goalP, stride, sc, gc)))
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
            if (!hasTerrain)
            {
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
            }
            else
            {
                var tm = terrainMask!;
                while (head < tail)
                {
                    int cur = queue[head++];
                    byte tmCur = tm[cur];

                    int n0 = cur + 1;
                    bool eOpen = false;
                    if ((tmCur & TerrainBlockE) == 0)
                    {
                        eOpen = (navMask[n0] & blockMask) == 0 && (tm[n0] & TerrainCliff) == 0;
                        if ((eOpen || n0 == goalP) && visited[n0] != gen)
                        {
                            visited[n0] = gen;
                            cameFrom[n0] = cur;
                            if (n0 == goalP) { found = true; break; }
                            queue[tail++] = n0;
                        }
                    }

                    int n1 = cur - 1;
                    bool wOpen = false;
                    if ((tmCur & TerrainBlockW) == 0)
                    {
                        wOpen = (navMask[n1] & blockMask) == 0 && (tm[n1] & TerrainCliff) == 0;
                        if ((wOpen || n1 == goalP) && visited[n1] != gen)
                        {
                            visited[n1] = gen;
                            cameFrom[n1] = cur;
                            if (n1 == goalP) { found = true; break; }
                            queue[tail++] = n1;
                        }
                    }

                    int n2 = cur + stride;
                    bool sOpen = false;
                    if ((tmCur & TerrainBlockS) == 0)
                    {
                        sOpen = (navMask[n2] & blockMask) == 0 && (tm[n2] & TerrainCliff) == 0;
                        if ((sOpen || n2 == goalP) && visited[n2] != gen)
                        {
                            visited[n2] = gen;
                            cameFrom[n2] = cur;
                            if (n2 == goalP) { found = true; break; }
                            queue[tail++] = n2;
                        }
                    }

                    int n3 = cur - stride;
                    bool nOpen = false;
                    if ((tmCur & TerrainBlockN) == 0)
                    {
                        nOpen = (navMask[n3] & blockMask) == 0 && (tm[n3] & TerrainCliff) == 0;
                        if ((nOpen || n3 == goalP) && visited[n3] != gen)
                        {
                            visited[n3] = gen;
                            cameFrom[n3] = cur;
                            if (n3 == goalP) { found = true; break; }
                            queue[tail++] = n3;
                        }
                    }

                    // Diagonals: both orthogonal neighbours open (implies cur->ortho edges open & non-cliff),
                    // both edges from those orthogonals into the diagonal open (tested symmetrically via the
                    // diagonal's own reverse edge bits), and the diagonal tile itself not a cliff.
                    if (eOpen)
                    {
                        if (sOpen)
                        {
                            int n4 = n2 + 1;
                            if (visited[n4] != gen
                                && (tm[n4] & (TerrainBlockN | TerrainBlockW | TerrainCliff)) == 0
                                && ((navMask[n4] & blockMask) == 0 || n4 == goalP))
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
                            if (visited[n5] != gen
                                && (tm[n5] & (TerrainBlockS | TerrainBlockW | TerrainCliff)) == 0
                                && ((navMask[n5] & blockMask) == 0 || n5 == goalP))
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
                            if (visited[n6] != gen
                                && (tm[n6] & (TerrainBlockN | TerrainBlockE | TerrainCliff)) == 0
                                && ((navMask[n6] & blockMask) == 0 || n6 == goalP))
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
                            if (visited[n7] != gen
                                && (tm[n7] & (TerrainBlockS | TerrainBlockE | TerrainCliff)) == 0
                                && ((navMask[n7] & blockMask) == 0 || n7 == goalP))
                            {
                                visited[n7] = gen;
                                cameFrom[n7] = cur;
                                if (n7 == goalP) { found = true; break; }
                                queue[tail++] = n7;
                            }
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
                    entry.TerrainVersion = terrainVersion;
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
                        slot.TerrainVersion = terrainVersion;
                        slot.Version = compVersion;
                        slot.Valid = hasTerrain
                            ? BuildComponentsTerrain(navMask, terrainMask!, blockMask, cols, rows, slot.Comp, queue)
                            : BuildComponents(navMask, blockMask, cols, rows, slot.Comp, queue);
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
                    entry.TerrainVersion = terrainVersion;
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

        private static bool ComponentsConnectTerrain(ushort[] comp, byte[] terrainMask, int startP, int goalP, int stride, ushort sc, ushort gc)
        {
            if (sc != 0)
            {
                byte tmg = terrainMask[goalP];
                return ((tmg & TerrainBlockE) == 0 && comp[goalP + 1] == sc)
                    || ((tmg & TerrainBlockW) == 0 && comp[goalP - 1] == sc)
                    || ((tmg & TerrainBlockS) == 0 && comp[goalP + stride] == sc)
                    || ((tmg & TerrainBlockN) == 0 && comp[goalP - stride] == sc);
            }
            if (gc != 0)
            {
                byte tms = terrainMask[startP];
                return ((tms & TerrainBlockE) == 0 && comp[startP + 1] == gc)
                    || ((tms & TerrainBlockW) == 0 && comp[startP - 1] == gc)
                    || ((tms & TerrainBlockS) == 0 && comp[startP + stride] == gc)
                    || ((tms & TerrainBlockN) == 0 && comp[startP - stride] == gc);
            }
            byte tmg2 = terrainMask[goalP];
            ushort g0 = (tmg2 & TerrainBlockE) == 0 ? comp[goalP + 1] : (ushort)0;
            ushort g1 = (tmg2 & TerrainBlockW) == 0 ? comp[goalP - 1] : (ushort)0;
            ushort g2 = (tmg2 & TerrainBlockS) == 0 ? comp[goalP + stride] : (ushort)0;
            ushort g3 = (tmg2 & TerrainBlockN) == 0 ? comp[goalP - stride] : (ushort)0;
            if ((g0 | g1 | g2 | g3) == 0) return false;
            byte tms2 = terrainMask[startP];
            ushort s;
            if ((tms2 & TerrainBlockE) == 0 && (s = comp[startP + 1]) != 0 && (s == g0 || s == g1 || s == g2 || s == g3)) return true;
            if ((tms2 & TerrainBlockW) == 0 && (s = comp[startP - 1]) != 0 && (s == g0 || s == g1 || s == g2 || s == g3)) return true;
            if ((tms2 & TerrainBlockS) == 0 && (s = comp[startP + stride]) != 0 && (s == g0 || s == g1 || s == g2 || s == g3)) return true;
            if ((tms2 & TerrainBlockN) == 0 && (s = comp[startP - stride]) != 0 && (s == g0 || s == g1 || s == g2 || s == g3)) return true;
            return false;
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

        private static bool BuildComponentsTerrain(byte[] navMask, byte[] terrainMask, int blockMask, int cols, int rows, ushort[] comp, int[] queue)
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
                    if (comp[p] != 0 || (navMask[p] & blockMask) != 0 || (terrainMask[p] & TerrainCliff) != 0) continue;
                    if (++nextId > ushort.MaxValue) return false;
                    ushort id = (ushort)nextId;
                    comp[p] = id;
                    int head = 0, tail = 0;
                    queue[tail++] = p;
                    while (head < tail)
                    {
                        int cur = queue[head++];
                        byte tmCur = terrainMask[cur];
                        int n0 = cur + 1;
                        if ((tmCur & TerrainBlockE) == 0 && comp[n0] == 0 && (navMask[n0] & blockMask) == 0 && (terrainMask[n0] & TerrainCliff) == 0)
                        { comp[n0] = id; queue[tail++] = n0; }
                        int n1 = cur - 1;
                        if ((tmCur & TerrainBlockW) == 0 && comp[n1] == 0 && (navMask[n1] & blockMask) == 0 && (terrainMask[n1] & TerrainCliff) == 0)
                        { comp[n1] = id; queue[tail++] = n1; }
                        int n2 = cur + stride;
                        if ((tmCur & TerrainBlockS) == 0 && comp[n2] == 0 && (navMask[n2] & blockMask) == 0 && (terrainMask[n2] & TerrainCliff) == 0)
                        { comp[n2] = id; queue[tail++] = n2; }
                        int n3 = cur - stride;
                        if ((tmCur & TerrainBlockN) == 0 && comp[n3] == 0 && (navMask[n3] & blockMask) == 0 && (terrainMask[n3] & TerrainCliff) == 0)
                        { comp[n3] = id; queue[tail++] = n3; }
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// True if the straight segment from <c>(x0, z0)</c> to <c>(x1, z1)</c> stays in bounds and
        /// crosses no cliff tile and no blocked terrain edge (<c>|Δh| &gt; WalkerMaxStepCm</c>), applying
        /// the same no-corner-cutting rule on diagonal tile transitions as <see cref="Find"/>.
        /// Allocates zero bytes.
        /// </summary>
        public static bool TerrainLineClear(WorldMap map, float x0, float z0, float x1, float z1)
        {
            if (!float.IsFinite(x0) || !float.IsFinite(z0) || !float.IsFinite(x1) || !float.IsFinite(z1)) return false;
            const float tile = SimConstants.TileSize;
            int cols = map.Cols, rows = map.Rows;
            int prevTx = (int)MathF.Floor(x0 / tile), prevTz = (int)MathF.Floor(z0 / tile);
            int endTx = (int)MathF.Floor(x1 / tile), endTz = (int)MathF.Floor(z1 / tile);
            if ((uint)prevTx >= (uint)cols || (uint)prevTz >= (uint)rows || (uint)endTx >= (uint)cols || (uint)endTz >= (uint)rows)
                return false;
            if (!map.HasTerrainBlocks) return true;
            if (prevTx == endTx && prevTz == endTz) return true;

            byte[] tm = map.PaddedTerrainMask;
            int stride = cols + 2;
            float dx = x1 - x0, dz = z1 - z0;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            int steps = Math.Max(1, (int)MathF.Ceiling(dist / 0.5f));
            int prevP = (prevTz + 1) * stride + (prevTx + 1);

            for (int i = 1; i <= steps; i++)
            {
                int tx, tz;
                if (i == steps)
                {
                    tx = endTx;
                    tz = endTz;
                }
                else
                {
                    float t = i / (float)steps;
                    tx = (int)MathF.Floor((x0 + dx * t) / tile);
                    tz = (int)MathF.Floor((z0 + dz * t) / tile);
                    if ((uint)tx >= (uint)cols || (uint)tz >= (uint)rows) return false;
                }
                if (tx == prevTx && tz == prevTz) continue;

                int dtx = tx - prevTx, dtz = tz - prevTz;
                int curP = (tz + 1) * stride + (tx + 1);
                if (dtz == 0)
                {
                    byte dirBit = dtx > 0 ? TerrainBlockE : TerrainBlockW;
                    if ((tm[prevP] & dirBit) != 0 || (tm[curP] & TerrainCliff) != 0) return false;
                }
                else if (dtx == 0)
                {
                    byte dirBit = dtz > 0 ? TerrainBlockS : TerrainBlockN;
                    if ((tm[prevP] & dirBit) != 0 || (tm[curP] & TerrainCliff) != 0) return false;
                }
                else
                {
                    // Diagonal tile transition: require both orthogonal edges out of prev open,
                    // both orthogonal neighbours non-cliff, both edges into cur open, and cur non-cliff.
                    byte xBit = dtx > 0 ? TerrainBlockE : TerrainBlockW;
                    byte zBit = dtz > 0 ? TerrainBlockS : TerrainBlockN;
                    byte invXBit = dtx > 0 ? TerrainBlockW : TerrainBlockE;
                    byte invZBit = dtz > 0 ? TerrainBlockN : TerrainBlockS;
                    if ((tm[prevP] & (xBit | zBit)) != 0) return false;
                    if ((tm[prevP + dtx] & TerrainCliff) != 0 || (tm[prevP + dtz * stride] & TerrainCliff) != 0) return false;
                    if ((tm[curP] & (invXBit | invZBit | TerrainCliff)) != 0) return false;
                }

                prevTx = tx;
                prevTz = tz;
                prevP = curP;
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
            int cols = map.Cols, rows = map.Rows;
            var reached = new bool[cols * rows];
            int sx = (int)MathF.Floor(fromX / tile), sz = (int)MathF.Floor(fromZ / tile);
            if (map.IsSolid(sx, sz)) return reached;
            var queue = new Queue<int>();
            int start = sz * cols + sx;
            reached[start] = true;
            queue.Enqueue(start);
            if (!map.HasTerrainBlocks)
            {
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

            byte[] tm = map.PaddedTerrainMask;
            int stride = cols + 2;
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                int cx = cur % cols, cz = cur / cols;
                int curP = (cz + 1) * stride + (cx + 1);
                byte tmCur = tm[curP];

                bool eOpen = (tmCur & TerrainBlockE) == 0 && !Blocked(map, null, cx + 1, cz, false, false) && (tm[curP + 1] & TerrainCliff) == 0;
                if (eOpen)
                {
                    int next = cur + 1;
                    if (!reached[next]) { reached[next] = true; queue.Enqueue(next); }
                }

                bool wOpen = (tmCur & TerrainBlockW) == 0 && !Blocked(map, null, cx - 1, cz, false, false) && (tm[curP - 1] & TerrainCliff) == 0;
                if (wOpen)
                {
                    int next = cur - 1;
                    if (!reached[next]) { reached[next] = true; queue.Enqueue(next); }
                }

                bool sOpen = (tmCur & TerrainBlockS) == 0 && !Blocked(map, null, cx, cz + 1, false, false) && (tm[curP + stride] & TerrainCliff) == 0;
                if (sOpen)
                {
                    int next = cur + cols;
                    if (!reached[next]) { reached[next] = true; queue.Enqueue(next); }
                }

                bool nOpen = (tmCur & TerrainBlockN) == 0 && !Blocked(map, null, cx, cz - 1, false, false) && (tm[curP - stride] & TerrainCliff) == 0;
                if (nOpen)
                {
                    int next = cur - cols;
                    if (!reached[next]) { reached[next] = true; queue.Enqueue(next); }
                }

                if (eOpen)
                {
                    if (sOpen && !Blocked(map, null, cx + 1, cz + 1, false, false)
                        && (tm[curP + stride + 1] & (TerrainBlockN | TerrainBlockW | TerrainCliff)) == 0)
                    {
                        int next = cur + cols + 1;
                        if (!reached[next]) { reached[next] = true; queue.Enqueue(next); }
                    }
                    if (nOpen && !Blocked(map, null, cx + 1, cz - 1, false, false)
                        && (tm[curP - stride + 1] & (TerrainBlockS | TerrainBlockW | TerrainCliff)) == 0)
                    {
                        int next = cur - cols + 1;
                        if (!reached[next]) { reached[next] = true; queue.Enqueue(next); }
                    }
                }

                if (wOpen)
                {
                    if (sOpen && !Blocked(map, null, cx - 1, cz + 1, false, false)
                        && (tm[curP + stride - 1] & (TerrainBlockN | TerrainBlockE | TerrainCliff)) == 0)
                    {
                        int next = cur + cols - 1;
                        if (!reached[next]) { reached[next] = true; queue.Enqueue(next); }
                    }
                    if (nOpen && !Blocked(map, null, cx - 1, cz - 1, false, false)
                        && (tm[curP - stride - 1] & (TerrainBlockS | TerrainBlockE | TerrainCliff)) == 0)
                    {
                        int next = cur - cols - 1;
                        if (!reached[next]) { reached[next] = true; queue.Enqueue(next); }
                    }
                }
            }
            return reached;
        }

        private static bool Blocked(WorldMap map, ConstructField? constructs, int tx, int tz, bool carrier, bool jumper, bool ignoreBuilt = false) =>
            (constructs != null ? constructs.NavBlocked(tx, tz) : map.IsNavBlocked(tx, tz))
            || (!ignoreBuilt && constructs != null && constructs.Blocks(tx, tz, carrier, jumper));
    }
}
