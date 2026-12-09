using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Players;

namespace PerformativeMail.App
{
    /// <summary>
    /// Triggered by <c>--windup-shot</c> (optionally with <c>--shots=DIR</c>): places the host on
    /// Test Street (Larch Lane) in Delivery, spawns a provoked Horned Giant and then a Raider close
    /// ahead targeting the local player, waits until each is ~65% through its reliable
    /// <see cref="EnemyWindupEvent"/> wind-up, saves <c>windup-giant.png</c> and
    /// <c>windup-raider.png</c>, prints <c>SHOTS OK</c>, and quits.
    /// </summary>
    public partial class WindupShotDriver : Node
    {
        private enum Step
        {
            SetupGiant,
            WaitGiantWindup,
            SaveGiant,
            SetupRaider,
            WaitRaiderWindup,
            SaveRaider,
            Done,
        }

        private const float GiantTriggerX = 22.0f, GiantViewX = 18.9f, GiantX = 24.5f, LaneZ = 28.0f;
        private const float RaiderTriggerX = 26.0f, RaiderViewX = 25.0f, RaiderViewZ = 28.75f, RaiderX = 27.6f;
        private const int MaxStepFrames = 300;

        public string? ShotDir;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private Step _step = Step.SetupGiant;
        private int _frames;
        private Enemy? _giant, _raider;
        private ushort _giantId, _raiderId;
        private bool _giantSteppedBack, _raiderSteppedBack;

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            // One sim tick per rendered frame so we land squarely at 60–70% of the 12-tick wind-up.
            _session.FixedTicksPerFrame = 1;
            if (!string.IsNullOrWhiteSpace(ShotDir)) DirAccess.MakeDirRecursiveAbsolute(ShotDir);
        }

        private void Check(bool ok, string failure)
        {
            if (!ok) _failures.Add(failure);
        }

        private void Advance(Step next)
        {
            _step = next;
            _frames = 0;
        }

        private void SaveShot(string name)
        {
            if (string.IsNullOrWhiteSpace(ShotDir)) return;
            string path = $"{ShotDir}/{name}.png";
            Harness.SaveFrame(this, path);
            GD.Print($"[windup-shot] saved {path}");
        }

        private static void KeepAliveAndTargetable(Player player)
        {
            player.Hp = player.MaxHp;
            player.ProtectedUntilTick = 0;
            player.ProtectedInYard = false;
            player.ProtectedAtPark = false;
        }

        private static bool WindupProgress(ClientWorld world, ushort enemyId, double tickFraction, out EnemyWindup windup, out float progress)
        {
            progress = -1f;
            if (!world.EnemyWindups.TryGetValue(enemyId, out windup)) return false;
            double nowTick = world.Paused ? world.ServerTick : world.ServerTick + tickFraction;
            double span = Math.Max(1.0, (double)(windup.StrikeTick - windup.StartTick));
            double afterTicks = nowTick - windup.StrikeTick;
            if (afterTicks >= 0.0) return false;
            progress = (float)Math.Clamp((nowTick - windup.StartTick) / span, 0.0, 0.999);
            return true;
        }

        public override void _Process(double delta)
        {
            if (_step == Step.Done) return;
            var client = _session.Client;
            var world = client.World;
            var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal) return;
            var hud = _screen.Hud;
            var player = server.GetPlayer(world.LocalId);
            if (player == null) return;
            KeepAliveAndTargetable(player);
            hud.Refresh();

            if (++_frames > MaxStepFrames)
            {
                _failures.Add($"step {_step} timed out (tick {world.ServerTick}, enemies {world.Enemies.Count}, windups {world.EnemyWindups.Count})");
                _step = Step.Done;
                Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                return;
            }

            switch (_step)
            {
                case Step.SetupGiant:
                {
                    player.Move.X = GiantTriggerX;
                    player.Move.Z = LaneZ;
                    float gy = world.Map.HeightAt(GiantX, LaneZ);
                    ViewRay.Aim(world.Local, GiantX, gy + 1.35f, LaneZ, out client.Input.YawRadians, out client.Input.PitchRadians);
                    if (_frames < 8 || MathF.Abs(world.Local.X - GiantTriggerX) > 0.3f) return;

                    var giant = server.SpawnEnemy(_session.Content.Enemy("giant"), GiantX, LaneZ);
                    if (giant == null)
                    {
                        _failures.Add("could not spawn Horned Giant");
                        Advance(Step.Done);
                        Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                        return;
                    }
                    // Provoke the siege giant directly so it targets the player without cluttering its HP bar.
                    giant.ProvokedBy = player.Id;
                    giant.ProvokedUntilTick = server.Tick + 300;
                    giant.RepathTick = server.Tick;
                    _giant = giant;
                    _giantId = (ushort)giant.Id.Counter;
                    _giantSteppedBack = false;
                    Advance(Step.WaitGiantWindup);
                    return;
                }

                case Step.WaitGiantWindup:
                {
                    if (_giant != null)
                    {
                        _giant.ProvokedBy = player.Id;
                        _giant.ProvokedUntilTick = server.Tick + 300;
                    }
                    bool inWindup = WindupProgress(world, _giantId, client.TickFraction, out var windup, out float progress);
                    if (inWindup && !_giantSteppedBack)
                    {
                        // Step cleanly outside the Giant's 2.9 m ground ring so both ring and raised arms frame cleanly.
                        player.Move.X = GiantViewX;
                        player.Move.Z = LaneZ;
                        _giantSteppedBack = true;
                    }
                    float tx = inWindup ? windup.X : GiantX;
                    float tz = inWindup ? windup.Z : LaneZ;
                    float gy = world.Map.HeightAt(tx, tz);
                    ViewRay.Aim(world.Local, tx, gy + 1.35f, tz, out client.Input.YawRadians, out client.Input.PitchRadians);

                    if (!inWindup || progress < 0.60f || progress > 0.78f) return;
                    if (MathF.Abs(world.Local.X - GiantViewX) > 0.35f) return;
                    if (_screen.Enemies.ModelOf(_giantId) != "Giant") return;
                    Check(windup.Kind == EnemyWindupKind.Heavy, $"expected Heavy windup for Giant, got {windup.Kind}");
                    Check(windup.Reach > 2.5f, $"expected Giant reach > 2.5 m, got {windup.Reach:0.00}");
                    SaveShot("windup-giant");
                    Advance(Step.SaveGiant);
                    return;
                }

                case Step.SaveGiant:
                {
                    // Wait one frame for FramePostDraw to write windup-giant.png, then remove the Giant far off-street
                    // so its loot / perk drops do not pop up in the Raider shot.
                    if (_frames < 2) return;
                    if (_giant != null && _giant.Hp > 0f)
                    {
                        _giant.X = 2f;
                        _giant.Z = 2f;
                        server.DamageEnemy(_giant, 99999f, null);
                    }
                    _giant = null;
                    Advance(Step.SetupRaider);
                    return;
                }

                case Step.SetupRaider:
                {
                    player.Move.X = RaiderTriggerX;
                    player.Move.Z = LaneZ;
                    float gy = world.Map.HeightAt(RaiderX, LaneZ);
                    ViewRay.Aim(world.Local, RaiderX, gy + 1.1f, LaneZ, out client.Input.YawRadians, out client.Input.PitchRadians);
                    if (_frames < 10 || MathF.Abs(world.Local.X - RaiderTriggerX) > 0.3f) return;

                    var raider = server.SpawnEnemy(_session.Content.Enemy("barbarian"), RaiderX, LaneZ);
                    if (raider == null)
                    {
                        _failures.Add("could not spawn Raider");
                        Advance(Step.Done);
                        Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                        return;
                    }
                    _raider = raider;
                    _raiderId = (ushort)raider.Id.Counter;
                    _raiderSteppedBack = false;
                    Advance(Step.WaitRaiderWindup);
                    return;
                }

                case Step.WaitRaiderWindup:
                {
                    bool inWindup = WindupProgress(world, _raiderId, client.TickFraction, out var windup, out float progress);
                    if (inWindup && !_raiderSteppedBack)
                    {
                        // Step just outside the Raider's 1.9 m club reach at a slight 3/4 dodge angle so the raised club reads clearly.
                        player.Move.X = RaiderViewX;
                        player.Move.Z = RaiderViewZ;
                        _raiderSteppedBack = true;
                    }
                    float tx = inWindup ? windup.X : RaiderX;
                    float tz = inWindup ? windup.Z : LaneZ;
                    float gy = world.Map.HeightAt(tx, tz);
                    ViewRay.Aim(world.Local, tx, gy + 1.25f, tz, out client.Input.YawRadians, out client.Input.PitchRadians);

                    if (!inWindup || progress < 0.60f || progress > 0.78f) return;
                    if (MathF.Abs(world.Local.X - RaiderViewX) > 0.35f || MathF.Abs(world.Local.Z - RaiderViewZ) > 0.35f) return;
                    if (_screen.Enemies.ModelOf(_raiderId) != "Raider") return;
                    Check(windup.Kind == EnemyWindupKind.Melee, $"expected Melee windup for Raider, got {windup.Kind}");
                    SaveShot("windup-raider");
                    Advance(Step.SaveRaider);
                    return;
                }

                case Step.SaveRaider:
                {
                    if (_frames < 2) return;
                    if (_raider != null && _raider.Hp > 0f) server.DamageEnemy(_raider, 99999f, null);
                    _raider = null;
                    _step = Step.Done;
                    Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ", delaySeconds: 0.15);
                    return;
                }
            }
        }
    }
}
