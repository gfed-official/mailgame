using System.Linq;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// The load test's belt factory (design choice 188, doc 07 §8 "400 belt tiles, 5000 items"):
    /// closed rings on free ground by the Post Office, filled to their share and going round.
    /// </summary>
    public class FactoryTests
    {
        private static ContentDb Db => TestContent.Db;

        private static SimWorld World(string map, FactoryPreset factory, uint seed = 1)
        {
            var world = new SimWorld(Db, new SimSettings { Seed = seed, MapId = map, QuickStart = true, Raids = false, Draft = false, Factory = factory });
            world.AddPlayer("host");
            world.Step();
            return world;
        }

        [Fact]
        public void OnTheLargeIsland_400TilesOfRings_GoUp_AndFillToTheirShare()
        {
            Assert.True(FactoryPreset.TryParse("400:1300", out var preset));
            var world = World(LargeIslandGenerator.LargeIsland, preset);
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.InRange(world.FactoryTiles, 400, 400 + 27);
            Assert.Equal(1300, world.FactoryItemsTarget);
            // Every ring is one segment that feeds itself.
            var rings = world.Belts.Segments.Where(s => s.Next == s).ToList();
            Assert.Equal(world.FactoryRings, rings.Count);
            // Side 8 where the woods leave room for it, then 6 and 4: 28, 20 or 12 belts a ring.
            Assert.All(rings, r => Assert.Contains(r.Tiles.Count, new[] { 28, 20, 12 }));
            Assert.Equal(world.FactoryTiles, rings.Sum(r => r.Tiles.Count));

            SimDriver.StepTicks(world, 60 * 30);
            Assert.Equal(1300, rings.Sum(r => r.Items.Count));
            // And round they go: in every ring most pieces have moved on a third of a second later.
            var before = rings.Select(r => r.Items.ToDictionary(it => it.Mail.Id, it => it.Pos)).ToList();
            SimDriver.StepTicks(world, 10);
            for (int i = 0; i < rings.Count; i++)
            {
                int moved = rings[i].Items.Count(it => before[i][it.Mail.Id] != it.Pos);
                Assert.True(moved * 2 > rings[i].Items.Count, $"ring {i}: {moved} of {rings[i].Items.Count} moved");
            }
            Assert.Equal(1300, world.Belts.ItemCount - world.Belts.Segments.Where(s => s.Next != s).Sum(s => s.Items.Count));
            // A minute on, still all in the one lane they were put in: none was pushed onto the other at the seam.
            Assert.All(rings, r => Assert.Single(r.Items.Select(it => it.Lane).Distinct()));
        }

        [Fact]
        public void ARingTakesNoMoreThanItCanMove_SoTheShareIsCapped()
        {
            Assert.True(FactoryPreset.TryParse("56:5000", out var preset));
            var world = World(LargeIslandGenerator.LargeIsland, preset);
            Assert.Equal(2, world.FactoryRings);
            // 28 belts of 2 m, one lane of 0.5 m letters (a loop's seam is a side feed), 85 % full: 95 a ring.
            Assert.Equal(2 * 95, world.FactoryItemsTarget);
        }

        [Fact]
        public void TheSameSeed_PutsTheRingsInTheSamePlaces()
        {
            Assert.True(FactoryPreset.TryParse("200", out var preset));
            var a = World(LargeIslandGenerator.LargeIsland, preset, seed: 4);
            var b = World(LargeIslandGenerator.LargeIsland, preset, seed: 4);
            Assert.Equal(a.Belts.Segments.Select(s => s.Head), b.Belts.Segments.Select(s => s.Head));
        }

        [Fact]
        public void TheRaidFloor_Keeps40RaidersUp_ThroughTheDelivery()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 1, MapId = LargeIslandGenerator.LargeIsland, QuickStart = true, Raids = false, Draft = false, RaidersAlive = 40 });
            world.AddPlayer("host");
            SimDriver.StepTicks(world, 3 * 30);
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.Equal(40, world.Enemies.Count);
            // Felled ones come again.
            foreach (var e in world.Enemies.Take(10).ToList()) world.DamageEnemy(e, 10000f, null);
            SimDriver.StepTicks(world, 30);
            Assert.Equal(40, world.Enemies.Count);
            Assert.Contains(world.Enemies, e => e.Def.Id == "archer");
        }

        [Fact]
        public void BadPresets_AreRefused()
        {
            foreach (string bad in new[] { "", "x", "3", "400:", "400:-1", "1:2:3", "6000" })
                Assert.False(FactoryPreset.TryParse(bad, out _), bad);
        }
    }
}
