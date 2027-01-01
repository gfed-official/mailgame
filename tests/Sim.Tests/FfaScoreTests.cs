using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Story FFA-003: Free-for-All kill scoring, killer resolution (direct attacker including dead
    /// explicit-attacker trade kills, living LastAttacker fallback, suicide/environment/dead-fallback/
    /// away/removed exclusion), PlayerDiedEvent.KillerPlayer, kill-limit termination, match-clock
    /// sole-leader win, sudden death tie-breaking and timeout draw, stopped-clock Continue, score
    /// reset across matches, co-op invariance, and zero per-tick allocations during sudden death.
    /// </summary>
    public class FfaScoreTests
    {
        private static ContentDb Db => TestContent.Db;

        private static ContentDb LoadWithBalance(Func<string, string> transform)
        {
            string root = DirectoryContentSource.FindContentRoot(AppContext.BaseDirectory)!;
            var real = new DirectoryContentSource(root);
            string balance = transform(real.ReadText("balance.json")!);
            var db = ContentDb.TryLoad(new OverrideBalanceSource(real, balance), out var errors);
            Assert.Empty(errors);
            return db;
        }

        private static (SimWorld World, Player[] Players) NewFfaMatch(ContentDb? content = null, uint seed = 41, params string[] names)
        {
            var db = content ?? Db;
            if (names.Length == 0) names = new[] { "ada", "bob" };
            var world = new SimWorld(db, new SimSettings { Seed = seed, Raids = false, StartingKits = false });
            var players = new Player[names.Length];
            for (int i = 0; i < names.Length; i++) players[i] = world.AddPlayer(names[i])!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, players[0], SimRequest.SetWorld(0, 0, seed, RunMode.Ffa), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, players[0], SimRequest.StartRun(0), keepEvents: true));
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            SimDriver.StepTicks(world, (int)(world.Run.PhaseEndTick - world.Tick));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.Equal(RunMode.Ffa, world.Run.Mode);
            return (world, players);
        }

        /// <summary>Clears respawn state and protection on <paramref name="p"/> so repeated kills can be driven deterministically.</summary>
        private static void ReadyToFight(SimWorld world, Player p)
        {
            if (p.Dead)
            {
                int left = (int)(p.RespawnTick - world.Tick);
                if (left > 0) SimDriver.StepTicks(world, left);
                Assert.False(p.Dead);
            }
            if (world.Protected(p))
            {
                int left = (int)(p.ProtectedUntilTick - world.Tick);
                if (left > 0) SimDriver.StepTicks(world, left);
                Assert.False(world.Protected(p));
            }
        }

        private static void FindOpenEastLine(PerformativeMail.Sim.World.WorldMap map, int tilesNeeded, out float x, out float z)
        {
            const float tile = SimConstants.TileSize;
            for (int tz = 2; tz < map.Rows - 2; tz++)
            {
                int run = 0;
                for (int tx = 2; tx < map.Cols - 2; tx++)
                {
                    if (map.GetTile(tx, tz) == PerformativeMail.Sim.World.TileType.Street && !map.IsNavBlocked(tx, tz))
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

        private static void ParkOffLine(SimWorld world, Player p, float lineZ)
        {
            for (int i = 0; i < world.FfaSpawnCount; i++)
            {
                var pt = world.GetFfaSpawnPoint(i);
                if (MathF.Abs(pt.Z - lineZ) > 6f) { SimDriver.Teleport(p, pt.X, pt.Z); return; }
            }
            SimDriver.Teleport(p, world.Map.PostOffice.SpawnPadX, world.Map.PostOffice.SpawnPadZ);
        }

        private static void FireCannonEast(SimWorld world, Player shooter)
        {
            world.QueueInput(shooter.Id, new PlayerInput
            {
                Seq = shooter.LastQueuedSeq + 1,
                Yaw = PlayerInput.QuantizeYaw(-MathF.PI / 2f),
                Buttons = InputButtons.AltAttack,
            });
            world.Step();
        }

        // --- balance keys & validation ----------------------------------------------------------

        [Fact]
        public void FfaScoringBalanceKeys_ExistWithExpectedDefaults_AndInvalidValuesAreFlagged()
        {
            Assert.Equal(20, Db.Balance.GetInt("ffaKillLimit"));
            Assert.Equal(60.0, Db.Balance.GetDouble("ffaSuddenDeathSeconds"));
            Assert.Equal(20, RunModes.FfaKillLimit(Db));
            Assert.Equal(60.0, RunModes.FfaSuddenDeathSeconds(Db));

            string root = DirectoryContentSource.FindContentRoot(AppContext.BaseDirectory)!;
            var real = new DirectoryContentSource(root);
            string broken = real.ReadText("balance.json")!
                .Replace("\"ffaKillLimit\": 20", "\"ffaKillLimit\": 0")
                .Replace("\"ffaSuddenDeathSeconds\": 60", "\"ffaSuddenDeathSeconds\": 0");
            ContentDb.TryLoad(new OverrideBalanceSource(real, broken), out var errors);

            Assert.Contains(errors, e => e.Contains("'ffaKillLimit' must be >= 1"));
            Assert.Contains(errors, e => e.Contains("'ffaSuddenDeathSeconds' must be > 0"));
        }

        // --- kill credit & exclusions -----------------------------------------------------------

        [Fact]
        public void DirectFfaKnockout_CreditsAttacker_EmitsKillerPlayer_AndNeverGoesNegative()
        {
            var (world, ps) = NewFfaMatch(seed: 101, names: new[] { "ada", "bob" });
            var ada = ps[0];
            var bob = ps[1];

            world.Events.Clear();
            world.DamagePlayer(bob, 200f, attacker: ada);

            Assert.True(bob.Dead);
            Assert.Equal(1, ada.FfaKills);
            Assert.Equal(0, bob.FfaKills);
            Assert.Equal(0, ada.Kills); // co-op raider kills untouched
            var died = Assert.Single(world.Events.OfType<PlayerDiedEvent>());
            Assert.Equal((bob.Id, ada.Id), (died.Player, died.KillerPlayer));
        }

        [Fact]
        public void SuicideEnvironmentalDeadOrAwayAttacker_ScoresNothing()
        {
            var (world, ps) = NewFfaMatch(seed: 103, names: new[] { "ada", "bob", "cy" });
            var ada = ps[0];
            var bob = ps[1];
            var cy = ps[2];

            // 1. Suicide (attacker == victim) does no self-damage and scores nothing.
            world.Events.Clear();
            world.DamagePlayer(ada, 200f, attacker: ada);
            Assert.False(ada.Dead);
            Assert.Equal(0, ada.FfaKills);
            Assert.Empty(world.Events.OfType<PlayerDiedEvent>());

            // 2. Environmental / unattributed death (no attacker, no LastAttacker) scores nothing.
            world.Events.Clear();
            world.DamagePlayer(bob, 200f);
            Assert.True(bob.Dead);
            Assert.Equal((0, 0, 0), (ada.FfaKills, bob.FfaKills, cy.FfaKills));
            var envDied = Assert.Single(world.Events.OfType<PlayerDiedEvent>());
            Assert.Equal((bob.Id, EntityId.None), (envDied.Player, envDied.KillerPlayer));
            ReadyToFight(world, bob);

            // 3. Attacker wounds victim, then attacker dies before victim is knocked out -> no living attacker -> scores nothing.
            world.DamagePlayer(bob, 40f, attacker: ada);
            Assert.Equal(ada.Id, bob.LastAttacker);
            world.DamagePlayer(ada, 200f); // ada dies from environment
            Assert.True(ada.Dead);
            world.Events.Clear();
            world.DamagePlayer(bob, 200f); // bob dies while ada is dead
            Assert.True(bob.Dead);
            Assert.Equal(0, ada.FfaKills);
            var deadAttackerEv = Assert.Single(world.Events.OfType<PlayerDiedEvent>());
            Assert.Equal((bob.Id, EntityId.None), (deadAttackerEv.Player, deadAttackerEv.KillerPlayer));
            ReadyToFight(world, ada);
            ReadyToFight(world, bob);

            // 4. Disconnected (Away) attacker scores nothing, both via LastAttacker fallback and direct call.
            world.DamagePlayer(bob, 40f, attacker: cy);
            Assert.True(world.Disconnect(cy.Id));
            Assert.True(cy.Away);
            world.Events.Clear();
            world.DamagePlayer(bob, 200f);
            Assert.True(bob.Dead);
            Assert.Equal(0, cy.FfaKills);
            Assert.Equal(EntityId.None, Assert.Single(world.Events.OfType<PlayerDiedEvent>()).KillerPlayer);
            ReadyToFight(world, bob);

            world.Events.Clear();
            world.DamagePlayer(bob, 200f, attacker: cy);
            Assert.True(bob.Dead);
            Assert.Equal(0, cy.FfaKills);
            Assert.Equal(EntityId.None, Assert.Single(world.Events.OfType<PlayerDiedEvent>()).KillerPlayer);
            ReadyToFight(world, bob);

            // 5. Removed (no longer in _players) explicit attacker scores nothing, even if Bob had a living LastAttacker.
            world.DamagePlayer(bob, 20f, attacker: ada);
            world.RemovePlayer(cy.Id);
            world.Events.Clear();
            world.DamagePlayer(bob, 200f, attacker: cy);
            Assert.True(bob.Dead);
            Assert.Equal((0, 0, 0), (ada.FfaKills, bob.FfaKills, cy.FfaKills));
            Assert.Equal(EntityId.None, Assert.Single(world.Events.OfType<PlayerDiedEvent>()).KillerPlayer);
        }

        // --- trade kills (dead / respawned / removed cannon owner) ------------------------------

        [Fact]
        public void CannonTradeKill_OwnerKnockedOutBeforeShellLands_CreditsOwnerAndIsSafeForDeadAttacker()
        {
            var (world, ps) = NewFfaMatch(seed: 105, names: new[] { "ada", "bob", "cy" });
            var ada = ps[0];
            var bob = ps[1];
            var cy = ps[2];

            FindOpenEastLine(world.Map, 12, out float sx, out float sz);
            SimDriver.Teleport(ada, sx, sz);
            SimDriver.Teleport(bob, sx + 16f, sz);
            ParkOffLine(world, cy, sz);
            bob.Hp = 20f;

            // Ada fires a cannon shell east toward Bob; shell is now in flight.
            FireCannonEast(world, ada);
            var shot = Assert.Single(world.Shots);
            Assert.Equal(ada.Id, shot.Owner);
            Assert.False(bob.Dead);

            // Before the shell lands, Bob knocks out Ada; Ada's in-flight shell stays alive.
            world.DamagePlayer(ada, 200f, attacker: bob);
            Assert.True(ada.Dead);
            Assert.Equal(1, bob.FfaKills);
            uint adaRespawnTick = ada.RespawnTick;
            Assert.Single(world.Shots);

            // Step until the shell lands while Ada is still dead -> trade kill credited to Ada.
            world.Events.Clear();
            for (int i = 0; i < SimConstants.TickRate && world.Shots.Count > 0; i++) world.Step();

            Assert.Empty(world.Shots);
            Assert.True(bob.Dead);
            Assert.True(ada.Dead);
            Assert.False(world.Protected(ada)); // EndProtection on dead attacker does not throw or re-protect
            Assert.Equal(adaRespawnTick, ada.RespawnTick);
            Assert.Equal((1, 1, 0), (ada.FfaKills, bob.FfaKills, cy.FfaKills));
            var died = Assert.Single(world.Events.OfType<PlayerDiedEvent>());
            Assert.Equal((bob.Id, ada.Id), (died.Player, died.KillerPlayer));

            // Ada still respawns on schedule with normal FFA protection afterwards.
            int toRespawn = (int)(adaRespawnTick - world.Tick);
            Assert.True(toRespawn > 0);
            SimDriver.StepTicks(world, toRespawn);
            Assert.False(ada.Dead);
            Assert.True(world.Protected(ada));
        }

        [Fact]
        public void CannonTradeKill_OwnerRespawnsBeforeShellLands_CreditsOwner()
        {
            var (world, ps) = NewFfaMatch(seed: 106, names: new[] { "ada", "bob" });
            var ada = ps[0];
            var bob = ps[1];

            FindOpenEastLine(world.Map, 12, out float sx, out float sz);
            SimDriver.Teleport(world.Map, ada, sx, sz);
            SimDriver.Teleport(world.Map, bob, sx + 18f, sz);
            bob.Hp = 20f;

            // Ada fires a cannon shell, then gets knocked out while it is in flight.
            FireCannonEast(world, ada);
            Assert.Single(world.Shots);
            world.DamagePlayer(ada, 200f, attacker: bob);
            Assert.True(ada.Dead);
            Assert.Equal(1, bob.FfaKills);

            // Advance Ada's respawn tick so Ada respawns before the shell reaches Bob.
            ada.RespawnTick = world.Tick + 2;
            SimDriver.StepTicks(world, 2);
            Assert.False(ada.Dead);
            Assert.Single(world.Shots);
            Assert.False(bob.Dead);

            // Shell lands after Ada has respawned -> still credits Ada (and never self-damages Ada).
            world.Events.Clear();
            for (int i = 0; i < SimConstants.TickRate && world.Shots.Count > 0; i++) world.Step();

            Assert.Empty(world.Shots);
            Assert.True(bob.Dead);
            Assert.Equal(ada.MaxHp, ada.Hp);
            Assert.Equal((1, 1), (ada.FfaKills, bob.FfaKills));
            var died = Assert.Single(world.Events.OfType<PlayerDiedEvent>());
            Assert.Equal((bob.Id, ada.Id), (died.Player, died.KillerPlayer));
        }

        [Fact]
        public void CannonShellInFlight_OwnerRemovedOrDisconnectedBeforeLanding_CreditsNobody()
        {
            var (world, ps) = NewFfaMatch(seed: 108, names: new[] { "ada", "bob", "cy" });
            var ada = ps[0];
            var bob = ps[1];
            var cy = ps[2];

            FindOpenEastLine(world.Map, 12, out float sx, out float sz);
            SimDriver.Teleport(ada, sx, sz);
            SimDriver.Teleport(bob, sx + 16f, sz);
            ParkOffLine(world, cy, sz);
            bob.Hp = 20f;

            // 1. Owner removed via RemovePlayer while shell is in flight -> Shot.Owner cleared -> nobody credited.
            FireCannonEast(world, ada);
            Assert.Equal(ada.Id, Assert.Single(world.Shots).Owner);
            world.RemovePlayer(ada.Id);
            Assert.Null(world.GetPlayer(ada.Id));
            Assert.Equal(EntityId.None, Assert.Single(world.Shots).Owner);

            world.Events.Clear();
            for (int i = 0; i < SimConstants.TickRate && world.Shots.Count > 0; i++) world.Step();

            Assert.Empty(world.Shots);
            Assert.True(bob.Dead);
            Assert.Equal((0, 0, 0), (ada.FfaKills, bob.FfaKills, cy.FfaKills));
            var removedDied = Assert.Single(world.Events.OfType<PlayerDiedEvent>());
            Assert.Equal((bob.Id, EntityId.None), (removedDied.Player, removedDied.KillerPlayer));

            // 2. Owner disconnected (Away) while shell is in flight -> Away owner gets no credit.
            ReadyToFight(world, bob);
            SimDriver.Teleport(cy, sx, sz);
            SimDriver.Teleport(bob, sx + 16f, sz);
            bob.Hp = 20f;

            FireCannonEast(world, cy);
            Assert.Equal(cy.Id, Assert.Single(world.Shots).Owner);
            Assert.True(world.Disconnect(cy.Id));
            Assert.True(cy.Away);

            world.Events.Clear();
            for (int i = 0; i < SimConstants.TickRate && world.Shots.Count > 0; i++) world.Step();

            Assert.Empty(world.Shots);
            Assert.True(bob.Dead);
            Assert.Equal((0, 0), (bob.FfaKills, cy.FfaKills));
            var awayDied = Assert.Single(world.Events.OfType<PlayerDiedEvent>());
            Assert.Equal((bob.Id, EntityId.None), (awayDied.Player, awayDied.KillerPlayer));
        }

        [Fact]
        public void SuddenDeath_DeadNonLeaderTradeKillContinues_DeadLeaderTradeKillWins()
        {
            var fastDb = LoadWithBalance(s => s
                .Replace("\"ffaMatchSeconds\": 480", "\"ffaMatchSeconds\": 20")
                .Replace("\"ffaSuddenDeathSeconds\": 60", "\"ffaSuddenDeathSeconds\": 30"));
            var (world, ps) = NewFfaMatch(fastDb, seed: 110, names: new[] { "ada", "bob", "cy" });
            var ada = ps[0];
            var bob = ps[1];
            var cy = ps[2];

            // Tie Ada=2, Bob=2, Cy=0 and enter sudden death.
            for (int i = 0; i < 2; i++)
            {
                ReadyToFight(world, cy);
                world.DamagePlayer(cy, 200f, attacker: ada);
                ReadyToFight(world, cy);
                world.DamagePlayer(cy, 200f, attacker: bob);
            }
            SimDriver.StepTicks(world, (int)(world.Run.PhaseEndTick - world.Tick));
            Assert.True(world.Run.SuddenDeath);
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);

            // Non-leader Cy dies then scores a direct trade kill -> Cy=1, still tied 2-2 at top -> sudden death continues.
            ReadyToFight(world, ada);
            ReadyToFight(world, bob);
            ReadyToFight(world, cy);
            world.DamagePlayer(cy, 200f); // environment
            Assert.True(cy.Dead);
            world.DamagePlayer(bob, 200f, attacker: cy);
            Assert.Equal((2, 2, 1), (ada.FfaKills, bob.FfaKills, cy.FfaKills));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.True(world.Run.SuddenDeath);

            // Tied leader Ada fires a shell, dies to environment (not Bob), shell lands on Cy -> Ada=3 sole leader -> wins!
            ReadyToFight(world, cy);
            FindOpenEastLine(world.Map, 12, out float sx, out float sz);
            SimDriver.Teleport(ada, sx, sz);
            SimDriver.Teleport(cy, sx + 16f, sz);
            ParkOffLine(world, bob, sz);
            cy.Hp = 20f;

            FireCannonEast(world, ada);
            Assert.Single(world.Shots);
            world.DamagePlayer(ada, 200f);
            Assert.True(ada.Dead);

            for (int i = 0; i < SimConstants.TickRate && world.Run.Phase == RunPhase.Delivery; i++) world.Step();

            Assert.Equal(RunPhase.Results, world.Run.Phase);
            Assert.False(world.Run.SuddenDeath);
            Assert.Equal(ada.Id, world.Run.Results!.Winner);
            Assert.Equal((3, 2, 1), (ada.FfaKills, bob.FfaKills, cy.FfaKills));
            Assert.Empty(world.Shots);
        }

        [Fact]
        public void LastAttacker_GetsCreditWhenKnockoutHasNoDirectAttacker_AndClearsOnRespawn()
        {
            var (world, ps) = NewFfaMatch(seed: 107, names: new[] { "ada", "bob", "cy" });
            var ada = ps[0];
            var bob = ps[1];
            var cy = ps[2];

            // Ada damages Bob, then Cy damages Bob (replacing LastAttacker); Bob dies with attacker: null -> Cy scores.
            world.DamagePlayer(bob, 30f, attacker: ada);
            Assert.Equal(ada.Id, bob.LastAttacker);
            world.DamagePlayer(bob, 30f, attacker: cy);
            Assert.Equal(cy.Id, bob.LastAttacker);

            world.Events.Clear();
            world.DamagePlayer(bob, 200f); // no direct attacker
            Assert.True(bob.Dead);
            Assert.Equal((0, 0, 1), (ada.FfaKills, bob.FfaKills, cy.FfaKills));
            var died = Assert.Single(world.Events.OfType<PlayerDiedEvent>());
            Assert.Equal((bob.Id, cy.Id), (died.Player, died.KillerPlayer));

            // After Bob respawns, LastAttacker is cleared so an unattributed death scores nothing.
            ReadyToFight(world, bob);
            Assert.Equal(EntityId.None, bob.LastAttacker);
            world.Events.Clear();
            world.DamagePlayer(bob, 200f);
            Assert.Equal((0, 0, 1), (ada.FfaKills, bob.FfaKills, cy.FfaKills));
            Assert.Equal(EntityId.None, Assert.Single(world.Events.OfType<PlayerDiedEvent>()).KillerPlayer);
        }

        // --- kill limit -------------------------------------------------------------------------

        [Fact]
        public void ReachingDefaultKillLimit20_EndsMatchImmediatelyWithThatWinner_AndZeroXp()
        {
            var (world, ps) = NewFfaMatch(seed: 109, names: new[] { "ada", "bob" });
            var ada = ps[0];
            var bob = ps[1];
            int limit = RunModes.FfaKillLimit(Db);
            Assert.Equal(20, limit);

            for (int k = 1; k < limit; k++)
            {
                ReadyToFight(world, bob);
                world.DamagePlayer(bob, 200f, attacker: ada);
                Assert.Equal(k, ada.FfaKills);
                Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            }

            // 20th kill ends the match immediately.
            ReadyToFight(world, bob);
            world.Events.Clear();
            world.DamagePlayer(bob, 200f, attacker: ada);

            Assert.Equal(limit, ada.FfaKills);
            Assert.Equal(RunPhase.Results, world.Run.Phase);
            Assert.False(world.Run.SuddenDeath);
            Assert.False(world.GetGlobalState().SuddenDeath);
            Assert.NotNull(world.Run.Results);
            Assert.Equal(ada.Id, world.Run.Results!.Winner);
            Assert.Equal(RunOutcome.Victory, world.Run.Results.Outcome);
            var adaRow = world.Run.Results.Players.Single(r => r.Player == ada.Id);
            var bobRow = world.Run.Results.Players.Single(r => r.Player == bob.Id);
            Assert.Equal((ushort)limit, adaRow.Kills);
            Assert.Equal((ushort)0, bobRow.Kills);
            Assert.All(world.Run.Results.Players, r => Assert.Equal(0, r.Xp));
            var died = Assert.Single(world.Events.OfType<PlayerDiedEvent>());
            Assert.Equal((bob.Id, ada.Id), (died.Player, died.KillerPlayer));
            Assert.Single(world.Events.OfType<RunResultsEvent>());
        }

        [Fact]
        public void CannonBlastHittingKillLimitWithMultipleTargetsInRadius_EndsCleanlyAtExactLimit()
        {
            var limitOneDb = LoadWithBalance(s => s.Replace("\"ffaKillLimit\": 20", "\"ffaKillLimit\": 1"));
            var (world, ps) = NewFfaMatch(limitOneDb, seed: 111, names: new[] { "ada", "bob", "cy" });
            var ada = ps[0];
            var bob = ps[1];
            var cy = ps[2];

            // Stand on an open street with both bob and cy low HP inside the cannon blast radius.
            float sx = world.Map.PostOffice.SpawnPadX, sz = world.Map.PostOffice.SpawnPadZ;
            for (int tz = 2; tz < world.Map.Rows - 2; tz++)
            {
                int run = 0;
                for (int tx = 2; tx < world.Map.Cols - 2; tx++)
                {
                    if (world.Map.GetTile(tx, tz) == PerformativeMail.Sim.World.TileType.Street && !world.Map.IsNavBlocked(tx, tz))
                    {
                        if (++run >= 10) { sx = (tx - 8 + 0.5f) * SimConstants.TileSize; sz = (tz + 0.5f) * SimConstants.TileSize; goto found; }
                    }
                    else run = 0;
                }
            }
            found:
            SimDriver.Teleport(world.Map, ada, sx, sz);
            SimDriver.Teleport(world.Map, bob, sx + 5f, sz);
            SimDriver.Teleport(world.Map, cy, sx + 5.2f, sz);
            bob.Hp = 10f;
            cy.Hp = 10f;

            world.QueueInput(ada.Id, new PlayerInput
            {
                Seq = ada.LastQueuedSeq + 1,
                Yaw = PlayerInput.QuantizeYaw(-MathF.PI / 2f),
                Buttons = InputButtons.AltAttack,
            });
            for (int i = 0; i < SimConstants.TickRate && world.Run.Phase == RunPhase.Delivery; i++) world.Step();

            Assert.Equal(RunPhase.Results, world.Run.Phase);
            Assert.Equal(ada.Id, world.Run.Results!.Winner);
            Assert.Equal(1, ada.FfaKills);
            Assert.Empty(world.Shots);
        }

        // --- time-up with sole leader -----------------------------------------------------------

        [Fact]
        public void TimeUp_WithSoleLeader_EndsMatchImmediatelyWithThatWinner()
        {
            var fastDb = LoadWithBalance(s => s.Replace("\"ffaMatchSeconds\": 480", "\"ffaMatchSeconds\": 20"));
            var (world, ps) = NewFfaMatch(fastDb, seed: 113, names: new[] { "ada", "bob", "cy" });
            var ada = ps[0];
            var bob = ps[1];
            var cy = ps[2];

            world.DamagePlayer(ada, 200f, attacker: bob); // Bob = 1
            ReadyToFight(world, ada);
            world.DamagePlayer(cy, 200f, attacker: bob); // Bob = 2
            ReadyToFight(world, cy);
            world.DamagePlayer(bob, 200f, attacker: ada); // Ada = 1

            int left = (int)(world.Run.PhaseEndTick - world.Tick);
            Assert.True(left > 0);
            SimDriver.StepTicks(world, left - 1);
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);

            world.Step();
            Assert.Equal(RunPhase.Results, world.Run.Phase);
            Assert.False(world.Run.SuddenDeath);
            Assert.Equal(bob.Id, world.Run.Results!.Winner);
            Assert.Equal((ushort)2, world.Run.Results.Players.Single(r => r.Player == bob.Id).Kills);
            Assert.Equal((ushort)1, world.Run.Results.Players.Single(r => r.Player == ada.Id).Kills);
            Assert.Equal((ushort)0, world.Run.Results.Players.Single(r => r.Player == cy.Id).Kills);
            Assert.All(world.Run.Results.Players, r => Assert.Equal(0, r.Xp));
        }

        // --- time-up tie -> sudden death -> leader kill wins ------------------------------------

        [Fact]
        public void TimeUpTie_EntersSuddenDeath_NonLeaderKillContinues_SoleLeaderKillWins()
        {
            var fastDb = LoadWithBalance(s => s
                .Replace("\"ffaMatchSeconds\": 480", "\"ffaMatchSeconds\": 25")
                .Replace("\"ffaSuddenDeathSeconds\": 60", "\"ffaSuddenDeathSeconds\": 30"));
            var (world, ps) = NewFfaMatch(fastDb, seed: 127, names: new[] { "ada", "bob", "cy" });
            var ada = ps[0];
            var bob = ps[1];
            var cy = ps[2];

            // Ada=2, Bob=2, Cy=0 -> tied at top between Ada and Bob.
            for (int i = 0; i < 2; i++)
            {
                ReadyToFight(world, cy);
                world.DamagePlayer(cy, 200f, attacker: ada);
                ReadyToFight(world, cy);
                world.DamagePlayer(cy, 200f, attacker: bob);
            }
            Assert.Equal((2, 2, 0), (ada.FfaKills, bob.FfaKills, cy.FfaKills));

            // Advance to match clock expiry -> enters sudden death (stays Delivery, PhaseEndTick extended by ffaSuddenDeathSeconds).
            SimDriver.StepTicks(world, (int)(world.Run.PhaseEndTick - world.Tick));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.True(world.Run.SuddenDeath);
            Assert.True(world.GetGlobalState().SuddenDeath);
            Assert.Equal(world.Tick + SimConstants.SecondsToTicks(30.0), world.Run.PhaseEndTick);

            // Non-leader Cy scores 1 kill (2, 2, 1): still tied at top -> continues.
            ReadyToFight(world, ada);
            world.DamagePlayer(ada, 200f, attacker: cy);
            Assert.Equal((2, 2, 1), (ada.FfaKills, bob.FfaKills, cy.FfaKills));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.True(world.Run.SuddenDeath);

            // Non-leader Cy scores another kill (2, 2, 2): 3-way tie -> still continues.
            ReadyToFight(world, bob);
            world.DamagePlayer(bob, 200f, attacker: cy);
            Assert.Equal((2, 2, 2), (ada.FfaKills, bob.FfaKills, cy.FfaKills));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.True(world.Run.SuddenDeath);

            // Environmental death in sudden death changes nothing -> still continues.
            ReadyToFight(world, ada);
            world.DamagePlayer(ada, 200f);
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.True(world.Run.SuddenDeath);

            // One of the tied leaders (Ada) scores -> Ada=3 is now sole leader -> wins immediately!
            ReadyToFight(world, ada);
            ReadyToFight(world, bob);
            world.DamagePlayer(bob, 200f, attacker: ada);
            Assert.Equal(RunPhase.Results, world.Run.Phase);
            Assert.False(world.Run.SuddenDeath);
            Assert.False(world.GetGlobalState().SuddenDeath);
            Assert.Equal(ada.Id, world.Run.Results!.Winner);
            Assert.Equal((ushort)3, world.Run.Results.Players.Single(r => r.Player == ada.Id).Kills);
            Assert.Equal((ushort)2, world.Run.Results.Players.Single(r => r.Player == bob.Id).Kills);
            Assert.Equal((ushort)2, world.Run.Results.Players.Single(r => r.Player == cy.Id).Kills);
        }

        // --- sudden death timeout -> draw -------------------------------------------------------

        [Fact]
        public void SuddenDeathTimeout_WhileStillTied_EndsAsDrawWithNoWinner()
        {
            var fastDb = LoadWithBalance(s => s
                .Replace("\"ffaMatchSeconds\": 480", "\"ffaMatchSeconds\": 6")
                .Replace("\"ffaSuddenDeathSeconds\": 60", "\"ffaSuddenDeathSeconds\": 5"));
            var (world, ps) = NewFfaMatch(fastDb, seed: 131, names: new[] { "ada", "bob" });
            var ada = ps[0];
            var bob = ps[1];

            world.DamagePlayer(bob, 200f, attacker: ada);
            ReadyToFight(world, bob);
            world.DamagePlayer(ada, 200f, attacker: bob);
            Assert.Equal((1, 1), (ada.FfaKills, bob.FfaKills));

            // Match clock runs out -> enters sudden death.
            SimDriver.StepTicks(world, (int)(world.Run.PhaseEndTick - world.Tick));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.True(world.Run.SuddenDeath);

            // Sudden death clock runs out with nobody breaking the tie -> draw!
            int sdTicks = (int)(world.Run.PhaseEndTick - world.Tick);
            SimDriver.StepTicks(world, sdTicks - 1);
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            world.Step();

            Assert.Equal(RunPhase.Results, world.Run.Phase);
            Assert.False(world.Run.SuddenDeath);
            Assert.Equal(EntityId.None, world.Run.Results!.Winner);
            Assert.Equal((ushort)1, world.Run.Results.Players.Single(r => r.Player == ada.Id).Kills);
            Assert.Equal((ushort)1, world.Run.Results.Players.Single(r => r.Player == bob.Id).Kills);
            Assert.All(world.Run.Results.Players, r => Assert.Equal(0, r.Xp));
        }

        // --- playtest stopped-clock Continue ----------------------------------------------------

        [Fact]
        public void PlaytestStoppedClockContinue_UsesSameTimeUpLogic_SuddenDeathThenDraw_OrImmediateSoleLeaderWin()
        {
            var (world, ps) = NewFfaMatch(seed: 137, names: new[] { "ada", "bob" });
            var ada = ps[0];
            var bob = ps[1];
            world.SetPlaytest(ada, PlaytestFlags.NoTimer);
            Assert.True(world.ClockStopped);

            // Tied 0-0: first Continue enters sudden death (clock still held).
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, ada, SimRequest.ContinueRun(0), keepEvents: true));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.True(world.Run.SuddenDeath);

            // Second Continue while still tied ends sudden death as a draw -> Results.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, ada, SimRequest.ContinueRun(0), keepEvents: true));
            Assert.Equal(RunPhase.Results, world.Run.Phase);
            Assert.False(world.Run.SuddenDeath);
            Assert.Equal(EntityId.None, world.Run.Results!.Winner);

            // Return to lobby, start a new match, give Ada a 1-0 lead -> single Continue wins immediately!
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, ada, SimRequest.ContinueRun(0), keepEvents: true));
            Assert.Equal(RunPhase.Lobby, world.Run.Phase);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, ada, SimRequest.StartRun(0), keepEvents: true));
            SimDriver.StepTicks(world, (int)(world.Run.PhaseEndTick - world.Tick));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);

            world.DamagePlayer(bob, 200f, attacker: ada);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, ada, SimRequest.ContinueRun(0), keepEvents: true));
            Assert.Equal(RunPhase.Results, world.Run.Phase);
            Assert.Equal(ada.Id, world.Run.Results!.Winner);
        }

        // --- scores reset on new match / restart ------------------------------------------------

        [Fact]
        public void ScoresAndSuddenDeath_ResetOnReturnToLobby_RestartRun_AndNewMatch()
        {
            var fastDb = LoadWithBalance(s => s
                .Replace("\"ffaKillLimit\": 20", "\"ffaKillLimit\": 2")
                .Replace("\"ffaMatchSeconds\": 480", "\"ffaMatchSeconds\": 10"));
            var (world, ps) = NewFfaMatch(fastDb, seed: 139, names: new[] { "ada", "bob" });
            var ada = ps[0];
            var bob = ps[1];

            // Match 1: Ada gets 1 kill, Bob gets 1 kill, match clock expires -> sudden death.
            world.DamagePlayer(bob, 200f, attacker: ada);
            ReadyToFight(world, bob);
            world.DamagePlayer(ada, 200f, attacker: bob);
            SimDriver.StepTicks(world, (int)(world.Run.PhaseEndTick - world.Tick));
            Assert.True(world.Run.SuddenDeath);

            // Restart mid-sudden-death -> Lobby clears scores and SuddenDeath.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, ada, SimRequest.RestartRun(0), keepEvents: true));
            Assert.Equal(RunPhase.Lobby, world.Run.Phase);
            Assert.False(world.Run.SuddenDeath);
            Assert.Equal((0, 0), (ada.FfaKills, bob.FfaKills));

            // Match 2: Bob wins 2-0 -> Results -> Continue to Lobby -> Match 3 starts at 0-0.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, ada, SimRequest.StartRun(0), keepEvents: true));
            SimDriver.StepTicks(world, (int)(world.Run.PhaseEndTick - world.Tick));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.Equal((0, 0), (ada.FfaKills, bob.FfaKills));

            world.DamagePlayer(ada, 200f, attacker: bob);
            ReadyToFight(world, ada);
            world.DamagePlayer(ada, 200f, attacker: bob);
            Assert.Equal(RunPhase.Results, world.Run.Phase);
            Assert.Equal(bob.Id, world.Run.Results!.Winner);

            Assert.Equal(OpResult.Ok, SimDriver.Request(world, ada, SimRequest.ContinueRun(0), keepEvents: true));
            Assert.Equal(RunPhase.Lobby, world.Run.Phase);
            Assert.Equal((0, 0), (ada.FfaKills, bob.FfaKills));

            Assert.Equal(OpResult.Ok, SimDriver.Request(world, ada, SimRequest.StartRun(0), keepEvents: true));
            SimDriver.StepTicks(world, (int)(world.Run.PhaseEndTick - world.Tick));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.Equal((0, 0), (ada.FfaKills, bob.FfaKills));
            Assert.False(world.Run.SuddenDeath);
        }

        // --- co-op modes unaffected -------------------------------------------------------------

        [Theory]
        [InlineData(RunMode.Normal)]
        [InlineData(RunMode.Practice)]
        [InlineData(RunMode.Daily)]
        public void CoopModes_AreUnaffectedByFfaScoring_KillerPlayerIsNone_AndResultsWinnerIsNone(RunMode mode)
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 19, Raids = false, StartingKits = false });
            var host = world.AddPlayer("host")!;
            var guest = world.AddPlayer("guest")!;
            if (mode != RunMode.Normal)
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 19, mode), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, guest, SimRequest.SetReady(0, true), keepEvents: true));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);

            // Kill a raider -> increments co-op Kills, leaves FfaKills 0.
            var raider = world.SpawnEnemy(Db.Enemy("barbarian"), host.Move.X + 2f, host.Move.Z)!;
            world.DamageEnemy(raider, 9999f, host);
            Assert.Equal(1, host.Kills);
            Assert.Equal(0, host.FfaKills);

            // Player death in co-op emits KillerPlayer == None and never increments FfaKills.
            world.Events.Clear();
            world.DamagePlayer(guest, 9999f, (byte)Db.Enemy("barbarian").Index);
            var died = Assert.Single(world.Events.OfType<PlayerDiedEvent>());
            Assert.Equal(EntityId.None, died.KillerPlayer);
            Assert.Equal((0, 0), (host.FfaKills, guest.FfaKills));

            // Ending the run via Post Office fall keeps Winner == None, SuddenDeath == false, and co-op Kills in PlayerResult.
            world.DamagePostOffice(99999f, null);
            Assert.Equal(RunPhase.Results, world.Run.Phase);
            Assert.False(world.GetGlobalState().SuddenDeath);
            Assert.Equal(EntityId.None, world.Run.Results!.Winner);
            Assert.Equal((ushort)1, world.Run.Results.Players.Single(r => r.Player == host.Id).Kills);
        }

        // --- ADR-0006 zero per-tick allocations during sudden death -----------------------------

        [Collection(ZeroAllocationCollection.Name)]
        public class ZeroAllocation
        {
            [Fact]
            public void SuddenDeathSteadyStateTicks_AllocateZeroBytesPerTick()
            {
                var fastDb = LoadWithBalance(s => s
                    .Replace("\"ffaMatchSeconds\": 480", "\"ffaMatchSeconds\": 2")
                    .Replace("\"ffaSuddenDeathSeconds\": 60", "\"ffaSuddenDeathSeconds\": 60"));
                var (world, ps) = NewFfaMatch(fastDb, seed: 149, names: new[] { "ada", "bob" });
                SimDriver.Teleport(ps[0], world.Map.PostOffice.SpawnPadX, world.Map.PostOffice.SpawnPadZ);
                SimDriver.Teleport(ps[1], world.Map.PostOffice.SpawnPadX + 2f, world.Map.PostOffice.SpawnPadZ);

                // Advance into sudden death (0-0 tie).
                SimDriver.StepTicks(world, (int)(world.Run.PhaseEndTick - world.Tick));
                Assert.True(world.Run.SuddenDeath);
                Assert.Equal(RunPhase.Delivery, world.Run.Phase);

                // Warm up JIT and list capacities.
                for (int i = 0; i < 30; i++)
                {
                    world.Events.Clear();
                    world.Step();
                }

                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 300; i++)
                {
                    world.Events.Clear();
                    world.Step();
                }
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.Equal(0L, allocated);
            }
        }

        private sealed class OverrideBalanceSource : IContentSource
        {
            private readonly IContentSource _inner;
            private readonly string _balance;
            public OverrideBalanceSource(IContentSource inner, string balance) { _inner = inner; _balance = balance; }
            public string? ReadText(string relativePath) => relativePath == "balance.json" ? _balance : _inner.ReadText(relativePath);
            public IReadOnlyList<string> ListJson(string relativeDir) => _inner.ListJson(relativeDir);
        }
    }
}
