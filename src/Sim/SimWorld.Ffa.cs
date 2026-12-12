using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim
{
    /// <summary>
    /// Free-for-All combat support (FFA-002): deterministic walkable spawn points and Small Package
    /// ammo pickup points on land, walk-over pickup collection/respawn without per-tick allocations,
    /// max-min-distance respawn placement, and the single knockout hook for FFA-003.
    /// </summary>
    public sealed partial class SimWorld
    {
        private struct FfaPoint
        {
            public int Tx, Tz;
            public float X, Z;
        }

        private struct FfaPickupSlot
        {
            public int Tx, Tz;
            public float X, Z;
            /// <summary>Id of the active <see cref="LootBundle"/> in <see cref="_loot"/>; 0 while waiting to respawn.</summary>
            public uint ActiveLootId;
            /// <summary>Tick at which to respawn the pickup once taken; 0 while active or inactive.</summary>
            public uint RespawnTick;
        }

        /// <summary>Number of candidate respawn points precomputed around the island for FFA.</summary>
        private const int FfaTargetSpawnPoints = 16;

        /// <summary>Mail id base for FFA Small Package cannon ammo (disjoint from spawner and playtest ids).</summary>
        private const uint FfaAmmoMailIdBase = 0xE0000000u;

        private FfaPoint[] _ffaSpawnPoints = Array.Empty<FfaPoint>();
        private int _ffaSpawnCount;
        private FfaPickupSlot[] _ffaPickupSlots = Array.Empty<FfaPickupSlot>();
        private int _ffaPickupCount;
        private bool _ffaPointsBuilt;
        private ulong _ffaPointsMapHash;
        private uint _ffaPointsSeed;
        private int _ffaPointsRequestedPickups;
        private bool _ffaPickupsActive;
        private uint _ffaAmmoMailSeq;
        private uint _ffaRespawnSeq;

        /// <summary>Number of precomputed FFA spawn candidate points for the current map and seed.</summary>
        public int FfaSpawnCount => _ffaSpawnCount;

        /// <summary>World coordinates of precomputed FFA spawn candidate <paramref name="index"/>.</summary>
        public (float X, float Z) GetFfaSpawnPoint(int index)
        {
            ref readonly var pt = ref _ffaSpawnPoints[index];
            return (pt.X, pt.Z);
        }

        /// <summary>Number of precomputed FFA Small Package pickup slots for the current map and seed.</summary>
        public int FfaPickupCount => _ffaPickupCount;

        /// <summary>World coordinates and live state of FFA ammo pickup slot <paramref name="index"/>.</summary>
        public (float X, float Z, uint ActiveLootId, uint RespawnTick) GetFfaPickupSlot(int index)
        {
            ref readonly var s = ref _ffaPickupSlots[index];
            return (s.X, s.Z, s.ActiveLootId, s.RespawnTick);
        }

        /// <summary>
        /// Resolves the present player credited with knocking out <paramref name="victim"/> in
        /// Free-for-All, falling back to <see cref="Player.LastAttacker"/> when the lethal blow had no
        /// direct attacker. An explicitly passed <paramref name="attacker"/> (e.g. a cannon shell in
        /// flight) still gets credit while dead (trade kill) as long as the same player instance remains
        /// in <see cref="_players"/> and is not <see cref="Player.Away"/>; credit via the
        /// <see cref="Player.LastAttacker"/> fallback (<paramref name="attacker"/> == null) still
        /// requires a living, present, non-away player. Returns null outside active match play, on
        /// suicide, environmental death, or when the candidate is away, no longer in the world, or
        /// (for fallback) dead.
        /// </summary>
        private Player? ResolveFfaKiller(Player victim, Player? attacker)
        {
            if (Run.Phase != RunPhase.Delivery || !RunModes.IsFfa(Run.Mode)) return null;
            bool explicitAttacker = attacker != null;
            var candidate = attacker ?? GetPlayer(victim.LastAttacker);
            if (candidate == null || ReferenceEquals(candidate, victim) || candidate.Id == victim.Id) return null;
            if (candidate.Away || (!explicitAttacker && candidate.Dead)) return null;
            return ReferenceEquals(GetPlayer(candidate.Id), candidate) ? candidate : null;
        }

        /// <summary>
        /// Single knockout hook for Free-for-All (FFA-003): credits the resolved attacker's
        /// <see cref="Player.FfaKills"/> (never negative; includes dead explicit attackers for trade
        /// kills) and checks kill-limit or sudden-death match termination through
        /// <see cref="EndFfaMatch"/>.
        /// </summary>
        private void OnFfaKnockout(Player victim, Player? attacker)
        {
            var killer = ResolveFfaKiller(victim, attacker);
            if (killer == null) return;
            if (killer.FfaKills < int.MaxValue) killer.FfaKills++;
            EndFfaMatch(timeUp: false);
        }

        /// <summary>
        /// Scans <see cref="_players"/> without allocating to find the top FFA kill count and how many
        /// players hold it. <paramref name="soleLeader"/> is non-null iff <paramref name="leaderCount"/> == 1.
        /// </summary>
        private void FindFfaLeaders(out Player? soleLeader, out int topScore, out int leaderCount)
        {
            soleLeader = null;
            topScore = -1;
            leaderCount = 0;
            for (int i = 0; i < _players.Count; i++)
            {
                var p = _players[i];
                int score = p.FfaKills;
                if (score > topScore)
                {
                    topScore = score;
                    soleLeader = p;
                    leaderCount = 1;
                }
                else if (score == topScore)
                {
                    soleLeader = null;
                    leaderCount++;
                }
            }
        }

        private void InvalidateFfaPoints()
        {
            _ffaPointsBuilt = false;
            _ffaSpawnCount = 0;
            _ffaPickupCount = 0;
            _ffaPickupsActive = false;
        }

        /// <summary>
        /// Precomputes deterministic, walkable, reachable, spread-out spawn and ammo pickup points
        /// from <see cref="SimSettings.Seed"/> once at FFA setup so stepping allocates nothing per tick.
        /// </summary>
        private void EnsureFfaPoints()
        {
            int wantPickups = _combat.FfaPickupCount;
            if (_ffaPointsBuilt && _ffaPointsMapHash == Map.MapHash && _ffaPointsSeed == Settings.Seed && _ffaPointsRequestedPickups == wantPickups)
                return;

            int cols = Map.Cols, rows = Map.Rows;
            const float tile = SimConstants.TileSize;
            float chestClear = MapChestDef.Radius + _move.Radius + 0.35f;
            float chestClearSq = chestClear * chestClear;

            // Flood-fill walkable land reachable from the Post Office spawn pad so no point is trapped or in water.
            int startTx = Math.Clamp((int)MathF.Floor(Map.PostOffice.SpawnPadX / tile), 0, Math.Max(0, cols - 1));
            int startTz = Math.Clamp((int)MathF.Floor(Map.PostOffice.SpawnPadZ / tile), 0, Math.Max(0, rows - 1));
            if (Map.IsNavBlocked(startTx, startTz))
            {
                bool found = false;
                for (int r = 1; r <= 6 && !found; r++)
                {
                    for (int dz = -r; dz <= r && !found; dz++)
                        for (int dx = -r; dx <= r && !found; dx++)
                        {
                            int tx = startTx + dx, tz = startTz + dz;
                            if (Map.InBounds(tx, tz) && !Map.IsNavBlocked(tx, tz))
                            {
                                startTx = tx; startTz = tz; found = true;
                            }
                        }
                }
            }

            var visited = new bool[cols * rows];
            var queue = new int[cols * rows];
            int head = 0, tail = 0;
            if (Map.InBounds(startTx, startTz) && !Map.IsNavBlocked(startTx, startTz))
            {
                int idx = startTz * cols + startTx;
                visited[idx] = true;
                queue[tail++] = idx;
            }
            while (head < tail)
            {
                int cur = queue[head++];
                int cx = cur % cols, cz = cur / cols;
                TryVisit(cx + 1, cz);
                TryVisit(cx - 1, cz);
                TryVisit(cx, cz + 1);
                TryVisit(cx, cz - 1);
            }

            void TryVisit(int tx, int tz)
            {
                if (!Map.InBounds(tx, tz)) return;
                int idx = tz * cols + tx;
                if (visited[idx] || Map.IsNavBlocked(tx, tz)) return;
                visited[idx] = true;
                queue[tail++] = idx;
            }

            var preferred = new List<FfaPoint>();
            var fallback = new List<FfaPoint>();
            for (int tz = 1; tz < rows - 1; tz++)
            {
                for (int tx = 1; tx < cols - 1; tx++)
                {
                    if (!visited[tz * cols + tx]) continue;
                    var t = Map.GetTile(tx, tz);
                    if (t is TileType.Building or TileType.Water or TileType.DeepWater) continue;
                    float wx = (tx + 0.5f) * tile, wz = (tz + 0.5f) * tile;
                    bool blockedByChest = false;
                    for (int c = 0; c < Map.Chests.Count; c++)
                    {
                        float dx = wx - Map.Chests[c].X, dz = wz - Map.Chests[c].Z;
                        if (dx * dx + dz * dz <= chestClearSq) { blockedByChest = true; break; }
                    }
                    if (blockedByChest) continue;
                    var pt = new FfaPoint { Tx = tx, Tz = tz, X = wx, Z = wz };
                    if (t is TileType.Street or TileType.Yard or TileType.Beach) preferred.Add(pt);
                    else fallback.Add(pt);
                }
            }

            List<FfaPoint> pool;
            int minDesired = Math.Max(FfaTargetSpawnPoints, wantPickups);
            if (preferred.Count >= minDesired)
            {
                pool = preferred;
            }
            else
            {
                pool = new List<FfaPoint>(preferred.Count + fallback.Count);
                // Keep deterministic tile-index order across combined pools.
                int pi = 0, fi = 0;
                while (pi < preferred.Count || fi < fallback.Count)
                {
                    if (fi >= fallback.Count) pool.Add(preferred[pi++]);
                    else if (pi >= preferred.Count) pool.Add(fallback[fi++]);
                    else
                    {
                        int pk = preferred[pi].Tz * cols + preferred[pi].Tx;
                        int fk = fallback[fi].Tz * cols + fallback[fi].Tx;
                        pool.Add(pk <= fk ? preferred[pi++] : fallback[fi++]);
                    }
                }
            }
            if (pool.Count == 0)
            {
                pool.Add(new FfaPoint
                {
                    Tx = startTx, Tz = startTz,
                    X = Map.PostOffice.SpawnPadX, Z = Map.PostOffice.SpawnPadZ,
                });
            }

            var rng = new RngStream(Settings.Seed, "ffa");

            // 1. Spread-out spawn points via seed-anchored farthest-point sampling.
            int spawnCount = Math.Min(FfaTargetSpawnPoints, pool.Count);
            if (_ffaSpawnPoints.Length < spawnCount) _ffaSpawnPoints = new FfaPoint[spawnCount];
            _ffaSpawnCount = SampleSpreadPoints(pool, spawnCount, rng, _ffaSpawnPoints);

            // 2. Spread-out pickup points kept clear of spawn points so spawning does not immediately vacuum ammo.
            float spawnGap = _combat.LootPickupRange + 1.5f;
            float spawnGapSq = spawnGap * spawnGap;
            var pickupPool = new List<FfaPoint>(pool.Count);
            for (int i = 0; i < pool.Count; i++)
            {
                var pt = pool[i];
                bool tooClose = false;
                for (int s = 0; s < _ffaSpawnCount; s++)
                {
                    float dx = pt.X - _ffaSpawnPoints[s].X, dz = pt.Z - _ffaSpawnPoints[s].Z;
                    if (dx * dx + dz * dz < spawnGapSq) { tooClose = true; break; }
                }
                if (!tooClose) pickupPool.Add(pt);
            }
            if (pickupPool.Count < wantPickups)
            {
                pickupPool.Clear();
                for (int i = 0; i < pool.Count; i++)
                {
                    var pt = pool[i];
                    bool sameTile = false;
                    for (int s = 0; s < _ffaSpawnCount; s++)
                        if (pt.Tx == _ffaSpawnPoints[s].Tx && pt.Tz == _ffaSpawnPoints[s].Tz) { sameTile = true; break; }
                    if (!sameTile) pickupPool.Add(pt);
                }
            }
            if (pickupPool.Count < wantPickups) pickupPool = pool;

            int pickupCount = Math.Min(wantPickups, pickupPool.Count);
            var picked = new FfaPoint[pickupCount];
            pickupCount = SampleSpreadPoints(pickupPool, pickupCount, rng, picked);
            if (_ffaPickupSlots.Length < pickupCount) _ffaPickupSlots = new FfaPickupSlot[pickupCount];
            _ffaPickupCount = pickupCount;
            for (int i = 0; i < pickupCount; i++)
            {
                _ffaPickupSlots[i] = new FfaPickupSlot
                {
                    Tx = picked[i].Tx,
                    Tz = picked[i].Tz,
                    X = picked[i].X,
                    Z = picked[i].Z,
                    ActiveLootId = 0,
                    RespawnTick = 0,
                };
            }

            _ffaPointsBuilt = true;
            _ffaPointsMapHash = Map.MapHash;
            _ffaPointsSeed = Settings.Seed;
            _ffaPointsRequestedPickups = wantPickups;
        }

        /// <summary>
        /// Deterministic O(K * N) farthest-point sampling anchored at a seed-chosen start point.
        /// </summary>
        private static int SampleSpreadPoints(List<FfaPoint> pool, int count, RngStream rng, FfaPoint[] dest)
        {
            if (pool.Count == 0 || count <= 0) return 0;
            int n = Math.Min(count, pool.Count);
            var minDistSq = new float[pool.Count];
            for (int i = 0; i < minDistSq.Length; i++) minDistSq[i] = float.MaxValue;

            int chosen = rng.NextInt(pool.Count);
            for (int k = 0; k < n; k++)
            {
                var pt = pool[chosen];
                dest[k] = pt;
                minDistSq[chosen] = -1f;
                int nextBest = -1;
                float bestDistSq = -1f;
                for (int i = 0; i < pool.Count; i++)
                {
                    if (minDistSq[i] < 0f) continue;
                    float dx = pool[i].X - pt.X, dz = pool[i].Z - pt.Z;
                    float dSq = dx * dx + dz * dz;
                    if (dSq < minDistSq[i]) minDistSq[i] = dSq;
                    if (minDistSq[i] > bestDistSq)
                    {
                        bestDistSq = minDistSq[i];
                        nextBest = i;
                    }
                }
                if (nextBest < 0) return k + 1;
                chosen = nextBest;
            }
            return n;
        }

        /// <summary>
        /// Picks the precomputed FFA spawn point maximizing minimum squared distance to all other
        /// living, non-away players. Deterministic and zero-allocation on the steady-state tick path.
        /// </summary>
        private void PickFfaSpawn(Player p, out float x, out float z)
        {
            EnsureFfaPoints();
            if (_ffaSpawnCount == 0)
            {
                SeatPosition(p.Slot, out x, out z);
                return;
            }

            bool anyOtherLiving = false;
            for (int j = 0; j < _players.Count; j++)
            {
                var other = _players[j];
                if (other != p && !other.Dead && !other.Away) { anyOtherLiving = true; break; }
            }

            if (!anyOtherLiving)
            {
                int start = (int)(((uint)p.Slot + _ffaRespawnSeq++) % (uint)_ffaSpawnCount);
                for (int k = 0; k < _ffaSpawnCount; k++)
                {
                    int idx = (start + k) % _ffaSpawnCount;
                    ref readonly var pt = ref _ffaSpawnPoints[idx];
                    if (!Constructs.Blocks(pt.Tx, pt.Tz)) { x = pt.X; z = pt.Z; return; }
                }
                x = _ffaSpawnPoints[start].X;
                z = _ffaSpawnPoints[start].Z;
                return;
            }

            int bestIdx = -1;
            float bestMinDistSq = -1f;
            for (int pass = 0; pass < 2 && bestIdx < 0; pass++)
            {
                bool checkConstructs = pass == 0;
                for (int i = 0; i < _ffaSpawnCount; i++)
                {
                    ref readonly var pt = ref _ffaSpawnPoints[i];
                    if (checkConstructs && Constructs.Blocks(pt.Tx, pt.Tz)) continue;
                    float minDistSq = float.MaxValue;
                    for (int j = 0; j < _players.Count; j++)
                    {
                        var other = _players[j];
                        if (other == p || other.Dead || other.Away) continue;
                        float dx = pt.X - other.Move.X, dz = pt.Z - other.Move.Z;
                        float dSq = dx * dx + dz * dz;
                        if (dSq < minDistSq) minDistSq = dSq;
                    }
                    if (minDistSq > bestMinDistSq)
                    {
                        bestMinDistSq = minDistSq;
                        bestIdx = i;
                    }
                }
            }

            ref readonly var chosen = ref _ffaSpawnPoints[bestIdx >= 0 ? bestIdx : 0];
            x = chosen.X;
            z = chosen.Z;
        }

        /// <summary>Places players at spread-out FFA spawn points and gives each the starting ammo load.</summary>
        private void PlaceFfaMatchPlayers()
        {
            EnsureFfaPoints();
            for (int i = 0; i < _players.Count; i++)
            {
                var p = _players[i];
                if (p.Away) continue;
                ClearFfaCarriedAmmo(p);
                float x, z;
                if (_ffaSpawnCount > 0)
                {
                    ref readonly var pt = ref _ffaSpawnPoints[p.Slot % _ffaSpawnCount];
                    x = pt.X; z = pt.Z;
                }
                else SeatPosition(p.Slot, out x, out z);
                p.Move = new PlayerMoveState
                {
                    X = x, Z = z, Y = Map.HeightAt(x, z), Grounded = true, Yaw = p.Move.Yaw,
                };
                p.Hp = p.MaxHp;
                p.LastDamageTick = 0;
                p.LastAttacker = EntityId.None;
                GiveFfaAmmo(p, _combat.FfaStartAmmo);
            }
        }

        private void SpawnFfaPickups()
        {
            EnsureFfaPoints();
            _ffaPickupsActive = true;
            for (int i = 0; i < _ffaPickupCount; i++) SpawnFfaPickupAt(i);
        }

        private void SpawnFfaPickupAt(int slotIndex)
        {
            var kind = _cannonAmmoKind;
            if (kind == null || (uint)slotIndex >= (uint)_ffaPickupCount) return;
            ref var slot = ref _ffaPickupSlots[slotIndex];
            var bundle = new LootBundle
            {
                Id = _entityIds.Allocate(EntityClass.WorldItem).Value,
                X = slot.X,
                Z = slot.Z,
                EnemyKind = LootBundle.AmmoPickupKind,
                Mega = false,
                Coins = 0,
                PickupTick = Tick,
                DespawnTick = uint.MaxValue,
                FfaPickupSlot = slotIndex,
            };
            var item = new LootItem { Item = kind.Index, Count = (byte)_combat.FfaPickupAmmo };
            bundle.Items.Add(item);
            _loot.Add(bundle);
            slot.ActiveLootId = bundle.Id;
            slot.RespawnTick = 0;
            var ev = new LootDroppedEvent
            {
                LootId = bundle.Id,
                X = bundle.X,
                Z = bundle.Z,
                EnemyKind = bundle.EnemyKind,
                Mega = false,
                Coins = 0,
            };
            ev.Items.Add(item);
            Events.Add(ev);
        }

        private void OnFfaPickupTaken(int slotIndex)
        {
            if ((uint)slotIndex >= (uint)_ffaPickupCount) return;
            ref var slot = ref _ffaPickupSlots[slotIndex];
            slot.ActiveLootId = 0;
            slot.RespawnTick = _ffaPickupsActive ? Tick + _combat.FfaPickupRespawnTicks : 0;
        }

        private void StepFfaPickups()
        {
            if (!_ffaPickupsActive || !RunModes.IsFfa(Run.Mode)) return;
            for (int i = 0; i < _ffaPickupCount; i++)
            {
                ref var slot = ref _ffaPickupSlots[i];
                if (slot.ActiveLootId == 0 && slot.RespawnTick != 0 && Tick >= slot.RespawnTick)
                    SpawnFfaPickupAt(i);
            }
        }

        private void ClearFfaPickups()
        {
            _ffaPickupsActive = false;
            for (int i = 0; i < _ffaPickupCount; i++)
            {
                _ffaPickupSlots[i].ActiveLootId = 0;
                _ffaPickupSlots[i].RespawnTick = 0;
            }
        }

        private void TakeAmmoPickup(int lootIndex, LootBundle bundle, Player p)
        {
            if (bundle.Items.Count == 0)
            {
                _loot.RemoveAt(lootIndex);
                OnFfaPickupTaken(bundle.FfaPickupSlot);
                Events.Add(new LootGoneEvent { LootId = bundle.Id });
                return;
            }
            var item = bundle.Items[0];
            int got = GiveFfaAmmo(p, item.Count);
            if (got <= 0)
            {
                bundle.PickupTick = Tick + LootRetryTicks;
                return;
            }
            int left = item.Count - got;
            var taken = new LootTakenEvent { LootId = bundle.Id, Player = p.Id, Coins = 0, Gone = left == 0 };
            taken.Items.Add(new LootItem { Item = item.Item, Count = (byte)got });
            if (left == 0)
            {
                _loot.RemoveAt(lootIndex);
                OnFfaPickupTaken(bundle.FfaPickupSlot);
            }
            else
            {
                bundle.Items[0] = new LootItem { Item = item.Item, Count = (byte)left };
                bundle.PickupTick = Tick + LootRetryTicks;
            }
            Events.Add(taken);
        }

        /// <summary>
        /// Places up to <paramref name="count"/> Small Package cannon-ammo items into <paramref name="p"/>'s
        /// hotbar, inventory, or equipped backpack, committing each touched container once.
        /// </summary>
        private int GiveFfaAmmo(Player p, int count)
        {
            var kind = _cannonAmmoKind;
            if (kind == null || count <= 0) return 0;
            int given = 0;
            bool touchedHotbar = false, touchedInventory = false, touchedBackpack = false;
            for (int n = 0; n < count; n++)
            {
                var mail = new MailItem
                {
                    Id = FfaAmmoMailIdBase + _ffaAmmoMailSeq++,
                    Kind = kind.Index,
                    Address = default,
                    Value = 0,
                    SpawnShift = 1,
                    DeadlineShift = 1,
                };
                var stack = ItemStack.OfMail(mail);
                if (InventoryOps.AutoPlace(Content, p.Hotbar, stack, _entryIds)) touchedHotbar = true;
                else if (InventoryOps.AutoPlace(Content, p.Inventory, stack, _entryIds)) touchedInventory = true;
                else if (p.HasBackpack && InventoryOps.AutoPlace(Content, p.Backpack, stack, _entryIds)) touchedBackpack = true;
                else break;
                given++;
            }
            if (touchedHotbar) CommitContainer(p.Hotbar.Id);
            if (touchedInventory) CommitContainer(p.Inventory.Id);
            if (touchedBackpack) CommitContainer(p.Backpack.Id);
            return given;
        }

        /// <summary>Clears all carried mail (cannon ammo) from a player's pockets on FFA knockout without dropping a bag.</summary>
        private void ClearFfaCarriedAmmo(Player p)
        {
            ClearMail(p.Hotbar, everything: false);
            ClearMail(p.Inventory, everything: false);
            if (p.HasBackpack || p.Backpack.EntryCount > 0) ClearMail(p.Backpack, everything: false);
        }
    }
}
