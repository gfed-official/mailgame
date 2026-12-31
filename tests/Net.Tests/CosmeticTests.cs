using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Client.Meta;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>The cosmetics of doc 10 §8 (design choice 174): uniform and cap colours and carrier styles, some open to all and some by rank and achievements, worn for all to see.</summary>
    public class CosmeticTests
    {
        private static ContentDb Content => Shared.Content;

        [Fact]
        public void TheContentHasUniformsCapsAndCarrierStyles_AfterTheDefaults()
        {
            Assert.Equal(16, Content.Uniforms.Count);
            Assert.Equal(13, Content.Caps.Count);
            Assert.Equal(new[] { "style_classic", "style_storybook", "style_carved", "style_inked" }, Content.CarrierStyles.Select(s => s.Id));
            Assert.Equal(("uniform_team", ""), (Content.Uniforms[0].Id, Content.Uniforms[0].Colour));
            Assert.Equal(("cap_match", ""), (Content.Caps[0].Id, Content.Caps[0].Colour));
            // Every achievement opens something.
            foreach (string a in CosmeticDef.Achievements)
                Assert.Contains(RankUnlocks.Cosmetics(Content), c => c.Achievement == a);
        }

        [Fact]
        public void RanksFromFifteenAndAchievementsOpenThem_AndTheProfileKeepsThem()
        {
            // A new profile has seven uniforms and six caps beside the defaults, and every style.
            var start = Looks.Open(Content, 1, new List<string>());
            Assert.Equal((8, 7, 4), (start.Count(id => id.StartsWith("uniform_")), start.Count(id => id.StartsWith("cap_")), start.Count(id => id.StartsWith("style_"))));
            Assert.Equal(start, Looks.Open(Content, 14, new List<string>()));
            Assert.Equal(new[] { "uniform_post_red" }, Looks.Open(Content, 15, new List<string>()).Except(start));
            Assert.Contains("cap_red", Looks.Open(Content, 16, new List<string>()));
            var gold = Looks.Open(Content, 1, new List<string> { CosmeticDef.FirstVictory });
            Assert.Equal(new[] { "cap_gold" }, gold.Except(start));
            Assert.Equal(new[] { "the Post Red uniform" }, RankUnlocks.Revealed(Content, 14, 15));

            var profile = MetaProfile.Create("Ada");
            profile.Uniform = "uniform_post_red";
            profile.Cap = "cap_gold";
            profile.CarrierStyle = "style_inked";
            profile.Achievements.Add(CosmeticDef.FirstVictory);
            var back = MetaProfile.FromJson(profile.ToJson());
            Assert.Equal(("uniform_post_red", "cap_gold", "style_inked"), (back.Uniform, back.Cap, back.CarrierStyle));
            Assert.Equal(new[] { CosmeticDef.FirstVictory }, back.Achievements);
            Assert.Equal(profile.ToJson(), back.ToJson());
        }

        [Fact]
        public void ARunEarnsItsAchievements_OnceEach_AndAPracticeRunNone()
        {
            var profile = MetaProfile.Create("Ada");
            var win = new RunResults { Outcome = RunOutcome.Victory, ShiftsCompleted = 5, Deliveries = 80, Misdeliveries = 2 };
            byte threeStamps = 0b1011;
            Assert.Equal(new[] { CosmeticDef.FirstVictory, CosmeticDef.StampedVictory }, Looks.Earned(win, RunMode.Normal, threeStamps, profile));
            Assert.Equal(new[] { CosmeticDef.FirstVictory }, Looks.Earned(win, RunMode.Normal, 0b11, profile));
            Assert.Empty(Looks.Earned(win, RunMode.Practice, threeStamps, profile));
            profile.Achievements.Add(CosmeticDef.FirstVictory);
            Assert.Empty(Looks.Earned(win, RunMode.Normal, 0, profile));

            // A clean run: three shifts or more, deliveries, nobody's misdelivery; and the thousandth delivery.
            var clean = new RunResults { Outcome = RunOutcome.QuotaMissed, ShiftsCompleted = 3, Deliveries = 40 };
            Assert.Equal(new[] { CosmeticDef.CleanRun }, Looks.Earned(clean, RunMode.Daily, 0, profile));
            clean.ShiftsCompleted = 2;
            Assert.Empty(Looks.Earned(clean, RunMode.Normal, 0, profile));
            profile.Deliveries = 1000;
            Assert.Equal(new[] { CosmeticDef.Deliveries1000 }, Looks.Earned(clean, RunMode.Normal, 0, profile));
        }

        [Fact]
        public void TheLookIsWornForAll_FromTheProfileOnJoining_AndPickedInTheLobbyOnly()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Content, new SimSettings { Seed = 3, Raids = false }, hub);
            var clients = new List<ClientRuntime>();
            void Run(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                {
                    foreach (var c in clients) c.Tick();
                    server.Tick();
                }
            }
            // Ada is rank 20 and has won once; what she wore last goes with her as she joins.
            var adaProfile = MetaProfile.Create("Ada");
            adaProfile.RankXp = 19 * 500;
            adaProfile.Uniform = "uniform_royal_blue";
            adaProfile.Achievements.Add(CosmeticDef.FirstVictory);
            var ada = new ClientRuntime(Content, hub.CreateClient(), "Ada", rank: 20);
            var adaStore = new MemoryProfileStore();
            var adaLooks = new Looks(ada, new ProfileTracker(ada, adaProfile, adaStore));
            clients.Add(ada);
            var bo = new ClientRuntime(Content, hub.CreateClient(), "Bo");
            var boLooks = new Looks(bo, new ProfileTracker(bo, MetaProfile.Create("Bo"), new MemoryProfileStore()));
            clients.Add(bo);
            Run(20);
            var adaId = ada.World!.LocalId;
            var royal = Content.Uniforms.Single(u => u.Id == "uniform_royal_blue");
            Assert.Equal(royal.Index, bo.World!.Players[adaId].Uniform);
            Assert.Equal(0, bo.World.Players[adaId].Cap);
            Assert.Equal("Look: Royal Blue [U]   ·   Matching cap [J]   ·   Classic [/]", HudText.LookTracker(adaLooks));
            Assert.Equal("Look: Team colour [U]   ·   Matching cap [J]   ·   Classic [/]", HudText.LookTracker(boLooks));

            // A new player picks a colour and a style, and the others see both; what is not in the content is refused.
            Assert.True(boLooks.Next(CosmeticKind.Uniform));
            Assert.True(boLooks.Next(CosmeticKind.Style));
            Run(10);
            var boSeen = ada.World.Players[bo.World.LocalId];
            Assert.Equal(("uniform_cherry", "style_storybook"), (Content.Uniforms[boSeen.Uniform].Id, Content.CarrierStyles[boSeen.Style].Id));
            ushort worn = boSeen.Look;
            bo.Send(SimRequest.SetLook(0, 0, 0, Content.CarrierStyles.Count));
            Run(10);
            Assert.Equal(worn, ada.World.Players[bo.World.LocalId].Look);

            // J: the next cap open to her, rank 16's red; again and again, round to the Gold cap of her Victory.
            Assert.True(adaLooks.Next(CosmeticKind.Cap));
            Run(10);
            Assert.Equal("cap_red", adaProfile.Cap);
            Assert.Equal(Content.Caps.Single(c => c.Id == "cap_red").Index, bo.World.Players[adaId].Cap);
            Assert.Equal(adaProfile.ToJson(), adaStore.Json);
            var caps = new List<string>();
            for (int i = 0; i < 12; i++) { adaLooks.Next(CosmeticKind.Cap); caps.Add(adaLooks.Cap.Id); }
            // The Spotless White waits for a clean run, the Black cap for rank 22.
            Assert.Equal(new[] { "cap_navy", "cap_green", "cap_gold", "cap_orange", "cap_lemon", "cap_teal", "cap_sky", "cap_pink", "cap_brown", "cap_match", "cap_red", "cap_navy" }, caps);

            // Out of the Lobby the look stands.
            ada.PressGo();
            Run(10);
            Assert.Equal(RunPhase.Prep, ada.World.Global.Phase);
            Assert.False(adaLooks.Next(CosmeticKind.Uniform));
            Assert.Equal(royal.Index, bo.World.Players[adaId].Uniform);
        }
    }
}
