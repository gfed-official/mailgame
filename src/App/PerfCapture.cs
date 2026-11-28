using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using Godot;
using PerformativeMail.Sim;

namespace PerformativeMail.App
{
    /// <summary>
    /// "-- --perf-capture=DIR" (M5 story 3c; doc 07 §8 "client frame time ≤ 16.6 ms in a shift-5 raid", doc 12 M5
    /// "p99 frame time ≤ 20 ms during a shift-5 finale with a 400-tile factory"): with --bot, the local bot plays
    /// the finale while every frame is timed through the player's own camera and HUD, then a short tour of
    /// fixed viewpoints over the factory, the Post Office, the raid and the town is timed from above; the
    /// numbers go to DIR/perf.json and DIR/perf.md (tools/perf-compare.sh compares two). On a machine without a
    /// GPU (llvmpipe) the numbers only say "worked" and "better or worse than before": the report says which
    /// adapter drew them.
    /// </summary>
    public partial class PerfCapture : Node
    {
        public string Dir = "";
        public double Seconds = 60;
        /// <summary>The host's world (the capture is a host's).</summary>
        public SimWorld? Server;

        private const double WaitSeconds = 90;
        private const int ViewSettleFrames = 20, ViewFrames = 90;
        /// <summary>A software renderer takes a second or more a frame: fewer frames a view there.</summary>
        private int _settle = ViewSettleFrames, _frames = ViewFrames;

        private sealed class Series
        {
            public readonly List<double> FrameMs = new List<double>();
            public readonly List<double> DrawCalls = new List<double>(), Primitives = new List<double>(), Objects = new List<double>();
            public readonly List<double> SecondMax = new List<double>();
            public double BeltItemsDrawn, BeltItemsFar;
            private double _second, _secondMax;

            public void Add(double ms)
            {
                FrameMs.Add(ms);
                DrawCalls.Add(RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame));
                Primitives.Add(RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame));
                Objects.Add(RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalObjectsInFrame));
                _second += ms;
                _secondMax = Math.Max(_secondMax, ms);
                if (_second >= 1000)
                {
                    SecondMax.Add(_secondMax);
                    _second = _secondMax = 0;
                }
            }

            public Dictionary<string, object> Summary()
            {
                var sorted = FrameMs.OrderBy(x => x).ToList();
                double Pct(double p) => sorted.Count == 0 ? 0 : sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1)];
                return new Dictionary<string, object>
                {
                    ["frames"] = FrameMs.Count,
                    ["frameMeanMs"] = FrameMs.Count == 0 ? 0 : FrameMs.Average(),
                    ["frameP50Ms"] = Pct(0.50),
                    ["frameP95Ms"] = Pct(0.95),
                    ["frameP99Ms"] = Pct(0.99),
                    ["frameMaxMs"] = sorted.Count == 0 ? 0 : sorted[^1],
                    ["fpsMean"] = FrameMs.Count == 0 ? 0 : 1000.0 / FrameMs.Average(),
                    ["drawCallsMean"] = DrawCalls.Count == 0 ? 0 : DrawCalls.Average(),
                    ["primitivesMean"] = Primitives.Count == 0 ? 0 : Primitives.Average(),
                    ["objectsMean"] = Objects.Count == 0 ? 0 : Objects.Average(),
                    ["secondsOver20Ms"] = SecondMax.Count(m => m > 20),
                    ["worstSecondsMs"] = SecondMax.OrderByDescending(m => m).Take(5).ToList(),
                    ["beltItemsDrawnMean"] = FrameMs.Count == 0 ? 0 : BeltItemsDrawn / FrameMs.Count,
                    ["beltSegmentsFarMean"] = FrameMs.Count == 0 ? 0 : BeltItemsFar / FrameMs.Count,
                };
            }
        }

        private readonly struct View
        {
            public readonly string Name;
            public readonly Vector3 Eye, Target;
            public View(string name, Vector3 eye, Vector3 target) { Name = name; Eye = eye; Target = target; }
        }

        private enum Stage { Waiting, Finale, Views, Done }

        private GameScreen _screen = null!;
        private Stage _stage;
        private double _waited, _captured;
        private ulong _lastUsec;
        private readonly Series _finale = new Series();
        private readonly List<(View View, Series Series)> _views = new List<(View, Series)>();
        private int _viewIndex, _viewFrame;
        private Camera3D? _camera;
        private string _why = "";
        private bool _uncapped;

        public void Setup(GameScreen screen)
        {
            _screen = screen;
            DirAccess.MakeDirRecursiveAbsolute(Dir);
        }

        public override void _Process(double delta)
        {
            if (!_uncapped)
            {
                // A frame time under a cap is the cap: the bot's 60 fps limit and vsync are off while it measures.
                _uncapped = true;
                Engine.MaxFps = 0;
                DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            }
            ulong now = Time.GetTicksUsec();
            double ms = _lastUsec == 0 ? 0 : (now - _lastUsec) / 1000.0;
            _lastUsec = now;
            switch (_stage)
            {
                case Stage.Waiting:
                    _waited += delta;
                    // The finale: the Delivery under way, its factory up and the raid in.
                    var w = Server;
                    bool ready = w != null && w.Run.Phase == Sim.Run.RunPhase.Delivery
                        && (w.Settings.Factory == null || w.FactoryTiles > 0)
                        && w.Enemies.Count >= Math.Min(30, w.Settings.RaidersAlive > 0 ? w.Settings.RaidersAlive : 5);
                    if (ready || _waited > WaitSeconds)
                    {
                        _why = ready ? "the finale" : $"what there was after {WaitSeconds:0} s";
                        GD.Print($"[perf] capturing {Seconds:0} s of {_why}");
                        _stage = Stage.Finale;
                    }
                    break;
                case Stage.Finale:
                    if (ms <= 0) break;
                    _finale.Add(ms);
                    _finale.BeltItemsDrawn += _screen.BeltItems.Drawn;
                    _finale.BeltItemsFar += _screen.BeltItems.FarSegments;
                    _captured += ms / 1000.0;
                    if (_captured >= Seconds) StartViews();
                    break;
                case Stage.Views:
                    StepViews(ms);
                    break;
            }
        }

        private void StartViews()
        {
            _stage = Stage.Views;
            var w = Server;
            if (w == null) { Finish(); return; }
            var po = w.Map.PostOffice.Rect;
            var poc = new Vector3(po.CenterX, 0f, po.CenterZ);
            // The factory: its ring nearest the Post Office, where it is built thickest.
            Vector3 factory = poc;
            float nearest = float.MaxValue;
            foreach (var r in w.Belts.Segments)
            {
                if (r.Next != r) continue;
                var at = new Vector3((r.Head % w.Map.Cols + 0.5f) * 2f, 0f, (r.Head / w.Map.Cols + 0.5f) * 2f);
                float d = at.DistanceSquaredTo(poc);
                if (d < nearest) { nearest = d; factory = at; }
            }
            Vector3 raid = poc;
            if (w.Enemies.Count > 0)
            {
                raid = Vector3.Zero;
                foreach (var e in w.Enemies) raid += new Vector3(e.X, 0f, e.Z);
                raid /= w.Enemies.Count;
            }
            var views = new[]
            {
                new View("factory_near", factory + new Vector3(-12f, 6f, -12f), factory),
                new View("factory_far", factory + new Vector3(-70f, 25f, -70f), factory),
                new View("post_office", poc + new Vector3(0f, 1.6f, 14f), poc),
                new View("raid", raid + new Vector3(-10f, 4f, -10f), raid),
                new View("above", poc + new Vector3(0f, 120f, 60f), poc),
            };
            foreach (var v in views) _views.Add((v, new Series()));
            _camera = new Camera3D { Name = "PerfCamera", Fov = 75f, Near = 0.05f, Far = 4000f };
            AddChild(_camera);
            _camera.Current = true;
            if ((RenderingServer.GetVideoAdapterName() ?? "").Contains("llvmpipe", StringComparison.OrdinalIgnoreCase)) { _settle = 4; _frames = 15; }
            _viewIndex = 0;
            _viewFrame = 0;
        }

        private void StepViews(double ms)
        {
            if (_viewIndex >= _views.Count) { Finish(); return; }
            var (view, series) = _views[_viewIndex];
            if (_viewFrame == 0) _camera!.LookAtFromPosition(view.Eye, view.Target, Vector3.Up);
            _viewFrame++;
            if (_viewFrame > _settle && ms > 0)
            {
                series.Add(ms);
                series.BeltItemsDrawn += _screen.BeltItems.Drawn;
                series.BeltItemsFar += _screen.BeltItems.FarSegments;
            }
            if (_viewFrame >= _settle + _frames)
            {
                _viewIndex++;
                _viewFrame = 0;
            }
        }

        private void Finish()
        {
            if (_stage == Stage.Done) return;
            _stage = Stage.Done;
            string adapter = RenderingServer.GetVideoAdapterName() ?? "";
            bool software = adapter.Contains("llvmpipe", StringComparison.OrdinalIgnoreCase) || adapter.Contains("software", StringComparison.OrdinalIgnoreCase);
            var size = GetViewport().GetVisibleRect().Size;
            var w = Server;
            var result = new Dictionary<string, object>
            {
                ["adapter"] = adapter,
                ["vendor"] = RenderingServer.GetVideoAdapterVendor() ?? "",
                ["renderer"] = RenderingServer.GetCurrentRenderingDriverName() + " / " + RenderingServer.GetCurrentRenderingMethod(),
                ["softwareRenderer"] = software,
                ["note"] = software ? "drawn by a software renderer: frame times are a relative guide only, not a measure of any GPU target" : "",
                ["resolution"] = $"{size.X:0}x{size.Y:0}",
                ["low"] = Client.Presentation.WorldView.Cheap,
                ["beltLod"] = Client.Presentation.BeltItemsView.LodEnabled,
                ["capped"] = "none: max fps 0, vsync off while measuring",
                ["scenario"] = w == null ? "" : $"{w.Map.Name}, shift {w.Run.Shift}, {w.Players.Count} players, {w.FactoryTiles} belt tiles, {w.Belts.ItemCount} belt items, {w.Enemies.Count} raiders at the end; captured {_why}",
                ["videoMemoryMB"] = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed) / 1048576.0,
                ["textureMemoryMB"] = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TextureMemUsed) / 1048576.0,
                ["finale"] = _finale.Summary(),
            };
            var views = new Dictionary<string, object>();
            foreach (var (view, series) in _views) views[view.Name] = series.Summary();
            result["views"] = views;
            string json = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
            using (var f = FileAccess.Open($"{Dir}/perf.json", FileAccess.ModeFlags.Write)) f?.StoreString(json);

            var md = new StringBuilder();
            md.AppendLine("# Client perf capture\n");
            md.AppendLine($"- adapter: {adapter} ({result["renderer"]}), {result["resolution"]}{(Client.Presentation.WorldView.Cheap ? ", --low" : "")}{(Client.Presentation.BeltItemsView.LodEnabled ? "" : ", --no-belt-lod")}");
            if (software) md.AppendLine("- **software renderer (llvmpipe): these frame times only show the capture works and compare runs on the same machine; they say nothing of doc 07 §8 / doc 12 M5's GPU targets**");
            md.AppendLine($"- scenario: {result["scenario"]}");
            md.AppendLine(FormattableString.Invariant($"- video memory {(double)result["videoMemoryMB"]:0} MB, textures {(double)result["textureMemoryMB"]:0} MB"));
            md.AppendLine();
            md.AppendLine("| Part | Frames | Mean ms | p50 | p95 | p99 | Max | Draw calls | Primitives | Objects | Seconds with a frame > 20 ms | Belt items drawn |");
            md.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|");
            void Row(string name, Dictionary<string, object> s) => md.AppendLine(FormattableString.Invariant(
                $"| {name} | {s["frames"]} | {(double)s["frameMeanMs"]:0.0} | {(double)s["frameP50Ms"]:0.0} | {(double)s["frameP95Ms"]:0.0} | {(double)s["frameP99Ms"]:0.0} | {(double)s["frameMaxMs"]:0.0} | {(double)s["drawCallsMean"]:0} | {(double)s["primitivesMean"]:0} | {(double)s["objectsMean"]:0} | {s["secondsOver20Ms"]} | {(double)s["beltItemsDrawnMean"]:0} |"));
            Row("finale (the player's view)", (Dictionary<string, object>)result["finale"]);
            foreach (var kv in views) Row(kv.Key, (Dictionary<string, object>)kv.Value);
            md.AppendLine();
            md.AppendLine("Targets (judged on a mid-range GPU at 1080p, not here): doc 07 §8 frame ≤ 16.6 ms in a shift-5 raid; doc 12 M5 p99 ≤ 20 ms in a shift-5 finale with a 400-tile factory.");
            using (var f = FileAccess.Open($"{Dir}/perf.md", FileAccess.ModeFlags.Write)) f?.StoreString(md.ToString());
            var fin = (Dictionary<string, object>)result["finale"];
            GD.Print(FormattableString.Invariant($"[perf] finale: {fin["frames"]} frames, mean {(double)fin["frameMeanMs"]:0.0} ms, p99 {(double)fin["frameP99Ms"]:0.0} ms on {adapter}; {Dir}/perf.json, {Dir}/perf.md"));
            GD.Print("PERF OK");
            GetTree().Quit(0);
        }
    }
}
