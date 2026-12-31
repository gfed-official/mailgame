using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim
{
    /// <summary>
    /// The fight (doc 05): carriers' health, the hammer and the mail cannon, the raiders, the night
    /// raid's schedule and what the fallen leave behind. All of it server-side; clients see enemies
    /// in snapshots and everything else as events.
    /// </summary>
    public sealed partial class SimWorld
    {
        /// <summary>Balance numbers of the fight, in ticks and metres.</summary>
        private sealed class CombatTuning
        {
            public readonly float PlayerHp, RegenPerTick;
            public readonly uint RegenDelayTicks;
            public readonly float RespawnSeconds;
            public readonly float HammerDamage, HammerRange, HammerHalfArc, HammerKnockback;
            public readonly uint HammerCooldownTicks;
            public readonly float CannonDamage, CannonBlastRadius, CannonFuseRadius, CannonRange, CannonStep;
            public readonly uint CannonCooldownTicks;
            public readonly uint WindupTicks, FleeTicks, LootDespawnTicks, BagDespawnTicks, BombFallTicks;
            public readonly float ArrowSpeed, ArrowStep;
            public readonly uint PerkDropDespawnTicks;
            public readonly int PerkRareWeightPerShift, MegaPerkChanceBonusPermille;
            public readonly int[] MegaPerkRarityBonus;
            public readonly int PerkPityStartKills, PerkPityStepPermille, PerkFirstRaidWaveGuaranteedPerPlayer, PerkLuckRank, PerkLuckBonusPermille;
            public readonly float FleeSpeedMult, LootPickupRange;
            public readonly uint ProtectionTicks, ProvokedTicks;
            public readonly float RaidStandoff, LeashMult, WaitDistance, YardRadius;
            public readonly int MaxAttackers;
            public readonly float FfaRespawnSeconds, FfaMinKoSeconds;
            public readonly uint FfaProtectionTicks, FfaPickupRespawnTicks, FfaSuddenDeathTicks;
            public readonly int FfaPickupCount, FfaPickupAmmo, FfaStartAmmo, FfaKillLimit;

            public CombatTuning(Balance b)
            {
                PlayerHp = b.GetFloat("playerHp");
                RegenPerTick = b.GetFloat("hpRegenPerSecond") * SimConstants.TickDt;
                RegenDelayTicks = SimConstants.SecondsToTicks(b.GetDouble("hpRegenDelaySeconds"));
                RespawnSeconds = b.GetFloat("respawnSeconds");
                HammerDamage = b.GetFloat("hammerDamage");
                HammerRange = b.GetFloat("hammerRange");
                HammerHalfArc = b.GetFloat("hammerArcDegrees") * MathF.PI / 360f;
                HammerKnockback = b.GetFloat("hammerKnockback");
                HammerCooldownTicks = SimConstants.SecondsToTicks(b.GetDouble("hammerCooldownSeconds"));
                CannonDamage = b.GetFloat("cannonDamage");
                CannonBlastRadius = b.GetFloat("cannonBlastRadius");
                CannonFuseRadius = b.GetFloat("cannonFuseRadius");
                CannonRange = b.GetFloat("cannonRange");
                CannonStep = b.GetFloat("cannonSpeed") * SimConstants.TickDt;
                CannonCooldownTicks = SimConstants.SecondsToTicks(b.GetDouble("cannonCooldownSeconds"));
                WindupTicks = SimConstants.SecondsToTicks(b.GetDouble("enemyWindupSeconds"));
                ArrowSpeed = b.GetFloat("enemyArrowSpeed");
                ArrowStep = ArrowSpeed * SimConstants.TickDt;
                BombFallTicks = Math.Max(1u, SimConstants.SecondsToTicks(b.GetDouble("enemyBombFallSeconds")));
                FleeTicks = SimConstants.SecondsToTicks(b.GetDouble("enemyFleeSeconds"));
                FleeSpeedMult = b.GetFloat("enemyFleeSpeedMult");
                LootDespawnTicks = SimConstants.SecondsToTicks(b.GetDouble("lootDespawnSeconds"));
                LootPickupRange = b.GetFloat("lootPickupRange");
                PerkDropDespawnTicks = SimConstants.SecondsToTicks(b.GetDouble("perkDropDespawnSeconds"));
                PerkRareWeightPerShift = Math.Max(0, b.GetInt("perkRareWeightPerShift"));
                MegaPerkChanceBonusPermille = Math.Clamp((int)Math.Round(b.GetDouble("megaPerkChanceBonus") * 1000.0), 0, 1000);
                double[] megaRw = b.GetArray("megaPerkRarityBonus");
                MegaPerkRarityBonus = new[]
                {
                    megaRw.Length > 0 ? Math.Max(0, (int)Math.Round(megaRw[0])) : 0,
                    megaRw.Length > 1 ? Math.Max(0, (int)Math.Round(megaRw[1])) : 0,
                    megaRw.Length > 2 ? Math.Max(0, (int)Math.Round(megaRw[2])) : 0,
                };
                PerkPityStartKills = Math.Max(1, b.GetInt("perkPityStartKills"));
                PerkPityStepPermille = Math.Clamp((int)Math.Round(b.GetDouble("perkPityStepChance") * 1000.0), 0, 1000);
                PerkFirstRaidWaveGuaranteedPerPlayer = Math.Max(0, b.GetInt("perkFirstRaidWaveGuaranteedPerPlayer"));
                PerkLuckRank = Math.Max(1, b.GetInt("perkLuckRank"));
                PerkLuckBonusPermille = Math.Max(0, (int)Math.Round(b.GetDouble("perkLuckBonus") * 1000.0));
                BagDespawnTicks = SimConstants.SecondsToTicks(b.GetDouble("deathBagDespawnSeconds"));
                ProtectionTicks = SimConstants.SecondsToTicks(b.GetDouble("respawnProtectionSeconds"));
                ProvokedTicks = SimConstants.SecondsToTicks(b.GetDouble("enemyProvokedSeconds"));
                YardRadius = b.GetFloat("respawnYardMetres");
                RaidStandoff = b.GetFloat("raidStandoffMetres");
                LeashMult = b.GetFloat("enemyLeashMult");
                MaxAttackers = b.GetInt("maxAttackersPerCarrier");
                WaitDistance = b.GetFloat("attackerWaitMetres");
                FfaRespawnSeconds = b.GetFloat("ffaRespawnSeconds");
                FfaMinKoSeconds = MathF.Max(
                    WeaponRules.FfaMinKoSeconds,
                    WeaponRules.EffectiveFfaKoSeconds(CannonDamage, CannonCooldownTicks * SimConstants.TickDt));
                FfaProtectionTicks = SimConstants.SecondsToTicks(b.GetDouble("ffaProtectionSeconds"));
                FfaSuddenDeathTicks = Math.Max(1u, SimConstants.SecondsToTicks(b.GetDouble("ffaSuddenDeathSeconds")));
                FfaKillLimit = Math.Max(1, b.GetInt("ffaKillLimit"));
                FfaPickupCount = Math.Max(1, b.GetInt("ffaPickupCount"));
                FfaPickupRespawnTicks = Math.Max(1u, SimConstants.SecondsToTicks(b.GetDouble("ffaPickupRespawnSeconds")));
                FfaPickupAmmo = Math.Clamp(b.GetInt("ffaPickupAmmo"), 1, byte.MaxValue);
                FfaStartAmmo = Math.Max(0, b.GetInt("ffaStartAmmo"));
            }
        }

        /// <summary>Enemies look for a new target and a new path this often, each on its own tick.</summary>
        private const uint RepathTicks = 15;
        /// <summary>Melee enemies close this far inside their hit reach before committing, so crowd nudges never whiff stationary targets while player hit reach stays exact (0 slack).</summary>
        private const float MeleeTriggerMargin = 0.15f;
        /// <summary>Small crowd-nudge tolerance for immovable constructs and the Post Office only (down from 0.6 m).</summary>
        private const float ConstructWindupSlack = 0.2f;
        /// <summary>Horizontal radius of an Archer arrow in flight, shared with client hit-spark matching.</summary>
        public const float EnemyArrowHitRadius = 0.15f;
        /// <summary>A raider this near to something built that is in its way strikes it.</summary>
        private const float StrikeReach = 0.3f;
        /// <summary>Knockback travels at this speed.</summary>
        private const float PushSpeed = 12f;
        /// <summary>The raiders' line: lanes across the street, ranks over this many metres towards the gate.</summary>
        private const int HoldLanes = 4, HoldRanks = 6;
        private const float HoldDeep = 6f;
        /// <summary>A raider this near its place on the line stands.</summary>
        private const float HoldSlack = 0.4f;
        /// <summary>A cannon package that comes this close to an enemy's body has hit it.</summary>
        private const float ShotRadius = 0.35f;
        private const uint LootSettleTicks = 15;
        private const uint LootRetryTicks = 30;

        private CombatTuning _combat = null!;
        private readonly List<Enemy> _enemies = new List<Enemy>();
        private readonly List<LootBundle> _loot = new List<LootBundle>();
        private readonly List<Shot> _shots = new List<Shot>();
        private readonly List<EnemyArrow> _enemyArrows = new List<EnemyArrow>();
        private readonly List<EnemyBomb> _enemyBombs = new List<EnemyBomb>();
        private readonly TilePathfinder.Scratch _navScratch = new TilePathfinder.Scratch();
        private readonly List<KeyValuePair<EnemyDef, int>> _affordable = new List<KeyValuePair<EnemyDef, int>>();
        private readonly List<Enemy> _pulseSpawned = new List<Enemy>();
        private int _raidPerkGuaranteesLeft;
        private bool _shiftRaidGuaranteeGiven;
        private RngStream _waveRng = null!;
        private RngStream _lootRng = null!;

        private uint _raidWarnTick, _raidStartTick, _fleeEndTick;
        /// <summary>The raid under way or to come was asked for at the shift's start (<see cref="PlaytestFlags.RaidNow"/>).</summary>
        private bool _raidAtStart;
        /// <summary>
        /// Doc 01 §6 Double Raids: the end of the raid of the first minute of Delivery (0: none under way); whether this
        /// Delivery had it; and the shift's own raid, to be scheduled once its raiders have fled.
        /// </summary>
        private uint _earlyRaidEndTick;
        private bool _earlyRaidDone, _lateRaidDue;
        /// <summary>The shift whose budget and enemies the raid has: the running one, unless that has no raid of its own.</summary>
        private int _raidShift;
        private int _raidPulse;
        private double _raidBudget, _raidCarry;
        /// <summary>What of the budget is left to the pulses' rolls once the leads are bought (design choice 141).</summary>
        private double _raidRollBudget;
        /// <summary>The raid's leads, bought when it starts, by the pulse they come with (design choice 141).</summary>
        private readonly List<List<EnemyDef>> _raidLeads = new List<List<EnemyDef>>();
        /// <summary>The raid's ways in (doc 05 §3.2): the first half of its pulses by the one, then both; −1: none.</summary>
        private int _raidEdgeA = -1, _raidEdgeB = -1;
        private RngStream _spawnRng = null!;
        /// <summary>How many of each enemy the raid under way brings, against their caps.</summary>
        private readonly Dictionary<EnemyDef, int> _raidSpawnedOf = new Dictionary<EnemyDef, int>();

        public IReadOnlyList<Enemy> Enemies => _enemies;
        public IReadOnlyList<LootBundle> Loot => _loot;
        public IReadOnlyList<Shot> Shots => _shots;
        public IReadOnlyList<EnemyArrow> EnemyArrows => _enemyArrows;
        public IReadOnlyList<EnemyBomb> EnemyBombs => _enemyBombs;
        public RaidState Raid { get; private set; }
        /// <summary>The tick of the raid's first spawn this shift, 0 if the shift has no raid.</summary>
        public uint RaidStartTick => _raidStartTick;
        /// <summary>The tick the raid of this shift is announced by (Alarm Posts move it while it is to come); 0 without one.</summary>
        public uint RaidWarnTick => _raidWarnTick;
        /// <summary>The tick the last <see cref="RaidChangedEvent"/> carried, for who joins after it.</summary>
        public uint RaidTick { get; private set; }
        /// <summary>The whole budget of the raid under way (doc 05 §3.2), set when it starts.</summary>
        public double RaidBudget => _raidBudget;
        /// <summary>Pulses of the raid under way that have come in.</summary>
        public int RaidPulsesSpawned => _raidPulse;
        /// <summary>The way in of the raid's first pulses (an index into the map's spawn edges); −1 without a raid.</summary>
        public int RaidEdgeA => _raidEdgeA;
        /// <summary>The second way in of its later pulses; −1 if they come by the first too.</summary>
        public int RaidEdgeB => _raidEdgeB;
        public int EnemiesSpawnedTotal { get; private set; }
        public int EnemiesKilledTotal { get; private set; }

        // --- tick -----------------------------------------------------------------------------

        private void StepCombat()
        {
            StepPostOffice();
            StepHealth();
            StepRaid();
            StepShots();
            StepBoomerangs();
            StepEnemyProjectiles();
            StepEnemies();
            StepTurrets();
            StepLoot();
            StepFfaPickups();
            StepPerkDrops();
            StepBags();
            RecordEnemyPositions();
        }

        private void StepHealth()
        {
            foreach (var p in _players)
            {
                if (p.Dead)
                {
                    if (Tick >= p.RespawnTick) Respawn(p);
                    continue;
                }
                // Out of the yard once its time is up, the protection does not come back by walking in
                // again; and with no raider about there is nothing to be protected from.
                if (p.ProtectedInYard && Tick >= p.ProtectedUntilTick && (_enemies.Count == 0 || !InYard(p))) p.ProtectedInYard = false;
                // Walked off the mailbox, they are in the raid like anybody else.
                if (p.ProtectedAtPark && !AtPark(p)) p.ProtectedAtPark = false;
                if (p.Hp < p.MaxHp && Tick - p.LastDamageTick >= _combat.RegenDelayTicks)
                    p.Hp = MathF.Min(p.MaxHp, p.Hp + StatFor(p, Stat.HealthRegen, _combat.RegenPerTick));
                StepHealing(p);
            }
        }

        // --- carriers ---------------------------------------------------------------------------

        private void SeatPosition(byte slot, out float x, out float z) => Map.PostOffice.Seat(slot, out x, out z);

        /// <summary>
        /// Hurts a carrier; at 0 HP they are down until the respawn and what they carried lies in
        /// a bag where they fell (doc 05 §1.1). In Free-for-All, knockouts respawn quickly with no
        /// death bag and report through <see cref="OnFfaKnockout"/>.
        /// </summary>
        public void DamagePlayer(Player p, float damage, byte enemyKind = 0, Player? attacker = null)
        {
            if (p.Dead || p.Away || damage <= 0f || Protected(p) || GodMode) return;
            if (attacker != null && ReferenceEquals(attacker, p)) return;
            bool ffa = RunModes.IsFfa(Run.Mode);
            p.LastDamageTick = Tick;
            if (ffa && attacker != null && ReferenceEquals(GetPlayer(attacker.Id), attacker))
            {
                p.LastAttacker = attacker.Id;
                EndProtection(attacker);
            }
            p.Hp -= damage;
            if (p.Hp > 0f) return;
            p.Hp = 0f;
            StopHealing(p);
            p.Move.Dead = true;
            ClearPlayerPerkDropRange(p);
            // Gone down on the open water, they and their bag wash up on the nearest shore (design choice 113).
            if (p.Move.Riding && Map.IsWater((int)MathF.Floor(p.Move.X / SimConstants.TileSize), (int)MathF.Floor(p.Move.Z / SimConstants.TileSize))
                && PlayerMovement.Ashore(Map, Constructs, p.Move.X, p.Move.Z, out float ax, out float az))
            {
                p.Move.X = ax;
                p.Move.Y = Map.HeightAt(ax, az);
                p.Move.Z = az;
            }
            if (ffa)
            {
                var killer = ResolveFfaKiller(p, attacker);
                p.RespawnTick = Tick + Math.Max(1u, SimConstants.SecondsToTicks(_combat.FfaRespawnSeconds));
                CloseExternal(p, notify: true);
                Events.Add(new PlayerDiedEvent { Player = p.Id, RespawnTick = p.RespawnTick, Killer = enemyKind, KillerPlayer = killer?.Id ?? EntityId.None });
                ClearFfaCarriedAmmo(p);
                OnFfaKnockout(p, attacker);
                return;
            }
            p.RespawnTick = Tick + Math.Max(1, SimConstants.SecondsToTicks(StatFor(p, Stat.RespawnSeconds, _combat.RespawnSeconds)));
            CloseExternal(p, notify: true);
            Events.Add(new PlayerDiedEvent { Player = p.Id, RespawnTick = p.RespawnTick, Killer = enemyKind });
            bool keepHotbar = StatFor(p, Stat.KeepHotbarOnDeath, 0f) > 0f;
            TakeBackPlaytestMaterials(p, keepHotbar);
            DropBag(p, keepHotbar);
        }

        /// <summary>
        /// Back on their feet at the Post Office. In a fight they stand up protected (nit 17):
        /// nothing hurts them and no raider goes for them for a few seconds, and after those for
        /// as long as they stay in the yard — until they hurt a raider themselves.
        /// In Free-for-All, they respawn away from living players with fixed spawn protection and no yard carry-over.
        /// </summary>
        private void Respawn(Player p, bool protect = true)
        {
            bool ffa = RunModes.IsFfa(Run.Mode);
            float x, z;
            if (ffa) PickFfaSpawn(p, out x, out z);
            else SeatPosition(p.Slot, out x, out z);
            p.Move = new PlayerMoveState { X = x, Z = z, Y = Map.HeightAt(x, z), Grounded = true, Yaw = p.Move.Yaw };
            p.Hp = p.MaxHp;
            p.LastDamageTick = 0;
            p.LastAttacker = EntityId.None;
            p.ProtectedUntilTick = protect ? Tick + (ffa ? _combat.FfaProtectionTicks : _combat.ProtectionTicks) : 0;
            p.ProtectedInYard = protect && !ffa;
            p.ProtectedAtPark = false;
            Events.Add(new PlayerRespawnedEvent { Player = p.Id, ProtectedUntilTick = p.ProtectedUntilTick });
            if (ffa)
            {
                if (protect && Run.Phase == RunPhase.Delivery) GiveFfaAmmo(p, _combat.FfaStartAmmo);
                return;
            }
            // What they carried lies in the bag where they fell.
            GivePlaytestPackages(p);
            GivePlaytestMaterials(p);
        }

        /// <summary>True while the carrier's protection after a respawn holds.</summary>
        public bool Protected(Player p) => !p.Dead && (Tick < p.ProtectedUntilTick || (p.ProtectedInYard && InYard(p)) || (p.ProtectedAtPark && AtPark(p)));

        /// <summary>Still where a playtest parked them, before their mailbox.</summary>
        private static bool AtPark(Player p)
        {
            float dx = p.Move.X - p.ParkX, dz = p.Move.Z - p.ParkZ;
            return dx * dx + dz * dz <= PlaytestSpot.GuardRadius * PlaytestSpot.GuardRadius;
        }

        /// <summary>The Post Office's yard: respawnYardMetres around the pad, the Intake within it.</summary>
        public bool InYard(Player p)
        {
            float dx = p.Move.X - Map.PostOffice.SpawnPadX, dz = p.Move.Z - Map.PostOffice.SpawnPadZ;
            return dx * dx + dz * dz <= _combat.YardRadius * _combat.YardRadius;
        }

        /// <summary>Clears any active respawn protection on <paramref name="p"/> (safe even if <paramref name="p"/> is dead).</summary>
        private static void EndProtection(Player p)
        {
            p.ProtectedUntilTick = 0;
            p.ProtectedInYard = false;
            p.ProtectedAtPark = false;
        }

        private void HandleAttackInput(Player p, in PlayerInput input)
        {
            if (p.Dead) return;
            // At a turret's controls the attack is the gun's, and neither the hammer nor the cannon is in the hands.
            if (p.Turret != null)
            {
                if (input.Has(InputButtons.Attack)) FireOperatedTurret(p);
                return;
            }
            // The Slingshot in the hand looses a Stone instead of a swing (doc 05 §1.2); the cannon stays on the other button.
            if (HeldSlingshot(p) is { } sling)
            {
                p.RepairTarget = null;
                if (input.Has(InputButtons.Attack) && Tick >= p.SlingReadyTick) FireSlingshot(p, sling);
                if (input.Has(InputButtons.AltAttack) && Tick >= p.CannonReadyTick) FireCannon(p);
                return;
            }
            // Data-driven shop weapons (ML-52): LMB fires the held weapon, RMB keeps the mail cannon.
            if (HeldWeapon(p) is { } weaponItem)
            {
                p.RepairTarget = null;
                if (input.Has(InputButtons.Attack)) UseWeapon(p, weaponItem);
                if (input.Has(InputButtons.AltAttack) && Tick >= p.CannonReadyTick) FireCannon(p);
                return;
            }
            // The Repair Hammer in the hand mends what is hurt before it; with nothing hurt there, it swings (doc 05 §4).
            bool mending = input.Has(InputButtons.Attack) && StepRepair(p);
            if (!mending) p.RepairTarget = null;
            if (input.Has(InputButtons.Attack) && !mending && Tick >= p.HammerReadyTick) SwingHammer(p);
            if (input.Has(InputButtons.AltAttack) && Tick >= p.CannonReadyTick) FireCannon(p);
        }

        /// <summary>
        /// The hammer (the Mail Bat of doc 05 §1.2): everything in a 60° arc within reach is hit
        /// and shoved back. The arc is widened by each enemy's own girth.
        /// </summary>
        private void SwingHammer(Player p)
        {
            p.HammerReadyTick = Tick + _combat.HammerCooldownTicks;
            bool hasRelief = Map.Relief != null;
            float yaw = PlayerInput.YawToRadians(p.Move.Yaw);
            float fx = -MathF.Sin(yaw), fz = -MathF.Cos(yaw);
            float damage = StatFor(p, Stat.MeleeDamage, _combat.HammerDamage);
            // Doc 05 §2 Tank "Pickaxe deals 2×": the swing of one with a Pickaxe in the hand.
            bool pickaxe = HeldTool(p) is byte held && held > 0 && Content.Items[held - 1].Id == "pickaxe";
            float knockback = StatFor(p, Stat.MeleeKnockback, _combat.HammerKnockback);
            int hits = 0;
            for (int i = _enemies.Count - 1; i >= 0; i--)
            {
                var e = _enemies[i];
                // Doc 05 §2 Balloon: "Only ranged weapons and turrets can hit it".
                if (e.Def.Airborne) continue;
                // Doc 06 §4.3: where the swinger's client drew it, and its body 0.3 m the larger.
                Rewound(e, out float ex, out float ez);
                float dx = ex - p.Move.X, dz = ez - p.Move.Z, body = e.Radius + MeleeHitSlack;
                float dist = MathF.Sqrt(dx * dx + dz * dz);
                if (dist > _combat.HammerRange + body) continue;
                if (dist > body)
                {
                    float angle = MathF.Acos(Math.Clamp((dx * fx + dz * fz) / dist, -1f, 1f));
                    if (angle > _combat.HammerHalfArc + MathF.Asin(body / dist)) continue;
                }
                if (hasRelief)
                {
                    float enemyY = EnemyGrounding.DrawnY(Map, e.Def, ex, ez, Constructs);
                    if (!TerrainCombat.InMeleeVerticalReach(p.Move.Y, enemyY)) continue;
                    if (!TerrainCombat.TerrainLineOfSight(Map,
                        p.Move.X, p.Move.Y + TerrainCombat.ShotMuzzleHeight, p.Move.Z,
                        ex, enemyY + TerrainCombat.ShotMuzzleHeight, ez))
                        continue;
                }
                // Shoved away from the swinger from where it is now.
                float nx = e.X - p.Move.X, nz = e.Z - p.Move.Z, now = MathF.Sqrt(nx * nx + nz * nz);
                if (now > e.Radius)
                {
                    e.PushX += nx / now * knockback;
                    e.PushZ += nz / now * knockback;
                }
                hits++;
                DamageEnemy(e, pickaxe ? damage * e.Def.PickaxeMult : damage, p);
            }
            if (RunModes.IsFfa(Run.Mode))
            {
                // Legacy Hammer keeps its base 25 FFA damage (2.1 s base KO, known limit) but melee perks
                // may never push it past its base FFA damage.
                float ffaDamage = MathF.Min(damage, _combat.HammerDamage);
                float body = _move.Radius + MeleeHitSlack;
                var phaseBefore = Run.Phase;
                for (int i = _players.Count - 1; i >= 0; i--)
                {
                    var target = _players[i];
                    if (ReferenceEquals(target, p) || target.Dead || target.Away || Protected(target)) continue;
                    float dx = target.Move.X - p.Move.X, dz = target.Move.Z - p.Move.Z;
                    float dist = MathF.Sqrt(dx * dx + dz * dz);
                    if (dist > _combat.HammerRange + body) continue;
                    if (dist > body)
                    {
                        float angle = MathF.Acos(Math.Clamp((dx * fx + dz * fz) / dist, -1f, 1f));
                        if (angle > _combat.HammerHalfArc + MathF.Asin(body / dist)) continue;
                    }
                    if (hasRelief)
                    {
                        if (!TerrainCombat.InMeleeVerticalReach(p.Move.Y, target.Move.Y)) continue;
                        if (!TerrainCombat.TerrainLineOfSight(Map,
                            p.Move.X, p.Move.Y + TerrainCombat.ShotMuzzleHeight, p.Move.Z,
                            target.Move.X, target.Move.Y + TerrainCombat.ShotMuzzleHeight, target.Move.Z))
                            continue;
                    }
                    hits++;
                    DamagePlayer(target, ffaDamage, attacker: p);
                    if (Run.Phase != phaseBefore) break;
                }
            }
            Events.Add(new AttackEvent
            {
                Player = p.Id, Weapon = Weapon.Hammer, X = p.Move.X, Z = p.Move.Z, Yaw = p.Move.Yaw, Hits = (byte)Math.Min(hits, 255),
            });
        }

        /// <summary>
        /// The mail cannon (doc 05 §1.2): fires a Small Package out of the carrier's own mail. The
        /// package is gone for good, with no misdelivery penalty. Without one, nothing happens.
        /// </summary>
        private void FireCannon(Player p)
        {
            if (!TakeAmmo(p, p.Hotbar) && !TakeAmmo(p, p.Inventory) && !(p.HasBackpack && TakeAmmo(p, p.Backpack))) return;
            p.CannonReadyTick = Tick + _combat.CannonCooldownTicks;
            float yaw = PlayerInput.YawToRadians(p.Move.Yaw);
            float fx = -MathF.Sin(yaw), fz = -MathF.Cos(yaw);
            bool hasRelief = Map.Relief != null;
            float launchY = hasRelief ? p.Move.Y + TerrainCombat.ShotMuzzleHeight : 0f;
            float spawnOff = hasRelief
                ? TerrainCombat.RayTerrainHitDistance(Map, p.Move.X, launchY, p.Move.Z, fx, fz, 0.5f)
                : 0.5f;
            _shots.Add(new Shot
            {
                Owner = p.Id,
                X = p.Move.X + fx * spawnOff,
                Z = p.Move.Z + fz * spawnOff,
                DirX = fx,
                DirZ = fz,
                LaunchY = launchY,
            });
            Events.Add(new AttackEvent { Player = p.Id, Weapon = Weapon.Cannon, X = p.Move.X, Z = p.Move.Z, Yaw = p.Move.Yaw });
        }

        private bool TakeAmmo(Player p, GridContainer container)
        {
            GridEntry? found = null;
            foreach (var e in container.Entries)
            {
                if (e.Stack.Kind != StackKind.Mail || !Content.MailKinds[e.Stack.DefIndex].CannonAmmo) continue;
                // The lowest entry id: the package carried longest goes first, whatever the dictionary's order.
                if (found == null || e.EntryId < found.EntryId) found = e;
            }
            if (found == null) return false;
            var mail = found.Stack.Mail;
            mail.RemoveAt(mail.Count - 1);
            if (mail.Count == 0) container.Remove(found.EntryId);
            else container.MarkDirty(found.EntryId);
            CommitContainer(container.Id);
            return true;
        }

        /// <summary>True if the carrier has a package the cannon can fire.</summary>
        public bool HasAmmo(Player p) => HasAmmo(p.Hotbar) || HasAmmo(p.Inventory) || (p.HasBackpack && HasAmmo(p.Backpack));

        private bool HasAmmo(GridContainer container) => CountAmmo(container) > 0;

        private int CountAmmo(GridContainer container)
        {
            int n = 0;
            foreach (var e in container.Entries)
                if (e.Stack.Kind == StackKind.Mail && Content.MailKinds[e.Stack.DefIndex].CannonAmmo) n += e.Stack.Count;
            return n;
        }

        // --- the cannon's packages --------------------------------------------------------------

        private void StepShots()
        {
            const float tile = SimConstants.TileSize;
            bool hasRelief = Map.Relief != null;
            for (int i = _shots.Count - 1; i >= 0; i--)
            {
                // A blast that ends an FFA match clears shots mid-step.
                if (i >= _shots.Count) { i = _shots.Count; continue; }
                var s = _shots[i];
                float left = _combat.CannonStep;
                bool done = false;
                bool fusedAirborne = false;
                float airborneBlastY = 0f;
                while (left > 0f && !done)
                {
                    float step = MathF.Min(left, 0.4f);
                    left -= step;
                    float nx = s.X + s.DirX * step, nz = s.Z + s.DirZ * step;
                    if (Map.IsSolid((int)MathF.Floor(nx / tile), (int)MathF.Floor(nz / tile))) { done = true; break; }
                    if (hasRelief && TerrainCombat.TerrainBlocksHorizontalStep(Map, s.X, s.Z, nx, nz, s.LaunchY, out float hitX, out float hitZ))
                    {
                        s.X = hitX; s.Z = hitZ;
                        done = true;
                        break;
                    }
                    s.X = nx; s.Z = nz;
                    s.Travelled += step;
                    if (s.Travelled >= _combat.CannonRange) done = true;
                    // A package goes off on a raider, and also beside one: at the point where it is
                    // nearest to a raider it would pass within the fuse's reach, so the blast has them.
                    foreach (var e in _enemies)
                    {
                        float dx = e.X - s.X, dz = e.Z - s.Z, distSq = dx * dx + dz * dz;
                        float touch = e.Radius + ShotRadius, fuse = e.Radius + _combat.CannonFuseRadius;
                        if (!(distSq <= touch * touch || (distSq <= fuse * fuse && dx * s.DirX + dz * s.DirZ <= 0f))) continue;
                        if (hasRelief)
                        {
                            if (e.Def.Airborne)
                            {
                                float groundY = Map.HeightAt(e.X, e.Z);
                                float balloonBottom = groundY + e.Def.Altitude;
                                float balloonTop = balloonBottom + TerrainCombat.BalloonBodyHeight;
                                if (s.LaunchY < groundY || s.LaunchY > balloonTop) continue;
                                fusedAirborne = true;
                                airborneBlastY = balloonBottom + TerrainCombat.BalloonTargetOffset;
                            }
                            else
                            {
                                TerrainCombat.EnemyVerticalSpan(Map, e.Def, e.Mega, e.X, e.Z, Constructs, out float bot, out float top);
                                if (!TerrainCombat.OverlapsSpan(s.LaunchY, bot, top)) continue;
                            }
                        }
                        done = true;
                        break;
                    }
                    if (!done && RunModes.IsFfa(Run.Mode))
                    {
                        float touch = _move.Radius + ShotRadius, fuse = _move.Radius + _combat.CannonFuseRadius;
                        float touchSq = touch * touch, fuseSq = fuse * fuse;
                        for (int k = 0; k < _players.Count; k++)
                        {
                            var target = _players[k];
                            if (target.Id == s.Owner || target.Dead || target.Away || Protected(target)) continue;
                            float dx = target.Move.X - s.X, dz = target.Move.Z - s.Z, distSq = dx * dx + dz * dz;
                            if (!(distSq <= touchSq || (distSq <= fuseSq && dx * s.DirX + dz * s.DirZ <= 0f))) continue;
                            if (hasRelief && !TerrainCombat.OverlapsSpan(s.LaunchY, target.Move.Y, target.Move.Y + TerrainCombat.PlayerBodyHeight)) continue;
                            done = true;
                            break;
                        }
                    }
                }
                if (!done) continue;
                _shots.RemoveAt(i);
                float blastY = !hasRelief ? 0f : fusedAirborne ? airborneBlastY : MathF.Max(s.LaunchY, Map.HeightAt(s.X, s.Z));
                Blast(s.X, s.Z, GetPlayer(s.Owner), blastY);
            }
        }

        private void Blast(float x, float z, Player? owner, float blastY = 0f)
        {
            bool hasRelief = Map.Relief != null;
            int hits = 0;
            for (int i = _enemies.Count - 1; i >= 0; i--)
            {
                var e = _enemies[i];
                float dx = e.X - x, dz = e.Z - z;
                float dy = hasRelief ? TerrainCombat.EnemyAimY(Map, e.Def, e.Mega, e.X, e.Z, Constructs) - blastY : 0f;
                float dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                if (dist > _combat.CannonBlastRadius + e.Radius) continue;
                if (dist > 0.05f)
                {
                    e.PushX += dx / dist;
                    e.PushZ += dz / dist;
                }
                hits++;
                DamageEnemy(e, _combat.CannonDamage, owner);
            }
            if (RunModes.IsFfa(Run.Mode))
            {
                float reach = _combat.CannonBlastRadius + _move.Radius;
                float reachSq = reach * reach;
                var phaseBefore = Run.Phase;
                for (int i = _players.Count - 1; i >= 0; i--)
                {
                    var target = _players[i];
                    if (ReferenceEquals(target, owner) || target.Dead || target.Away || Protected(target)) continue;
                    float dx = target.Move.X - x, dz = target.Move.Z - z;
                    float dy = hasRelief ? (target.Move.Y + TerrainCombat.PlayerCenterOffset) - blastY : 0f;
                    if (dx * dx + dy * dy + dz * dz > reachSq) continue;
                    hits++;
                    DamagePlayer(target, _combat.CannonDamage, attacker: owner);
                    if (Run.Phase != phaseBefore) break;
                }
            }
            Events.Add(new BlastEvent { X = x, Z = z, Hits = (byte)Math.Min(hits, 255) });
        }

        // --- enemies ----------------------------------------------------------------------------

        /// <summary>
        /// Puts an enemy into the world (the raid's pulses; tests and the smoke directly). Null at
        /// the cap on living enemies.
        /// </summary>
        public Enemy? SpawnEnemy(EnemyDef def, float x, float z, bool mega = false) => SpawnEnemy(def, x, z, mega, always: false);

        /// <param name="always">An exit's boss comes even to a full field.</param>
        private Enemy? SpawnEnemy(EnemyDef def, float x, float z, bool mega, bool always)
        {
            var waves = Content.Waves;
            if (!always && _enemies.Count >= (waves.MaxAlive > 0 ? waves.MaxAlive : 255)) return null;
            var e = new Enemy
            {
                Id = _entityIds.Allocate(EntityClass.Enemy),
                Def = def,
                Mega = mega,
                X = x, Z = z,
                Yaw = MathF.PI / 2f,
                MaxHp = def.Hp * (mega ? waves.MegaHpMult : 1f) * ShiftSchedule.EnemyHpMult(waves, Run.Shift),
                Damage = def.Damage * (mega ? waves.MegaDamageMult : 1f),
                Speed = def.Speed * (mega ? waves.MegaSpeedMult : 1f),
                BaseSpeed = def.Speed * (mega ? waves.MegaSpeedMult : 1f),
                Radius = waves.BodyRadius(def, mega),
            };
            e.Hp = e.MaxHp;
            e.Edge = NearestEdge(x, z);
            // Each enemy thinks on its own tick, so a pulse does not path all at once.
            e.RepathTick = Tick + 1 + e.Id.Counter % RepathTicks;
            if (!def.Airborne) PlayerMovement.ResolveCollisions(ref e.X, ref e.Z, Map.HeightAt(e.X, e.Z), Map, e.Radius, Constructs, carrier: false, jumper: def.JumpsWalls);
            _enemies.Add(e);
            EnemiesSpawnedTotal++;
            return e;
        }

        /// <summary>A player has left: their shots in the air, the blows they dealt and their bags are nobody's now.</summary>
        private void ForgetInCombat(EntityId player)
        {
            foreach (var e in _enemies)
            {
                if (e.Target == player) e.Target = EntityId.None;
                if (e.LastHitBy == player) e.LastHitBy = EntityId.None;
                if (e.ProvokedBy == player) e.ProvokedBy = EntityId.None;
            }
            foreach (var s in _shots)
                if (s.Owner == player) s.Owner = EntityId.None;
            for (int i = 0; i < _boomerangs.Count; i++)
                if (_boomerangs[i].Owner == player) _boomerangs[i].Owner = EntityId.None;
            foreach (var p in _players)
                if (p.LastAttacker == player) p.LastAttacker = EntityId.None;
            DisownBags(player);
        }

        public Enemy? GetEnemy(EntityId id)
        {
            foreach (var e in _enemies) if (e.Id == id) return e;
            return null;
        }

        /// <summary>Hurts an enemy; at 0 HP it falls and leaves its loot.</summary>
        public void DamageEnemy(Enemy e, float damage, Player? attacker)
        {
            if (e.Hp <= 0f) return;
            if (Tick < e.BossRestTick && e.Boss?.Attack is { } own) damage *= own.RestDamageMult;
            float dealt = MathF.Min(damage, e.Hp);
            e.Hp -= damage;
            if (attacker != null)
            {
                int whole = (int)MathF.Round(dealt);
                attacker.ShiftDamage += whole;
                attacker.Damage += whole;
                e.LastHitBy = attacker.Id;
                // Who hurts a raider is in the fight again; a swing at the air is not a blow.
                EndProtection(attacker);
                // Whoever hurt it has its attention for a while, from however far the blow came;
                // a siege raider's only from close by.
                if (!e.Def.Siege) e.ProvokedUntilTick = Tick + _combat.ProvokedTicks;
                else Provoke(e, attacker);
            }
            if (e.Hp > 0f) return;
            _enemies.Remove(e);
            EnemiesKilledTotal++;
            var killer = GetPlayer(e.LastHitBy);
            if (killer != null) killer.Kills++;
            Events.Add(new EnemyDiedEvent { Enemy = e.Id, Kind = e.Def.Index, Mega = e.Mega, X = e.X, Z = e.Z, Killer = e.LastHitBy });
            DropLoot(e);
            TryDropPerk(e);
            if (e == _boss) BossFell(e);
            DropCarried(e);
            if (e.Mega) DropLostParcel(e);
        }

        private void StepEnemies()
        {
            if (_enemies.Count == 0) return;
            const float dt = SimConstants.TickDt;
            bool hasRelief = Map.Relief != null;
            bool fleeOver = _fleeEndTick != 0 && Tick >= _fleeEndTick;
            if (hasRelief)
            {
                for (int i = 0; i < _enemies.Count; i++)
                {
                    var e = _enemies[i];
                    e.StepFromX = e.X;
                    e.StepFromZ = e.Z;
                }
            }
            RankAttackers();
            StepMegaAuras();
            for (int i = _enemies.Count - 1; i >= 0; i--)
            {
                // A blow that fells the Post Office ends the run and clears the field mid-step.
                if (i >= _enemies.Count) { i = _enemies.Count; continue; }
                var e = _enemies[i];
                StepPush(e, dt);
                switch (e.State)
                {
                    case EnemyState.Flee:
                    {
                        var edge = EdgeOf(e);
                        float gx = edge.X, gz = edge.Z;
                        float dx = gx - e.X, dz = gz - e.Z;
                        if (fleeOver || dx * dx + dz * dz < 1.5f * 1.5f) { LoseCarried(e); _enemies.RemoveAt(i); continue; }
                        Walk(e, gx, gz, e.Speed * _combat.FleeSpeedMult * dt);
                        break;
                    }
                    case EnemyState.Windup:
                    {
                        if (Tick < e.StateEndTick)
                        {
                            // An Archer tracks its target while drawing; the shot locks its line at release.
                            if (e.Def.Ranged && e.StrikeTx < 0 && GetPlayer(e.Target) is { Dead: false } aiming)
                                Face(e, aiming.Move.X, aiming.Move.Z);
                            break;
                        }
                        e.State = EnemyState.Chase;
                        if (e.BossStrike) { BossStrikes(e); break; }
                        if (e.Def.Suicide) { GoOff(e); break; }
                        if (e.Def.Ranged) { Loose(e); break; }
                        if (e.Def.Airborne) { DropBomb(e); break; }
                        if (e.StrikeTx == PostOfficeStrike)
                        {
                            e.StrikeTx = -1;
                            if (PostOfficeDistance3D(e.X, e.Z, out _, out _) <= e.Radius + MathF.Max(StrikeReach, e.Def.AttackRange) + ConstructWindupSlack) DamagePostOffice(e.Damage, e);
                            break;
                        }
                        if (e.StrikeTx >= 0)
                        {
                            var built = Constructs.At(e.StrikeTx, e.StrikeTz);
                            e.StrikeTx = -1;
                            // A raider at a construct of its targetPriority strikes from its attackRange.
                            float strikeReach = MathF.Max(StrikeReach, e.Def.AttackRange);
                            if (built != null)
                            {
                                bool inReach = !hasRelief
                                    ? Constructs.Distance(built, e.X, e.Z, out _, out _) <= built.Def.Radius + e.Radius + strikeReach + ConstructWindupSlack
                                    : ConstructSurfaceDistance(built, e.X, e.Z, out _, out _) <= e.Radius + strikeReach + ConstructWindupSlack;
                                if (inReach)
                                {
                                    if (e.Def.StealsItems) Steal(e, built);
                                    DamageConstruct(built, e.Damage);
                                }
                            }
                            break;
                        }
                        var target = GetPlayer(e.Target);
                        if (target == null || target.Dead) break;
                        float dx = target.Move.X - e.X, dz = target.Move.Z - e.Z;
                        float dy = hasRelief ? target.Move.Y - Map.HeightAt(e.X, e.Z) : 0f;
                        float distSq = dx * dx + dy * dy + dz * dz;
                        float reach = e.Def.AttackRange + e.Radius;
                        if (distSq > reach * reach) break;
                        // Standard melee swings land in front of the facing committed at wind-up start;
                        // Siege (Giant) slams a full circle matching its ground ring telegraph.
                        if (!e.Def.Siege)
                        {
                            float close = e.Radius + _move.Radius;
                            if (distSq > close * close)
                            {
                                float fx = -MathF.Sin(e.Yaw), fz = -MathF.Cos(e.Yaw);
                                if (dx * fx + dz * fz < 0f) break;
                            }
                        }
                        // A wall between them takes the blow that was meant for the carrier behind it (one who jumps walls reaches over).
                        var cover = e.Def.JumpsWalls ? null
                            : Map.Relief == null
                                ? Constructs.Between(e.X, e.Z, target.Move.X, target.Move.Z)
                                : Constructs.Between(
                                    e.X, Map.HeightAt(e.X, e.Z) + ConstructField.CoverStrikeHeight, e.Z,
                                    target.Move.X, target.Move.Y + ConstructField.CoverStrikeHeight, target.Move.Z);
                        if (cover != null) DamageConstruct(cover, e.Damage);
                        else DamagePlayer(target, e.Damage, e.Def.Index);
                        break;
                    }
                    default:
                        if (e.Boss?.Attack is { } own && StepBossAttack(e, own, dt)) break;
                        if (e.Def.Airborne) StepAirborne(e, dt);
                        else if (e.Def.PushesConstructs) StepPusher(e, dt);
                        else if (e.Def.Ranged) StepRanged(e, dt);
                        else if (e.Def.Suicide) StepSuicide(e, dt);
                        else if (e.Def.Siege || e.Def.StealsItems) StepPriorityMelee(e, dt);
                        else StepChase(e, dt);
                        break;
                }
            }

            // Spikes hurt whoever of them stands on their tile (doc 05 §4), carriers never.
            if (Constructs.All.Count > 0)
            {
                for (int i = _enemies.Count - 1; i >= 0; i--)
                {
                    var e = _enemies[i];
                    var under = Constructs.At((int)MathF.Floor(e.X / SimConstants.TileSize), (int)MathF.Floor(e.Z / SimConstants.TileSize));
                    if (under != null && under.Def.Behaviour == BuildingBehaviour.Spikes && e.State != EnemyState.Flee && !e.Def.Airborne)
                        DamageEnemy(e, under.Def.DamagePerSecond * dt, null);
                }
            }

            // Bodies do not stack: overlapping enemies are pushed apart, then kept out of walls.
            for (int i = 0; i < _enemies.Count; i++)
            {
                var a = _enemies[i];
                for (int j = i + 1; j < _enemies.Count; j++)
                {
                    var b = _enemies[j];
                    // Those in the air keep apart from each other, not from those under them.
                    if (a.Def.Airborne != b.Def.Airborne) continue;
                    float dx = b.X - a.X, dz = b.Z - a.Z, min = a.Radius + b.Radius;
                    float distSq = dx * dx + dz * dz;
                    if (distSq >= min * min) continue;
                    float dist = MathF.Sqrt(distSq);
                    if (dist < 1e-4f)
                    {
                        // Exactly on top of each other: apart along a direction the pair's ids pick.
                        float angle = (a.Id.Counter * 7 + b.Id.Counter * 13) % 16 * (MathF.PI / 8f);
                        dx = MathF.Cos(angle); dz = MathF.Sin(angle); dist = 1f;
                    }
                    float push = (min - dist) * 0.5f / dist;
                    a.X -= dx * push; a.Z -= dz * push;
                    b.X += dx * push; b.Z += dz * push;
                }
            }
            for (int i = 0; i < _enemies.Count; i++)
            {
                var e = _enemies[i];
                if (e.Def.Airborne) continue;
                PlayerMovement.ResolveCollisions(ref e.X, ref e.Z, Map.HeightAt(e.X, e.Z), Map, e.Radius, Constructs, carrier: false, jumper: e.Def.JumpsWalls);
                // Ground enemies have no falling physics; symmetric cliff blocking (uphill and downhill,
                // consistent with TilePathfinder's cliff/140 cm step mask) slides or stops them at cliff edges
                // before NoteBlocked() checks progress for steer-aside. Airborne balloons are exempt.
                if (hasRelief)
                    PlayerMovement.ResolveEnemyTerrainSlope(e.StepFromX, e.StepFromZ, ref e.X, ref e.Z, Map, e.Radius, Constructs, jumper: e.Def.JumpsWalls);
            }
            NoteBlocked();
        }

        /// <summary>
        /// Among the raiders after one carrier only the nearest few close in; the rest wait their
        /// turn a few steps back, so a carrier is fought rather than buried (nit 17).
        /// </summary>
        private void RankAttackers()
        {
            foreach (var e in _enemies)
            {
                e.Waiting = false;
                // One who shoots from afar takes nobody's place at the carrier.
                var target = e.State == EnemyState.Flee || e.Def.Ranged || e.Def.Suicide ? null : GetPlayer(e.Target);
                if (target == null) continue;
                float own = DistanceSq(e, target);
                int nearer = 0;
                foreach (var other in _enemies)
                {
                    if (other == e || other.Target != e.Target || other.State == EnemyState.Flee || other.Def.Ranged || other.Def.Suicide) continue;
                    float d = DistanceSq(other, target);
                    if (d < own || (d == own && other.Id.Value < e.Id.Value)) nearer++;
                }
                e.Waiting = nearer >= _combat.MaxAttackers;
            }
        }

        private float DistanceSq(Enemy e, Player p)
        {
            float dx = p.Move.X - e.X, dz = p.Move.Z - e.Z;
            if (Map.Relief == null) return dx * dx + dz * dz;
            float dy = p.Move.Y - Map.HeightAt(e.X, e.Z);
            return dx * dx + dy * dy + dz * dz;
        }

        /// <summary>
        /// Surface distance from <c>(fromX, fromZ)</c> to a construct's outer body: pure 2D on flat maps,
        /// and 3D using terrain ground height vs <see cref="ConstructHeight.ConstructBaseY"/> on relief maps.
        /// </summary>
        private float ConstructSurfaceDistance(Construct c, float fromX, float fromZ, out float nearX, out float nearZ)
        {
            float horiz = Constructs.Distance(c, fromX, fromZ, out nearX, out nearZ) - c.Def.Radius;
            if (Map.Relief == null) return horiz;
            float h = MathF.Max(0f, horiz);
            float dy = ConstructHeight.ConstructBaseY(Map, c) - Map.HeightAt(fromX, fromZ);
            return MathF.Sqrt(h * h + dy * dy);
        }

        /// <summary>Distance to the Post Office's walls: pure 2D on flat maps, 3D on relief maps.</summary>
        private float PostOfficeDistance3D(float fromX, float fromZ, out float nearX, out float nearZ)
        {
            float d = PostOfficeDistance(fromX, fromZ, out nearX, out nearZ);
            if (Map.Relief == null) return d;
            float dy = Map.HeightAt(nearX, nearZ) - Map.HeightAt(fromX, fromZ);
            return MathF.Sqrt(d * d + dy * dy);
        }

        /// <summary>
        /// Whether an enemy may be after a carrier at most <paramref name="range"/> from a point:
        /// not one who is down or stands protected after a respawn; one who hurt it lately, from
        /// any distance. Uses 3D distance on relief maps (ground feet Y vs player feet Y).
        /// </summary>
        private bool ValidTarget(Enemy e, Player p, float range, float fromX, float fromZ)
        {
            if (p.Dead || p.Away || Protected(p)) return false;
            if (e.LastHitBy == p.Id && Tick < e.ProvokedUntilTick) return true;
            float dx = p.Move.X - fromX, dz = p.Move.Z - fromZ;
            if (Map.Relief == null) return dx * dx + dz * dz <= range * range;
            float dy = p.Move.Y - Map.HeightAt(fromX, fromZ);
            return dx * dx + dy * dy + dz * dz <= range * range;
        }

        /// <summary>Doc 05 §2: the nearest valid target within aggroRange.</summary>
        private Player? Acquire(Enemy e)
        {
            Player? best = null;
            float bestSq = float.MaxValue;
            foreach (var p in _players)
            {
                if (!ValidTarget(e, p, e.Def.AggroRange, e.X, e.Z)) continue;
                float sq = DistanceSq(e, p);
                if (sq >= bestSq) continue;
                best = p;
                bestSq = sq;
            }
            return best;
        }

        private void StepChase(Enemy e, float dt)
        {
            // Whoever it is after is let go once they have got well away from where it last had them
            // within aggroRange (its own way round a house does not count as their getting away).
            var target = GetPlayer(e.Target);
            if (target != null)
            {
                if (DistanceSq(e, target) <= e.Def.AggroRange * e.Def.AggroRange) { e.SeenX = e.X; e.SeenZ = e.Z; }
                if (!ValidTarget(e, target, e.Def.AggroRange * _combat.LeashMult, e.SeenX, e.SeenZ)) target = null;
            }
            if (target == null || Tick >= e.RepathTick)
            {
                var nearest = Acquire(e);
                if (nearest != null && nearest != target)
                {
                    target = nearest;
                    e.SeenX = e.X; e.SeenZ = e.Z;
                }
                e.Target = target?.Id ?? EntityId.None;
                e.RepathTick = Tick + RepathTicks;
                e.Path.Clear();
                e.Waypoint = 0;
                float gx, gz;
                if (target != null) { gx = target.Move.X; gz = target.Move.Z; }
                else HoldSpot(e, out gx, out gz);
                FindPath(e, gx, gz);
            }
            if (target == null) { Hold(e, dt); return; }

            float dx = target.Move.X - e.X, dz = target.Move.Z - e.Z;
            float horizSq = dx * dx + dz * dz;
            float dy = Map.Relief != null ? target.Move.Y - Map.HeightAt(e.X, e.Z) : 0f;
            float dist = MathF.Sqrt(horizSq + dy * dy);
            float reach = e.Def.AttackRange + e.Radius;
            float triggerReach = MathF.Max(e.Radius + 0.3f, reach - MeleeTriggerMargin);
            if (dist <= triggerReach && Tick >= e.NextAttackTick)
            {
                e.NextAttackTick = Tick + SimConstants.SecondsToTicks(e.Def.AttackRate);
                if (horizSq > 1e-6f) e.Yaw = MathF.Atan2(-dx, -dz);
                StartWindup(e, _combat.WindupTicks, EnemyWindupKind.Melee, reach);
                return;
            }
            // Close enough to strike, or waiting for room at the carrier: hold the ground rather than walk in.
            if (dist <= reach * 0.7f || (e.Waiting && dist <= _combat.WaitDistance + e.Radius))
            {
                if (horizSq > 1e-6f) e.Yaw = MathF.Atan2(-dx, -dz);
                return;
            }
            if (StrikeWhatBlocks(e, target.Move.X, target.Move.Z)) return;
            Walk(e, target.Move.X, target.Move.Z, e.Speed * dt);
        }

        /// <summary>
        /// The way to a point: none if it can be walked straight; else round the houses, the props
        /// and what the carriers built; and where they have built every way shut, the way there
        /// would be without it (<see cref="StrikeWhatBlocks"/> makes it one).
        /// </summary>
        private void FindPath(Enemy e, float gx, float gz)
        {
            // One in the air flies straight.
            if (e.Def.Airborne) return;
            // One that shoves what is built out of its way goes round the houses only.
            if (e.Def.PushesConstructs)
            {
                if (!LineClear(e.X, e.Z, gx, gz, ignoreBuilt: true)) TilePathfinder.Find(Map, e.X, e.Z, gx, gz, e.Path, _navScratch, Constructs, ignoreBuilt: true);
                return;
            }
            bool jumper = e.Def.JumpsWalls;
            if (LineClear(e.X, e.Z, gx, gz, jumper)) return;
            if (TilePathfinder.Find(Map, e.X, e.Z, gx, gz, e.Path, _navScratch, Constructs, jumper: jumper) || !Constructs.HasSolidConstructs) return;
            TilePathfinder.Find(Map, e.X, e.Z, gx, gz, e.Path, _navScratch, Constructs, ignoreBuilt: true);
        }

        /// <summary>
        /// A raider on its way to a carrier that is up against something they built breaks it
        /// (doc 05 §4): it stands and strikes, a blow every attackRate. True if that is what it
        /// does this tick. Its tile paths keep off what is built, so it only comes up against a
        /// wall where there is no way round, or where its target stands right behind one.
        /// </summary>
        private bool StrikeWhatBlocks(Enemy e, float goalX, float goalZ)
        {
            if (Constructs.All.Count == 0) return false;
            WalkPoint(e, goalX, goalZ, out float tx, out float tz);
            float dx = tx - e.X, dz = tz - e.Z;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            if (dist < 1e-3f) return false;
            var built = Constructs.Ahead(e.X, e.Z, dx / dist, dz / dist, e.Radius + StrikeReach, e.Def.JumpsWalls);
            if (built == null) return false;
            Constructs.Distance(built, e.X, e.Z, out float nearX, out float nearZ);
            if (MathF.Abs(nearX - e.X) + MathF.Abs(nearZ - e.Z) > 1e-3f) e.Yaw = MathF.Atan2(-(nearX - e.X), -(nearZ - e.Z));
            StartConstructWindup(e, built);
            return true;
        }

        private void StartConstructWindup(Enemy e, Construct built)
        {
            if (Tick < e.NextAttackTick) return;
            e.NextAttackTick = Tick + SimConstants.SecondsToTicks(e.Def.AttackRate);
            var kind = e.Def.Siege || e.Def.PushesConstructs ? EnemyWindupKind.Heavy : EnemyWindupKind.Melee;
            StartWindup(e, _combat.WindupTicks, kind, MathF.Max(StrikeReach, e.Def.AttackRange) + e.Radius, built.Tx, built.Tz);
        }

        /// <summary>
        /// Commits an enemy to its wind-up and broadcasts a reliable <see cref="EnemyWindupEvent"/> so
        /// clients align the raise and impact frame directly to <see cref="Enemy.StateEndTick"/>.
        /// </summary>
        private void StartWindup(Enemy e, uint durationTicks, EnemyWindupKind kind, float reach, int strikeTx = -1, int strikeTz = 0)
        {
            uint ticks = Math.Max(1u, durationTicks);
            e.State = EnemyState.Windup;
            e.StateEndTick = Tick + ticks;
            e.StrikeTx = strikeTx;
            e.StrikeTz = strikeTz;
            Events.Add(new EnemyWindupEvent
            {
                Enemy = e.Id,
                Kind = kind,
                StrikeTick = e.StateEndTick,
                WindupTicks = (byte)Math.Min(255u, ticks),
                X = e.X,
                Z = e.Z,
                Reach = reach,
            });
        }

        private void StepEnemyProjectiles()
        {
            StepEnemyArrows();
            StepEnemyBombs();
        }

        /// <summary>
        /// The raiders' line (nit 17) of the raid's first way in: on its path to the Post Office,
        /// raidStandoffMetres from the pad. Farther than any aggroRange, so nobody is fought on
        /// the pad who did not pick the fight; the street between the Post Office and its
        /// mailboxes is theirs.
        /// </summary>
        public void RaidLine(out float x, out float z) => RaidLine(RaidEdge(), out x, out z, out _, out _);

        /// <summary>The line of a way in, and the way along its path towards the Post Office there.</summary>
        private void RaidLine(SpawnEdge edge, out float x, out float z, out float dirX, out float dirZ) =>
            // On a path too short for the standoff the line is the gate's mouth.
            edge.LinePoint(Map.PostOffice.SpawnPadX, Map.PostOffice.SpawnPadZ, _combat.RaidStandoff, HoldDeep, out x, out z, out dirX, out dirZ);

        /// <summary>Where on its way in's line this raider stands: lanes across the street, ranks back towards the mouth.</summary>
        public void HoldSpot(Enemy e, out float x, out float z)
        {
            var edge = EdgeOf(e);
            RaidLine(edge, out x, out z, out float dirX, out float dirZ);
            uint n = e.Id.Counter;
            float back = (n / HoldLanes % HoldRanks) * (HoldDeep / HoldRanks);
            float across = ((n % HoldLanes) / (HoldLanes - 1f) * 2f - 1f) * edge.HalfWidth;
            x += -dirX * back + dirZ * across;
            z += -dirZ * back - dirX * across;
        }

        /// <summary>With nobody to go for: to its place on the line, and there it watches the Post Office.</summary>
        private void Hold(Enemy e, float dt)
        {
            HoldSpot(e, out float hx, out float hz);
            float dx = hx - e.X, dz = hz - e.Z;
            if (dx * dx + dz * dz > HoldSlack * HoldSlack)
            {
                Walk(e, hx, hz, e.Speed * dt);
                return;
            }
            e.Yaw = MathF.Atan2(-(Map.PostOffice.SpawnPadX - e.X), -(Map.PostOffice.SpawnPadZ - e.Z));
        }

        /// <summary>One tick of walking at a point: along the tile path while it has one, straight otherwise.</summary>
        private void Walk(Enemy e, float goalX, float goalZ, float step)
        {
            WalkPoint(e, goalX, goalZ, out float tx, out float tz);
            float dx = tx - e.X, dz = tz - e.Z;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            if (dist < 1e-3f) return;
            if (step > dist) step = dist;
            float dirX = dx / dist, dirZ = dz / dist;
            if (e.SteerTicks > 0)
            {
                // Design choice 147: head-on into a post or a corner, it steps aside to get round.
                e.SteerTicks--;
                float c = MathF.Cos(SteerAngle * e.SteerSide), s = MathF.Sin(SteerAngle * e.SteerSide);
                (dirX, dirZ) = (dirX * c - dirZ * s, dirX * s + dirZ * c);
            }
            e.WalkFromX = e.X;
            e.WalkFromZ = e.Z;
            e.WalkStep = step;
            e.X += dirX * step;
            e.Z += dirZ * step;
            e.Yaw = MathF.Atan2(-dirX, -dirZ);
        }

        /// <summary>
        /// Design choice 147 (the pathing fuzz found a Giant walking dead centre into a post for good): a
        /// raider whose step is undone by what it bumps for <see cref="BlockedTicks"/> ticks running walks
        /// <see cref="SteerAngle"/> to one side for <see cref="SteerFor"/> ticks; still blocked, the other.
        /// </summary>
        private const int BlockedTicks = 4, SteerFor = 8;
        private const float SteerAngle = 70f * MathF.PI / 180f;

        private void NoteBlocked()
        {
            foreach (var e in _enemies)
            {
                if (e.WalkStep <= 0f) { e.Blocked = 0; continue; }
                float mx = e.X - e.WalkFromX, mz = e.Z - e.WalkFromZ;
                if (mx * mx + mz * mz < 0.09f * e.WalkStep * e.WalkStep)
                {
                    if (++e.Blocked >= BlockedTicks)
                    {
                        // Blocked even while stepping aside: the other side.
                        if (e.SteerTicks > 0) e.SteerSide = (sbyte)-e.SteerSide;
                        e.SteerTicks = SteerFor;
                        e.Blocked = 0;
                    }
                }
                else e.Blocked = 0;
                e.WalkStep = 0f;
            }
        }

        /// <summary>Where it walks at next: the waypoint of its path it has not reached yet, or the goal itself.</summary>
        private static void WalkPoint(Enemy e, float goalX, float goalZ, out float x, out float z)
        {
            x = goalX; z = goalZ;
            while (e.Waypoint < e.Path.Count - 1)
            {
                float wx = e.Path[e.Waypoint].X - e.X, wz = e.Path[e.Waypoint].Z - e.Z;
                if (wx * wx + wz * wz > 0.6f * 0.6f) { x = e.Path[e.Waypoint].X; z = e.Path[e.Waypoint].Z; break; }
                e.Waypoint++;
            }
        }

        private static void StepPush(Enemy e, float dt)
        {
            float left = MathF.Sqrt(e.PushX * e.PushX + e.PushZ * e.PushZ);
            if (left < 1e-3f) { e.PushX = e.PushZ = 0f; return; }
            float step = MathF.Min(left, PushSpeed * dt);
            e.X += e.PushX / left * step;
            e.Z += e.PushZ / left * step;
            float keep = (left - step) / left;
            e.PushX *= keep; e.PushZ *= keep;
        }

        private Player? NearestLivingPlayer(float x, float z, float range)
        {
            Player? best = null;
            float bestSq = range == float.MaxValue ? float.MaxValue : range * range;
            bool hasRelief = Map.Relief != null;
            float dropY = hasRelief ? Map.HeightAt(x, z) : 0f;
            foreach (var p in _players)
            {
                if (p.Dead || p.Away) continue;
                float dx = p.Move.X - x, dz = p.Move.Z - z;
                float sq;
                if (hasRelief)
                {
                    if (!TerrainCombat.InPickupVerticalReach(p.Move.Y, dropY)) continue;
                    float dy = p.Move.Y - dropY;
                    sq = dx * dx + dy * dy + dz * dz;
                }
                else sq = dx * dx + dz * dz;
                if (sq > bestSq || (best != null && sq == bestSq)) continue;
                best = p;
                bestSq = sq;
            }
            return best;
        }

        /// <summary>True if a walker can go straight from one point to the other without leaving the open tiles or crossing a cliff/steep terrain edge.</summary>
        private bool LineClear(float x0, float z0, float x1, float z1, bool jumper = false, bool ignoreBuilt = false)
        {
            const float tile = SimConstants.TileSize;
            float dx = x1 - x0, dz = z1 - z0;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            int steps = (int)MathF.Ceiling(dist / 0.5f);
            byte[] navMask = Constructs.GetNavMask();
            int blockMask = TilePathfinder.BlockMask(carrier: false, jumper: jumper, ignoreBuilt: ignoreBuilt);
            int cols = Map.Cols, rows = Map.Rows, stride = Constructs.NavStride;
            for (int i = 1; i < steps; i++)
            {
                float t = i / (float)steps;
                int tx = (int)MathF.Floor((x0 + dx * t) / tile), tz = (int)MathF.Floor((z0 + dz * t) / tile);
                if ((uint)tx >= (uint)cols || (uint)tz >= (uint)rows || (navMask[(tz + 1) * stride + (tx + 1)] & blockMask) != 0) return false;
            }
            return !Map.HasTerrainBlocks || TilePathfinder.TerrainLineClear(Map, x0, z0, x1, z1);
        }

        // --- the raid ---------------------------------------------------------------------------

        /// <summary>Where the raid's first pulses come in: the mouth of its first way in (the first of the map's without a raid).</summary>
        public void RaidGate(out float x, out float z)
        {
            var edge = RaidEdge();
            x = edge.X;
            z = edge.Z;
        }

        private SpawnEdge RaidEdge() => Map.SpawnEdges[_raidEdgeA >= 0 && _raidEdgeA < Map.SpawnEdges.Count ? _raidEdgeA : 0];

        /// <summary>The way in a raider came by, and leaves by.</summary>
        public SpawnEdge EdgeOf(Enemy e) => Map.SpawnEdges[e.Edge >= 0 && e.Edge < Map.SpawnEdges.Count ? e.Edge : 0];

        /// <summary>The way in nearest a point: whoever is put down there came by it.</summary>
        private int NearestEdge(float x, float z)
        {
            int best = 0;
            float bestSq = float.MaxValue;
            foreach (var edge in Map.SpawnEdges)
            {
                float dx = edge.X - x, dz = edge.Z - z, sq = dx * dx + dz * dz;
                if (sq < bestSq) { bestSq = sq; best = edge.Index; }
            }
            return best;
        }

        /// <summary>
        /// Doc 05 §3.2: the raid's ways in, chosen from those facing the districts open now — one
        /// for the first half of the pulses, a second one (if there is another) for the rest.
        /// From the seed's "spawns" stream, so a raid's way in moves nothing else of the run.
        /// </summary>
        private void ChooseRaidEdges()
        {
            _raidEdgeA = _raidEdgeB = -1;
            var open = new List<int>();
            foreach (var edge in Map.SpawnEdges)
                if (edge.OpenAt(Run.Shift)) open.Add(edge.Index);
            if (open.Count == 0) open.Add(0);
            if (open.Count == 1) { _raidEdgeA = open[0]; return; }
            int a = _spawnRng.NextInt(open.Count);
            _raidEdgeA = open[a];
            open.RemoveAt(a);
            _raidEdgeB = open[_spawnRng.NextInt(open.Count)];
        }

        /// <summary>
        /// Seconds of warning before the raid (doc 11 §10): the waves', with Early Warning, plus
        /// every Alarm Post in range of the raiders' way in, up to the cap.
        /// </summary>
        public double RaidWarningSeconds()
        {
            var waves = Content.Waves;
            return RaidRules.WarningSeconds(waves, TeamStat(Stat.RaidWarningSeconds, (float)waves.WarningSeconds), RaidRules.AlarmBonusSeconds(Map, Constructs, Run.Shift));
        }

        /// <summary>
        /// When the raid is announced, from the warning as it stands. An Alarm Post built or lost
        /// before then moves it; once announced, it stays.
        /// </summary>
        private void SetRaidWarnTick()
        {
            if (_raidStartTick == 0 || _raidAtStart || Raid != RaidState.None || Tick + 1 >= _raidStartTick) return;
            uint warning = SimConstants.SecondsToTicks(RaidWarningSeconds());
            _raidWarnTick = _raidStartTick - Math.Min(warning, _raidStartTick - Tick - 1);
        }

        /// <summary>
        /// Called when Delivery starts: a shift with a wave budget gets a raid over its last
        /// raidWindowSeconds, announced warningSeconds before (doc 05 §3.1).
        /// </summary>
        private void ScheduleRaid()
        {
            _raidWarnTick = _raidStartTick = 0;
            _raidAtStart = false;
            _raidShift = Run.Shift;
            _raidEdgeA = _raidEdgeB = -1;
            var waves = Content.Waves;
            // Doc 09 §6: a practice run (and Free-for-All) has no raid.
            if (!Settings.Raids || !RunModes.HasRaids(Run.Mode) || Content.Enemies.Count == 0 || (Map.Debug is { Raids: false } && !RaidsAtShiftStart)) return;
            if (RaidsAtShiftStart)
            {
                // A shift without a raid of its own borrows the first one there is.
                int cap = Math.Max(1, waves.BaseBudget.Length);
                while (_raidShift < cap && waves.BudgetFor(_raidShift) <= 0) _raidShift++;
                if (waves.BudgetFor(_raidShift) <= 0) return;
                ChooseRaidEdges();
                _raidAtStart = true;
                _raidWarnTick = Tick + 1;
                _raidStartTick = Tick + Math.Max(2, SimConstants.SecondsToTicks(PlaytestMask.RaidNowSeconds));
                return;
            }
            if (waves.BudgetFor(Run.Shift) <= 0) return;
            if (!_earlyRaidDone && Run.Phase == RunPhase.Delivery && HasStampRule(StampRule.DoubleRaids))
            {
                // Doc 01 §6 Double Raids: a raid in the first minute of Delivery too, its warning short, its pulses
                // close enough to come within the minute; the shift's own raid is scheduled once it is over.
                var b = Content.Balance;
                _earlyRaidDone = true;
                ChooseRaidEdges();
                _raidAtStart = true;
                _raidWarnTick = Tick + 1;
                _raidStartTick = Tick + Math.Max(2, SimConstants.SecondsToTicks(b.GetDouble("doubleRaidWarnSeconds")));
                _earlyRaidEndTick = Math.Min(Run.PhaseEndTick - 1, Tick + SimConstants.SecondsToTicks(b.GetDouble("doubleRaidSeconds")));
                return;
            }
            ChooseRaidEdges();
            uint length = Run.PhaseEndTick - Tick;
            uint window = Math.Min(SimConstants.SecondsToTicks(waves.RaidWindowSeconds), length - 1);
            _raidStartTick = Run.PhaseEndTick - window;
            SetRaidWarnTick();
        }

        /// <summary>waveBudget(shift, n) of doc 05 §3.2 (no stamps yet).</summary>
        public static double WaveBudget(WaveDef waves, int shift, int players, int complaint)
        {
            if (players < 1) players = 1;
            double budget = waves.BudgetFor(shift) * (1 + waves.WaveScalePerExtraPlayer * (players - 1)) * (1 + complaint / 100.0);
            return players <= waves.SoloMaxPlayers ? budget * waves.SoloMult : budget;
        }

        private void StepRaid()
        {
            StepBoss();
            // Doc 01 §6 Double Raids: the first raid's raiders gone, the shift's own raid is scheduled as usual.
            if (_lateRaidDue && Run.Phase == RunPhase.Delivery && (_enemies.Count == 0 || Tick >= _fleeEndTick))
            {
                _lateRaidDue = false;
                _fleeEndTick = 0;
                SetRaid(RaidState.None, 0);
                ScheduleRaid();
            }
            if (_raidStartTick == 0 || Run.Phase != RunPhase.Delivery) return;
            var waves = Content.Waves;
            if (_earlyRaidEndTick != 0 && Tick >= _earlyRaidEndTick)
            {
                _earlyRaidEndTick = 0;
                EndRaid();
                _lateRaidDue = true;
                return;
            }
            if (Raid == RaidState.None && Tick >= _raidWarnTick) SetRaid(RaidState.Warning, _raidStartTick);
            if (Raid == RaidState.Warning && Tick >= _raidStartTick)
            {
                // The head count of the shift's start (doc 06 §6: not recalculated mid-shift).
                _raidBudget = WaveBudget(waves, _raidShift, Run.PlayerCount, Economy.Complaint);
                _raidCarry = 0;
                _raidPulse = 0;
                if (!_shiftRaidGuaranteeGiven)
                {
                    _shiftRaidGuaranteeGiven = true;
                    _raidPerkGuaranteesLeft = Math.Max(0, PresentCount) * _combat.PerkFirstRaidWaveGuaranteedPerPlayer;
                }
                PlanRaid(waves);
                SetRaid(RaidState.Active, _earlyRaidEndTick != 0 ? _earlyRaidEndTick : Run.PhaseEndTick);
            }
            if (Raid != RaidState.Active) return;
            uint interval = Math.Max(1, SimConstants.SecondsToTicks(waves.PulseIntervalSeconds));
            if (_earlyRaidEndTick != 0 && waves.Pulses > 0)
                interval = Math.Max(1, Math.Min(interval, (_earlyRaidEndTick - _raidStartTick) / (uint)(waves.Pulses + 1)));
            while (_raidPulse < waves.Pulses && Tick >= _raidStartTick + (uint)_raidPulse * interval)
            {
                if (_raidPulse == 0 && _earlyRaidEndTick == 0) SpawnBoss(waves);
                SpawnPulse(waves, _raidPulse);
                _raidPulse++;
            }
        }

        /// <summary>
        /// Design choice 141: a pulse's share of doc 05 §3.2's budget (budget / 6) never bought a
        /// Tank (150), and seldom a Giant (60), for a team of four or fewer. The shift's leads
        /// (waves.json "lead") are bought from the whole raid's budget when it starts instead,
        /// dearest first, each while what is left is at least leadBudgetRatio times its cost, and
        /// walk in one a pulse from the first (the Tank walks 2 m/s and the raid lasts 90 s). What
        /// they cost is taken from every pulse's share alike; a shift without leads rolls as it did.
        /// </summary>
        private void PlanRaid(WaveDef waves)
        {
            int pulses = waves.Pulses;
            while (_raidLeads.Count < pulses) _raidLeads.Add(new List<EnemyDef>());
            while (_raidLeads.Count > pulses) _raidLeads.RemoveAt(_raidLeads.Count - 1);
            foreach (var list in _raidLeads) list.Clear();
            _raidSpawnedOf.Clear();
            // The pulses' shares together: budget / 6 each, the finale's half again.
            double shares = (pulses - 1 + waves.FinalePulseMult) / pulses;
            double whole = _raidBudget * shares;
            int nth = 0;
            if (waves.LeadBudgetRatio > 0)
                foreach (var l in waves.LeadsFor(_raidShift))
                    for (int n = 0; n < l.Value && whole >= l.Key.Cost * waves.LeadBudgetRatio; n++)
                    {
                        _raidLeads[Math.Min(nth++, pulses - 1)].Add(l.Key);
                        _raidSpawnedOf[l.Key] = n + 1;
                        whole -= l.Key.Cost;
                    }
            _raidRollBudget = whole / shares;
        }

        /// <summary>
        /// One pulse (doc 05 §3.2): its leads (design choice 141), then weighted picks until its
        /// share of the budget is spent; what is too little for any enemy carries over to the next pulse.
        /// </summary>
        private void SpawnPulse(WaveDef waves, int pulse)
        {
            bool finale = pulse == waves.Pulses - 1;
            double budget = _raidRollBudget / waves.Pulses * (finale ? waves.FinalePulseMult : 1.0) + _raidCarry;
            var weights = waves.WeightsFor(_raidShift);
            int megaPermille = (int)Math.Round(ShiftSchedule.MegaChance(waves, Run.Shift) * TeamStat(Stat.MegaChance, 1f) * 1000);
            // Doc 05 §3.2: from shift 5 onward, pulse 6 (finale) always includes at least one Mega.
            bool forceMega = finale && ShiftSchedule.GuaranteesMegaOnFinale(waves, Run.Shift);
            int nth = 0;
            var leads = pulse < _raidLeads.Count ? _raidLeads[pulse] : null;
            int lead = 0;
            // Doc 10 §6 Sea Fog: no Balloon finds its way in while it lies.
            bool fog = LiveRuleOn(RunEventRule.SeaFog);
            _pulseSpawned.Clear();
            while (_enemies.Count < waves.MaxAlive)
            {
                EnemyDef def;
                bool led = leads != null && lead < leads.Count;
                if (led)
                {
                    def = leads![lead];
                    if (fog && def.Airborne) { lead++; continue; }
                }
                else
                {
                    _affordable.Clear();
                    int total = 0;
                    foreach (var w in weights)
                    {
                        if (w.Key.Cost > budget || (fog && w.Key.Airborne)) continue;
                        // Doc 05 §3.2 "Tank … (max 1)": no more of it than the raid's cap.
                        if (_raidSpawnedOf.TryGetValue(w.Key, out int sent) && sent >= waves.MaxFor(_raidShift, w.Key)) continue;
                        _affordable.Add(w);
                        total += w.Value;
                    }
                    if (total == 0) break;
                    int roll = _waveRng.NextInt(total);
                    def = _affordable[_affordable.Count - 1].Key;
                    foreach (var w in _affordable)
                    {
                        if (roll < w.Value) { def = w.Key; break; }
                        roll -= w.Value;
                    }
                }
                bool mega = forceMega || _waveRng.Chance(megaPermille);
                forceMega = false;
                var edge = Map.SpawnEdges[Math.Max(0, RaidRules.PulseEdge(pulse, waves.Pulses, nth++, _raidEdgeA, _raidEdgeB))];
                // Spread over the mouth, so a pulse walks in as a crowd rather than a stack.
                float inward = _waveRng.NextInt(300) / 100f, across = (_waveRng.NextInt(2001) - 1000) / 1000f * edge.HalfWidth;
                float x = edge.X + edge.InX * inward + edge.InZ * across;
                float z = edge.Z + edge.InZ * inward - edge.InX * across;
                var spawned = SpawnEnemy(def, x, z, mega);
                if (spawned == null) break;
                spawned.Edge = edge.Index;
                _pulseSpawned.Add(spawned);
                if (mega) Events.Add(new MegaSightedEvent { Enemy = spawned.Id, Kind = def.Index, Edge = (sbyte)edge.Index });
                if (led) { lead++; continue; }
                _raidSpawnedOf[def] = _raidSpawnedOf.TryGetValue(def, out int before) ? before + 1 : 1;
                budget -= def.Cost;
            }
            // Bad-luck protection (doc 01 §2.5, doc 05 §2.2): mark the N highest-cost enemies of pulse 1
            // (N = present players × perkFirstRaidWaveGuaranteedPerPlayer), carrying any unspent remainder to
            // subsequent pulses of the same raid when a pulse spawns fewer than N enemies.
            if (_raidPerkGuaranteesLeft > 0 && _pulseSpawned.Count > 0)
            {
                _pulseSpawned.Sort((a, b) =>
                {
                    int cost = b.Def.Cost.CompareTo(a.Def.Cost);
                    if (cost != 0) return cost;
                    int mega = b.Mega.CompareTo(a.Mega);
                    return mega != 0 ? mega : a.Id.Value.CompareTo(b.Id.Value);
                });
                int mark = Math.Min(_raidPerkGuaranteesLeft, _pulseSpawned.Count);
                for (int i = 0; i < mark; i++) _pulseSpawned[i].GuaranteedPerkDrop = true;
                _raidPerkGuaranteesLeft -= mark;
            }
            // A lead that found the field full comes with the next pulse.
            if (leads != null && lead < leads.Count && pulse + 1 < _raidLeads.Count)
                _raidLeads[pulse + 1].InsertRange(0, leads.GetRange(lead, leads.Count - lead));
            _raidCarry = budget;
        }

        private void SetRaid(RaidState state, uint tick)
        {
            if (Raid == state) return;
            Raid = state;
            RaidTick = tick;
            if (state == RaidState.None) _raidEdgeA = _raidEdgeB = -1;
            Events.Add(new RaidChangedEvent { Raid = state, Tick = tick, EdgeA = (sbyte)_raidEdgeA, EdgeB = (sbyte)_raidEdgeB });
        }

        /// <summary>Doc 05 §3.4: when the shift clock ends every enemy runs for the gate and is gone 5 s later.</summary>
        private void EndRaid()
        {
            _raidWarnTick = _raidStartTick = 0;
            _raidAtStart = false;
            _raidPerkGuaranteesLeft = 0;
            BossGotAway();
            _shots.Clear();
            ClearBoomerangs(emitEvents: true);
            _enemyArrows.Clear();
            _enemyBombs.Clear();
            if (_enemies.Count == 0 && Raid == RaidState.None) return;
            _fleeEndTick = Tick + _combat.FleeTicks;
            foreach (var e in _enemies)
            {
                e.State = EnemyState.Flee;
                e.Path.Clear();
                e.Waypoint = 0;
                e.StrikeTx = -1;
                var edge = EdgeOf(e);
                FindPath(e, edge.X, edge.Z);
            }
            if (Raid != RaidState.None) SetRaid(RaidState.Fleeing, _fleeEndTick);
        }

        /// <summary>
        /// Between shifts nothing of the fight is left (doc 05 §3.4: "Enemies never persist into
        /// Prep"): enemies, packages in flight and loot go, bags are returned, and whoever was down
        /// stands up.
        /// </summary>
        private void ClearCombat()
        {
            foreach (var e in _enemies) LoseCarried(e);
            _enemies.Clear();
            _boss = null;
            Run.Exit = ExitState.None;
            _shots.Clear();
            ClearBoomerangs(emitEvents: true);
            _enemyArrows.Clear();
            _enemyBombs.Clear();
            foreach (var bundle in _loot) Events.Add(new LootGoneEvent { LootId = bundle.Id });
            _loot.Clear();
            ClearFfaPickups();
            ClearPerkDrops();
            ReturnAllBags();
            _raidWarnTick = _raidStartTick = _fleeEndTick = 0;
            _raidAtStart = false;
            _raidPerkGuaranteesLeft = 0;
            _shiftRaidGuaranteeGiven = false;
            _earlyRaidEndTick = 0;
            _earlyRaidDone = false;
            _lateRaidDue = false;
            SetRaid(RaidState.None, 0);
            _raidEdgeA = _raidEdgeB = -1;
            RaidTick = 0;
            foreach (var p in _players)
            {
                if (p.Dead) Respawn(p, protect: false);
                EndProtection(p);
            }
        }

        private void ResetCombatRng()
        {
            _waveRng = new RngStream(Settings.Seed, "waves");
            _lootRng = new RngStream(Settings.Seed, "loot");
            _spawnRng = new RngStream(Settings.Seed, "spawns");
            _raidShift = 0;
            _raidPulse = 0;
            _raidBudget = 0;
            _raidCarry = 0;
            _raidRollBudget = 0;
            _nextBoomerangId = 0;
            foreach (var list in _raidLeads) list.Clear();
            _raidSpawnedOf.Clear();
        }

        // --- loot -------------------------------------------------------------------------------

        private void DropLoot(Enemy e)
        {
            int mult = e.Mega ? Math.Max(1, Content.Waves.MegaLootMult) : 1;
            int rawCoins = (e.Def.CoinsMax > 0 ? _lootRng.NextRange(e.Def.CoinsMin, e.Def.CoinsMax) : 0) * mult;
            int coins = rawCoins > 0 ? Math.Clamp((int)MathF.Round(TeamStat(Stat.LootCoins, rawCoins)), 0, ushort.MaxValue) : 0;
            var bundle = new LootBundle
            {
                X = e.X, Z = e.Z, EnemyKind = e.Def.Index, Mega = e.Mega,
                Coins = coins,
                PickupTick = Tick + LootSettleTicks,
                DespawnTick = Tick + _combat.LootDespawnTicks,
            };
            foreach (var drop in e.Def.Drops)
            {
                if (!_lootRng.Chance(drop.ChancePermille)) continue;
                bundle.Items.Add(new LootItem { Item = drop.Item.Index, Count = (byte)Math.Min(255, drop.Count * mult) });
            }
            // Doc 05 §2.1 "plus 2 Iron Ingots", on top of its kind's drops.
            if (e.Mega) AddMegaItems(bundle);
            if (bundle.Coins == 0 && bundle.Items.Count == 0) return;
            bundle.Id = _entityIds.Allocate(EntityClass.WorldItem).Value;
            _loot.Add(bundle);
            var ev = new LootDroppedEvent
            {
                LootId = bundle.Id, X = bundle.X, Z = bundle.Z, EnemyKind = bundle.EnemyKind, Mega = bundle.Mega, Coins = (ushort)bundle.Coins,
            };
            ev.Items.AddRange(bundle.Items);
            Events.Add(ev);
        }

        /// <summary>
        /// Loot goes to whoever walks up: coins into the team wallet, items into that carrier's
        /// inventory. What does not fit stays on the ground until it does, or until the despawn.
        /// </summary>
        private void StepLoot()
        {
            for (int i = _loot.Count - 1; i >= 0; i--)
            {
                var bundle = _loot[i];
                if (!bundle.IsAmmoPickup && Tick >= bundle.DespawnTick)
                {
                    _loot.RemoveAt(i);
                    Events.Add(new LootGoneEvent { LootId = bundle.Id });
                    continue;
                }
                if (Tick < bundle.PickupTick) continue;
                var p = NearestLivingPlayer(bundle.X, bundle.Z, _combat.LootPickupRange);
                if (p == null) continue;
                if (bundle.IsAmmoPickup)
                {
                    TakeAmmoPickup(i, bundle, p);
                    continue;
                }

                var taken = new LootTakenEvent { LootId = bundle.Id, Player = p.Id, Coins = (ushort)bundle.Coins };
                Economy.AddLoot(bundle.Coins);
                p.LootCoins += bundle.Coins;
                bundle.Coins = 0;
                for (int k = bundle.Items.Count - 1; k >= 0; k--)
                {
                    var item = bundle.Items[k];
                    var stack = ItemStack.OfItem(Content.Items[item.Item], item.Count);
                    // Placed whole, the stack itself is in the grid now; otherwise what merged is gone from it.
                    int left = InventoryOps.AutoPlace(Content, p.Inventory, stack, _entryIds) ? 0 : stack.Count;
                    if (left > 0 && p.HasBackpack)
                        left = InventoryOps.AutoPlace(Content, p.Backpack, stack, _entryIds) ? 0 : stack.Count;
                    int got = item.Count - left;
                    if (got <= 0) continue;
                    taken.Items.Add(new LootItem { Item = item.Item, Count = (byte)got });
                    if (left == 0) bundle.Items.RemoveAt(k);
                    else bundle.Items[k] = new LootItem { Item = item.Item, Count = (byte)left };
                }
                if (taken.Items.Count > 0)
                {
                    CommitContainer(p.Inventory.Id);
                    if (p.HasBackpack) CommitContainer(p.Backpack.Id);
                }
                taken.Gone = bundle.Items.Count == 0;
                if (taken.Gone) _loot.RemoveAt(i);
                else bundle.PickupTick = Tick + LootRetryTicks;
                if (taken.Coins > 0 || taken.Items.Count > 0) Events.Add(taken);
                else if (taken.Gone) Events.Add(new LootGoneEvent { LootId = bundle.Id });
            }
        }
    }
}
