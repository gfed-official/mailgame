using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// Story ML-52 part 1 network &amp; client flow tests: codec round-trip for WeaponFiredEvent and
    /// BoomerangEvent on protocol m5.13, end-to-end loopback combat across all four shop weapons
    /// (co-op + FFA), HUD held-weapon text/ammo tracking, and boomerang flight state sync.
    /// </summary>
    public class WeaponsFlowTests
    {
        private static NetReader Body(NetWriter w, MsgType expected)
        {
            var r = new NetReader(w.ToArray());
            Assert.Equal(expected, (MsgType)r.U8());
            return r;
        }

        [Fact]
        public void WeaponFiredAndBoomerangEvents_RoundTripOnM513Protocol()
        {
            Assert.Equal("m5.13", Protocol.Version);
            var player = new EntityId(EntityClass.Player, 2);

            var melee = new WeaponFiredEvent
            {
                Player = player,
                Item = 17,
                FromX = 12.5f,
                FromZ = 28.25f,
                Yaw = 16384,
                Loaded = 0,
                Hits = 2,
            };

            var spread = new WeaponFiredEvent
            {
                Player = player,
                Item = 19,
                FromX = 30.25f,
                FromZ = 28.0f,
                Yaw = 32768,
                Loaded = 1,
                Hits = 3,
            };
            for (int k = 0; k < 5; k++)
                spread.Rays.Add(new WeaponRay { ToX = 18f + k, ToZ = 26f + k * 0.5f, Hit = k < 3 ? SlingHit.Ground : SlingHit.None });

            var events = new List<SimEvent> { melee, spread };
            foreach (BoomerangStage stage in Enum.GetValues<BoomerangStage>())
            {
                events.Add(new BoomerangEvent
                {
                    BoomerangId = 42u + (uint)stage,
                    Owner = player,
                    Item = 20,
                    Stage = stage,
                    X = 25.5f + (int)stage,
                    Z = 28.75f,
                    Yaw = 49152,
                    Hit = stage == BoomerangStage.Hit ? SlingHit.Air : SlingHit.None,
                });
            }

            var w = new NetWriter();
            EventsMsg.Write(w, events);
            var back = EventsMsg.Read(Body(w, MsgType.Events));
            Assert.Equal(events.Count, back.Count);

            var meleeBack = Assert.IsType<WeaponFiredEvent>(back[0]);
            Assert.Equal((player, (ushort)17, 12.5f, 28.25f, (ushort)16384, (byte)0, (byte)2),
                (meleeBack.Player, meleeBack.Item, meleeBack.FromX, meleeBack.FromZ, meleeBack.Yaw, meleeBack.Loaded, meleeBack.Hits));
            Assert.Empty(meleeBack.Rays);

            var spreadBack = Assert.IsType<WeaponFiredEvent>(back[1]);
            Assert.Equal((player, (ushort)19, (byte)1, (byte)3, 5),
                (spreadBack.Player, spreadBack.Item, spreadBack.Loaded, spreadBack.Hits, spreadBack.Rays.Count));
            for (int k = 0; k < 5; k++)
                Assert.Equal((spread.Rays[k].ToX, spread.Rays[k].ToZ, spread.Rays[k].Hit),
                    (spreadBack.Rays[k].ToX, spreadBack.Rays[k].ToZ, spreadBack.Rays[k].Hit));

            for (int s = 0; s < 4; s++)
            {
                var orig = (BoomerangEvent)events[2 + s];
                var dec = Assert.IsType<BoomerangEvent>(back[2 + s]);
                Assert.Equal((orig.BoomerangId, orig.Owner, orig.Item, orig.Stage, orig.X, orig.Z, orig.Yaw, orig.Hit),
                    (dec.BoomerangId, dec.Owner, dec.Item, dec.Stage, dec.X, dec.Z, dec.Yaw, dec.Hit));
            }
        }

        [Fact]
        public void AllFourShopWeapons_ReplicateOverLoopback_UpdateHudTextAndBoomerangFlightState()
        {
            var hub = new LoopbackHub();
            var content = Shared.Content;
            var server = new ServerRuntime(content, new SimSettings { Seed = 5, Raids = false, StartingKits = false }, hub);
            var ada = new ClientRuntime(content, hub.CreateClient(), "Ada", PlaytestFlags.None, 1);
            var bob = new ClientRuntime(content, hub.CreateClient(), "Bob", PlaytestFlags.None, 1);
            var bobWeaponEvents = new List<WeaponFiredEvent>();
            var bobBoomerangEvents = new List<BoomerangEvent>();
            bob.EventReceived += ev =>
            {
                if (ev is WeaponFiredEvent wf) bobWeaponEvents.Add(wf);
                else if (ev is BoomerangEvent be) bobBoomerangEvents.Add(be);
            };

            void Run(int ticks)
            {
                for (int i = 0; i < ticks; i++) { ada.Tick(); bob.Tick(); server.Tick(); }
            }

            Run(10);
            Assert.NotEqual(0u, ada.PressGo());
            Run(10);
            Assert.NotEqual(0u, ada.PressGo());
            Assert.NotEqual(0u, bob.PressGo());
            Run(10);

            var sim = server.World;
            var aWorld = ada.World!;
            Assert.Equal(RunPhase.Delivery, aWorld.Global.Phase);
            var adaTruth = sim.GetPlayer(aWorld.LocalId)!;
            adaTruth.MaxHp = adaTruth.Hp = 100000f;
            adaTruth.Move.X = 30f;
            adaTruth.Move.Z = 28f;
            Assert.True(sim.Give(adaTruth.Inventory, ItemStack.OfItem(content.Item("stone"), 3)));
            foreach (string id in new[] { "letter_opener", "stamp_shooter", "bulk_mailer", "boomerang_parcel" })
                Assert.True(sim.Give(adaTruth.Hotbar, ItemStack.OfItem(content.Item(id), 1)));
            Run(8);

            byte Equip(string id)
            {
                var def = content.Item(id);
                int slot = aWorld.Hotbar.Entries.Single(e => e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == def.Index).X;
                ada.Input.HeldSlot = (byte)slot;
                Run(3);
                return (byte)slot;
            }

            var giant = sim.SpawnEnemy(content.Enemy("giant"), adaTruth.Move.X - 1.5f, adaTruth.Move.Z)!;
            giant.Speed = giant.BaseSpeed = 0f;
            float west = MathF.PI / 2f;
            ada.Input.YawRadians = west;

            // 1. Letter Opener
            Equip("letter_opener");
            Assert.StartsWith("[LMB] letter opener, stab", HudText.HeldWeapon(content.Item("letter_opener"), 0, false, ada.CannonAmmo), StringComparison.Ordinal);
            ada.Input.Buttons = InputButtons.Attack;
            Run(2);
            ada.Input.Buttons = InputButtons.None;
            Run(6);
            Assert.Equal(giant.Def.Hp - 10f, giant.Hp);
            Assert.Contains(bobWeaponEvents, e => e.Item == content.Item("letter_opener").Index && e.Hits == 1);

            // 2. Stamp Shooter
            var stampDef = content.Item("stamp_shooter");
            Equip("stamp_shooter");
            Assert.Equal(30, ada.WeaponShots(stampDef));
            Assert.StartsWith("[LMB] stamp shooter, 30 shots", HudText.HeldWeapon(stampDef, ada.WeaponShots(stampDef), false, ada.CannonAmmo), StringComparison.Ordinal);
            ada.Input.Buttons = InputButtons.Attack;
            Run(2);
            ada.Input.Buttons = InputButtons.None;
            Run(6);
            Assert.Equal(9, ada.WeaponLoaded(stampDef));
            Assert.Equal(29, ada.WeaponShots(stampDef));
            Assert.Contains(bobWeaponEvents, e => e.Item == stampDef.Index && e.Rays.Count == 1 && e.Hits == 1);

            // 3. Bulk Mailer
            var bulkDef = content.Item("bulk_mailer");
            Equip("bulk_mailer");
            Assert.Equal(4, ada.WeaponShots(bulkDef)); // 2 Stones left x 2 volleys
            Assert.StartsWith("[LMB] bulk mailer, 4 volleys", HudText.HeldWeapon(bulkDef, ada.WeaponShots(bulkDef), false, ada.CannonAmmo), StringComparison.Ordinal);
            ada.Input.Buttons = InputButtons.Attack;
            Run(2);
            ada.Input.Buttons = InputButtons.None;
            Run(6);
            Assert.Equal(1, ada.WeaponLoaded(bulkDef));
            Assert.Contains(bobWeaponEvents, e => e.Item == bulkDef.Index && e.Rays.Count == 5 && e.Hits >= 1);

            // 4. Boomerang Parcel
            var boomDef = content.Item("boomerang_parcel");
            Equip("boomerang_parcel");
            Assert.StartsWith("[LMB] boomerang parcel, throw", HudText.HeldWeapon(boomDef, 0, ada.LocalBoomerangOut, ada.CannonAmmo), StringComparison.Ordinal);
            giant.X = adaTruth.Move.X - 6f;
            ada.Input.Buttons = InputButtons.Attack;
            Run(2);
            ada.Input.Buttons = InputButtons.None;
            Run(4);
            Assert.True(ada.LocalBoomerangOut);
            Assert.StartsWith("[LMB] boomerang parcel: in flight", HudText.HeldWeapon(boomDef, 0, ada.LocalBoomerangOut, ada.CannonAmmo), StringComparison.Ordinal);
            Run(120);
            Assert.False(ada.LocalBoomerangOut);
            Assert.Contains(bobBoomerangEvents, e => e.Stage == BoomerangStage.Thrown);
            Assert.Contains(bobBoomerangEvents, e => e.Stage == BoomerangStage.Hit);
            Assert.Contains(bobBoomerangEvents, e => e.Stage == BoomerangStage.Return);
            Assert.Contains(bobBoomerangEvents, e => e.Stage == BoomerangStage.Gone);

            Assert.Equal(0, ada.ContainerDesyncs + ada.BadPackets + bob.ContainerDesyncs + bob.BadPackets);
        }
    }
}
