using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// End-to-end replication tests for <see cref="EnemyWindupEvent"/> (design choice 233):
    /// protocol bump, reliable delivery ahead of 10 Hz snapshots, exact strike-tick alignment with
    /// damage arrival, and clean cancellation on enemy death or raid end.
    /// </summary>
    public class EnemyWindupNetTests
    {
        private sealed class Session
        {
            public readonly LoopbackHub Hub;
            public readonly ServerRuntime Server;
            public readonly ClientRuntime Client;

            public Session(int delayPolls = 0, double unreliableLoss = 0.0)
            {
                Hub = new LoopbackHub { DelayPolls = delayPolls, UnreliableLoss = unreliableLoss };
                Server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 7, Raids = false }, Hub);
                Client = new ClientRuntime(Shared.Content, Hub.CreateClient(), "Ada");
                Step(10);
            }

            public SimWorld Sim => Server.World;
            public ClientWorld World => Client.World!;

            public void Step(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                {
                    Client.Tick();
                    Server.Tick();
                }
            }
        }

        [Fact]
        public void ProtocolVersionIsBumped_AndAllWindupKindsRoundTrip()
        {
            Assert.Equal("m5.11", Protocol.Version);
            foreach (EnemyWindupKind kind in System.Enum.GetValues<EnemyWindupKind>())
            {
                var ev = new EnemyWindupEvent
                {
                    Enemy = new EntityId(EntityClass.Enemy, 42 + (uint)kind),
                    Kind = kind,
                    StrikeTick = 900u + (uint)kind,
                    WindupTicks = 12,
                    X = 12.5f,
                    Z = 28.25f,
                    Reach = 2.4f,
                };
                var w = new NetWriter();
                EventCodec.Write(w, ev);
                var back = Assert.IsType<EnemyWindupEvent>(EventCodec.Read(new NetReader(w.ToArray())));
                Assert.Equal((ev.Enemy, ev.Kind, ev.StrikeTick, ev.WindupTicks, ev.X, ev.Z, ev.Reach),
                    (back.Enemy, back.Kind, back.StrikeTick, back.WindupTicks, back.X, back.Z, back.Reach));
            }
        }

        [Fact]
        public void RaiderWindup_ArrivesReliablyBeforeDamage_WithExactStrikeTickAndReach()
        {
            var s = new Session();
            var player = s.Sim.Players[0];
            player.Move.X = 50f;
            player.Move.Z = 28f;
            s.Step(4);

            var raiderDef = Shared.Content.Enemy("barbarian");
            var raider = s.Sim.SpawnEnemy(raiderDef, 51.4f, 28f)!;
            ushort key = (ushort)raider.Id.Counter;

            // Step until the client receives the wind-up record (sent reliably on the commit tick).
            int guard = 0;
            while (!s.World.EnemyWindups.ContainsKey(key) && guard++ < 60) s.Step(1);
            Assert.True(s.World.EnemyWindups.TryGetValue(key, out var windup));
            Assert.Equal(EnemyWindupKind.Melee, windup.Kind);
            Assert.Equal(12u, windup.StrikeTick - windup.StartTick);
            Assert.Equal(raiderDef.AttackRange + raider.Radius, windup.Reach, 4);
            // Full health when the wind-up starts on the client, and enough ticks left to dodge!
            Assert.Equal(player.MaxHp, s.World.LocalHp);
            Assert.True(windup.StrikeTick > s.Sim.Tick, $"wind-up arrived late: strike {windup.StrikeTick}, sim {s.Sim.Tick}");

            // Step until one tick before StrikeTick: still undamaged.
            while (s.Sim.Tick < windup.StrikeTick - 1) s.Step(1);
            Assert.Equal(player.MaxHp, player.Hp);

            // Step across StrikeTick: damage lands on exact StrikeTick and reaches client within 1 snapshot.
            s.Step(1);
            Assert.Equal(windup.StrikeTick, s.Sim.Tick);
            Assert.Equal(player.MaxHp - raiderDef.Damage, player.Hp);
            s.Step(3);
            Assert.Equal(player.MaxHp - raiderDef.Damage, s.World.LocalHp);
        }

        [Fact]
        public void WallBreakerFuse_ArrivesReliablyEvenUnderUnreliableLoss_AndClearsOnKill()
        {
            // 50% unreliable packet loss: reliable EnemyWindupEvent still reaches the client cleanly.
            var s = new Session(delayPolls: 1, unreliableLoss: 0.5);
            var player = s.Sim.Players[0];
            player.Move.X = 50f;
            player.Move.Z = 28f;
            s.Step(6);

            var wbDef = Shared.Content.Enemy("wall_breaker");
            var wb = s.Sim.SpawnEnemy(wbDef, 50.8f, 28f)!;
            ushort key = (ushort)wb.Id.Counter;

            int guard = 0;
            while (!s.World.EnemyWindups.ContainsKey(key) && guard++ < 60) s.Step(1);
            Assert.True(s.World.EnemyWindups.TryGetValue(key, out var fuse));
            Assert.Equal(EnemyWindupKind.Fuse, fuse.Kind);
            Assert.Equal(wbDef.BlastRadius + Shared.Content.Balance.GetFloat("playerRadius"), fuse.Reach, 4);
            Assert.Equal(player.MaxHp, player.Hp);

            // Killing the Wall Breaker mid-fuse cancels the wind-up on the client too.
            s.Sim.DamageEnemy(wb, 999f, player);
            s.Step(6);
            Assert.False(s.World.EnemyWindups.ContainsKey(key));
            Assert.Equal(player.MaxHp, player.Hp);
        }
    }
}
