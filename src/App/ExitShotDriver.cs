using System.Collections.Generic;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.App
{
    /// <summary>
    /// Triggered by <c>--exit-shot</c> (optionally <c>--shift=15</c>, <c>--shots=DIR</c>): starts at an exit shift, saves the
    /// boss with its health bar, its call for help, EXIT OPEN, the vote at Payday and the Results, checks that the
    /// panels stay on the screen, prints <c>SHOTS OK</c> and quits.
    /// </summary>
    public partial class ExitShotDriver : Node
    {
        public string? ShotDir;
        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private int _step, _frames;

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            _session.FixedTicksPerFrame = 1;
            if (!string.IsNullOrWhiteSpace(ShotDir)) DirAccess.MakeDirRecursiveAbsolute(ShotDir);
        }

        private void Check(bool ok, string failure) { if (!ok) _failures.Add(failure); }

        private void Next(string shot)
        {
            if (!string.IsNullOrWhiteSpace(ShotDir)) Harness.SaveFrame(this, $"{ShotDir}/{shot}.png");
            _step++;
            _frames = 0;
        }

        private void Finish()
        {
            SetProcess(false);
            Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
        }

        public override void _Process(double delta)
        {
            var client = _session.Client;
            var world = client.World;
            var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal) return;
            var player = server.GetPlayer(world.LocalId);
            if (player == null) return;
            player.Hp = player.MaxHp;
            if (++_frames > 600) { _failures.Add($"step {_step} timed out in {world.Global.Phase}, exit {world.Global.Exit}"); Finish(); return; }
            var boss = server.Boss;
            if (boss != null)
            {
                // Beside it, looking up at it.
                player.Move.X = boss.X - 7f;
                player.Move.Z = boss.Z;
                ViewRay.Aim(world.Local, boss.X, world.Map.HeightAt(boss.X, boss.Z) + 2.2f, boss.Z, out client.Input.YawRadians, out client.Input.PitchRadians);
            }
            var bar = _screen.Hud.BossBar;
            switch (_step)
            {
                case 0:
                    if (boss == null || boss.X > 62f && _frames < 90 || _frames < 30 || world.Boss == null) return;
                    Check(bar.Visible, "no health bar for the boss");
                    Next("exit-boss");
                    return;
                case 1:
                    if (_frames == 2) server.DamageEnemy(boss!, boss!.MaxHp * 0.4f, player);
                    if (_frames < 30) return;
                    Check(server.Enemies.Count > 1, "nobody came to the boss's help");
                    Next("exit-boss-help");
                    return;
                case 2:
                    if (_frames == 2) server.DamageEnemy(boss!, 99999f, player);
                    if (_frames < 24) return;
                    Check(!bar.Visible, "the health bar outlived the boss");
                    Check(world.Global.Exit == ExitState.Open, $"the exit is {world.Global.Exit}");
                    Next("exit-open");
                    return;
                case 3:
                    if (_frames == 2) server.Run.PhaseEndTick = server.Tick + 1;
                    if (_frames < 90) return;
                    Check(world.ExitVoteVisible, "no vote at Payday");
                    var card = _screen.Hud.Overlay.GetGlobalRect();
                    Check(_screen.Hud.GetViewportRect().Encloses(card), $"the vote's card {card} runs off the screen");
                    Next("exit-vote");
                    return;
                case 4:
                    if (_frames == 2) Check(client.PressExitKey(0), "[1] did not vote");
                    if (_frames < 90) return;
                    Check(world.Results?.Outcome == RunOutcome.Victory, $"left with {world.Results?.Outcome}");
                    Next("exit-results");
                    return;
                default:
                    if (_frames > 5) Finish();
                    return;
            }
        }
    }
}
