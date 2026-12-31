using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Story ML-52 part 1: four new data-driven shop weapons (Letter Opener, Stamp Shooter, Bulk Mailer,
    /// Boomerang Parcel) — co-op damage/range/arc/cooldown/ammo/spread/pierce/return/Balloon rules,
    /// FFA damage/kill-credit/protection/no-self-damage/KO-time floor, perk stat hooks &amp; 100-stack clamps,
    /// shop purchasing, ContentDb validation, determinism, and 0 B/tick steady-state allocations.
    /// </summary>
    public class WeaponsTests
    {
        private const int Tps = SimConstants.TickRate;
        private const float East = -MathF.PI / 2f;
        private const float West = MathF.PI / 2f;

        private static ContentDb Db => TestContent.Db;
        private static ItemDef Stone => Db.Item("stone");

        private static (SimWorld World, Player Host, byte Slot) ArmedCoop(string weaponId, int stones = 0, uint seed = 7)
        {
            var world = new SimWorld(Db, new SimSettings { Seed = seed, Raids = false, StartingKits = false });
            var host = world.AddPlayer("host")!;
            host.MaxHp = host.Hp = 100000f;
            world.SetPlaytest(host, PlaytestFlags.None, 1);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
            var item = Db.Item(weaponId);
            Assert.True(world.Give(host.Hotbar, ItemStack.OfItem(item, 1)));
            byte slot = (byte)host.Hotbar.Entries.Single(e => e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == item.Index).X;
            host.HeldSlot = slot;
            if (stones > 0) Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Stone, stones)));
            SimDriver.Teleport(host, 30f, 28f);
            return (world, host, slot);
        }

        private static (SimWorld World, Player Host, Player Guest) NewFfa(uint seed = 19)
        {
            var world = new SimWorld(Db, new SimSettings { Seed = seed, Raids = false, StartingKits = false });
            var host = world.AddPlayer("host")!;
            var guest = world.AddPlayer("guest")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, seed, RunMode.Ffa), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            SimDriver.StepTicks(world, (int)(world.Run.PhaseEndTick - world.Tick));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.Equal(RunMode.Ffa, world.Run.Mode);
            return (world, host, guest);
        }

        private static byte EquipWeapon(SimWorld world, Player p, string weaponId, int stones = 0)
        {
            foreach (var e in p.Hotbar.Entries.ToList()) p.Hotbar.Remove(e.EntryId);
            var item = Db.Item(weaponId);
            Assert.True(world.Give(p.Hotbar, ItemStack.OfItem(item, 1)));
            if (stones > 0) Assert.True(world.Give(p.Inventory, ItemStack.OfItem(Stone, stones)));
            byte slot = (byte)p.Hotbar.Entries.Single(e => e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == item.Index).X;
            p.HeldSlot = slot;
            return slot;
        }

        private static List<SimEvent> Hold(SimWorld world, Player p, float yaw, int ticks, InputButtons buttons = InputButtons.Attack)
        {
            var seen = new List<SimEvent>();
            ushort qyaw = PlayerInput.QuantizeYaw(yaw);
            for (int i = 0; i < ticks; i++)
            {
                world.Events.Clear();
                world.QueueInput(p.Id, new PlayerInput { Seq = p.LastQueuedSeq + 1, Yaw = qyaw, Buttons = buttons, HeldSlot = p.HeldSlot });
                world.Step();
                seen.AddRange(world.Events);
            }
            return seen;
        }

        private static float YawToward(Player p, float tx, float tz) =>
            MathF.Atan2(-(tx - p.Move.X), -(tz - p.Move.Z));

        private static void FindOpenEastLine(WorldMap map, int tilesNeeded, out float x, out float z)
        {
            const float tile = SimConstants.TileSize;
            for (int tz = 2; tz < map.Rows - 2; tz++)
            {
                int run = 0;
                for (int tx = 2; tx < map.Cols - 2; tx++)
                {
                    if (map.GetTile(tx, tz) == TileType.Street && !map.IsNavBlocked(tx, tz))
                    {
                        if (++run >= tilesNeeded)
                        {
                            int startTx = tx - tilesNeeded + 1;
                            x = (startTx + 0.5f) * tile;
                            z = (tz + 0.5f) * tile;
                            return;
                        }
                    }
                    else run = 0;
                }
            }
            throw new InvalidOperationException("No open east street line found");
        }

        // --- 1. Content & FFA KO-time invariants ------------------------------------------------

        [Fact]
        public void ContentDefinesAllFourShopWeapons_WithExpectedStatsAndShopEntries()
        {
            Assert.Equal(4, Db.Weapons.Count);

            var opener = Db.Item("letter_opener");
            Assert.NotNull(opener.Weapon);
            Assert.Equal((WeaponKind.Melee, 15f, 7f, 0.3f, 1.8f, 40f),
                (opener.Weapon!.Kind, opener.Weapon.Damage, opener.Weapon.FfaDamage, opener.Weapon.Cooldown, opener.Weapon.Range, opener.Weapon.ArcDegrees));
            Assert.Null(opener.Weapon.Ammo);
            Assert.False(opener.Weapon.HitsAirborne);

            var stamp = Db.Item("stamp_shooter");
            Assert.NotNull(stamp.Weapon);
            Assert.Equal((WeaponKind.Hitscan, 6f, 4f, 0.2f, 20f, "stone", 10),
                (stamp.Weapon!.Kind, stamp.Weapon.Damage, stamp.Weapon.FfaDamage, stamp.Weapon.Cooldown, stamp.Weapon.Range, stamp.Weapon.Ammo!.Id, stamp.Weapon.ShotsPerAmmo));
            Assert.True(stamp.Weapon.HitsAirborne);

            var bulk = Db.Item("bulk_mailer");
            Assert.NotNull(bulk.Weapon);
            Assert.Equal((WeaponKind.Spread, 6f, 4f, 1.2f, 12f, 5, 20f, "stone", 2),
                (bulk.Weapon!.Kind, bulk.Weapon.Damage, bulk.Weapon.FfaDamage, bulk.Weapon.Cooldown, bulk.Weapon.Range, bulk.Weapon.Pellets, bulk.Weapon.SpreadDegrees, bulk.Weapon.Ammo!.Id, bulk.Weapon.ShotsPerAmmo));
            Assert.True(bulk.Weapon.HitsAirborne);

            var boom = Db.Item("boomerang_parcel");
            Assert.NotNull(boom.Weapon);
            Assert.Equal((WeaponKind.Boomerang, 20f, 20f, 1.5f, 18f, 18f, true),
                (boom.Weapon!.Kind, boom.Weapon.Damage, boom.Weapon.FfaDamage, boom.Weapon.Cooldown, boom.Weapon.Range, boom.Weapon.Speed, boom.Weapon.Returns));
            Assert.True(boom.Weapon.Pierce > 0);
            Assert.Null(boom.Weapon.Ammo);
            Assert.True(boom.Weapon.HitsAirborne);

            Assert.Equal((120, 1, "letter_opener"), (Db.ShopItem("letter_opener").Price, Db.ShopItem("letter_opener").FromShift, Db.ShopItem("letter_opener").Item!.Id));
            Assert.Equal((300, 2, "stamp_shooter"), (Db.ShopItem("stamp_shooter").Price, Db.ShopItem("stamp_shooter").FromShift, Db.ShopItem("stamp_shooter").Item!.Id));
            Assert.Equal((450, 2, "bulk_mailer"), (Db.ShopItem("bulk_mailer").Price, Db.ShopItem("bulk_mailer").FromShift, Db.ShopItem("bulk_mailer").Item!.Id));
            Assert.Equal((400, 2, "boomerang_parcel"), (Db.ShopItem("boomerang_parcel").Price, Db.ShopItem("boomerang_parcel").FromShift, Db.ShopItem("boomerang_parcel").Item!.Id));
        }

        [Fact]
        public void EveryContentWeaponWithFfaDamage_HasEffectiveKoTimeAtLeastThePackageCannons()
        {
            float playerHp = Db.Balance.GetFloat("playerHp");
            float cannonDmg = Db.Balance.GetFloat("cannonDamage");
            float cannonCd = Db.Balance.GetFloat("cannonCooldownSeconds");
            float cannonKo = WeaponRules.EffectiveFfaKoSeconds(cannonDmg, cannonCd);
            Assert.Equal(4.0f, cannonKo, 4);
            Assert.Equal(WeaponRules.FfaMinKoSeconds, cannonKo, 4);

            // 1. Base values (0 perks): every data-driven weapon and Slingshot has base KO time >= 4.0 s,
            //    and the FFA damage clamp leaves base FFA damage completely untouched.
            Assert.NotEmpty(Db.Weapons);
            foreach (var item in Db.Weapons)
            {
                var w = item.Weapon!;
                float dmgPerAttack = WeaponRules.BaseFfaDamagePerAttack(w);
                float ko = WeaponRules.EffectiveFfaKoSeconds(dmgPerAttack, w.Cooldown);
                Assert.True(ko + 1e-4f >= cannonKo,
                    $"Weapon '{item.Id}' base FFA KO time {ko:0.###} s is faster than Package Cannon {cannonKo:0.###} s (dmg/attack={dmgPerAttack}, cd={w.Cooldown})");
                uint baseCdTicks = WeaponRules.CooldownTicks(w.Cooldown, 1f);
                int basePellets = w.Kind == WeaponKind.Spread ? w.Pellets : 1;
                Assert.Equal(w.FfaDamage, WeaponRules.ClampFfaPerHitDamage(w.FfaDamage, baseCdTicks, basePellets, playerHp, cannonKo), 4);
            }

            foreach (var item in Db.Items.Where(i => i.Shoots))
            {
                float ko = WeaponRules.EffectiveFfaKoSeconds(item.ShotDamage, item.ShotCooldown);
                Assert.True(ko + 1e-4f >= cannonKo,
                    $"Tool '{item.Id}' base FFA KO time {ko:0.###} s is faster than Package Cannon {cannonKo:0.###} s");
                uint baseCdTicks = WeaponRules.CooldownTicks(item.ShotCooldown, 1f);
                Assert.Equal(item.ShotDamage, WeaponRules.ClampFfaPerHitDamage(item.ShotDamage, baseCdTicks, 1, playerHp, cannonKo), 4);
            }

            // 2. Extended ML-52 part 2 invariant: with MAX STACKS (100) of EVERY perk in content (old and new,
            //    personal and team together) that touches WeaponFireRate, MeleeDamage, SpreadPellets,
            //    WeaponPierce, or AmmoEfficiency — as well as every single-perk max-stack configuration —
            //    the sim's effective KO time (discrete hits & continuous HP/DPS, including the 1-tick cooldown floor)
            //    must NEVER drop below the Package Cannon's 4.0 s KO floor.
            var combatStats = new HashSet<Stat>
            {
                Stat.WeaponFireRate, Stat.MeleeDamage, Stat.SpreadPellets, Stat.WeaponPierce, Stat.AmmoEfficiency,
            };
            var combatPerks = Db.Perks.Where(p => p.Modifiers.Any(m => combatStats.Contains(m.Stat))).ToList();
            Assert.True(combatPerks.Count >= 6, $"expected at least 6 combat/weapon perks in content, found {combatPerks.Count}");

            var allTeam = new StatSheet();
            var allPersonal = new StatSheet();
            foreach (var perk in combatPerks)
            {
                var target = perk.Team ? allTeam : allPersonal;
                for (int s = 0; s < perk.MaxStacks; s++) target.Apply(perk);
            }

            // Check both all combat perks maxed together AND each individual combat perk maxed alone.
            var configs = new List<(string Label, StatSheet Team, StatSheet Personal)>
            {
                ("ALL_COMBAT_PERKS_MAXED", allTeam, allPersonal),
            };
            foreach (var perk in combatPerks)
            {
                var t = new StatSheet();
                var p = new StatSheet();
                var target = perk.Team ? t : p;
                for (int s = 0; s < perk.MaxStacks; s++) target.Apply(perk);
                configs.Add(($"{perk.Id}x{perk.MaxStacks}", t, p));
            }

            foreach (var (label, teamSheet, personalSheet) in configs)
            {
                float fireRate = teamSheet.Resolve(Stat.WeaponFireRate, 1f, personalSheet);
                float extraPellets = teamSheet.Resolve(Stat.SpreadPellets, 0f, personalSheet);

                foreach (var item in Db.Weapons)
                {
                    var w = item.Weapon!;
                    uint cdTicks = WeaponRules.CooldownTicks(w.Cooldown, fireRate);
                    float cdSec = cdTicks * SimConstants.TickDt;
                    int pellets = w.Kind == WeaponKind.Spread ? WeaponRules.Pellets(w, extraPellets) : 1;
                    float rawPerHit = w.Kind == WeaponKind.Melee
                        ? teamSheet.Resolve(Stat.MeleeDamage, w.FfaDamage, personalSheet)
                        : w.FfaDamage;
                    float clampedPerHit = WeaponRules.ClampFfaPerHitDamage(rawPerHit, cdTicks, pellets, playerHp, cannonKo);
                    float attackDmg = clampedPerHit * pellets;

                    float discreteKo = WeaponRules.EffectiveFfaKoSeconds(attackDmg, cdSec);
                    float dps = attackDmg * (SimConstants.TickRate / (float)cdTicks);
                    float continuousKo = playerHp / dps;

                    Assert.True(discreteKo + 1e-4f >= cannonKo,
                        $"Weapon '{item.Id}' under {label}: discrete FFA KO {discreteKo:0.###} s < {cannonKo:0.###} s (cdTicks={cdTicks}, pellets={pellets}, perHit={clampedPerHit:0.###})");
                    Assert.True(continuousKo + 1e-4f >= cannonKo,
                        $"Weapon '{item.Id}' under {label}: continuous FFA KO {continuousKo:0.###} s < {cannonKo:0.###} s (dps={dps:0.###})");
                }

                foreach (var item in Db.Items.Where(i => i.Shoots))
                {
                    uint cdTicks = WeaponRules.CooldownTicks(item.ShotCooldown, fireRate);
                    float cdSec = cdTicks * SimConstants.TickDt;
                    float clampedPerHit = WeaponRules.ClampFfaPerHitDamage(item.ShotDamage, cdTicks, 1, playerHp, cannonKo);
                    float discreteKo = WeaponRules.EffectiveFfaKoSeconds(clampedPerHit, cdSec);
                    float continuousKo = playerHp / (clampedPerHit * (SimConstants.TickRate / (float)cdTicks));

                    Assert.True(discreteKo + 1e-4f >= cannonKo,
                        $"Tool '{item.Id}' under {label}: discrete FFA KO {discreteKo:0.###} s < {cannonKo:0.###} s");
                    Assert.True(continuousKo + 1e-4f >= cannonKo,
                        $"Tool '{item.Id}' under {label}: continuous FFA KO {continuousKo:0.###} s < {cannonKo:0.###} s");
                }
            }
        }

        [Fact]
        public void LetterOpener_FellsALoneTargetFasterThanTheFreeHammer()
        {
            // Bought for 120 and shorter, narrower and without the hammer's shove: it must at least kill faster.
            static uint TicksToFell(string? weaponId)
            {
                var (world, host, _) = ArmedCoop(weaponId ?? "letter_opener");
                if (weaponId == null) host.HeldSlot = 0;
                var giant = world.SpawnEnemy(Db.Enemy("giant"), 28.4f, 28f)!;
                giant.Speed = giant.BaseSpeed = 0f;
                uint start = world.Tick;
                while (giant.Hp > 0f && world.Tick - start < 900)
                {
                    host.Hp = host.MaxHp;
                    giant.X = 28.4f;
                    giant.PushX = giant.PushZ = 0f; // hold it against the hammer's shove, so every swing lands
                    Hold(world, host, West, 1);
                }
                Assert.True(giant.Hp <= 0f);
                return world.Tick - start;
            }

            uint opener = TicksToFell("letter_opener"), hammer = TicksToFell(null);
            Assert.True(opener < hammer * 0.85f, $"Letter Opener {opener} ticks, hammer {hammer} ticks");
        }

        // --- 2. Letter Opener: melee damage, MeleeDamage stat, arc, range, cooldown, Balloon ----

        [Fact]
        public void LetterOpener_DamageCooldownRangeArcMeleePerkAndNoAirborne()
        {
            var (world, host, _) = ArmedCoop("letter_opener");
            var w = Db.Item("letter_opener").Weapon!;
            uint cdTicks = WeaponRules.CooldownTicks(w.Cooldown);
            Assert.Equal(9u, cdTicks);

            // Enemy just inside range (1.8 m + radius + MeleeHitSlack) and inside 40° arc -> takes 15 damage.
            var barb = world.SpawnEnemy(Db.Enemy("barbarian"), 28.4f, 28f)!;
            barb.Speed = barb.BaseSpeed = 0f;
            var seen1 = Hold(world, host, West, 1);
            var ev1 = Assert.Single(seen1.OfType<WeaponFiredEvent>());
            Assert.Equal((host.Id, Db.Item("letter_opener").Index, (byte)1), (ev1.Player, ev1.Item, ev1.Hits));
            Assert.Empty(ev1.Rays);
            Assert.Equal(barb.Def.Hp - 15f, barb.Hp);

            // Cooldown: cannot fire during the next cdTicks - 1 ticks; fires on the exact cdTicks tick.
            var tooSoon = Hold(world, host, West, (int)cdTicks - 1);
            Assert.Empty(tooSoon.OfType<WeaponFiredEvent>());
            Assert.Equal(barb.Def.Hp - 15f, barb.Hp);

            var exactReady = Hold(world, host, West, 1);
            Assert.Single(exactReady.OfType<WeaponFiredEvent>());
            Assert.Equal(barb.Def.Hp - 30f, barb.Hp);

            // Range: enemy just outside range + body misses.
            SimDriver.StepTicks(world, (int)cdTicks);
            var far = world.SpawnEnemy(Db.Enemy("barbarian"), 30f - (w.Range + barb.Radius + SimWorld.MeleeHitSlack + 0.35f), 28f)!;
            far.Speed = far.BaseSpeed = 0f;
            barb.X = 10f; // move first enemy out of the way
            var missRange = Hold(world, host, West, 1);
            Assert.Equal((byte)0, Assert.Single(missRange.OfType<WeaponFiredEvent>()).Hits);
            Assert.Equal(far.Def.Hp, far.Hp);

            // Narrow 40° arc: target 1.7 m away at 60° off-axis misses (would be outside 20° half-arc + angular body slack).
            SimDriver.StepTicks(world, (int)cdTicks);
            float offAngle = 65f * MathF.PI / 180f;
            var side = world.SpawnEnemy(Db.Enemy("barbarian"), 30f - MathF.Cos(offAngle) * 2.1f, 28f + MathF.Sin(offAngle) * 2.1f)!;
            side.Speed = side.BaseSpeed = 0f;
            var missArc = Hold(world, host, West, 1);
            Assert.Equal((byte)0, Assert.Single(missArc.OfType<WeaponFiredEvent>()).Hits);
            Assert.Equal(side.Def.Hp, side.Hp);

            // MeleeDamage perk scales Letter Opener damage just like the hammer.
            SimDriver.StepTicks(world, (int)cdTicks);
            var muscle = Db.Perk("union_muscle");
            for (int s = 0; s < 4; s++) host.Stats.Apply(muscle); // 4 stacks = 1.5x MeleeDamage
            var perkTarget = world.SpawnEnemy(Db.Enemy("barbarian"), 28.5f, 28f)!;
            perkTarget.Speed = perkTarget.BaseSpeed = 0f;
            Hold(world, host, West, 1);
            Assert.Equal(perkTarget.Def.Hp - 22.5f, perkTarget.Hp, 2);

            // Cannot hit airborne Balloon.
            SimDriver.StepTicks(world, (int)cdTicks);
            perkTarget.X = 10f;
            var balloon = world.SpawnEnemy(Db.Enemy("balloon"), 28.8f, 28f)!;
            balloon.Speed = balloon.BaseSpeed = 0f;
            var airMiss = Hold(world, host, West, 1);
            Assert.Equal((byte)0, Assert.Single(airMiss.OfType<WeaponFiredEvent>()).Hits);
            Assert.Equal(balloon.Def.Hp, balloon.Hp);
        }

        // --- 3. Stamp Shooter: hitscan damage, 0.2 s cooldown, 20 m range, 1 Stone = 10 shots, Balloon ---

        [Fact]
        public void StampShooter_DamageCooldownRangeAmmoTenPerStoneAndHitsBalloon()
        {
            var (world, host, _) = ArmedCoop("stamp_shooter", stones: 2);
            var w = Db.Item("stamp_shooter").Weapon!;
            uint cdTicks = WeaponRules.CooldownTicks(w.Cooldown);
            Assert.Equal(6u, cdTicks);

            // Hit enemy at 18 m (inside 20 m range) for 6 damage; 1 Stone consumed -> 9 chambered left.
            var giant = world.SpawnEnemy(Db.Enemy("giant"), 12f, 28f)!;
            giant.Speed = giant.BaseSpeed = 0f;
            var seen1 = Hold(world, host, West, 1);
            var ev1 = Assert.Single(seen1.OfType<WeaponFiredEvent>());
            Assert.Equal((byte)9, ev1.Loaded);
            Assert.Equal((byte)1, ev1.Hits);
            Assert.Equal(SlingHit.Ground, Assert.Single(ev1.Rays).Hit);
            Assert.Equal(giant.Def.Hp - 6f, giant.Hp);
            Assert.Equal(1, SlingRules.Ammo(Stone, host.Hotbar, host.Inventory));

            // Cooldown: 5 ticks silent, 6th tick fires.
            Assert.Empty(Hold(world, host, West, (int)cdTicks - 1).OfType<WeaponFiredEvent>());
            var ev2 = Assert.Single(Hold(world, host, West, 1).OfType<WeaponFiredEvent>());
            Assert.Equal((byte)8, ev2.Loaded);
            Assert.Equal(giant.Def.Hp - 12f, giant.Hp);

            // Fire remaining 8 chambered shots + 1st shot of 2nd Stone (total 11 shots): 2nd Stone consumed on shot #11.
            var more = Hold(world, host, West, (int)cdTicks * 9);
            var firedMore = more.OfType<WeaponFiredEvent>().ToList();
            Assert.Equal(9, firedMore.Count);
            Assert.Equal(new byte[] { 7, 6, 5, 4, 3, 2, 1, 0, 9 }, firedMore.Select(e => e.Loaded).ToArray());
            Assert.Equal(0, SlingRules.Ammo(Stone, host.Hotbar, host.Inventory));

            // Just outside 20 m range misses.
            var (w2, h2, _) = ArmedCoop("stamp_shooter", stones: 1);
            var beyond = w2.SpawnEnemy(Db.Enemy("barbarian"), 30f - (w.Range + Db.Enemy("barbarian").Radius + 0.5f), 28f)!;
            beyond.Speed = beyond.BaseSpeed = 0f;
            var miss = Assert.Single(Hold(w2, h2, West, 1).OfType<WeaponFiredEvent>());
            Assert.Equal((byte)0, miss.Hits);
            Assert.Equal(SlingHit.None, Assert.Single(miss.Rays).Hit);
            Assert.Equal(beyond.Def.Hp, beyond.Hp);

            // Hits airborne Balloon.
            SimDriver.StepTicks(w2, (int)cdTicks);
            var balloon = w2.SpawnEnemy(Db.Enemy("balloon"), 16f, 28f)!;
            balloon.Speed = balloon.BaseSpeed = 0f;
            var air = Assert.Single(Hold(w2, h2, West, 1).OfType<WeaponFiredEvent>());
            Assert.Equal(SlingHit.Air, Assert.Single(air.Rays).Hit);
            Assert.Equal(balloon.Def.Hp - 6f, balloon.Hp);

            // No ammo -> no fire and hammer does not swing instead.
            var (w3, h3, _) = ArmedCoop("stamp_shooter", stones: 0);
            w3.SpawnEnemy(Db.Enemy("barbarian"), 28f, 28f);
            var dry = Hold(w3, h3, West, 20);
            Assert.Empty(dry.OfType<WeaponFiredEvent>());
            Assert.Empty(dry.OfType<AttackEvent>());
        }

        // --- 4. Bulk Mailer: 5 deterministic pellets, first-body-only, 1 Stone = 2 volleys, range, Balloon ---

        [Fact]
        public void BulkMailer_FiveDeterministicPellets_FirstBodyPerRay_TwoVolleysPerStone_RangeAndBalloon()
        {
            var (world, host, _) = ArmedCoop("bulk_mailer", stones: 2);
            var w = Db.Item("bulk_mailer").Weapon!;
            uint cdTicks = WeaponRules.CooldownTicks(w.Cooldown);
            Assert.Equal(36u, cdTicks);

            // Open shot with no targets: exactly 5 rays, exact deterministic angles fanned across 20° (-10, -5, 0, +5, +10).
            var openEv = Assert.Single(Hold(world, host, West, 1).OfType<WeaponFiredEvent>());
            Assert.Equal(5, openEv.Rays.Count);
            Assert.Equal((byte)1, openEv.Loaded); // 1 Stone = 2 volleys -> 1 left chambered
            Assert.Equal(1, SlingRules.Ammo(Stone, host.Hotbar, host.Inventory));
            float baseYaw = PlayerInput.YawToRadians(openEv.Yaw);
            for (int k = 0; k < 5; k++)
            {
                float expectedYaw = WeaponRules.SpreadRayAngle(baseYaw, k, 5, w.SpreadDegrees);
                float ex = openEv.FromX - MathF.Sin(expectedYaw) * w.Range;
                float ez = openEv.FromZ - MathF.Cos(expectedYaw) * w.Range;
                Assert.Equal(ex, openEv.Rays[k].ToX, 2);
                Assert.Equal(ez, openEv.Rays[k].ToZ, 2);
                Assert.Equal(SlingHit.None, openEv.Rays[k].Hit);
            }

            // Cooldown enforced; 2nd volley uses chambered shot (Loaded -> 0); 3rd volley reloads 2nd Stone (Loaded -> 1).
            Assert.Empty(Hold(world, host, West, (int)cdTicks - 1).OfType<WeaponFiredEvent>());
            var v2 = Assert.Single(Hold(world, host, West, 1).OfType<WeaponFiredEvent>());
            Assert.Equal((byte)0, v2.Loaded);
            Assert.Equal(1, SlingRules.Ammo(Stone, host.Hotbar, host.Inventory));

            SimDriver.StepTicks(world, (int)cdTicks - 1);
            var v3 = Assert.Single(Hold(world, host, West, 1).OfType<WeaponFiredEvent>());
            Assert.Equal((byte)1, v3.Loaded);
            Assert.Equal(0, SlingRules.Ammo(Stone, host.Hotbar, host.Inventory));

            // Point-blank Giant (2.0 m ahead): all 5 pellets hit -> 5 x 6 = 30 damage.
            // A second Giant directly behind it on the same line (7.0 m ahead) must NOT be hit by pellets blocked by the first!
            var (w2, h2, _) = ArmedCoop("bulk_mailer", stones: 2);
            var front = w2.SpawnEnemy(Db.Enemy("giant"), 28f, 28f)!;
            var behind = w2.SpawnEnemy(Db.Enemy("giant"), 22f, 28f)!;
            front.Speed = front.BaseSpeed = 0f;
            behind.Speed = behind.BaseSpeed = 0f;
            var hitEv = Assert.Single(Hold(w2, h2, West, 1).OfType<WeaponFiredEvent>());
            Assert.Equal(5, hitEv.Rays.Count);
            Assert.Equal((byte)5, hitEv.Hits);
            Assert.Equal(front.Def.Hp - 30f, front.Hp);
            Assert.Equal(behind.Def.Hp, behind.Hp); // each pellet hits only the first body on its ray

            // Beyond 12 m range misses.
            var (w3, h3, _) = ArmedCoop("bulk_mailer", stones: 1);
            var beyond = w3.SpawnEnemy(Db.Enemy("giant"), 30f - (w.Range + Db.Enemy("giant").Radius + 1.5f), 28f)!;
            beyond.Speed = beyond.BaseSpeed = 0f;
            var missEv = Assert.Single(Hold(w3, h3, West, 1).OfType<WeaponFiredEvent>());
            Assert.Equal((byte)0, missEv.Hits);
            Assert.Equal(beyond.Def.Hp, beyond.Hp);

            // Hits airborne Balloon.
            SimDriver.StepTicks(w3, (int)cdTicks);
            var balloon = w3.SpawnEnemy(Db.Enemy("balloon"), 26f, 28f)!;
            balloon.Speed = balloon.BaseSpeed = 0f;
            var airEv = Assert.Single(Hold(w3, h3, West, 1).OfType<WeaponFiredEvent>());
            Assert.True(airEv.Hits >= 1);
            Assert.Contains(airEv.Rays, r => r.Hit == SlingHit.Air);
            Assert.Equal(balloon.Def.Hp - 6f * airEv.Hits, balloon.Hp);

            // No ammo -> no fire.
            var (w4, h4, _) = ArmedCoop("bulk_mailer", stones: 0);
            w4.SpawnEnemy(Db.Enemy("barbarian"), 28f, 28f);
            Assert.Empty(Hold(w4, h4, West, 20).OfType<WeaponFiredEvent>());
            Assert.Empty(Hold(w4, h4, West, 1).OfType<AttackEvent>());
        }

        // --- 5. Boomerang Parcel: pierce, once-per-throw, return & catch, in-flight lock, wall bounce, Balloon ---

        [Fact]
        public void BoomerangParcel_PiercesLineOncePerThrow_BlocksReThrowInFlight_ReturnsAndCatches_AndHitsBalloon()
        {
            var (world, host, _) = ArmedCoop("boomerang_parcel");
            var w = Db.Item("boomerang_parcel").Weapon!;
            uint cdTicks = WeaponRules.CooldownTicks(w.Cooldown);
            Assert.Equal(45u, cdTicks);

            // Two Giants in a line (6 m and 12 m west) + an airborne Balloon (15 m west) + one beyond 18 m (21 m west).
            var g1 = world.SpawnEnemy(Db.Enemy("giant"), 24f, 28f)!;
            var g2 = world.SpawnEnemy(Db.Enemy("giant"), 18f, 28f)!;
            var balloon = world.SpawnEnemy(Db.Enemy("balloon"), 15f, 28f)!;
            var beyond = world.SpawnEnemy(Db.Enemy("giant"), 9f, 28f)!;
            g1.Speed = g1.BaseSpeed = g2.Speed = g2.BaseSpeed = balloon.Speed = balloon.BaseSpeed = beyond.Speed = beyond.BaseSpeed = 0f;

            var thrownEvs = Hold(world, host, West, 1);
            var thrown = Assert.Single(thrownEvs.OfType<BoomerangEvent>(), e => e.Stage == BoomerangStage.Thrown);
            Assert.Single(world.Boomerangs);
            Assert.True(world.HasActiveBoomerang(host.Id));

            // Attempt to re-throw while in flight (even after cooldown would have expired if still out): must be blocked.
            var allEvs = new List<SimEvent>(thrownEvs);
            bool sawReturn = false;
            bool sawGone = false;
            int extraThrows = 0;
            for (int t = 0; t < 5 * Tps; t++)
            {
                // Move thrower slightly south while returning to prove boomerang tracks thrower's live position!
                if (sawReturn && t % 10 == 0 && !sawGone) SimDriver.Teleport(host, host.Move.X, 30f);
                world.Events.Clear();
                if (!sawGone)
                    world.QueueInput(host.Id, new PlayerInput { Seq = host.LastQueuedSeq + 1, Yaw = PlayerInput.QuantizeYaw(West), Buttons = InputButtons.Attack, HeldSlot = host.HeldSlot });
                world.Step();
                allEvs.AddRange(world.Events);
                foreach (var be in world.Events.OfType<BoomerangEvent>())
                {
                    if (be.Stage == BoomerangStage.Thrown) extraThrows++;
                    if (be.Stage == BoomerangStage.Return) sawReturn = true;
                    if (be.Stage == BoomerangStage.Gone) sawGone = true;
                }
                if (sawGone) break;
            }

            Assert.Equal(0, extraThrows); // cannot re-throw while in flight
            Assert.True(sawReturn, "boomerang never started returning");
            Assert.True(sawGone, "boomerang was never caught");
            Assert.Empty(world.Boomerangs);
            Assert.False(world.HasActiveBoomerang(host.Id));

            // Pierced g1, g2, and airborne balloon exactly ONCE each (not twice on return); missed beyond 18 m.
            Assert.Equal(g1.Def.Hp - 20f, g1.Hp);
            Assert.Equal(g2.Def.Hp - 20f, g2.Hp);
            Assert.Equal(balloon.Def.Hp - 20f, balloon.Hp);
            Assert.Equal(beyond.Def.Hp, beyond.Hp);
            Assert.Contains(allEvs.OfType<BoomerangEvent>(), e => e.Stage == BoomerangStage.Hit && e.Hit == SlingHit.Air);

            // Once caught and past cooldown, can throw again!
            SimDriver.StepTicks(world, (int)cdTicks);
            var secondThrow = Hold(world, host, West, 1);
            Assert.Single(secondThrow.OfType<BoomerangEvent>(), e => e.Stage == BoomerangStage.Thrown);
            Assert.Single(world.Boomerangs);
        }

        [Fact]
        public void BoomerangParcel_StopsOutwardLegOnConstructWallWithoutDamagingIt_AndReturns()
        {
            var (world, host, _) = ArmedCoop("boomerang_parcel");
            var wallDef = Db.Building("wall_wood");
            int wallTx = (int)MathF.Floor(24f / SimConstants.TileSize);
            int wallTz = (int)MathF.Floor(28f / SimConstants.TileSize);
            var wall = world.Constructs.Add(wallDef, wallTx, wallTz, 0, wallDef.Hp, 0);
            Assert.NotNull(wall);
            float wallHpBefore = wall!.Hp;

            // Enemy behind the wall should not be reached because wall stops the outward leg.
            var behindWall = world.SpawnEnemy(Db.Enemy("barbarian"), 18f, 28f)!;
            behindWall.Speed = behindWall.BaseSpeed = 0f;

            var evs = new List<SimEvent>();
            evs.AddRange(Hold(world, host, West, 1));
            for (int t = 0; t < 4 * Tps && world.Boomerangs.Count > 0; t++)
            {
                world.Events.Clear();
                world.Step();
                evs.AddRange(world.Events);
            }

            Assert.Empty(world.Boomerangs);
            var ret = Assert.Single(evs.OfType<BoomerangEvent>(), e => e.Stage == BoomerangStage.Return);
            Assert.True(ret.X > 24f, $"expected boomerang to reverse before wall tile x=24, reversed at x={ret.X:0.00}");
            Assert.Single(evs.OfType<BoomerangEvent>(), e => e.Stage == BoomerangStage.Gone);
            Assert.Equal(wallHpBefore, wall.Hp); // never deals construct damage
            Assert.Equal(behindWall.Def.Hp, behindWall.Hp);
        }

        // --- 6. FFA combat: damage, kill credit, no self-damage, protection ---------------------

        [Fact]
        public void FfaCombat_AllFourWeaponsDamageRivalWithFfaDamage_CreditKills_RespectProtection_AndNeverSelfDamage()
        {
            var (world, host, guest) = NewFfa(seed: 29);
            FindOpenEastLine(world.Map, 12, out float sx, out float sz);
            SimDriver.Teleport(world.Map, host, sx, sz);

            // 1. Letter Opener: 7 FFA damage.
            EquipWeapon(world, host, "letter_opener");
            SimDriver.Teleport(world.Map, guest, sx + 1.5f, sz);
            Hold(world, host, East, 1);
            Assert.Equal(100f - 7f, guest.Hp);
            Assert.Equal(host.Id, guest.LastAttacker);
            Assert.Equal(host.MaxHp, host.Hp);

            // 2. Stamp Shooter: 4 FFA damage.
            guest.Hp = 100f;
            EquipWeapon(world, host, "stamp_shooter", stones: 2);
            SimDriver.Teleport(world.Map, guest, sx + 6f, sz);
            Hold(world, host, East, 1);
            Assert.Equal(100f - 4f, guest.Hp);
            Assert.Equal(host.MaxHp, host.Hp);

            // 3. Bulk Mailer: 4 FFA damage per pellet (at 2 m all 5 hit = 20 damage).
            guest.Hp = 100f;
            EquipWeapon(world, host, "bulk_mailer", stones: 2);
            SimDriver.Teleport(world.Map, guest, sx + 2f, sz);
            var bulkEv = Assert.Single(Hold(world, host, East, 1).OfType<WeaponFiredEvent>());
            Assert.Equal((byte)5, bulkEv.Hits);
            Assert.Equal(100f - 20f, guest.Hp);
            Assert.Equal(host.MaxHp, host.Hp);

            // 4. Boomerang Parcel: 20 FFA damage (once per throw) AND credits FFA kill when lethal!
            guest.Hp = 20f;
            EquipWeapon(world, host, "boomerang_parcel");
            SimDriver.Teleport(world.Map, guest, sx + 6f, sz);
            // Give host active protection first to prove dealing damage ends attacker's protection.
            host.ProtectedUntilTick = world.Tick + 60;
            Assert.True(world.Protected(host));

            var boomEvs = new List<SimEvent>(Hold(world, host, East, 1));
            for (int t = 0; t < 4 * Tps && world.Boomerangs.Count > 0; t++)
            {
                world.Events.Clear();
                world.Step();
                boomEvs.AddRange(world.Events);
            }
            Assert.True(guest.Dead);
            Assert.Equal(0f, guest.Hp);
            var died = Assert.Single(boomEvs.OfType<PlayerDiedEvent>());
            Assert.Equal((guest.Id, host.Id), (died.Player, died.KillerPlayer));
            Assert.Equal(1, host.FfaKills);
            Assert.False(world.Protected(host)); // dealing damage ended attacker's protection
            Assert.Equal(host.MaxHp, host.Hp); // no self-damage on return catch

            // 5. Protected target after respawn is untouched by all four weapons.
            SimDriver.StepTicks(world, (int)SimConstants.SecondsToTicks(Db.Balance.GetDouble("ffaRespawnSeconds")));
            Assert.False(guest.Dead);
            Assert.True(world.Protected(guest));
            SimDriver.Teleport(world.Map, host, sx, sz);
            SimDriver.Teleport(world.Map, guest, sx + 1.5f, sz);

            foreach (string id in new[] { "letter_opener", "stamp_shooter", "bulk_mailer", "boomerang_parcel" })
            {
                // Keep spawn protection active throughout the entire boomerang out-and-back flight (~2 s).
                guest.ProtectedUntilTick = world.Tick + 90;
                EquipWeapon(world, host, id, stones: 2);
                Hold(world, host, East, 1);
                for (int t = 0; t < 3 * Tps && world.Boomerangs.Count > 0; t++) world.Step();
                Assert.True(world.Protected(guest));
                Assert.Equal(guest.MaxHp, guest.Hp);
                Assert.Equal(host.MaxHp, host.Hp);
            }
        }

        // --- 7. Perk hooks & 100-stack clamps ---------------------------------------------------

        [Fact]
        public void WeaponPerkStats_ArePersonal_MatchBaseWithNoPerks_ClampAt100Stacks_AndAffectSim()
        {
            var weaponStats = new[] { Stat.WeaponFireRate, Stat.AmmoEfficiency, Stat.WeaponPierce, Stat.SpreadPellets };
            foreach (var stat in weaponStats)
            {
                Assert.False(Stats.IsTeam(stat), $"{stat} must be a personal stat so personal perks can modify it");
            }

            // Base values unchanged with an empty StatSheet.
            var empty = new StatSheet();
            Assert.Equal(1f, empty.Resolve(Stat.WeaponFireRate, 1f));
            Assert.Equal(1f, empty.Resolve(Stat.AmmoEfficiency, 1f));
            Assert.Equal(0f, empty.Resolve(Stat.WeaponPierce, 0f));
            Assert.Equal(0f, empty.Resolve(Stat.SpreadPellets, 0f));
            Assert.Equal(6u, WeaponRules.CooldownTicks(0.2f, empty.Resolve(Stat.WeaponFireRate, 1f)));
            Assert.Equal(10, WeaponRules.ShotsPerAmmo(10, empty.Resolve(Stat.AmmoEfficiency, 1f)));
            Assert.Equal(5, WeaponRules.Pellets(Db.Item("bulk_mailer").Weapon!, empty.Resolve(Stat.SpreadPellets, 0f)));
            Assert.Equal(1, WeaponRules.MaxTargets(Db.Item("stamp_shooter").Weapon!, empty.Resolve(Stat.WeaponPierce, 0f)));

            // 100 stacks of hypothetical personal perk modifiers stay strictly bounded and monotonic.
            var hundred = new StatSheet();
            var mods = new[]
            {
                new StatModifier(Stat.WeaponFireRate, ModifierOp.Mul, 1.05f),
                new StatModifier(Stat.AmmoEfficiency, ModifierOp.Mul, 1.05f),
                new StatModifier(Stat.WeaponPierce, ModifierOp.Add, 0.1f),
                new StatModifier(Stat.SpreadPellets, ModifierOp.Add, 0.1f),
            };
            float prevRate = 1f, prevAmmo = 1f;
            for (int stack = 1; stack <= 100; stack++)
            {
                hundred.Apply(mods);
                float rate = hundred.Resolve(Stat.WeaponFireRate, 1f);
                float ammo = hundred.Resolve(Stat.AmmoEfficiency, 1f);
                Assert.True(rate > prevRate && rate < 4.0f, $"WeaponFireRate at {stack} stacks: {rate}");
                Assert.True(ammo > prevAmmo && ammo < 4.0f, $"AmmoEfficiency at {stack} stacks: {ammo}");
                prevRate = rate;
                prevAmmo = ammo;
                if (stack == 10)
                {
                    Assert.Equal(1.5f, rate, 4);
                    Assert.Equal(1.5f, ammo, 4);
                    Assert.Equal(1, StatCurves.FloorInt(hundred.Resolve(Stat.WeaponPierce, 0f)));
                    Assert.Equal(1, StatCurves.FloorInt(hundred.Resolve(Stat.SpreadPellets, 0f)));
                }
            }
            Assert.Equal(5, StatCurves.FloorInt(hundred.Resolve(Stat.WeaponPierce, 0f)));
            Assert.Equal(5, StatCurves.FloorInt(hundred.Resolve(Stat.SpreadPellets, 0f)));

            // Even extreme fire rate never reduces cooldown below 1 tick.
            Assert.Equal(1u, WeaponRules.CooldownTicks(0.01f, 100f));

            // Verify live SimWorld applies SpreadPellets, WeaponPierce, AmmoEfficiency, and WeaponFireRate.
            var (world, host, _) = ArmedCoop("bulk_mailer", stones: 1);
            host.Stats.Apply(new[]
            {
                new StatModifier(Stat.SpreadPellets, ModifierOp.Add, 2f),
                new StatModifier(Stat.WeaponPierce, ModifierOp.Add, 1f),
                new StatModifier(Stat.AmmoEfficiency, ModifierOp.Mul, 1.5f),
                new StatModifier(Stat.WeaponFireRate, ModifierOp.Mul, 1.5f),
            });
            var front = world.SpawnEnemy(Db.Enemy("giant"), 28f, 28f)!;
            var back = world.SpawnEnemy(Db.Enemy("giant"), 25f, 28f)!;
            front.Speed = front.BaseSpeed = back.Speed = back.BaseSpeed = 0f;

            var ev = Assert.Single(Hold(world, host, West, 1).OfType<WeaponFiredEvent>());
            Assert.Equal(7, ev.Rays.Count); // 5 base + 2 SpreadPellets
            Assert.Equal((byte)2, ev.Loaded); // 2 base * 1.5 AmmoEfficiency = 3 loaded, minus 1 fired = 2 left
            Assert.True(front.Hp < front.Def.Hp && back.Hp < back.Def.Hp, "WeaponPierce +1 should hit both front and back enemies");
            Assert.Equal(world.Tick + WeaponRules.CooldownTicks(1.2f, 1.5f), host.WeaponReadyTicks[Db.Item("bulk_mailer").Weapon!.WeaponIndex]);
        }

        // --- 8. Shop purchase flow --------------------------------------------------------------

        [Fact]
        public void AllFourShopWeapons_ArePurchasableAndGrantItemIntoHotbar()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 11, Raids = false, StartingKits = false });
            var host = world.AddPlayer("host")!;
            world.SetPlaytest(host, PlaytestFlags.None, startShift: 2, startWallet: 5000);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            Assert.Equal(2, world.Run.Shift);
            SimDriver.Teleport(host, world.Map.PostOffice.ShopX, world.Map.PostOffice.ShopZ);

            // Shift 2 has all 4 new weapons available; buying each grants it into the hotbar.
            int walletBefore = world.Economy.Wallet;
            int totalCost = 0;
            foreach (string id in new[] { "letter_opener", "stamp_shooter", "bulk_mailer", "boomerang_parcel" })
            {
                var shop = Db.ShopItem(id);
                var res = SimDriver.Request(world, host, SimRequest.Buy(0, shop.Index), keepEvents: true);
                Assert.Equal(OpResult.Ok, res);
                totalCost += shop.Price;
                Assert.Contains(host.Hotbar.Entries, e => e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == shop.Item!.Index);
            }
            Assert.Equal(walletBefore - totalCost, world.Economy.Wallet);

            // On shift 1 only Letter Opener is unlocked; the shift-2 weapons return ShopLocked.
            var w1 = new SimWorld(Db, new SimSettings { Seed = 11, Raids = false, StartingKits = false });
            var h1 = w1.AddPlayer("host")!;
            w1.SetPlaytest(h1, PlaytestFlags.None, startShift: 1, startWallet: 5000);
            Assert.Equal(OpResult.Ok, SimDriver.Request(w1, h1, SimRequest.StartRun(0)));
            SimDriver.Teleport(h1, w1.Map.PostOffice.ShopX, w1.Map.PostOffice.ShopZ);
            Assert.Equal(OpResult.Ok, SimDriver.Request(w1, h1, SimRequest.Buy(0, Db.ShopItem("letter_opener").Index)));
            Assert.Equal(OpResult.ShopLocked, SimDriver.Request(w1, h1, SimRequest.Buy(0, Db.ShopItem("stamp_shooter").Index)));
            Assert.Equal(OpResult.ShopLocked, SimDriver.Request(w1, h1, SimRequest.Buy(0, Db.ShopItem("bulk_mailer").Index)));
            Assert.Equal(OpResult.ShopLocked, SimDriver.Request(w1, h1, SimRequest.Buy(0, Db.ShopItem("boomerang_parcel").Index)));
        }

        // --- 9. Content validation --------------------------------------------------------------

        [Fact]
        public void InvalidWeaponToolDefs_AreRejectedByContentValidator()
        {
            string root = DirectoryContentSource.FindContentRoot(AppContext.BaseDirectory)!;
            var real = new DirectoryContentSource(root);
            string tools = real.ReadText("items/tools.json")!;
            int end = tools.LastIndexOf(']');
            string bad = tools.Substring(0, end)
                + ", { \"id\": \"bad_kind\", \"name\": \"Bad\", \"category\": \"tool\", \"grid\": [1, 1], \"maxStack\": 1, \"weightClass\": \"light\", \"sellPrice\": 1, \"tool\": { \"swingTime\": 0.5, \"weapon\": { \"kind\": \"laser\", \"damage\": 5, \"cooldown\": 0.5, \"range\": 10 } } }"
                + ", { \"id\": \"bad_ammo\", \"name\": \"Bad\", \"category\": \"tool\", \"grid\": [1, 1], \"maxStack\": 1, \"weightClass\": \"light\", \"sellPrice\": 1, \"tool\": { \"swingTime\": 0.5, \"weapon\": { \"kind\": \"hitscan\", \"damage\": 5, \"cooldown\": 0.5, \"range\": 10, \"ammo\": \"missing_item\", \"shotsPerAmmo\": 5 } } }"
                + ", { \"id\": \"bad_spread\", \"name\": \"Bad\", \"category\": \"tool\", \"grid\": [1, 1], \"maxStack\": 1, \"weightClass\": \"light\", \"sellPrice\": 1, \"tool\": { \"swingTime\": 0.5, \"weapon\": { \"kind\": \"spread\", \"damage\": 5, \"cooldown\": 0.5, \"range\": 10, \"pellets\": 1, \"spreadDegrees\": 0 } } }"
                + ", { \"id\": \"bad_boom\", \"name\": \"Bad\", \"category\": \"tool\", \"grid\": [1, 1], \"maxStack\": 1, \"weightClass\": \"light\", \"sellPrice\": 1, \"tool\": { \"swingTime\": 0.5, \"weapon\": { \"kind\": \"boomerang\", \"damage\": 5, \"cooldown\": 0.5, \"range\": 10, \"returns\": false, \"speed\": 0 } } }"
                + "]";
            var src = new OverrideToolsSource(real, bad);
            ContentDb.TryLoad(src, out var errors);

            Assert.Contains(errors, e => e.Contains("'bad_kind'") && e.Contains("tool.weapon.kind"));
            Assert.Contains(errors, e => e.Contains("'bad_ammo'") && e.Contains("missing_item"));
            Assert.Contains(errors, e => e.Contains("'bad_spread'") && e.Contains("pellets"));
            Assert.Contains(errors, e => e.Contains("'bad_boom'") && e.Contains("returns"));
        }

        private sealed class OverrideToolsSource : IContentSource
        {
            private readonly IContentSource _inner;
            private readonly string _tools;
            public OverrideToolsSource(IContentSource inner, string tools) { _inner = inner; _tools = tools; }
            public string? ReadText(string relativePath) => relativePath == "items/tools.json" ? _tools : _inner.ReadText(relativePath);
            public IReadOnlyList<string> ListJson(string relativeDir) => _inner.ListJson(relativeDir);
        }

        // --- 10. Determinism & 0 B/tick steady-state allocations --------------------------------

        [Fact]
        public void AllFourWeapons_AreDeterministicAcrossRuns()
        {
            uint RunOnce()
            {
                var (world, host, _) = ArmedCoop("letter_opener", stones: 4, seed: 77);
                var g1 = world.SpawnEnemy(Db.Enemy("giant"), 28.5f, 28f)!;
                var g2 = world.SpawnEnemy(Db.Enemy("giant"), 23f, 28f)!;
                g1.Speed = g1.BaseSpeed = g2.Speed = g2.BaseSpeed = 0f;

                var h = Fnv32.Create();
                void Record(IEnumerable<SimEvent> evs)
                {
                    foreach (var ev in evs)
                    {
                        if (ev is WeaponFiredEvent wf)
                        {
                            h.Add((int)wf.Item);
                            h.Add((int)wf.Hits);
                            h.Add((int)wf.Loaded);
                            h.Add(wf.Rays.Count);
                            foreach (var r in wf.Rays)
                            {
                                h.Add((int)MathF.Round(r.ToX * 100f));
                                h.Add((int)MathF.Round(r.ToZ * 100f));
                                h.Add((int)r.Hit);
                            }
                        }
                        else if (ev is BoomerangEvent be)
                        {
                            h.Add((int)be.BoomerangId);
                            h.Add((int)be.Stage);
                            h.Add((int)MathF.Round(be.X * 100f));
                            h.Add((int)MathF.Round(be.Z * 100f));
                        }
                    }
                }

                Record(Hold(world, host, West, 1));
                EquipWeapon(world, host, "stamp_shooter");
                Record(Hold(world, host, West, 1));
                EquipWeapon(world, host, "bulk_mailer");
                Record(Hold(world, host, West, 1));
                EquipWeapon(world, host, "boomerang_parcel");
                Record(Hold(world, host, West, 1));
                for (int t = 0; t < 4 * Tps && world.Boomerangs.Count > 0; t++)
                {
                    world.Events.Clear();
                    world.Step();
                    Record(world.Events);
                }
                h.Add((int)MathF.Round(g1.Hp * 10f));
                h.Add((int)MathF.Round(g2.Hp * 10f));
                return h.Value;
            }

            uint a = RunOnce();
            uint b = RunOnce();
            Assert.Equal(a, b);
        }

        [Fact]
        public void BoomerangInFlightTick_AllocatesZeroBytesPerTick()
        {
            var (world, host, _) = ArmedCoop("boomerang_parcel", seed: 55);
            // Warm up pool & JIT with one complete throw + catch.
            Hold(world, host, West, 1);
            for (int t = 0; t < 4 * Tps && world.Boomerangs.Count > 0; t++)
            {
                world.Events.Clear();
                world.Step();
            }
            SimDriver.StepTicks(world, 60);

            // Second throw reuses pooled Boomerang; measure pure flight ticks (between launch and turn-around).
            Hold(world, host, West, 1);
            Assert.Single(world.Boomerangs);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int t = 0; t < 20; t++)
            {
                world.Events.Clear();
                world.Step();
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0L, allocated);
        }
    }
}
