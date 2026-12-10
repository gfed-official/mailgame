using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Client.Menu;
using PerformativeMail.Client.Meta;
using PerformativeMail.Client.UI;

namespace PerformativeMail.App
{
    /// <summary>
    /// Opt-in harness <c>--fps-cap-shot --settings=FILE --shots=DIR</c>: opens Main Menu &gt; Settings, presses the
    /// FPS cap "&gt;" button once (Unlimited -> 30), measures the real frame rate over a few seconds by counting
    /// frames against the wall clock, saves screenshots, and with <c>--fps-cap-check</c> only reports what boot
    /// applied from the stored file (for the restart check).
    /// </summary>
    public partial class FpsCapShotDriver : Node
    {
        private const double MeasureSeconds = 4.0;

        public string ShotDir = "";
        public bool CheckOnly;
        public SettingsTracker Settings = null!;
        public MainMenuController Menu = null!;
        public MainMenuPanel Panel = null!;

        private int _phase;
        private int _frames;
        private int _measuredFrames;
        private ulong _measureStartUsec;
        private readonly List<string> _failures = new List<string>();

        public override void _Process(double delta)
        {
            _frames++;
            switch (_phase)
            {
                case 0:
                    if (_frames < 30) return;
                    GD.Print($"[fpscap] boot: stored fps cap {GameSettings.FpsCapLabel(Settings.Settings.FpsCap)}, Engine.MaxFps {Engine.MaxFps}, vsync {DisplayServer.WindowGetVsyncMode()}");
                    if (CheckOnly)
                    {
                        if (Settings.Settings.FpsCap != 30) _failures.Add($"stored fps cap is {Settings.Settings.FpsCap}, expected 30");
                        if (Engine.MaxFps != 30) _failures.Add($"Engine.MaxFps is {Engine.MaxFps}, expected 30");
                        StartMeasure(2);
                        return;
                    }
                    Menu.OpenSettings();
                    _phase = 1;
                    _frames = 0;
                    return;

                case 1:
                    if (_frames < 10) return;
                    Shot("01-settings-before");
                    var next = FindButton(Panel, "FpsCapNext");
                    if (next == null) { _failures.Add("FPS cap > button not found"); Finish(); return; }
                    next.EmitSignal(BaseButton.SignalName.Pressed);
                    GD.Print($"[fpscap] pressed FPS cap >: stored {GameSettings.FpsCapLabel(Settings.Settings.FpsCap)}, Engine.MaxFps {Engine.MaxFps}");
                    if (Settings.Settings.FpsCap != 30) _failures.Add($"after one > press stored fps cap is {Settings.Settings.FpsCap}, expected 30");
                    if (Engine.MaxFps != 30) _failures.Add($"after one > press Engine.MaxFps is {Engine.MaxFps}, expected 30");
                    _phase = 3;
                    _frames = 0;
                    return;

                case 3:
                    if (_frames < 10) return;
                    Shot("02-settings-cap-30");
                    StartMeasure(4);
                    return;

                case 2:
                case 4:
                    _measuredFrames++;
                    double elapsed = (Time.GetTicksUsec() - _measureStartUsec) / 1_000_000.0;
                    if (elapsed < MeasureSeconds) return;
                    double fps = _measuredFrames / elapsed;
                    GD.Print($"[fpscap] measured {fps:0.0} fps over {elapsed:0.00} s ({_measuredFrames} frames), Engine.GetFramesPerSecond {Engine.GetFramesPerSecond():0.0}, Engine.MaxFps {Engine.MaxFps}");
                    if (fps < 25 || fps > 33) _failures.Add($"measured {fps:0.0} fps, expected about 30");
                    Shot(_phase == 2 ? "03-restart-check" : "03-after-measure");
                    Finish();
                    return;
            }
        }

        private void StartMeasure(int phase)
        {
            _phase = phase;
            _measuredFrames = 0;
            _measureStartUsec = Time.GetTicksUsec();
        }

        private void Shot(string name)
        {
            DirAccess.MakeDirRecursiveAbsolute(ShotDir);
            string path = $"{ShotDir}/{name}.png";
            Harness.SaveFrame(this, path);
            GD.Print($"[fpscap] saved {path}");
        }

        private void Finish()
        {
            _phase = 9;
            if (_failures.Count == 0) GD.Print("[fpscap] FPSCAP OK");
            else foreach (string f in _failures) GD.PrintErr("[fpscap] FPSCAP FAIL: " + f);
            GetTree().Quit(_failures.Count == 0 ? 0 : 1);
        }

        private static BaseButton? FindButton(Node root, string name)
        {
            foreach (Node child in root.GetChildren())
            {
                if (child is BaseButton b && b.Name == name) return b;
                var found = FindButton(child, name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
