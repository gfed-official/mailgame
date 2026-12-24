using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Sim
{
    /// <summary>
    /// Perks (doc 01 §2.5, §4; ML-51): dropped by defeated enemies as glowing world pickups
    /// rolled deterministically on the "perks" RNG stream. Team perks apply to everybody and stack
    /// up to their <see cref="PerkDef.MaxStacks"/> (100 for numeric perks, 1 for rule/unlock perks);
    /// personal perks go to whoever picks them up (up to 5 distinct personal perks per carrier,
    /// stacking up to <see cref="PerkDef.MaxStacks"/>) and act through the stat sheets without
    /// mutating any def.
    /// </summary>
    public sealed partial class SimWorld
    {
        private readonly List<PerkDef> _teamPerks = new List<PerkDef>();
        private readonly StatSheet _teamStats = new StatSheet();

        /// <summary>The team perks of the run, in the order they were taken.</summary>
        public IReadOnlyList<PerkDef> TeamPerks => _teamPerks;

        /// <summary>A stat as this carrier has it: the team's perks and their own over the base.</summary>
        private float StatFor(Player p, Stat stat, float baseValue) => _teamStats.Resolve(stat, baseValue, p.Stats);

        /// <summary>Jumps off the ground this carrier may make (doc 10 §4.1 Bunny Hop).</summary>
        private int AirJumps(Player p) => Math.Max(0, (int)MathF.Round(StatFor(p, Stat.AirJumps, 0f)));

        /// <summary>The speed of a vehicle this carrier pedals on land, as a share (doc 10 §4.1 Bike Courier).</summary>
        private float BikeMult(Player p) => StatFor(p, Stat.BikeSpeed, 1f);

        /// <summary>
        /// The grids the perks make bigger, a row at a time below the def's (doc 10 §4.1 Big Pockets, Bike Courier; §4.2
        /// Bulk Depot): every carrier's inventory, every bike's cargo, every built chest and depot. Called when a perk is
        /// taken or the perks are cleared, and when such a grid is made. A grid with something in the rows it would
        /// lose keeps them until they are empty and this is called again (design choice 158).
        /// </summary>
        private void ApplyContainerRows()
        {
            int cargo = 0;
            foreach (var p in _players)
            {
                ResizeContainer(p.Inventory, StatCurves.FloorInt(StatFor(p, Stat.InventoryRows, 0f)));
                cargo = Math.Max(cargo, StatCurves.FloorInt(StatFor(p, Stat.BikeCargoRows, 0f)));
            }
            foreach (var v in _vehicles)
                if (!v.Def.Fuelled && !v.Def.OnWater) ResizeContainer(v.Cargo, cargo);
            float storage = TeamStat(Stat.StorageRows, 1f);
            foreach (var c in Constructs.All)
                if (c.ContainerId != 0 && c.Def.Behaviour == BuildingBehaviour.Container && GetContainer(c.ContainerId) is { } grid)
                    ResizeContainer(grid, Math.Max(0, (int)MathF.Round(grid.Def.Rows * (storage - 1f))));
        }

        /// <summary>A grid to so many rows over its def's; who has it open is sent it whole.</summary>
        private void ResizeContainer(GridContainer grid, int extraRows)
        {
            if (grid.ExtraRows == extraRows || !grid.Resize(extraRows)) return;
            if (!_containers.TryGetValue(grid.Id, out var info)) return;
            foreach (var viewer in info.Viewers) Events.Add(new ContainerStateEvent { Audience = viewer, State = grid.Snapshot() });
        }

        /// <summary>A land vehicle's speed on a road, as a share (doc 01 §6 No Roads).</summary>
        private float RoadMult => TeamStat(Stat.VehicleRoadSpeed, 1f);
        /// <summary>A boat's speed on the water as a share, the team's (doc 10 §6 Sea Fog).</summary>
        private float BoatMult => TeamStat(Stat.BoatSpeed, 1f);

        /// <summary>A stat of the team as a whole, its stamps' and perks' (tests and tools).</summary>
        public float TeamStatOf(Stat stat, float baseValue) => TeamStat(stat, baseValue);

        /// <summary>A stat of the team as a whole.</summary>
        private float TeamStat(Stat stat, float baseValue) => _teamStats.Resolve(stat, baseValue);

        /// <summary>The head count the quota is reckoned for: those here and the stamps' more (doc 01 §6 Skeleton Crew: n + 2).</summary>
        private int QuotaHeads(int present) => present + Math.Max(0, (int)MathF.Round(TeamStat(Stat.QuotaPlayers, 0f)));

        private int TeamQuota(int quota) => Math.Max(0, (int)Math.Round(TeamStat(Stat.Quota, quota)));

        public static int Stacks(Player p, PerkDef perk) => perk.StacksIn(p.Perks);

        /// <summary>How many stacks of a team perk the team currently holds.</summary>
        public int TeamStacks(PerkDef perk) => perk.StacksIn(_teamPerks);

        /// <summary>
        /// Whether this carrier may take the perk: a team perk up to its <see cref="PerkDef.MaxStacks"/>
        /// (even at the personal cap), a personal perk up to its <see cref="PerkDef.MaxStacks"/> and
        /// within <see cref="PersonalPerkCap"/> distinct personal perks (taking another stack of an
        /// already-held personal perk is allowed even at the cap), and never next to a perk it excludes
        /// (for a team perk anybody's; for a personal one the team's and the carrier's own).
        /// </summary>
        public OpResult CanTake(Player p, PerkDef perk)
        {
            if (perk.Team)
            {
                int held = perk.StacksIn(_teamPerks);
                if (held >= perk.MaxStacks)
                    return perk.MaxStacks == 1 ? OpResult.PerkTaken : OpResult.PerkMaxed;
                foreach (var other in _players)
                    if (perk.ConflictsWithAny(other.Perks)) return OpResult.PerkExcluded;
            }
            else
            {
                int held = Stacks(p, perk);
                if (held >= perk.MaxStacks) return OpResult.PerkMaxed;
                if (perk.ConflictsWithAny(p.Perks)) return OpResult.PerkExcluded;
                if (held == 0 && AtPersonalCap(p)) return OpResult.PerkCapped;
            }
            return perk.ConflictsWithAny(_teamPerks) ? OpResult.PerkExcluded : OpResult.Ok;
        }

        /// <summary>Doc 01 §4.2: maximum distinct personal perks a single carrier may hold.</summary>
        public int PersonalPerkCap => Content.Balance.GetInt("personalPerkCap");

        /// <summary>How many distinct personal perks <paramref name="p"/> holds (stacks of the same perk count once).</summary>
        public static int DistinctPersonalPerks(Player p) => PerkDef.DistinctCount(p.Perks);

        /// <summary>The carrier holds as many distinct personal perks as the cap allows (more stacks of owned perks remain allowed).</summary>
        public bool AtPersonalCap(Player p) => DistinctPersonalPerks(p) >= PersonalPerkCap;

        /// <summary>The perk may drop on this shift: its shift and rank are reached, and what it builds on is there.</summary>
        private bool InPool(PerkDef perk, int shift) => perk.ShiftMin <= shift && perk.RankMin <= PerkPoolRank && PrerequisitesMet(perk);

        /// <summary>
        /// Host, Lobby (ML-50 part 1): toggle Perk choice mode on or off. Updates the server-authoritative
        /// lobby setting (<see cref="SimSettings.PerkChoice"/>) and the live <see cref="RunState.PerkChoice"/>.
        /// </summary>
        private OpResult SetPerkChoiceOp(Player p, in SimRequest r)
        {
            if (Run.Phase != RunPhase.Lobby) return OpResult.WrongPhase;
            if (p.Id != Run.Host) return OpResult.NotHost;
            if (r.Count > 1) return OpResult.BadRequest;
            bool enabled = r.Count != 0;
            Settings.PerkChoice = enabled;
            Run.PerkChoice = enabled;
            return OpResult.Ok;
        }

        private bool AnyBlueprintOwned(IReadOnlyList<string> ids)
        {
            for (int i = 0; i < ids.Count; i++)
                if (OwnsBlueprint(ids[i])) return true;
            return false;
        }

        /// <summary>
        /// Whether <paramref name="p"/> may choose <paramref name="perk"/> from a Perk choice drop:
        /// enforces the run's pool (shift, host rank, prerequisites) and reuses <see cref="CanTake"/>.
        /// </summary>
        public OpResult CanChoosePerk(Player p, PerkDef perk)
        {
            int shift = Math.Max(1, Run.Shift);
            if (perk.RankMin > PerkPoolRank) return OpResult.RankTooLow;
            if (perk.ShiftMin > shift) return OpResult.NotAllowed;
            if (!PrerequisitesMet(perk))
                return perk.BlueprintAny.Count > 0 && !AnyBlueprintOwned(perk.BlueprintAny) ? OpResult.NeedsBlueprint : OpResult.NotAllowed;
            return CanTake(p, perk);
        }

        /// <summary>
        /// Populates <paramref name="eligible"/> with every perk of exactly <paramref name="rarity"/> that
        /// <paramref name="p"/> is currently eligible to choose (in pool and passing <see cref="CanTake"/>),
        /// in deterministic content order.
        /// </summary>
        public void FillEligibleChoicePerks(Player p, PerkRarity rarity, List<PerkDef> eligible) =>
            FillEligibleChoicePerks(p, rarity, eligible, out _);

        private void FillEligibleChoicePerks(Player p, PerkRarity rarity, List<PerkDef> eligible, out OpResult refuseReason)
        {
            eligible.Clear();
            refuseReason = OpResult.NotAllowed;
            int bestPriority = 0;
            for (int i = 0; i < Content.Perks.Count; i++)
            {
                var perk = Content.Perks[i];
                if (perk.Rarity != rarity) continue;
                var verdict = CanChoosePerk(p, perk);
                if (verdict == OpResult.Ok)
                {
                    eligible.Add(perk);
                    continue;
                }
                int priority = ChoiceRefusePriority(verdict);
                if (priority > bestPriority)
                {
                    bestPriority = priority;
                    refuseReason = verdict;
                }
            }
        }

        private static int ChoiceRefusePriority(OpResult reason) => reason switch
        {
            OpResult.PerkCapped => 7,
            OpResult.PerkExcluded => 6,
            OpResult.PerkMaxed => 5,
            OpResult.PerkTaken => 4,
            OpResult.NeedsBlueprint => 3,
            OpResult.RankTooLow => 2,
            _ => 1,
        };

        /// <summary>
        /// The Postal Rank the run's perk pool and Rank-4 Lucky Drops bonus are opened for (doc 01 §5.2):
        /// the host's as the run is set up, or max for a host with --playtest-stamps. Kept for the run,
        /// so a host handing over does not change the pool mid-run (design choice 164).
        /// </summary>
        public int PerkPoolRank { get; private set; } = 1;

        /// <summary>Doc 01 §5.2 Rank 4 unlock (replaces the former second reroll): +25% relative enemy perk drop chance.</summary>
        public bool PerkLuckActive { get; private set; }

        private void SetPerkPoolRank()
        {
            var host = GetPlayer(Run.Host);
            PerkPoolRank = host == null ? 1 : (host.Playtest & PlaytestFlags.AllUnlocks) != 0 ? int.MaxValue : host.Rank;
            PerkLuckActive = PerkPoolRank >= _combat.PerkLuckRank;
        }

        /// <summary>
        /// Doc 01 §2.5 "filtered by prerequisites": one of the buildings standing, one of the blueprints owned, one of
        /// the vehicles in the world, for each list the perk names.
        /// </summary>
        public bool PrerequisitesMet(PerkDef perk)
        {
            if (perk.BlueprintAny.Count > 0)
            {
                bool any = false;
                foreach (string id in perk.BlueprintAny) any |= OwnsBlueprint(id);
                if (!any) return false;
            }
            if (perk.VehicleAny.Count > 0)
            {
                bool any = false;
                foreach (var v in _vehicles) any |= Contains(perk.VehicleAny, v.Def.Id);
                if (!any) return false;
            }
            if (perk.BuiltAny.Count > 0)
            {
                bool any = false;
                foreach (var c in Constructs.All) any |= Contains(perk.BuiltAny, c.Def.Id);
                if (!any) return false;
            }
            return true;
        }

        private static bool Contains(IReadOnlyList<string> ids, string id)
        {
            for (int i = 0; i < ids.Count; i++)
                if (ids[i] == id) return true;
            return false;
        }

        /// <summary>Shifts before the map's that its districts open (doc 10 §4.3 Zoning Board); the raiders' ways in keep theirs.</summary>
        public int DistrictsEarly => StatCurves.FloorInt(TeamStat(Stat.DistrictsEarly, 0f));

        /// <summary>
        /// The team's sheet anew: the run's stamps' modifiers (doc 01 §6: Rush Hour's −30 s, Megamail's ×2, …), then
        /// its team perks; and what the sheet sets that is kept. A change of the stamps and a run's start call it.
        /// </summary>
        private void RebuildTeamSheet()
        {
            _teamStats.Clear();
            foreach (var s in Content.Stamps)
                if (HasStamp(s)) _teamStats.Apply(s.Modifiers);
            foreach (var perk in _teamPerks) _teamStats.Apply(perk);
            // Doc 10 §6: a live run event's numbers (the Inspector's −10 %, Mega Migration's ×3) lie on the sheet too.
            foreach (var e in Content.RunEvents)
                if (EventLive(e)) _teamStats.Apply(e.Modifiers);
            ApplyTeamStats();
        }

        /// <summary>
        /// Doc 10 §4.3 Forecast Desk: as Prep begins, everybody is told about how much mail the coming Delivery brings
        /// each street, reckoned as Delivery will reckon its spawn (the quota of those here now, the team's perks).
        /// </summary>
        private void SendForecast()
        {
            if (!TeamHas(RuleFlag.ForecastDesk) || Map.Debug != null) return;
            SendForecast(Run.Shift);
        }

        /// <summary>The forecast of a shift's Delivery to everybody (Forecast Desk's, or the shop's Extended Forecast).</summary>
        private void SendForecast(int shift)
        {
            var e = new ForecastEvent { Shift = (byte)shift };
            var streets = new List<(int Street, double Count)>();
            foreach (var kv in Spawner.Forecast(shift, ForecastValue(shift))) streets.Add((kv.Key, kv.Value));
            streets.Sort((a, b) => b.Count != a.Count ? b.Count.CompareTo(a.Count) : a.Street.CompareTo(b.Street));
            foreach (var (street, count) in streets)
            {
                int n = (int)Math.Round(count);
                if (n > 0) e.Streets.Add(((ushort)street, (ushort)Math.Min(n, ushort.MaxValue)));
            }
            LastForecast = e;
            Events.Add(e);
        }

        /// <summary>The value a shift's Delivery is reckoned to spawn, as Delivery will reckon it (the quota of those here now, the team's perks).</summary>
        private int ForecastValue(int shift)
        {
            int quota = QuotaFormula.Quota(Content.Balance, shift, QuotaHeads(Math.Max(1, PresentCount)));
            Spawner.DistrictsEarly = DistrictsEarly;
            return (int)Math.Round(quota * Content.MailMix.SpawnOverhead * TeamStat(Stat.SpawnValue, 1f));
        }

        /// <summary>The free mail forecast (design choice 177) last sent; null before the first.</summary>
        public MailForecastEvent? LastMailForecast { get; private set; }

        /// <summary>Doc 01 §2.1 / doc 09 §2.9: about how many pieces of each kind a shift's Delivery brings each district, to everybody.</summary>
        private void SendMailForecast(int shift)
        {
            if (Map.Debug != null) return;
            var e = new MailForecastEvent { Shift = (byte)shift };
            var counts = new List<(int Kind, int District, double Count)>();
            foreach (var kv in Spawner.ForecastByKind(shift, ForecastValue(shift))) counts.Add((kv.Key.Kind, kv.Key.District, kv.Value));
            counts.Sort((a, b) => a.District != b.District ? a.District.CompareTo(b.District) : a.Kind.CompareTo(b.Kind));
            foreach (var (kind, district, count) in counts)
            {
                int n = (int)Math.Round(count);
                if (n > 0) e.Counts.Add(((ushort)kind, (byte)Math.Min(district, 255), (ushort)Math.Min(n, ushort.MaxValue)));
            }
            LastMailForecast = e;
            Events.Add(e);
        }

        /// <summary>Who joins hears the last mail forecast.</summary>
        public void SendMailForecast(EntityId player)
        {
            if (LastMailForecast is not { } last || (Run.Phase != RunPhase.Prep && Run.Phase != RunPhase.Payday)) return;
            var e = new MailForecastEvent { Audience = player, Shift = last.Shift };
            e.Counts.AddRange(last.Counts);
            Events.Add(e);
        }

        /// <summary>The forecast sent as this shift's Prep began; null without Forecast Desk.</summary>
        public ForecastEvent? LastForecast { get; private set; }

        /// <summary>Doc 10 §4.3 Priority Post: the spawner's part of Priority mail, its worth and its time, from the balance.</summary>
        private void ApplyPriorityPost()
        {
            var b = Content.Balance;
            bool on = TeamHas(RuleFlag.PriorityPost);
            Spawner.PriorityPermille = on ? (int)MathF.Round(b.GetFloat("priorityMailChance") * 1000f) : 0;
            Spawner.PriorityValueMult = b.GetFloat("priorityValueMult");
            Spawner.PriorityTicks = SimConstants.SecondsToTicks(b.GetDouble("priorityMailSeconds"));
        }

        /// <summary>The filter slots of an output of a building of this def a carrier may set (doc 10 §4.2 Extra Labels).</summary>
        public int FilterSlotsOpen(Content.BuildingDef def) =>
            Math.Clamp((int)MathF.Round(TeamStat(Stat.SorterFilterSlots, def.FilterSlotsOpen)), 1, def.FilterSlots);

        /// <summary>Doc 10 §4.3 Bulk Mailer: a stack of letters or postcards holds this many times its kind's.</summary>
        public float MailStackMult => MathF.Max(1f, TeamStat(Stat.PaperMailStack, 1f));

        /// <summary>A team perk of the run holds the rule flag (ADR-0010 RuleFlag).</summary>
        public bool TeamHas(RuleFlag flag) => _teamStats.Has(flag);

        /// <summary>
        /// What the team's stats set that is kept rather than read at its use: every construct's most HP. Called when a
        /// team perk is taken and when the run's perks are cleared.
        /// </summary>
        private void ApplyTeamStats()
        {
            ApplyPriorityPost();
            float mult = MailStackMult;
            foreach (var info in _containers.Values) info.Container.MailStackMult = mult;
            float scale = TeamStat(Stat.ConstructHp, 1f);
            if (Math.Abs(scale - Constructs.HpScale) < 1e-6f) return;
            foreach (var (c, hp) in Constructs.Rescale(scale))
                Events.Add(new ConstructDamagedEvent { X = (ushort)c.Tx, Y = (ushort)c.Tz, Hp = (ushort)hp });
        }

        /// <summary>
        /// Gives the perk if <see cref="CanTake"/> allows it: a team perk to everybody, a personal
        /// one to <paramref name="p"/>. It acts from this tick on; what was sampled before (the
        /// quota of a Delivery under way, a raid already scheduled) stays as it was.
        /// </summary>
        public OpResult GrantPerk(Player p, PerkDef perk) => Grant(p, perk, dropId: 0);

        private OpResult Grant(Player p, PerkDef perk, uint dropId)
        {
            var verdict = CanTake(p, perk);
            if (verdict != OpResult.Ok) return verdict;
            if (perk.Team)
            {
                _teamPerks.Add(perk);
                _teamStats.Apply(perk);
                ApplyTeamStats();
                ApplyContainerRows();
                foreach (var other in _players) RecomputeWeight(other);
            }
            else
            {
                p.Perks.Add(perk);
                p.Stats.Apply(perk);
                ApplyContainerRows();
                RecomputeWeight(p);
            }
            Events.Add(new PerkPickedEvent { Player = p.Id, Perk = perk.Index, DropId = dropId });
            return OpResult.Ok;
        }

        /// <summary>A run starts and ends without perks, with fresh drop pity and RNG stream.</summary>
        private void ClearPerks()
        {
            _teamPerks.Clear();
            RebuildTeamSheet();
            foreach (var p in _players)
            {
                p.Perks.Clear();
                p.Stats.Clear();
                p.BoostUntilTick = 0;
                RecomputeWeight(p);
            }
            ApplyContainerRows();
            ClearPerkDrops();
            _perkDryKills = 0;
            _forcedPerkCursor = 0;
            _perkRng = new RngStream(Settings.Seed, "perks");
        }

        // --- enemy perk drops (doc 01 §2.5, doc 05 §2.2) ----------------------------------------

        private const int RarityCount = 3;
        /// <summary>Rate-limit refusal notices when a capped or ineligible player stands near a personal perk drop.</summary>
        private const uint PerkRefuseCooldownTicks = 90;

        private RngStream? _perkRng;
        private int _perkDryKills;
        private int _forcedPerkCursor;
        private readonly List<PerkDrop> _perkDrops = new List<PerkDrop>();
        private readonly List<PerkDef> _candidates = new List<PerkDef>();
        private readonly List<PerkDef> _choiceCandidates = new List<PerkDef>();
        private readonly List<(Player Player, float DistSq)> _perkPickers = new List<(Player, float)>();
        private readonly int[] _rarityCount = new int[RarityCount];
        private readonly int[] _rarityWeight = new int[RarityCount];

        /// <summary>Uncollected perk pickups currently on the ground.</summary>
        public IReadOnlyList<PerkDrop> PerkDrops => _perkDrops;

        /// <summary>Consecutive enemy kills without a perk drop in this run (bad-luck protection counter).</summary>
        public int PerkDryKills => _perkDryKills;

        /// <summary>
        /// Effective perk drop chance in permille (0..1000) for killing <paramref name="def"/> given
        /// Mega bonus, Rank-4 Lucky Drops, and the current dry-kill pity counter. Pure integer math.
        /// </summary>
        public int PerkDropChancePermille(EnemyDef def, bool mega)
        {
            int basePermille = def.PerkDropChancePermille + (mega ? _combat.MegaPerkChanceBonusPermille : 0);
            if (PerkLuckActive && basePermille > 0)
                basePermille = basePermille * (1000 + _combat.PerkLuckBonusPermille) / 1000;
            int pityPermille = _perkDryKills >= _combat.PerkPityStartKills
                ? (_perkDryKills - _combat.PerkPityStartKills + 1) * _combat.PerkPityStepPermille
                : 0;
            return Math.Clamp(basePermille + pityPermille, 0, 1000);
        }

        /// <summary>Rolls whether a slain enemy drops a perk pickup (deterministic on the "perks" RNG stream).</summary>
        private void TryDropPerk(Enemy e)
        {
            if (Content.Perks.Count == 0) return;
            if (Run.Phase == RunPhase.Lobby && !e.GuaranteedPerkDrop) return;
            var rng = _perkRng ??= new RngStream(Settings.Seed, "perks");
            bool drop;
            if (e.GuaranteedPerkDrop)
            {
                drop = true;
            }
            else
            {
                int chance = PerkDropChancePermille(e.Def, e.Mega);
                drop = chance >= 1000 || (chance > 0 && rng.Chance(chance));
            }
            if (!drop)
            {
                _perkDryKills++;
                return;
            }
            if (Run.PerkChoice)
            {
                var rarity = RollRarityForChoiceDrop(e.Def, e.Mega, rng);
                if (rarity == null) return;
                _perkDryKills = 0;
                SpawnPerkChoiceDrop(rarity.Value, e.X, e.Z, e.Def.Index, e.Mega);
                return;
            }
            var perk = RollPerkForDrop(e.Def, e.Mega, rng);
            if (perk == null) return;
            _perkDryKills = 0;
            SpawnPerkDrop(perk, e.X, e.Z, e.Def.Index, e.Mega);
        }

        /// <summary>Spawns a perk pickup directly on the ground at (<paramref name="x"/>, <paramref name="z"/>).</summary>
        public PerkDrop SpawnPerkDrop(PerkDef perk, float x, float z, byte enemyKind = 0, bool mega = false)
        {
            var drop = new PerkDrop
            {
                Id = _entityIds.Allocate(EntityClass.WorldItem).Value,
                Perk = perk,
                Rarity = perk.Rarity,
                IsChoice = false,
                X = x,
                Z = z,
                EnemyKind = enemyKind,
                Mega = mega,
                PickupTick = Tick + LootSettleTicks,
                DespawnTick = Tick + _combat.PerkDropDespawnTicks,
            };
            _perkDrops.Add(drop);
            Events.Add(new PerkDroppedEvent
            {
                DropId = drop.Id,
                Perk = perk.Index,
                Rarity = perk.Rarity,
                X = drop.X,
                Z = drop.Z,
                EnemyKind = enemyKind,
                Mega = mega,
                DespawnTick = drop.DespawnTick,
            });
            return drop;
        }

        /// <summary>Spawns a Perk choice pickup on the ground showing only <paramref name="rarity"/> (ML-50 part 1).</summary>
        public PerkDrop SpawnPerkChoiceDrop(PerkRarity rarity, float x, float z, byte enemyKind = 0, bool mega = false)
        {
            var drop = new PerkDrop
            {
                Id = _entityIds.Allocate(EntityClass.WorldItem).Value,
                Perk = null,
                Rarity = rarity,
                IsChoice = true,
                X = x,
                Z = z,
                EnemyKind = enemyKind,
                Mega = mega,
                PickupTick = Tick + LootSettleTicks,
                DespawnTick = Tick + _combat.PerkDropDespawnTicks,
            };
            _perkDrops.Add(drop);
            Events.Add(new PerkDroppedEvent
            {
                DropId = drop.Id,
                Perk = PerkDroppedEvent.NoPerk,
                Rarity = rarity,
                X = drop.X,
                Z = drop.Z,
                EnemyKind = enemyKind,
                Mega = mega,
                DespawnTick = drop.DespawnTick,
            });
            return drop;
        }

        /// <summary>
        /// Rolls the rarity of a Perk choice drop using the same enemy/mega/shift rarity weights and
        /// eligibility checks as <see cref="RollPerkForDrop"/>, without revealing or reserving a concrete perk.
        /// Note (ML-51): with 100-stack perks the default pool practically never exhausts, but the
        /// <c>totalCandidates == 0</c> and empty-rarity checks remain as zero-allocation safety guards
        /// for custom content, tests, or extreme late runs.
        /// </summary>
        private PerkRarity? RollRarityForChoiceDrop(EnemyDef enemy, bool mega, RngStream rng)
        {
            int shift = Math.Max(1, Run.Shift);
            if (Settings.ForcedPerks is { Count: > 0 } forced)
            {
                for (int n = 0; n < forced.Count; n++)
                {
                    int idx = (_forcedPerkCursor + n) % forced.Count;
                    if (!Content.TryPerk(forced[idx], out var fp)) continue;
                    if (!HasEligibleChoiceOfRarity(fp.Rarity, shift)) continue;
                    _forcedPerkCursor = (idx + 1) % forced.Count;
                    return fp.Rarity;
                }
            }

            Array.Clear(_rarityCount, 0, RarityCount);
            int totalCandidates = 0;
            for (int i = 0; i < Content.Perks.Count; i++)
            {
                var perk = Content.Perks[i];
                if (!InPool(perk, shift)) continue;
                if (perk.Team && TeamPerkMaxedWithGround(perk)) continue;
                if (!AnyEligiblePlayer(perk)) continue;
                _rarityCount[(int)perk.Rarity]++;
                totalCandidates++;
            }
            if (totalCandidates == 0) return null;

            for (int r = 0; r < RarityCount; r++)
            {
                int w = r < enemy.PerkRarityWeights.Length ? Math.Max(0, enemy.PerkRarityWeights[r]) : 0;
                if (mega) w += _combat.MegaPerkRarityBonus[r];
                _rarityWeight[r] = w;
            }
            _rarityWeight[(int)PerkRarity.Rare] += _combat.PerkRareWeightPerShift * Math.Max(0, shift - 1);

            int total = 0;
            for (int r = 0; r < RarityCount; r++)
                if (_rarityCount[r] > 0) total += _rarityWeight[r];
            if (total <= 0)
            {
                int nonEmpty = 0;
                for (int r = 0; r < RarityCount; r++) if (_rarityCount[r] > 0) nonEmpty++;
                int pick = rng.NextInt(nonEmpty);
                for (int r = 0; r < RarityCount; r++)
                {
                    if (_rarityCount[r] == 0) continue;
                    if (pick-- == 0) return (PerkRarity)r;
                }
                return PerkRarity.Common;
            }

            int roll = rng.NextInt(total);
            int rarity = 0;
            for (; rarity < RarityCount - 1; rarity++)
            {
                if (_rarityCount[rarity] == 0) continue;
                if (roll < _rarityWeight[rarity]) break;
                roll -= _rarityWeight[rarity];
            }
            return (PerkRarity)rarity;
        }

        private bool HasEligibleChoiceOfRarity(PerkRarity rarity, int shift)
        {
            for (int i = 0; i < Content.Perks.Count; i++)
            {
                var perk = Content.Perks[i];
                if (perk.Rarity != rarity) continue;
                if (!InPool(perk, shift)) continue;
                if (perk.Team && TeamPerkMaxedWithGround(perk)) continue;
                if (AnyEligiblePlayer(perk)) return true;
            }
            return false;
        }

        /// <summary>
        /// Chooses which perk drops at enemy death time so every player sees the same perk and rarity.
        /// Respects prerequisites, host rank pool, exclusions, ground-count capping of uncollected team
        /// drops (only excluded once held + on-ground would hit <see cref="PerkDef.MaxStacks"/>), and
        /// eligibility for at least one living present player (fallback to any present player if all are
        /// down). Empty-pool and empty-rarity fallbacks are retained as safety guards for custom content.
        /// </summary>
        private PerkDef? RollPerkForDrop(EnemyDef enemy, bool mega, RngStream rng)
        {
            if (Settings.ForcedPerks is { Count: > 0 } forced)
            {
                for (int n = 0; n < forced.Count; n++)
                {
                    int idx = (_forcedPerkCursor + n) % forced.Count;
                    if (!Content.TryPerk(forced[idx], out var fp)) continue;
                    if (fp.Team && TeamPerkMaxedWithGround(fp)) continue;
                    if (!AnyEligiblePlayer(fp)) continue;
                    _forcedPerkCursor = (idx + 1) % forced.Count;
                    return fp;
                }
            }

            int shift = Math.Max(1, Run.Shift);
            _candidates.Clear();
            Array.Clear(_rarityCount, 0, RarityCount);
            foreach (var perk in Content.Perks)
            {
                if (!InPool(perk, shift)) continue;
                if (perk.Team && TeamPerkMaxedWithGround(perk)) continue;
                if (!AnyEligiblePlayer(perk)) continue;
                _candidates.Add(perk);
                _rarityCount[(int)perk.Rarity]++;
            }
            if (_candidates.Count == 0) return null;

            for (int r = 0; r < RarityCount; r++)
            {
                int w = r < enemy.PerkRarityWeights.Length ? Math.Max(0, enemy.PerkRarityWeights[r]) : 0;
                if (mega) w += _combat.MegaPerkRarityBonus[r];
                _rarityWeight[r] = w;
            }
            _rarityWeight[(int)PerkRarity.Rare] += _combat.PerkRareWeightPerShift * Math.Max(0, shift - 1);

            int total = 0;
            for (int r = 0; r < RarityCount; r++)
                if (_rarityCount[r] > 0) total += _rarityWeight[r];
            if (total <= 0) return _candidates[rng.NextInt(_candidates.Count)];

            int roll = rng.NextInt(total);
            int rarity = 0;
            for (; rarity < RarityCount - 1; rarity++)
            {
                if (_rarityCount[rarity] == 0) continue;
                if (roll < _rarityWeight[rarity]) break;
                roll -= _rarityWeight[rarity];
            }
            int nth = rng.NextInt(_rarityCount[rarity]);
            foreach (var perk in _candidates)
            {
                if ((int)perk.Rarity != rarity || nth-- > 0) continue;
                return perk;
            }
            return _candidates[_candidates.Count - 1];
        }

        private int GroundTeamPerkCount(PerkDef perk)
        {
            int count = 0;
            for (int i = 0; i < _perkDrops.Count; i++)
                if (ReferenceEquals(_perkDrops[i].Perk, perk)) count++;
            return count;
        }

        /// <summary>
        /// A team perk drop already on the ground is excluded from further drops only once held stacks
        /// plus uncollected ground drops would reach <see cref="PerkDef.MaxStacks"/>.
        /// </summary>
        private bool TeamPerkMaxedWithGround(PerkDef perk) =>
            perk.StacksIn(_teamPerks) + GroundTeamPerkCount(perk) >= perk.MaxStacks;

        private bool AnyEligiblePlayer(PerkDef perk)
        {
            bool anyLiving = false;
            foreach (var p in _players)
            {
                if (p.Away || p.Dead) continue;
                anyLiving = true;
                if (CanTake(p, perk) == OpResult.Ok) return true;
            }
            if (anyLiving) return false;
            foreach (var p in _players)
                if (!p.Away && CanTake(p, perk) == OpResult.Ok) return true;
            return false;
        }

        /// <summary>
        /// Walk-over perk pickup (doc 01 §2.5): nearest eligible living player within pickup range claims
        /// the drop; capped or ineligible players leave personal drops on the ground for teammates and receive
        /// a rate-limited refusal event for HUD feedback.
        /// </summary>
        private void StepPerkDrops()
        {
            float rangeSq = _combat.LootPickupRange * _combat.LootPickupRange;
            bool hasRelief = Map.Relief != null;
            for (int i = _perkDrops.Count - 1; i >= 0; i--)
            {
                var drop = _perkDrops[i];
                if (Tick >= drop.DespawnTick)
                {
                    _perkDrops.RemoveAt(i);
                    Events.Add(new PerkDropGoneEvent { DropId = drop.Id });
                    continue;
                }
                if (Tick < drop.PickupTick) continue;
                if (drop.IsChoice)
                {
                    StepChoiceDrop(drop, rangeSq);
                    continue;
                }
                var dropPerk = drop.Perk!;
                float dropY = hasRelief ? Map.HeightAt(drop.X, drop.Z) : 0f;
                _perkPickers.Clear();
                foreach (var p in _players)
                {
                    if (p.Dead || p.Away) continue;
                    float dx = p.Move.X - drop.X, dz = p.Move.Z - drop.Z;
                    float sq;
                    if (hasRelief)
                    {
                        if (!TerrainCombat.InPickupVerticalReach(p.Move.Y, dropY)) continue;
                        float dy = p.Move.Y - dropY;
                        sq = dx * dx + dy * dy + dz * dz;
                    }
                    else sq = dx * dx + dz * dz;
                    if (sq <= rangeSq) _perkPickers.Add((p, sq));
                }
                if (_perkPickers.Count == 0) continue;
                _perkPickers.Sort((a, b) => a.DistSq != b.DistSq ? a.DistSq.CompareTo(b.DistSq) : a.Player.Id.Value.CompareTo(b.Player.Id.Value));

                for (int k = 0; k < _perkPickers.Count; k++)
                {
                    var p = _perkPickers[k].Player;
                    var verdict = CanTake(p, dropPerk);
                    if (verdict == OpResult.Ok)
                    {
                        _perkDrops.RemoveAt(i);
                        Grant(p, dropPerk, drop.Id);
                        break;
                    }
                    if (!drop.RefusedUntil.TryGetValue(p.Id, out uint until) || Tick >= until)
                    {
                        drop.RefusedUntil[p.Id] = Tick + PerkRefuseCooldownTicks;
                        Events.Add(new PerkPickupRefusedEvent
                        {
                            Audience = p.Id,
                            DropId = drop.Id,
                            Perk = dropPerk.Index,
                            Reason = verdict,
                        });
                    }
                }
            }
        }

        private void StepChoiceDrop(PerkDrop drop, float rangeSq)
        {
            uint prevMask = drop.InRangeMask;
            uint newMask = 0;
            bool hasRelief = Map.Relief != null;
            float dropY = hasRelief ? Map.HeightAt(drop.X, drop.Z) : 0f;
            for (int j = 0; j < _players.Count; j++)
            {
                var p = _players[j];
                if (p.Dead || p.Away) continue;
                float dx = p.Move.X - drop.X, dz = p.Move.Z - drop.Z;
                if (hasRelief)
                {
                    if (!TerrainCombat.InPickupVerticalReach(p.Move.Y, dropY)) continue;
                    float dy = p.Move.Y - dropY;
                    if (dx * dx + dy * dy + dz * dz > rangeSq) continue;
                }
                else if (dx * dx + dz * dz > rangeSq) continue;
                uint bit = 1u << (p.Slot & 31);
                newMask |= bit;
                if ((prevMask & bit) != 0) continue;

                FillEligibleChoicePerks(p, drop.Rarity, _choiceCandidates, out var refuseReason);
                if (_choiceCandidates.Count > 0)
                {
                    var offer = new PerkChoiceOfferEvent
                    {
                        Audience = p.Id,
                        DropId = drop.Id,
                        Rarity = drop.Rarity,
                    };
                    for (int c = 0; c < _choiceCandidates.Count; c++)
                        offer.Perks.Add(_choiceCandidates[c].Index);
                    Events.Add(offer);
                }
                else if (!drop.RefusedUntil.TryGetValue(p.Id, out uint until) || Tick >= until)
                {
                    drop.RefusedUntil[p.Id] = Tick + PerkRefuseCooldownTicks;
                    Events.Add(new PerkPickupRefusedEvent
                    {
                        Audience = p.Id,
                        DropId = drop.Id,
                        Perk = PerkDroppedEvent.NoPerk,
                        Reason = refuseReason,
                    });
                }
            }
            drop.InRangeMask = newMask;
        }

        private OpResult ChoosePerkOp(Player player, in SimRequest r)
        {
            if (player.Dead) return RefuseChoice(player, r.EntryId, PerkDroppedEvent.NoPerk, OpResult.Dead);
            if (player.Away) return RefuseChoice(player, r.EntryId, PerkDroppedEvent.NoPerk, OpResult.NotAllowed);
            if (Run.Phase == RunPhase.Lobby || Run.Phase == RunPhase.Generating || Run.Phase == RunPhase.Results)
                return RefuseChoice(player, r.EntryId, PerkDroppedEvent.NoPerk, OpResult.WrongPhase);

            int dropIndex = -1;
            for (int i = 0; i < _perkDrops.Count; i++)
            {
                if (_perkDrops[i].Id == r.EntryId) { dropIndex = i; break; }
            }
            if (dropIndex < 0) return RefuseChoice(player, r.EntryId, PerkDroppedEvent.NoPerk, OpResult.UnknownEntry);
            var drop = _perkDrops[dropIndex];
            if (!drop.IsChoice) return RefuseChoice(player, r.EntryId, PerkDroppedEvent.NoPerk, OpResult.NotAllowed);
            if (Tick < drop.PickupTick) return RefuseChoice(player, r.EntryId, PerkDroppedEvent.NoPerk, OpResult.TooFast);

            float dx = player.Move.X - drop.X, dz = player.Move.Z - drop.Z;
            float rangeSq = _combat.LootPickupRange * _combat.LootPickupRange;
            if (Map.Relief != null)
            {
                float dropY = Map.HeightAt(drop.X, drop.Z);
                float dy = player.Move.Y - dropY;
                if (!TerrainCombat.InPickupVerticalReach(player.Move.Y, dropY) || dx * dx + dy * dy + dz * dz > rangeSq)
                    return RefuseChoice(player, r.EntryId, PerkDroppedEvent.NoPerk, OpResult.OutOfRange);
            }
            else if (dx * dx + dz * dz > rangeSq) return RefuseChoice(player, r.EntryId, PerkDroppedEvent.NoPerk, OpResult.OutOfRange);

            if (r.Count >= Content.Perks.Count) return RefuseChoice(player, r.EntryId, PerkDroppedEvent.NoPerk, OpResult.BadRequest);
            var perk = Content.Perks[r.Count];
            if (perk.Rarity != drop.Rarity) return RefuseChoice(player, r.EntryId, perk.Index, OpResult.NotAllowed);

            var verdict = CanChoosePerk(player, perk);
            if (verdict != OpResult.Ok) return RefuseChoice(player, r.EntryId, perk.Index, verdict);

            var grant = Grant(player, perk, drop.Id);
            if (grant != OpResult.Ok) return RefuseChoice(player, r.EntryId, perk.Index, grant);
            _perkDrops.RemoveAt(dropIndex);

            // Clear this carrier's entry bit on any remaining drops so stacked crystals open on the next tick.
            ClearPlayerPerkDropRange(player);
            return OpResult.Ok;
        }

        private OpResult RefuseChoice(Player player, uint dropId, byte perk, OpResult reason)
        {
            Events.Add(new PerkPickupRefusedEvent
            {
                Audience = player.Id,
                DropId = dropId,
                Perk = perk,
                Reason = reason,
            });
            return reason;
        }

        private void ForgetPlayerInPerks(Player player)
        {
            uint bit = 1u << (player.Slot & 31);
            for (int i = 0; i < _perkDrops.Count; i++)
            {
                _perkDrops[i].InRangeMask &= ~bit;
                _perkDrops[i].RefusedUntil.Remove(player.Id);
            }
        }

        private void ClearPlayerPerkDropRange(Player player)
        {
            uint bit = 1u << (player.Slot & 31);
            for (int i = 0; i < _perkDrops.Count; i++)
                _perkDrops[i].InRangeMask &= ~bit;
        }

        private void ClearPerkDrops()
        {
            if (_perkDrops.Count == 0) return;
            foreach (var drop in _perkDrops) Events.Add(new PerkDropGoneEvent { DropId = drop.Id });
            _perkDrops.Clear();
        }

        /// <summary>A correct delivery starts (or renews) the speed of <see cref="Stat.DeliveryBoost"/>.</summary>
        private void StartDeliveryBoost(Player p)
        {
            uint ticks = SimConstants.SecondsToTicks(StatFor(p, Stat.DeliveryBoostSeconds, 0f));
            if (ticks == 0) return;
            p.BoostUntilTick = Tick + ticks;
            RecomputeWeight(p);
        }
    }
}
