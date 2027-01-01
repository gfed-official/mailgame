using System;
using System.Collections.Generic;
using System.IO;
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
    /// Story ML-50 part 1 — Perk choice mode simulation tests:
    /// toggle-off golden parity, Lobby toggle authority &amp; run-start copy, rarity-only choice drops,
    /// eligible chooser list reusing <see cref="SimWorld.CanTake"/> and pool rules, valid confirm,
    /// all rejection paths, cancel behavior, nothing-eligible refusal, same-tick &amp; cross-tick
    /// two-player races, death/leave/despawn handling, and 0 B/tick steady-state allocation.
    /// </summary>
    public class PerkChoiceTests
    {
        private const int Tps = 30;
        private uint _nextReq = 1;

        private static ContentDb Db => TestContent.Db;

        private OpResult Submit(SimWorld world, Player p, SimRequest req)
        {
            req.RequestId = _nextReq++;
            world.Submit(p.Id, req);
            world.Step();
            return world.Events.OfType<RequestResultEvent>().Last(e => e.RequestId == req.RequestId).Result;
        }

        private static SimWorld NewChoiceDeliveryWorld(
            uint seed = 42,
            bool perkChoice = true,
            bool raids = false,
            ContentDb? content = null,
            int hostRank = 1,
            IReadOnlyList<string>? forcedPerks = null,
            int playerCount = 1)
        {
            var world = new SimWorld(content ?? Db, new SimSettings
            {
                Seed = seed,
                Raids = raids,
                PerkChoice = perkChoice,
                ForcedPerks = forcedPerks,
            });
            var host = world.AddPlayer("Ada")!;
            if (hostRank != 1) world.SetRank(host, hostRank);
            for (int i = 1; i < playerCount; i++)
                world.AddPlayer(i == 1 ? "Bob" : $"P{i + 1}");

            world.Submit(host.Id, SimRequest.StartRun(1));
            world.Step();
            uint reqId = 2;
            foreach (var p in world.Players)
                world.Submit(p.Id, SimRequest.SetReady(reqId++, true));
            world.Step();
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            return world;
        }

        private static MemoryContentSource SourceWithCustomPerks(string perksJson)
        {
            string root = DirectoryContentSource.FindContentRoot(AppContext.BaseDirectory)!;
            var source = new MemoryContentSource();
            foreach (string file in Directory.GetFiles(root, "*.json", SearchOption.AllDirectories))
                source.Files[Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/')] = File.ReadAllText(file);
            foreach (string key in source.Files.Keys.Where(k => k.StartsWith("perks/", StringComparison.Ordinal)).ToList())
                source.Files.Remove(key);
            source.Files["perks/perks.json"] = perksJson;
            return source;
        }

        private static (uint Digest, uint Tick, int Drops, int Picks, int Refuses, int MailEv, int TeamPerks, int HostPerks) RunSeededParityScenario(bool? explicitPerkChoice)
        {
            var today = new DateTime(2026, 11, 27, 9, 30, 0, DateTimeKind.Utc);
            var settings = new SimSettings
            {
                Seed = 1,
                Raids = true,
                RunEvents = true,
                StartingKits = true,
                UtcNow = () => today,
            };
            if (explicitPerkChoice.HasValue) settings.PerkChoice = explicitPerkChoice.Value;
            var world = new SimWorld(Db, settings);
            var host = world.AddPlayer("Ada")!;
            var guest = world.AddPlayer("Bob")!;
            world.SetRank(host, 20);
            world.SetRank(guest, 20);
            host.Playtest |= PlaytestFlags.NoQuota;
            uint req = 1;
            void Req(Player p, SimRequest r) { r.RequestId = req++; world.Submit(p.Id, r); world.Step(); }
            int smallChoice = SimWorld.WorldChoices.ToList().IndexOf(WorldGenerator.SmallIsland);
            Req(host, SimRequest.SetWorld(0, smallChoice, 11, RunMode.Normal));
            Req(host, SimRequest.StartRun(0));

            var h = Fnv32.Create();
            h.Add((uint)world.Map.MapHash);
            h.Add((uint)(world.Map.MapHash >> 32));
            int dropCount = 0, pickCount = 0, refuseCount = 0, mailEvents = 0;

            for (int tick = 0; tick < Tps * 60 * 30; tick++)
            {
                if (world.Run.Phase == RunPhase.Results || world.Run.Shift > 3) break;
                if (world.Run.Phase == RunPhase.Prep)
                {
                    if (!host.Ready) world.Submit(host.Id, SimRequest.SetReady(req++, true));
                    if (!guest.Ready) world.Submit(guest.Id, SimRequest.SetReady(req++, true));
                }
                world.Events.Clear();
                world.Step();
                while (world.Enemies.Count > 0)
                    world.DamageEnemy(world.Enemies[0], 99999f, host);
                if (world.PerkDrops.Count > 0 && world.Tick >= world.PerkDrops[0].PickupTick)
                {
                    var d = world.PerkDrops[0];
                    host.Move.X = d.X;
                    host.Move.Z = d.Z;
                    host.Move.Y = world.Map.HeightAt(d.X, d.Z);
                }
                foreach (var ev in world.Events)
                {
                    switch (ev)
                    {
                        case PerkDroppedEvent e:
                            dropCount++;
                            h.Add($"D:{world.Tick}:{e.DropId}:{e.Perk}:{e.EnemyKind}:{e.Mega}:{e.DespawnTick}");
                            break;
                        case PerkPickedEvent e:
                            pickCount++;
                            h.Add($"P:{world.Tick}:{e.Player.Value}:{e.Perk}:{e.DropId}");
                            break;
                        case PerkPickupRefusedEvent e:
                            refuseCount++;
                            h.Add($"R:{world.Tick}:{e.Audience.Value}:{e.DropId}:{e.Perk}:{(byte)e.Reason}");
                            break;
                        case PerkDropGoneEvent e:
                            h.Add($"G:{world.Tick}:{e.DropId}");
                            break;
                        case MailSpawnedEvent e:
                            mailEvents++;
                            h.Add($"M:{world.Tick}:{e.FirstMailId}:{e.Count}:{e.Backlog}");
                            break;
                        case PhaseChangedEvent e:
                            h.Add($"PH:{world.Tick}:{e.Shift}:{(byte)e.Phase}:{e.Quota}");
                            break;
                    }
                }
            }
            h.Add(world.Tick);
            h.Add(world.TeamPerks.Count);
            foreach (var tp in world.TeamPerks) h.Add(tp.Id);
            h.Add(host.Perks.Count);
            foreach (var pp in host.Perks) h.Add(pp.Id);
            h.Add(BitConverter.SingleToInt32Bits(host.SpeedMult));
            return (h.Value, world.Tick, dropCount, pickCount, refuseCount, mailEvents, world.TeamPerks.Count, host.Perks.Count);
        }

        [Fact]
        public void ToggleOffParity_SeededRunMatchesPreChangeGoldenDigestAndEvents()
        {
            // Golden updated for V-02 organic Small Island relief (seed 11 MapHash & layout) and the rarer perk drops of 2026-12-31.
            var defaultOff = RunSeededParityScenario(explicitPerkChoice: null);
            var explicitOff = RunSeededParityScenario(explicitPerkChoice: false);

            Assert.Equal(defaultOff, explicitOff);
            Assert.Equal(0x071f0b0eu, defaultOff.Digest);
            Assert.Equal(25205u, defaultOff.Tick);
            Assert.Equal(4, defaultOff.Drops);
            Assert.Equal(4, defaultOff.Picks);
            Assert.Equal(0, defaultOff.Refuses);
            Assert.Equal(52, defaultOff.MailEv);
            Assert.Equal(2, defaultOff.TeamPerks);
            Assert.Equal(2, defaultOff.HostPerks);
        }

        [Fact]
        public void LobbyToggle_DefaultsOff_HostOnlyInLobby_CopiedAtRunStart_AndPreservedAcrossRuns()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false });
            var host = world.AddPlayer("Ada")!;
            var guest = world.AddPlayer("Bob")!;

            // Off by default everywhere.
            Assert.False(world.Settings.PerkChoice);
            Assert.False(world.Run.PerkChoice);
            Assert.False(world.GetGlobalState().PerkChoice);

            // Guest cannot toggle; invalid count rejected.
            Assert.Equal(OpResult.NotHost, Submit(world, guest, SimRequest.SetPerkChoice(0, true)));
            Assert.False(world.Run.PerkChoice);
            Assert.Equal(OpResult.BadRequest, Submit(world, host, new SimRequest { Kind = RequestKind.SetPerkChoice, Count = 2 }));
            Assert.False(world.Run.PerkChoice);

            // Host toggles ON in Lobby.
            Assert.Equal(OpResult.Ok, Submit(world, host, SimRequest.SetPerkChoice(0, true)));
            Assert.True(world.Settings.PerkChoice);
            Assert.True(world.Run.PerkChoice);
            Assert.True(world.GetGlobalState().PerkChoice);

            // Start run -> copied into active run; toggling mid-run is rejected.
            Assert.Equal(OpResult.Ok, Submit(world, host, SimRequest.StartRun(0)));
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            Assert.True(world.Run.PerkChoice);
            Assert.Equal(OpResult.WrongPhase, Submit(world, host, SimRequest.SetPerkChoice(0, false)));
            Assert.True(world.Run.PerkChoice);

            // Move to Delivery -> still locked on.
            Assert.Equal(OpResult.Ok, Submit(world, host, SimRequest.SetReady(0, true)));
            Assert.Equal(OpResult.Ok, Submit(world, guest, SimRequest.SetReady(0, true)));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.Equal(OpResult.WrongPhase, Submit(world, host, SimRequest.SetPerkChoice(0, false)));
            Assert.True(world.Run.PerkChoice);

            // Returning to Lobby preserves the Lobby setting, and host can toggle it OFF again.
            Assert.Equal(OpResult.Ok, Submit(world, host, SimRequest.RestartRun(0)));
            Assert.Equal(RunPhase.Lobby, world.Run.Phase);
            Assert.True(world.Run.PerkChoice);
            Assert.Equal(OpResult.Ok, Submit(world, host, SimRequest.SetPerkChoice(0, false)));
            Assert.False(world.Settings.PerkChoice);
            Assert.False(world.Run.PerkChoice);
            Assert.False(world.GetGlobalState().PerkChoice);
        }

        [Fact]
        public void ChoiceDrop_HidesConcretePerk_UsesRarityOnly_AndDropsNothingWhenPoolExhausted()
        {
            var world = NewChoiceDeliveryWorld(seed: 19, perkChoice: true, forcedPerks: new[] { "postal_sprint" });
            var host = world.Players[0];
            SimDriver.Teleport(host, 6f, 28f);
            world.Events.Clear();

            var giant = world.SpawnEnemy(Db.Enemy("giant"), 26f, 28f)!;
            giant.GuaranteedPerkDrop = true;
            world.DamageEnemy(giant, 99999f, host);

            var drop = Assert.Single(world.PerkDrops);
            Assert.True(drop.IsChoice);
            Assert.Null(drop.Perk);
            Assert.Equal(PerkRarity.Rare, drop.Rarity);

            var droppedEv = Assert.Single(world.Events.OfType<PerkDroppedEvent>());
            Assert.Equal(drop.Id, droppedEv.DropId);
            Assert.Equal(PerkDroppedEvent.NoPerk, droppedEv.Perk);
            Assert.True(droppedEv.IsChoice);
            Assert.Equal(PerkRarity.Rare, droppedEv.Rarity);

            // Custom content with only one perk: once taken, killing a guaranteed-drop enemy drops nothing.
            var onePerkDb = ContentDb.Load(SourceWithCustomPerks(
                "[ { \"id\": \"only_one\", \"name\": \"Only One\", \"description\": \"-\", \"category\": \"carrier\", \"scope\": \"personal\", \"rarity\": \"rare\", \"modifiers\": [{ \"stat\": \"PlayerSpeed\", \"op\": \"mul\", \"value\": 1.05 }], \"maxStacks\": 1 } ]"));
            var w2 = NewChoiceDeliveryWorld(seed: 21, perkChoice: true, content: onePerkDb);
            var p2 = w2.Players[0];
            SimDriver.Teleport(p2, 6f, 28f);
            Assert.Equal(OpResult.Ok, w2.GrantPerk(p2, onePerkDb.Perk("only_one")));

            var e2 = w2.SpawnEnemy(onePerkDb.Enemy("giant"), 26f, 28f)!;
            e2.GuaranteedPerkDrop = true;
            w2.DamageEnemy(e2, 99999f, p2);
            Assert.Empty(w2.PerkDrops);
        }

        [Fact]
        public void ChooserEligibleList_ExactRarityOnly_RespectsCapMaxStacksExclusionsRankPoolUniqueTeamAndPrerequisites()
        {
            // 1. Default content: rank pool, unique team perks, maxStacks, personal 5-cap, blueprints, vehicles.
            var world = NewChoiceDeliveryWorld(seed: 31, perkChoice: true, hostRank: 1);
            var host = world.Players[0];
            var list = new List<PerkDef>();

            // Rank 1 Rare: postal_sprint (personal), priority_post (team), second_district (team), piercing_postage (personal), militia_drill (team).
            // postmasters_eye (rank 5 + bp_sorting), insured / hazard_pay (rank 8) must NOT appear.
            world.FillEligibleChoicePerks(host, PerkRarity.Rare, list);
            Assert.All(list, p => Assert.Equal(PerkRarity.Rare, p.Rarity));
            Assert.Equal(new[] { "postal_sprint", "priority_post", "second_district", "piercing_postage", "militia_drill" }, list.Select(p => p.Id));

            // Rank 1 Uncommon without a bike: bike_courier (requires vehicleAny: bike) must NOT appear,
            // nor rank 5+ team perks (express_lane, presort, express_fleet); hot_barrels waits for its blueprint.
            world.FillEligibleChoicePerks(host, PerkRarity.Uncommon, list);
            Assert.All(list, p => Assert.Equal(PerkRarity.Uncommon, p.Rarity));
            Assert.DoesNotContain(list, p => p.Id == "bike_courier");
            Assert.DoesNotContain(list, p => p.Id == "express_lane");
            Assert.DoesNotContain(list, p => p.Id == "express_fleet");
            Assert.Contains(list, p => p.Id == "bunny_hop");
            Assert.Contains(list, p => p.Id == "union_rep");
            Assert.Contains(list, p => p.Id == "scatter_shot");
            Assert.Contains(list, p => p.Id == "field_mechanic");

            // Take unique team perk priority_post -> removed from Rare list.
            Assert.Equal(OpResult.Ok, world.GrantPerk(host, Db.Perk("priority_post")));
            world.FillEligibleChoicePerks(host, PerkRarity.Rare, list);
            Assert.Equal(new[] { "postal_sprint", "second_district", "piercing_postage", "militia_drill" }, list.Select(p => p.Id));

            // Max stacks of long_legs (100) -> removed from Common list while big_pockets remains.
            for (int i = 0; i < 100; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(host, Db.Perk("long_legs")));
            world.FillEligibleChoicePerks(host, PerkRarity.Common, list);
            Assert.All(list, p => Assert.Equal(PerkRarity.Common, p.Rarity));
            Assert.DoesNotContain(list, p => p.Id == "long_legs");
            Assert.Contains(list, p => p.Id == "big_pockets");

            // Hit 5-distinct-personal-perk cap (+big_pockets, quick_hands, strong_back, bunny_hop = 5 distinct).
            // Unowned personal perks vanish; owned unmaxed personal perks and eligible team perks STAY!
            foreach (string id in new[] { "big_pockets", "quick_hands", "strong_back", "bunny_hop" })
                Assert.Equal(OpResult.Ok, world.GrantPerk(host, Db.Perk(id)));
            Assert.True(world.AtPersonalCap(host));
            world.FillEligibleChoicePerks(host, PerkRarity.Common, list);
            // long_legs is maxed (100/100); big_pockets, quick_hands, strong_back are owned & below max; team perks stay.
            Assert.DoesNotContain(list, p => p.Id == "long_legs");
            Assert.Contains(list, p => p.Id == "big_pockets");
            Assert.Contains(list, p => p.Id == "stamp_collector");

            // Unowned Rare personal perk (postal_sprint) is blocked by the 5-distinct cap, while stackable team perks second_district and militia_drill stay.
            world.FillEligibleChoicePerks(host, PerkRarity.Rare, list);
            Assert.Equal(new[] { "second_district", "militia_drill" }, list.Select(p => p.Id));

            // Rank 8 host unlocks rank 5 & 8 perks (insured, greased_inserters, early_warning, etc.),
            // while bp_sorting perks still wait for the Sorting Blueprint.
            var highRank = NewChoiceDeliveryWorld(seed: 33, perkChoice: true, hostRank: 8);
            var hHost = highRank.Players[0];
            highRank.FillEligibleChoicePerks(hHost, PerkRarity.Rare, list);
            Assert.Contains(list, p => p.Id == "insured");
            Assert.DoesNotContain(list, p => p.Id == "postmasters_eye");

            // 2. Mutual exclusions (personal-vs-personal and team-vs-another-player's personal) + builtAny.
            var customDb = ContentDb.Load(SourceWithCustomPerks("["
                + "{ \"id\": \"base_a\", \"name\": \"Base A\", \"description\": \"-\", \"category\": \"carrier\", \"scope\": \"personal\", \"rarity\": \"rare\", \"modifiers\": [{ \"stat\": \"PlayerSpeed\", \"op\": \"mul\", \"value\": 1.05 }], \"maxStacks\": 1 },"
                + "{ \"id\": \"excl_personal\", \"name\": \"Excl P\", \"description\": \"-\", \"category\": \"carrier\", \"scope\": \"personal\", \"rarity\": \"rare\", \"excludes\": [\"base_a\"], \"modifiers\": [{ \"stat\": \"PlayerSpeed\", \"op\": \"mul\", \"value\": 1.05 }], \"maxStacks\": 1 },"
                + "{ \"id\": \"excl_team\", \"name\": \"Excl T\", \"description\": \"-\", \"category\": \"postal\", \"scope\": \"team\", \"rarity\": \"rare\", \"excludes\": [\"base_a\"], \"modifiers\": [{ \"stat\": \"Quota\", \"op\": \"mul\", \"value\": 0.95 }], \"maxStacks\": 1 },"
                + "{ \"id\": \"need_wall\", \"name\": \"Need Wall\", \"description\": \"-\", \"category\": \"defense\", \"scope\": \"team\", \"rarity\": \"rare\", \"prerequisites\": { \"builtAny\": [\"wall_wood\"] }, \"modifiers\": [{ \"stat\": \"ConstructHp\", \"op\": \"mul\", \"value\": 1.1 }], \"maxStacks\": 1 },"
                + "{ \"id\": \"shift2_only\", \"name\": \"Shift 2\", \"description\": \"-\", \"category\": \"postal\", \"scope\": \"team\", \"rarity\": \"rare\", \"prerequisites\": { \"shiftMin\": 2 }, \"modifiers\": [{ \"stat\": \"Quota\", \"op\": \"mul\", \"value\": 0.95 }], \"maxStacks\": 1 },"
                + "{ \"id\": \"common_decoy\", \"name\": \"Common Decoy\", \"description\": \"-\", \"category\": \"carrier\", \"scope\": \"personal\", \"rarity\": \"common\", \"modifiers\": [{ \"stat\": \"PlayerSpeed\", \"op\": \"mul\", \"value\": 1.05 }], \"maxStacks\": 1 }"
                + "]"));
            var cw = NewChoiceDeliveryWorld(seed: 35, perkChoice: true, content: customDb, playerCount: 2);
            var ada = cw.Players[0];
            var bob = cw.Players[1];
            Assert.Equal(OpResult.Ok, cw.GrantPerk(ada, customDb.Perk("base_a")));

            // Ada holds base_a: neither excl_personal nor excl_team is eligible for Ada; need_wall & shift2_only unmet; common_decoy wrong rarity.
            cw.FillEligibleChoicePerks(ada, PerkRarity.Rare, list);
            Assert.Empty(list);

            // Bob does NOT hold base_a: Bob CAN take base_a and excl_personal, but NOT excl_team (conflicts with Ada's base_a!).
            cw.FillEligibleChoicePerks(bob, PerkRarity.Rare, list);
            Assert.Equal(new[] { "base_a", "excl_personal" }, list.Select(p => p.Id));

            // Building a wooden wall unlocks need_wall in the live walk-over offer too!
            cw.PutUp(customDb.Building("wall_wood"), 12, 12);
            SimDriver.Teleport(ada, 26f, 28f);
            SimDriver.Teleport(bob, 6f, 28f);
            var drop = cw.SpawnPerkChoiceDrop(PerkRarity.Rare, 26f, 28f);
            cw.Events.Clear();
            for (int i = 0; i < 20; i++) cw.Step();
            var offer = Assert.Single(cw.Events.OfType<PerkChoiceOfferEvent>());
            Assert.Equal(ada.Id, offer.Audience);
            Assert.Equal(drop.Id, offer.DropId);
            Assert.Equal(PerkRarity.Rare, offer.Rarity);
            Assert.Equal(new[] { customDb.Perk("need_wall").Index }, offer.Perks);
        }

        [Fact]
        public void ValidConfirm_ConsumesDrop_GrantsViaExistingPath_AndAppliesStats()
        {
            var world = NewChoiceDeliveryWorld(seed: 41, perkChoice: true, playerCount: 2);
            var ada = world.Players[0];
            var bob = world.Players[1];
            SimDriver.Teleport(ada, 26f, 28f);
            SimDriver.Teleport(bob, 6f, 28f);

            var drop = world.SpawnPerkChoiceDrop(PerkRarity.Rare, 26f, 28f);
            world.Events.Clear();
            for (int i = 0; i < 20; i++) world.Step();

            // Only Ada (in pickup range) gets the targeted offer.
            var offer = Assert.Single(world.Events.OfType<PerkChoiceOfferEvent>());
            Assert.Equal(ada.Id, offer.Audience);
            Assert.Equal(drop.Id, offer.DropId);

            // Confirm Rare personal perk postal_sprint -> drop consumed, PerkPickedEvent with DropId emitted.
            var sprint = Db.Perk("postal_sprint");
            world.Events.Clear();
            Assert.Equal(OpResult.Ok, Submit(world, ada, SimRequest.ChoosePerk(0, drop.Id, sprint.Index)));
            Assert.Empty(world.PerkDrops);
            Assert.Contains(sprint, ada.Perks);
            var picked = Assert.Single(world.Events.OfType<PerkPickedEvent>());
            Assert.Equal((ada.Id, sprint.Index, drop.Id), (picked.Player, picked.Perk, picked.DropId));

            // Confirm Common personal perk long_legs -> speed multiplier increases.
            float speedBefore = ada.SpeedMult;
            var drop2 = world.SpawnPerkChoiceDrop(PerkRarity.Common, 26f, 28f);
            for (int i = 0; i < 20; i++) world.Step();
            Assert.Equal(OpResult.Ok, Submit(world, ada, SimRequest.ChoosePerk(0, drop2.Id, Db.Perk("long_legs").Index)));
            Assert.True(ada.SpeedMult > speedBefore);

            // Confirm Rare team perk priority_post -> added to TeamPerks and rule flag active.
            var drop3 = world.SpawnPerkChoiceDrop(PerkRarity.Rare, 26f, 28f);
            for (int i = 0; i < 20; i++) world.Step();
            Assert.Equal(OpResult.Ok, Submit(world, ada, SimRequest.ChoosePerk(0, drop3.Id, Db.Perk("priority_post").Index)));
            Assert.True(world.TeamHas(RuleFlag.PriorityPost));
            Assert.Contains(Db.Perk("priority_post"), world.TeamPerks);
        }

        [Fact]
        public void ConfirmRejections_AllInvalidCasesRejected_DropStaysAndRefusalEmitted()
        {
            var world = NewChoiceDeliveryWorld(seed: 51, perkChoice: true, hostRank: 1, playerCount: 2);
            var ada = world.Players[0];
            var bob = world.Players[1];
            SimDriver.Teleport(ada, 26f, 28f);
            SimDriver.Teleport(bob, 6f, 28f);

            var rareDrop = world.SpawnPerkChoiceDrop(PerkRarity.Rare, 26f, 28f);

            // 1. Unsettled drop -> TooFast, drop stays.
            Assert.Equal(OpResult.TooFast, Submit(world, ada, SimRequest.ChoosePerk(0, rareDrop.Id, Db.Perk("postal_sprint").Index)));
            Assert.Single(world.PerkDrops);

            for (int i = 0; i < 20; i++) world.Step();

            // 2. Wrong rarity (asking for Common long_legs on a Rare drop) -> NotAllowed, drop stays.
            world.Events.Clear();
            Assert.Equal(OpResult.NotAllowed, Submit(world, ada, SimRequest.ChoosePerk(0, rareDrop.Id, Db.Perk("long_legs").Index)));
            Assert.Single(world.PerkDrops);
            Assert.Contains(world.Events.OfType<PerkPickupRefusedEvent>(), e => e.Audience == ada.Id && e.DropId == rareDrop.Id && e.Reason == OpResult.NotAllowed);

            // 3. Invalid perk index -> BadRequest, drop stays.
            Assert.Equal(OpResult.BadRequest, Submit(world, ada, SimRequest.ChoosePerk(0, rareDrop.Id, 250)));
            Assert.Single(world.PerkDrops);

            // 4. Rank too low (insured is Rare rank 8, host is rank 1) -> RankTooLow, drop stays.
            Assert.Equal(OpResult.RankTooLow, Submit(world, ada, SimRequest.ChoosePerk(0, rareDrop.Id, Db.Perk("insured").Index)));
            Assert.Single(world.PerkDrops);

            // 5. Missing blueprint on high-rank host (postmasters_eye requires bp_sorting).
            var wRank = NewChoiceDeliveryWorld(seed: 52, perkChoice: true, hostRank: 8);
            var pRank = wRank.Players[0];
            SimDriver.Teleport(pRank, 26f, 28f);
            var bpDrop = wRank.SpawnPerkChoiceDrop(PerkRarity.Rare, 26f, 28f);
            for (int i = 0; i < 20; i++) wRank.Step();
            Assert.Equal(OpResult.NeedsBlueprint, Submit(wRank, pRank, SimRequest.ChoosePerk(0, bpDrop.Id, Db.Perk("postmasters_eye").Index)));
            Assert.Single(wRank.PerkDrops);

            // 6. Drop gone (unknown drop id) -> UnknownEntry.
            Assert.Equal(OpResult.UnknownEntry, Submit(world, ada, SimRequest.ChoosePerk(0, 999999u, Db.Perk("postal_sprint").Index)));

            // 7. Out of pickup range (Bob is 20 m away; also test just past lootPickupRange = 2.5 m).
            Assert.Equal(OpResult.OutOfRange, Submit(world, bob, SimRequest.ChoosePerk(0, rareDrop.Id, Db.Perk("postal_sprint").Index)));
            SimDriver.Teleport(bob, 26f + 2.65f, 28f);
            Assert.Equal(OpResult.OutOfRange, Submit(world, bob, SimRequest.ChoosePerk(0, rareDrop.Id, Db.Perk("postal_sprint").Index)));
            Assert.Single(world.PerkDrops);

            // 8. Ineligible: team perk already taken -> PerkTaken.
            Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk("priority_post")));
            Assert.Equal(OpResult.PerkTaken, Submit(world, ada, SimRequest.ChoosePerk(0, rareDrop.Id, Db.Perk("priority_post").Index)));
            Assert.Single(world.PerkDrops);

            // 9. Ineligible: max stacks (100) & 5-distinct personal cap -> PerkMaxed / PerkCapped.
            for (int i = 0; i < 100; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk("long_legs")));
            var commonDrop = world.SpawnPerkChoiceDrop(PerkRarity.Common, 26f, 28f);
            for (int i = 0; i < 20; i++) world.Step();
            Assert.Equal(OpResult.PerkMaxed, Submit(world, ada, SimRequest.ChoosePerk(0, commonDrop.Id, Db.Perk("long_legs").Index)));
            foreach (string id in new[] { "big_pockets", "quick_hands", "strong_back", "bunny_hop" })
                Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk(id)));
            Assert.Equal(OpResult.PerkCapped, Submit(world, ada, SimRequest.ChoosePerk(0, rareDrop.Id, Db.Perk("postal_sprint").Index)));
            Assert.Equal(2, world.PerkDrops.Count);

            // 10. Not a choice drop (normal concrete drop) -> NotAllowed.
            SimDriver.Teleport(bob, 14f, 28f);
            var normalDrop = world.SpawnPerkDrop(Db.Perk("postal_sprint"), 14f, 28f);
            // Send ChoosePerk before normal walk-over claims it (Wait until settled? Even settled, a capped player standing on it won't claim it).
            SimDriver.Teleport(ada, 14f, 28f);
            SimDriver.Teleport(bob, 6f, 28f);
            for (int i = 0; i < 20; i++) world.Step();
            Assert.Contains(world.PerkDrops, d => d.Id == normalDrop.Id);
            Assert.Equal(OpResult.NotAllowed, Submit(world, ada, SimRequest.ChoosePerk(0, normalDrop.Id, Db.Perk("postal_sprint").Index)));

            // 11. Dead player -> Dead; Away player -> NotAllowed.
            SimDriver.Teleport(bob, 26f, 28f);
            world.DamagePlayer(bob, 99999f);
            Assert.True(bob.Dead);
            Assert.Equal(OpResult.Dead, Submit(world, bob, SimRequest.ChoosePerk(0, rareDrop.Id, Db.Perk("postal_sprint").Index)));

            Assert.True(world.Disconnect(ada.Id));
            Assert.Equal(OpResult.NotAllowed, Submit(world, ada, SimRequest.ChoosePerk(0, rareDrop.Id, Db.Perk("second_district").Index)));

            // 12. Wrong phase (Lobby) -> WrongPhase.
            var lobbyWorld = new SimWorld(Db, new SimSettings { Seed = 55, PerkChoice = true });
            var lobbyHost = lobbyWorld.AddPlayer("Ada")!;
            Assert.Equal(OpResult.WrongPhase, Submit(lobbyWorld, lobbyHost, SimRequest.ChoosePerk(0, 1u, Db.Perk("postal_sprint").Index)));
        }

        [Fact]
        public void Cancel_LeavesDropOnGround_DoesNotSpamOffer_AndReoffersOnWalkOutAndBack()
        {
            var world = NewChoiceDeliveryWorld(seed: 61, perkChoice: true);
            var ada = world.Players[0];
            SimDriver.Teleport(ada, 26f, 28f);
            var drop = world.SpawnPerkChoiceDrop(PerkRarity.Uncommon, 26f, 28f);

            // Settle -> exactly one offer emitted.
            world.Events.Clear();
            for (int i = 0; i < 20; i++) world.Step();
            Assert.Single(world.Events.OfType<PerkChoiceOfferEvent>());
            Assert.Single(world.PerkDrops);

            // Player cancels locally and stays inside pickup range -> drop stays, zero repeat offers.
            world.Events.Clear();
            for (int i = 0; i < 60; i++) world.Step();
            Assert.Empty(world.Events.OfType<PerkChoiceOfferEvent>());
            Assert.Single(world.PerkDrops);

            // Player walks outside pickup range (4 m away) and back -> fresh offer emitted!
            SimDriver.Teleport(ada, 30f, 28f);
            world.Step();
            SimDriver.Teleport(ada, 26f, 28f);
            world.Events.Clear();
            world.Step();
            var reoffer = Assert.Single(world.Events.OfType<PerkChoiceOfferEvent>());
            Assert.Equal((ada.Id, drop.Id, PerkRarity.Uncommon), (reoffer.Audience, reoffer.DropId, reoffer.Rarity));
        }

        [Fact]
        public void NothingEligibleOfRarity_EmitsRefusal_NoOffer_AndLeavesDropForTeammate()
        {
            var world = NewChoiceDeliveryWorld(seed: 71, perkChoice: true, hostRank: 1, playerCount: 2);
            var ada = world.Players[0];
            var bob = world.Players[1];

            // Cap Ada (5 distinct personal perks), take rule team perk priority_post, and max second_district and militia_drill (100/100) -> Ada has 0 eligible Rare perks!
            foreach (string id in new[] { "long_legs", "big_pockets", "quick_hands", "strong_back", "bunny_hop" })
                Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk(id)));
            Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk("priority_post")));
            foreach (string id in new[] { "second_district", "militia_drill" })
                for (int i = 0; i < 100; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk(id)));

            SimDriver.Teleport(ada, 26f, 28f);
            SimDriver.Teleport(bob, 6f, 28f);
            var drop = world.SpawnPerkChoiceDrop(PerkRarity.Rare, 26f, 28f);

            world.Events.Clear();
            for (int i = 0; i < 20; i++) world.Step();

            Assert.Empty(world.Events.OfType<PerkChoiceOfferEvent>());
            var refused = Assert.Single(world.Events.OfType<PerkPickupRefusedEvent>());
            Assert.Equal((ada.Id, drop.Id, PerkDroppedEvent.NoPerk, OpResult.PerkCapped), (refused.Audience, refused.DropId, refused.Perk, refused.Reason));
            Assert.Single(world.PerkDrops);

            // Uncapped Bob walks onto the same drop -> gets an offer for postal_sprint & piercing_postage and can claim postal_sprint!
            SimDriver.Teleport(bob, 26f, 28f);
            world.Events.Clear();
            world.Step();
            var bobOffer = Assert.Single(world.Events.OfType<PerkChoiceOfferEvent>());
            Assert.Equal(bob.Id, bobOffer.Audience);
            Assert.Equal(new[] { Db.Perk("postal_sprint").Index, Db.Perk("piercing_postage").Index }, bobOffer.Perks);
            Assert.Equal(OpResult.Ok, Submit(world, bob, SimRequest.ChoosePerk(0, drop.Id, Db.Perk("postal_sprint").Index)));
            Assert.Empty(world.PerkDrops);
            Assert.Contains(Db.Perk("postal_sprint"), bob.Perks);
        }

        [Fact]
        public void TwoPlayerRace_SameTick_FirstArrivalWins_SecondRejectedDropGone()
        {
            var world = NewChoiceDeliveryWorld(seed: 81, perkChoice: true, playerCount: 2);
            var ada = world.Players[0];
            var bob = world.Players[1];
            SimDriver.Teleport(ada, 26f, 28f);
            SimDriver.Teleport(bob, 26f, 28f);

            var drop = world.SpawnPerkChoiceDrop(PerkRarity.Rare, 26f, 28f);
            world.Events.Clear();
            for (int i = 0; i < 20; i++) world.Step();

            // Both players received their own targeted offer.
            var offers = world.Events.OfType<PerkChoiceOfferEvent>().ToList();
            Assert.Equal(2, offers.Count);
            Assert.Contains(offers, o => o.Audience == ada.Id && o.DropId == drop.Id);
            Assert.Contains(offers, o => o.Audience == bob.Id && o.DropId == drop.Id);

            // Both confirm in the EXACT SAME tick: Bob arrived first -> Bob wins, Ada rejected with UnknownEntry.
            world.Events.Clear();
            uint bobReq = _nextReq++;
            uint adaReq = _nextReq++;
            world.Submit(bob.Id, SimRequest.ChoosePerk(bobReq, drop.Id, Db.Perk("postal_sprint").Index));
            world.Submit(ada.Id, SimRequest.ChoosePerk(adaReq, drop.Id, Db.Perk("priority_post").Index));
            world.Step();

            var results = world.Events.OfType<RequestResultEvent>().ToDictionary(e => e.RequestId, e => e.Result);
            Assert.Equal(OpResult.Ok, results[bobReq]);
            Assert.Equal(OpResult.UnknownEntry, results[adaReq]);
            Assert.Empty(world.PerkDrops);
            Assert.Contains(Db.Perk("postal_sprint"), bob.Perks);
            Assert.DoesNotContain(Db.Perk("priority_post"), world.TeamPerks);
            Assert.Contains(world.Events.OfType<PerkPickupRefusedEvent>(), e => e.Audience == ada.Id && e.DropId == drop.Id && e.Reason == OpResult.UnknownEntry);
        }

        [Fact]
        public void TwoPlayerRace_DifferentTicks_FirstWins_SecondLateConfirmRejected()
        {
            var world = NewChoiceDeliveryWorld(seed: 82, perkChoice: true, playerCount: 2);
            var ada = world.Players[0];
            var bob = world.Players[1];
            SimDriver.Teleport(ada, 26f, 28f);
            SimDriver.Teleport(bob, 26f, 28f);

            var drop = world.SpawnPerkChoiceDrop(PerkRarity.Rare, 26f, 28f);
            for (int i = 0; i < 20; i++) world.Step();

            // Tick T: Ada confirms and wins.
            Assert.Equal(OpResult.Ok, Submit(world, ada, SimRequest.ChoosePerk(0, drop.Id, Db.Perk("second_district").Index)));
            Assert.Empty(world.PerkDrops);
            Assert.Contains(Db.Perk("second_district"), world.TeamPerks);

            // Tick T+1: Bob sends late confirm -> rejected (drop gone).
            world.Events.Clear();
            Assert.Equal(OpResult.UnknownEntry, Submit(world, bob, SimRequest.ChoosePerk(0, drop.Id, Db.Perk("postal_sprint").Index)));
            Assert.DoesNotContain(Db.Perk("postal_sprint"), bob.Perks);
            Assert.Contains(world.Events.OfType<PerkPickupRefusedEvent>(), e => e.Audience == bob.Id && e.DropId == drop.Id && e.Reason == OpResult.UnknownEntry);
        }

        [Fact]
        public void DeathLeaveAndDespawn_WithChooserOpen_RejectsLateConfirm_AndResetsSeatRangeMask()
        {
            var world = NewChoiceDeliveryWorld(seed: 91, perkChoice: true, playerCount: 2);
            var ada = world.Players[0];
            var bob = world.Players[1];
            world.SetPlaytest(bob, PlaytestFlags.NoTimer, 0);
            SimDriver.Teleport(ada, 26f, 28f);
            SimDriver.Teleport(bob, 26f, 28f);
            var drop = world.SpawnPerkChoiceDrop(PerkRarity.Common, 26f, 28f);
            for (int i = 0; i < 20; i++) world.Step();

            // 1. Bob dies with chooser open -> late confirm rejected (Dead); drop remains.
            world.DamagePlayer(bob, 99999f);
            Assert.Equal(OpResult.Dead, Submit(world, bob, SimRequest.ChoosePerk(0, drop.Id, Db.Perk("long_legs").Index)));
            Assert.Single(world.PerkDrops);

            // 2. Ada leaves permanently while standing on the drop -> seat 0 is reused by a new joiner,
            //    who must immediately receive an offer when standing on the drop (no stale InRangeMask bit!).
            world.RemovePlayer(ada.Id);
            var cara = world.AddPlayer("Cara")!;
            Assert.Equal(0, cara.Slot);
            SimDriver.Teleport(cara, 26f, 28f);
            world.Events.Clear();
            world.Step();
            var caraOffer = Assert.Single(world.Events.OfType<PerkChoiceOfferEvent>());
            Assert.Equal((cara.Id, drop.Id), (caraOffer.Audience, caraOffer.DropId));

            // 3. Drop despawns while Cara's chooser is open -> PerkDropGoneEvent emitted and late confirm rejected.
            world.Events.Clear();
            while (world.Tick <= drop.DespawnTick) world.Step();
            Assert.Contains(world.Events.OfType<PerkDropGoneEvent>(), e => e.DropId == drop.Id);
            Assert.Empty(world.PerkDrops);
            Assert.Equal(OpResult.UnknownEntry, Submit(world, cara, SimRequest.ChoosePerk(0, drop.Id, Db.Perk("long_legs").Index)));
        }

        [Collection(ZeroAllocationCollection.Name)]
        public class ZeroAllocation
        {
            [Fact]
            public void StepPerkDrops_ChoiceDropSteadyState_AllocatesZeroBytesPerTick()
            {
                var world = NewChoiceDeliveryWorld(seed: 99, perkChoice: true, raids: false, playerCount: 2);
                var ada = world.Players[0];
                var bob = world.Players[1];
                SimDriver.Teleport(ada, 26f, 28f);
                SimDriver.Teleport(bob, 6f, 28f);

                // One player standing inside pickup range of a choice drop, another player far away.
                world.SpawnPerkChoiceDrop(PerkRarity.Rare, 26f, 28f);
                // Stop mail spawning during measurement so we measure the step + choice drop scan cleanly.
                world.Spawner.EndShift();
                for (int i = 0; i < 30; i++)
                {
                    world.Step();
                    world.Events.Clear();
                }

                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 60; i++)
                {
                    world.Step();
                    world.Events.Clear();
                }
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.Equal(0L, allocated);
            }
        }
    }
}
