using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Players;
using Xunit;
using Xunit.Abstractions;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// The wire format pinned byte for byte (part B of the bug fix pass and code cut): every event and
    /// message is filled field by field with made-up values, written, and the bytes' hash compared with
    /// what the codec of c8a7691 wrote; and what is read back writes the same bytes again. A codec may be
    /// rewritten freely as long as this holds; a deliberate change of the wire changes the hashes here
    /// and the protocol's schema text together.
    /// </summary>
    public class WireGoldenTests
    {
        private readonly ITestOutputHelper _out;
        public WireGoldenTests(ITestOutputHelper output) => _out = output;

        private sealed class Filler
        {
            private int _n = 1;

            public object? Value(Type t, int depth)
            {
                int n = _n++;
                if (t == typeof(byte)) return (byte)(n * 7 % 200 + 1);
                if (t == typeof(sbyte)) return (sbyte)(n % 50 - 25);
                if (t == typeof(ushort)) return (ushort)(n * 131 % 60000 + 1);
                if (t == typeof(short)) return (short)(n * 37 % 3000 - 1500);
                if (t == typeof(uint)) return (uint)(n * 2654435761u % 4000000000u + 1);
                if (t == typeof(int)) return n * 7919 % 100000 - 50000;
                if (t == typeof(ulong)) return (ulong)n * 0x9E3779B97F4A7C15UL;
                if (t == typeof(long)) return (long)n * 1234567;
                if (t == typeof(float)) return n * 1.25f - 3.5f;
                if (t == typeof(double)) return n * 0.5;
                if (t == typeof(bool)) return n % 2 == 0;
                if (t == typeof(string)) return "s" + n;
                if (t == typeof(EntityId)) return new EntityId((uint)(n * 977 % 100000 + 1));
                if (t.IsEnum)
                {
                    var values = Enum.GetValues(t);
                    return values.GetValue(n % values.Length);
                }
                if (t.IsArray)
                {
                    var a = Array.CreateInstance(t.GetElementType()!, 2);
                    for (int i = 0; i < 2; i++) a.SetValue(Value(t.GetElementType()!, depth + 1), i);
                    return a;
                }
                if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>))
                {
                    var list = (IList)Activator.CreateInstance(t)!;
                    if (depth < 4) for (int i = 0; i < 2; i++) list.Add(Value(t.GetGenericArguments()[0], depth + 1));
                    return list;
                }
                if (depth > 6) return t.IsValueType ? Activator.CreateInstance(t) : null;
                object o = Activator.CreateInstance(t)!;
                Fill(o, depth + 1);
                return o;
            }

            public void Fill(object o, int depth)
            {
                foreach (var f in o.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (f.Name == nameof(SimEvent.Audience)) continue;
                    if (f.IsInitOnly && f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(List<>))
                    {
                        var list = (IList)f.GetValue(o)!;
                        list.Clear();
                        foreach (var v in (IList)Value(f.FieldType, depth)!) list.Add(v);
                        continue;
                    }
                    if (f.IsInitOnly || f.IsLiteral) continue;
                    f.SetValue(o, Value(f.FieldType, depth));
                }
                foreach (var p in o.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
                    if (p.CanWrite && p.GetSetMethod() != null && p.GetIndexParameters().Length == 0) p.SetValue(o, Value(p.PropertyType, depth));
            }
        }

        private static string Hash(byte[] bytes)
        {
            var h = Fnv32.Create();
            foreach (byte b in bytes) h.Add((int)b);
            return $"{bytes.Length}:{h.Value:x8}";
        }

        private static byte[] Bytes(Action<NetWriter> write)
        {
            var w = new NetWriter();
            write(w);
            return w.ToArray();
        }

        /// <summary>Every event type of the Sim, filled, written, read back and written again.</summary>
        private static SortedDictionary<string, string> EventHashes()
        {
            var hashes = new SortedDictionary<string, string>();
            var types = typeof(SimEvent).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(SimEvent)) && !t.IsAbstract).OrderBy(t => t.Name);
            foreach (var t in types)
            {
                var ev = (SimEvent)Activator.CreateInstance(t)!;
                new Filler().Fill(ev, 0);
                byte[] bytes;
                try { bytes = Bytes(w => EventCodec.Write(w, ev)); }
                catch (ArgumentException) { continue; } // not on the wire
                var back = EventCodec.Read(new NetReader(bytes));
                Assert.Equal(t, back.GetType());
                Assert.Equal(bytes, Bytes(w => EventCodec.Write(w, back)));
                hashes[t.Name] = Hash(bytes);
            }
            return hashes;
        }

        private static SortedDictionary<string, string> MessageHashes()
        {
            var hashes = new SortedDictionary<string, string>();
            void Pin<T>(string name, Func<T> make, Action<NetWriter, T> write, Func<NetReader, T> read)
            {
                var m = make();
                var bytes = Bytes(w => write(w, m));
                var r = new NetReader(bytes);
                if (name != "Global") r.U8();
                Assert.Equal(bytes, Bytes(w => write(w, read(r))));
                hashes[name] = Hash(bytes);
            }
            T Filled<T>() where T : new()
            {
                object o = new T();
                new Filler().Fill(o, 0);
                return (T)o;
            }
            Pin("Hello", Filled<HelloMsg>, (w, m) => m.Write(w), HelloMsg.Read);
            Pin("Welcome", Filled<WelcomeMsg>, (w, m) => m.Write(w), WelcomeMsg.Read);
            Pin("Global", Filled<GlobalState>, (w, g) => GlobalCodec.Write(w, g), GlobalCodec.Read);
            Pin("Request", Filled<SimRequest>, (w, q) => RequestMsg.Write(w, q), RequestMsg.Read);
            Pin("Reject", () => RejectReason.RunInProgress, (w, x) => RejectMsg.Write(w, x), RejectMsg.Read);
            Pin("Inputs", () =>
            {
                var m = new InputsMsg { Ack = 300, EnemyAck = 297 };
                for (int i = 0; i < 3; i++)
                    m.Inputs.Add(new PlayerInput { Seq = 41 + (uint)i, MoveX = (sbyte)(i - 1), MoveZ = 100, Yaw = (ushort)(1000 * i), Buttons = (InputButtons)(i + 1), HeldSlot = (byte)i, View = (ushort)(500 + i) });
                return m;
            }, (w, m) => m.Write(w), InputsMsg.Read);
            return hashes;
        }

        // What the codec of c8a7691 wrote (printed by Print_TheHashes below).
        // m5.10 (FFA-001): only Global (42 B) and Welcome (512 B) hashes changed because adding RunMode.Ffa (= 3)
        // and GlobalCodec bit 16 changed the RunMode enum count from 3 to 4 in Filler (wire sizes and all other
        // messages/events are byte-for-byte unchanged; Protocol.Schema text bumped to m5.10).
        // m5.11 (FFA-003): only PlayerDiedEvent (10 -> 14 B, +u32 killerPlayer), RunResultsEvent (75 -> 79 B,
        // +u32 winner), Global (42 B, free bit 32 SuddenDeath in flags byte) and Welcome (512 B, embeds Global)
        // changed; every other event and message is byte-for-byte unchanged.
        // m5.12 (ML-50 part 1): added PerkChoiceOfferEvent (9 B), appended u8 Rarity to PerkDroppedEvent
        // (20 -> 21 B) and Welcome (512 -> 514 B, embeds 2 PerkDroppedEvents); Global uses free bit 64 for
        // PerkChoice (42 B unchanged) and every other event/message is byte-for-byte unchanged.
        // m5.13 (ML-52 part 1): added WeaponFiredEvent (38 B with 2 rays) and BoomerangEvent (23 B);
        // every other event and message is byte-for-byte unchanged.
        // m5.14 (exit bosses): added BossEvent (15 B); Global gained u8 exit, u16 boss and two u8 vote counts at its end
        // (42 -> 47 B), and with it Welcome (514 -> 519 B); every other event and message is byte-for-byte unchanged.
        // m5.15 (carrier styles): a player's look in a snapshot is u16 (was u8); every event and other message is byte-for-byte unchanged.
        private static readonly string[] Golden =
        {
            "AttackEvent=17:89262512",
            "BackpackChangedEvent=6:6568972e",
            "BagDroppedEvent=21:ffc6aa2c",
            "BagGoneEvent=8:05c1eb24",
            "BeltChecksumEvent=11:1f195e75",
            "BeltItemAddedEvent=21:9560ba94",
            "BeltItemMovedEvent=10:c0e4afa8",
            "BeltItemRemovedEvent=5:5afcde37",
            "BeltPushedEvent=11:5b57f0d4",
            "BeltStateEvent=43:c071a840",
            "BlastEvent=10:e8e70893",
            "BoomerangEvent=23:a1d8ce7d",
            "BossEvent=15:24a5d29c",
            "ConstructConfiguredEvent=14:2b48469a",
            "ConstructDamagedEvent=7:c0ecfcc9",
            "ConstructPlacedEvent=17:7730a4bd",
            "ConstructPushedEvent=10:cc1105c6",
            "ConstructRemovedEvent=10:83b1979d",
            "ConstructsClearedEvent=1:b0c55913",
            "ContainerClosedEvent=5:010c4f12",
            "ContainerDeltaEvent=60:4ac00a50",
            "ContainerStateEvent=53:400f0199",
            "CursedRaidEvent=10:faf6bbd7",
            "DeliveredEvent=16:60c7616c",
            "DriverEvent=25:14546f6f",
            "EnemyDiedEvent=19:946b8465",
            "EnemyShotEvent=19:9f60d3eb",
            "EnemyWindupEvent=23:8840128a",
            "ForecastEvent=12:d2cce2e2",
            "InserterSwungEvent=7:91b2e3d9",
            "KitGivenEvent=7:db7531a0",
            "LootDroppedEvent=24:c14a7378",
            "LootGoneEvent=5:58a15304",
            "LootTakenEvent=19:4c1f12b5",
            "LostParcelEvent=15:533fb4d4",
            "MailForecastEvent=14:168e5f29",
            "MailSpawnedEvent=9:8b4684dd",
            "MailWaitingEvent=11:98349c7a",
            "MegaSightedEvent=7:3ad26ca4",
            "MisdeliveredEvent=15:656d7a5b",
            "NodeHarvestedEvent=11:0188ebbe",
            "NodesRegrownEvent=2:02d013c7",
            "PausedChangedEvent=6:f587195d",
            "PerkChoiceOfferEvent=9:f500782e",
            "PerkDropGoneEvent=5:33182ada",
            "PerkDroppedEvent=21:832917c1",
            "PerkPickedEvent=10:04cc61e0",
            "PerkPickupRefusedEvent=7:d20a6395",
            "PhaseChangedEvent=16:7f86ee95",
            "PingEvent=18:e767021c",
            "PipeCapsuleEvent=25:7a474e8a",
            "PipeCapsuleRemovedEvent=5:e46d3ca0",
            "PlayerAwayEvent=9:9147251b",
            "PlayerBackEvent=5:d8e9a0ff",
            "PlayerDiedEvent=14:5228b3a8",
            "PlayerJoinedEvent=10:1c1d7af0",
            "PlayerLeftEvent=5:88592756",
            "PlayerParkedEvent=3:65340136",
            "PlayerRespawnedEvent=9:57fcb6d7",
            "PostOfficeDamagedEvent=4:7863eb9c",
            "RaidChangedEvent=8:893a9764",
            "RepairedEvent=10:da62b7fa",
            "RequestResultEvent=6:670b2d53",
            "RuinEvent=13:d3006180",
            "RunEventEvent=9:facbdc19",
            "RunResultsEvent=79:64ad5e98",
            "ShiftSummaryEvent=53:98e35f86",
            "ShopBoughtEvent=8:45acbccf",
            "ShopOfferEvent=5:bc5d01fa",
            "ShopSoldEvent=13:2e92aedd",
            "SlingshotFiredEvent=23:e2cb8e1f",
            "SorterStatusEvent=15:e3fa32d2",
            "TurretFiredEvent=13:d042591b",
            "TurretOperatedEvent=9:f4a4f556",
            "VehicleAddedEvent=26:ceef3d2b",
            "VehicleFuelEvent=9:1232b3e3",
            "VehicleMountedEvent=9:9f25b4a8",
            "VehicleParkedEvent=21:d6c5f3c6",
            "VehicleRemovedEvent=5:413f48bd",
            "VehiclesClearedEvent=1:72d84ddf",
            "WeaponFiredEvent=38:a70898ba",
            "WorldChangedEvent=26:0a3701d8",
            "Global=47:7d07e7b2",
            "Hello=24:a4df17c2",
            "Inputs=30:57c86d0a",
            "Reject=2:d3e50810",
            "Request=28:95a5f099",
            "Welcome=519:e5a315ca",
        };

        [Fact]
        public void Print_TheHashes()
        {
            foreach (var kv in EventHashes().Concat(MessageHashes())) _out.WriteLine($"            \"{kv.Key}={kv.Value}\",");
        }

        [Fact]
        public void EveryEventAndMessage_IsWrittenByteForByteAsBefore()
        {
            var now = EventHashes().Concat(MessageHashes()).Select(kv => $"{kv.Key}={kv.Value}").ToList();
            Assert.Equal(Golden, now);
        }
    }
}
