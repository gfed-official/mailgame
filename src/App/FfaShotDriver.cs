using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.InputHandling;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.App
{
    /// <summary>
    /// Flag-gated two-client verification and screenshot driver for Free-for-All (FFA-001..005).
    /// Host (<c>--ffa-shot [--port=N --wait-players=2] --shots=DIR</c>):
    /// 1. waits for 2 players in Lobby, toggles FFA (<see cref="ClientRuntime.ToggleFfa"/>), verifies
    ///    the Lobby plate <c>"Free-for-All · mail cannon"</c> (<c>ffa-lobby.png</c>), starts the run
    ///    with the stopped-clock playtest flag, waits through Generating and the 5 s countdown into
    ///    <see cref="RunPhase.Delivery"/> (<c>ffa-match.png</c>);
    /// 2. places host and guest 6 m apart on open, flat, walkable land searched deterministically
    ///    outward from the host's spawn, waits for protection to clear, faces the host at the guest,
    ///    ensures cannon ammo (Small Packages), and holds the guest still;
    /// 3. fires the mail cannon through the real <see cref="InputButtons.AltAttack"/> input path three
    ///    times, asserting exact guest HP 100 -&gt; 60 (<c>ffa-hit1</c> / <c>ffa-guest-hit1</c>) -&gt; 20
    ///    (<c>ffa-hit2</c>) -&gt; knocked out (<c>ffa-ko</c> / <c>ffa-guest-ko</c>,
    ///    <see cref="PlayerDiedEvent.KillerPlayer"/> == host), plus kill feed (<c>ffa-feed</c>) and
    ///    respawn countdown (<c>ffa-respawn-countdown</c>);
    /// 4. verifies guest respawn after <c>ffaRespawnSeconds</c> (3 s) with HP 100, spawn protection
    ///    (~2 s, <see cref="Player.ProtectedUntilTick"/>), at a precomputed FFA spawn point
    ///    (<c>ffa-respawn</c> / <c>ffa-guest-respawn</c>);
    /// 5. verifies kill credit (host <see cref="Player.FfaKills"/> == 1, guest 0, client saw
    ///    <see cref="PlayerDiedEvent.KillerPlayer"/> == host), top plate (<c>ffa-score</c>, <c>ffa-plate</c>),
    ///    and Tab-held live scoreboard (<c>ffa-tab</c>);
    /// 6. ends the match through stopped-clock host Continue (<see cref="ClientRuntime.PressGo"/> -&gt;
    ///    <c>EndFfaMatch</c> time-up path) to <see cref="RunPhase.Results"/>, asserts winner == host,
    ///    <see cref="HudText.FfaRankingLines"/>, and hidden Post Office HP tracker, Postal Rank tracker,
    ///    and gold readout (<c>ffa-results</c> / <c>ffa-guest-results</c>).
    /// Guest (<c>--ffa-guest --join=127.0.0.1:N --shots=DIR</c>) holds still facing the host and
    /// captures/verifies the guest-side hit, KO, respawn countdown, respawn, and Results views.
    /// </summary>
    public partial class FfaShotDriver : Node
    {
        private enum HostStep
        {
            WaitPlayers,
            WaitFfaLobby,
            LobbyFlush,
            WaitMatch,
            MatchFlush,
            PlacePlayers,
            WaitPlacement,
            WaitGuestReady,
            FireHit1,
            WaitHit1,
            Hit1Flush,
            FireHit2,
            WaitHit2,
            Hit2Flush,
            FireHit3,
            WaitKo,
            FeedShot,
            FeedFlush,
            WaitRespawn,
            RespawnShot,
            RespawnFlush,
            ScoreCheck,
            ScoreFlush,
            PlateShot,
            PlateFlush,
            TabShot,
            TabFlush,
            EndMatch,
            WaitResults,
            ResultsFlush,
            WaitGuestResults,
            Done,
        }

        private enum GuestStep
        {
            WaitHostPlaced,
            ReadyCombat,
            WaitHit1,
            Hit1Flush,
            WaitKo,
            WaitRespawnCountdown,
            CountdownFlush,
            WaitRespawn,
            RespawnFlush,
            WaitResults,
            ResultsFlush,
            Done,
        }

        private const int MaxStepFrames = 1800;
        private const int MaxWaitFrames = 60 * 180;
        private const int FlushFrames = 4;
        private const float SegmentDistance = 6.0f;
        private const uint DriverAmmoMailIdBase = 0xD1000000u;

        private static readonly string[] SignalFiles =
        {
            "ffa-host-placed",
            "ffa-guest-ready-combat",
            "ffa-guest-hit1-done",
            "ffa-guest-ko-done",
            "ffa-guest-respawn-done",
            "ffa-host-results-ready",
            "ffa-guest-results-done",
        };

        public string? ShotDir;
        public int WaitPlayers = 2;
        public bool Guest;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private readonly HudBounds _hudBounds = new HudBounds();

        private HostStep _hostStep = HostStep.WaitPlayers;
        private GuestStep _guestStep = GuestStep.WaitHostPlaced;
        private int _frames;
        private int _settled;
        private uint _ammoSeq;

        private bool _sawGenerating;
        private bool _sawCountdown;
        private bool _startSent;
        private bool _continueSent;

        private EntityId _guestId;
        private float _hostX, _hostZ, _guestX, _guestZ;
        private float _hostAimYaw, _guestAimYaw;
        private int _ammoBeforeShot;
        private int _blastsBeforeShot;
        private int _clientBlastCount;

        private PlayerDiedEvent? _hostDiedEvent;
        private PlayerRespawnedEvent? _hostRespawnEvent;
        private uint _koTick;
        private uint _expectedRespawnTick;
        private bool _respawnAsserted;

        private PlayerDiedEvent? _guestDiedEvent;
        private PlayerRespawnedEvent? _guestRespawnEvent;
        private string _guestInitialKoBanner = "";
        private float _guestPlacedHostX, _guestPlacedHostZ, _guestPlacedX, _guestPlacedZ;

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            session.Client.EventReceived += OnClientEvent;
            if (!string.IsNullOrWhiteSpace(ShotDir))
            {
                DirAccess.MakeDirRecursiveAbsolute(ShotDir);
                if (!Guest)
                {
                    foreach (string name in SignalFiles) TryDelete(SignalPath(name));
                }
            }
        }

        public override void _Ready() => GetTree().ProcessFrame += CheckHudBounds;

        public override void _ExitTree()
        {
            if (IsInsideTree() && GetTree() != null) GetTree().ProcessFrame -= CheckHudBounds;
            if (_session?.Client != null) _session.Client.EventReceived -= OnClientEvent;
        }

        private void CheckHudBounds()
        {
            bool done = Guest ? _guestStep == GuestStep.Done : _hostStep == HostStep.Done;
            var world = _session?.Client.World;
            if (done || world == null || !world.HasLocal || _screen == null || !_screen.IsInsideTree()
                || _screen.World.Map != world.Map || _screen.Hud == null || !_screen.Hud.IsInsideTree())
                return;
            if (_screen.Hud.GetParent() is Node uiLayer) _hudBounds.Check(uiLayer, _failures);
        }

        private void OnClientEvent(SimEvent ev)
        {
            var world = _session?.Client.World;
            if (ev is BlastEvent)
            {
                _clientBlastCount++;
            }
            else if (ev is PlayerDiedEvent died && world != null)
            {
                if (Guest && died.Player == world.LocalId) _guestDiedEvent = died;
                else if (!Guest && died.Player != world.LocalId) _hostDiedEvent = died;
            }
            else if (ev is PlayerRespawnedEvent respawned && world != null)
            {
                if (Guest && respawned.Player == world.LocalId) _guestRespawnEvent = respawned;
                else if (!Guest && respawned.Player != world.LocalId) _hostRespawnEvent = respawned;
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { }
        }

        private string SignalPath(string name) =>
            System.IO.Path.Combine(string.IsNullOrWhiteSpace(ShotDir) ? "/tmp" : ShotDir, name);

        private void WriteSignal(string name, string content = "ok") =>
            File.WriteAllText(SignalPath(name), content);

        private bool HasSignal(string name) => File.Exists(SignalPath(name));

        private void Check(bool ok, string failure)
        {
            if (!ok) _failures.Add(failure);
        }

        private void SaveShot(string name, Rect2I? crop = null)
        {
            if (string.IsNullOrWhiteSpace(ShotDir)) return;
            string path = System.IO.Path.Combine(ShotDir, name + ".png");
            string? cropPath = crop.HasValue ? System.IO.Path.Combine(ShotDir, name + "-crop.png") : null;
            Action? save = null;
            save = () =>
            {
                RenderingServer.FramePostDraw -= save;
                if (!IsInsideTree()) return;
                using var img = GetViewport().GetTexture().GetImage();
                img.SavePng(path);
                if (crop is { } rect && cropPath != null)
                {
                    int w = img.GetWidth(), h = img.GetHeight();
                    int x = Math.Clamp(rect.Position.X, 0, Math.Max(0, w - 1));
                    int y = Math.Clamp(rect.Position.Y, 0, Math.Max(0, h - 1));
                    int rw = Math.Clamp(rect.Size.X, 1, w - x);
                    int rh = Math.Clamp(rect.Size.Y, 1, h - y);
                    using var sub = img.GetRegion(new Rect2I(x, y, rw, rh));
                    sub.SavePng(cropPath);
                }
            };
            RenderingServer.FramePostDraw += save;
            GD.Print($"[ffa] saved {path}" + (cropPath != null ? $" (+ {cropPath})" : ""));
        }

        private Rect2I ViewportCrop(float xFrac, float yFrac, float wFrac, float hFrac)
        {
            var sz = GetViewport().GetVisibleRect().Size;
            int w = Math.Max(1, (int)MathF.Round(sz.X));
            int h = Math.Max(1, (int)MathF.Round(sz.Y));
            return new Rect2I(
                (int)MathF.Round(w * xFrac),
                (int)MathF.Round(h * yFrac),
                (int)MathF.Round(w * wFrac),
                (int)MathF.Round(h * hFrac));
        }

        private Rect2I ControlCrop(Control ctrl, int pad = 24)
        {
            var r = ctrl.GetGlobalRect();
            return new Rect2I(
                (int)MathF.Floor(r.Position.X) - pad,
                (int)MathF.Floor(r.Position.Y) - pad,
                (int)MathF.Ceiling(r.Size.X) + pad * 2,
                (int)MathF.Ceiling(r.Size.Y) + pad * 2);
        }

        private static bool ClientNear(ClientWorld world, float x, float z, float tol = 0.35f) =>
            MathF.Abs(world.Local.X - x) <= tol && MathF.Abs(world.Local.Z - z) <= tol;

        private static float Distance(float x0, float z0, float x1, float z1)
        {
            float dx = x1 - x0, dz = z1 - z0;
            return MathF.Sqrt(dx * dx + dz * dz);
        }

        private static int CountAmmo(SimWorld server, Player p)
        {
            int n = 0;
            foreach (var c in new[] { p.Hotbar, p.Inventory, p.Backpack })
            {
                if (ReferenceEquals(c, p.Backpack) && !p.HasBackpack) continue;
                foreach (var e in c.Entries)
                    if (e.Stack.Kind == StackKind.Mail && server.Content.MailKinds[e.Stack.DefIndex].CannonAmmo)
                        n += e.Stack.Count;
            }
            return n;
        }

        private void EnsureCannonAmmo(SimWorld server, Player p, int want)
        {
            var small = server.Content.MailKind("small");
            var addr = server.Map.Destinations.Count > 0 ? server.Map.Destinations[0].MailAddress : default;
            while (CountAmmo(server, p) < want)
            {
                var item = new MailItem
                {
                    Id = DriverAmmoMailIdBase + _ammoSeq++,
                    Kind = small.Index,
                    Address = addr,
                    Value = 0,
                    SpawnShift = 1,
                    DeadlineShift = 1,
                };
                var stack = ItemStack.OfMail(item);
                if (!server.Give(p.Hotbar, stack) && !server.Give(p.Inventory, stack) && !(p.HasBackpack && server.Give(p.Backpack, stack)))
                    break;
            }
        }

        private static bool IsPointClear(SimWorld server, float wx, float wz, bool avoidPickups)
        {
            var map = server.Map;
            const float tile = SimConstants.TileSize;
            const float margin = 0.65f;
            float diag = margin * 0.72f;
            float[] ox = { 0f, margin, -margin, 0f, 0f, diag, diag, -diag, -diag };
            float[] oz = { 0f, 0f, 0f, margin, -margin, diag, -diag, diag, -diag };
            for (int i = 0; i < ox.Length; i++)
            {
                int tx = (int)MathF.Floor((wx + ox[i]) / tile);
                int tz = (int)MathF.Floor((wz + oz[i]) / tile);
                if (!map.InBounds(tx, tz)) return false;
                if (map.IsSolid(tx, tz) || map.IsNavBlocked(tx, tz) || map.IsWater(tx, tz)) return false;
                if (map.GetTile(tx, tz) == TileType.Building) return false;
                if (server.Constructs.Blocks(tx, tz)) return false;
            }
            float chestClearSq = (MapChestDef.Radius + 0.85f) * (MapChestDef.Radius + 0.85f);
            for (int c = 0; c < map.Chests.Count; c++)
            {
                float dx = wx - map.Chests[c].X, dz = wz - map.Chests[c].Z;
                if (dx * dx + dz * dz <= chestClearSq) return false;
            }
            if (avoidPickups)
            {
                const float pickupClearSq = 2.8f * 2.8f;
                for (int l = 0; l < server.Loot.Count; l++)
                {
                    float dx = wx - server.Loot[l].X, dz = wz - server.Loot[l].Z;
                    if (dx * dx + dz * dz <= pickupClearSq) return false;
                }
            }
            return true;
        }

        private static bool IsSegmentClear(SimWorld server, float hx, float hz, float gx, float gz, bool preferStreet, bool avoidPickups)
        {
            var map = server.Map;
            const float tile = SimConstants.TileSize;
            if (!IsPointClear(server, hx, hz, avoidPickups) || !IsPointClear(server, gx, gz, avoidPickups))
                return false;
            float h0 = map.HeightAt(hx, hz);
            if (MathF.Abs(map.HeightAt(gx, gz) - h0) > 0.25f) return false;

            // Sample from host slightly past guest so neither cannon nor player body clips solid terrain/props.
            for (int s = 0; s <= 22; s++)
            {
                float t = s * 0.05f; // 0.00 .. 1.10 (6.6 m)
                float sx = hx + (gx - hx) * t;
                float sz = hz + (gz - hz) * t;
                if (!IsPointClear(server, sx, sz, avoidPickups: false)) return false;
                if (MathF.Abs(map.HeightAt(sx, sz) - h0) > 0.30f) return false;
                if (preferStreet && t <= 1.0f)
                {
                    int tx = (int)MathF.Floor(sx / tile);
                    int tz = (int)MathF.Floor(sz / tile);
                    if (map.GetTile(tx, tz) != TileType.Street) return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Searches deterministically outward from (<paramref name="originX"/>, <paramref name="originZ"/>)
        /// for a clear, flat, walkable straight segment of length <paramref name="distance"/> metres.
        /// Prefers open street segments clear of ammo pickups before falling back to any walkable land.
        /// </summary>
        private static bool FindOpenSegment(SimWorld server, float originX, float originZ, float distance,
            out float hx, out float hz, out float gx, out float gz)
        {
            var map = server.Map;
            const float tile = SimConstants.TileSize;
            var candidates = new List<(int Tx, int Tz, float DistSq)>(map.Cols * map.Rows);
            for (int tz = 2; tz < map.Rows - 2; tz++)
            {
                for (int tx = 2; tx < map.Cols - 2; tx++)
                {
                    if (map.IsSolid(tx, tz) || map.IsNavBlocked(tx, tz) || map.IsWater(tx, tz)) continue;
                    float wx = (tx + 0.5f) * tile, wz = (tz + 0.5f) * tile;
                    float dx = wx - originX, dz = wz - originZ;
                    candidates.Add((tx, tz, dx * dx + dz * dz));
                }
            }
            candidates.Sort((a, b) =>
            {
                int cmp = a.DistSq.CompareTo(b.DistSq);
                if (cmp != 0) return cmp;
                cmp = a.Tz.CompareTo(b.Tz);
                return cmp != 0 ? cmp : a.Tx.CompareTo(b.Tx);
            });

            // Try cardinal directions first for clean street alignment, then remaining 12 compass headings.
            float[] angles = new float[16];
            angles[0] = 0f;
            angles[1] = MathF.PI * 0.5f;
            angles[2] = MathF.PI;
            angles[3] = MathF.PI * 1.5f;
            int idx = 4;
            for (int i = 0; i < 16; i++)
            {
                if (i % 4 == 0) continue;
                angles[idx++] = i * MathF.Tau / 16f;
            }

            for (int pass = 0; pass < 3; pass++)
            {
                bool preferStreet = pass == 0;
                bool avoidPickups = pass < 2;
                for (int i = 0; i < candidates.Count; i++)
                {
                    var (tx, tz, _) = candidates[i];
                    if (preferStreet && map.GetTile(tx, tz) != TileType.Street) continue;
                    float cx = (tx + 0.5f) * tile;
                    float cz = (tz + 0.5f) * tile;
                    for (int a = 0; a < angles.Length; a++)
                    {
                        float tx2 = cx + MathF.Cos(angles[a]) * distance;
                        float tz2 = cz + MathF.Sin(angles[a]) * distance;
                        if (IsSegmentClear(server, cx, cz, tx2, tz2, preferStreet, avoidPickups))
                        {
                            hx = cx; hz = cz; gx = tx2; gz = tz2;
                            return true;
                        }
                    }
                }
            }

            hx = hz = gx = gz = 0f;
            return false;
        }

        private void AdvanceHost(HostStep next)
        {
            _hostStep = next;
            _frames = 0;
            _settled = 0;
        }

        private void AdvanceGuest(GuestStep next)
        {
            _guestStep = next;
            _frames = 0;
            _settled = 0;
        }

        private void FailHostNow(string reason)
        {
            _failures.Add(reason);
            _hostStep = HostStep.Done;
            Harness.Finish(this, _failures, ok: "FFA SHOTS OK", fail: "[ffa] FAIL ");
        }

        private void FailGuestNow(string reason)
        {
            _failures.Add(reason);
            _guestStep = GuestStep.Done;
            Harness.Finish(this, _failures, ok: "FFA GUEST OK", fail: "[ffa] FAIL ");
        }

        public override void _Process(double delta)
        {
            if (Guest)
            {
                if (_guestStep == GuestStep.Done) return;
                GuestProcess();
            }
            else
            {
                if (_hostStep == HostStep.Done) return;
                HostProcess();
            }
        }

        // ---------------------------------------------------------------- guest

        private void GuestProcess()
        {
            var client = _session.Client;
            var world = client.World;
            if (world == null || !world.HasLocal || _screen.World.Map != world.Map) return;
            _screen.Hud.Refresh();

            // Hold guest completely still throughout the FFA combat sequence.
            client.Input.MoveX = 0f;
            client.Input.MoveZ = 0f;
            client.Input.Buttons = InputButtons.None;

            int limit = _guestStep is GuestStep.WaitHostPlaced or GuestStep.WaitResults
                ? MaxWaitFrames : MaxStepFrames;
            if (++_frames > limit)
            {
                FailGuestNow($"guest timed out at {_guestStep} (phase={world.Global.Phase}, mode={world.Global.Mode}, hp={world.LocalHp:0.#}, dead={world.Local.Dead}, protected={world.LocalProtected}, pos=({world.Local.X:0.0},{world.Local.Z:0.0}))");
                return;
            }

            switch (_guestStep)
            {
                case GuestStep.WaitHostPlaced:
                {
                    if (!HasSignal("ffa-host-placed") || world.Global.Phase != RunPhase.Delivery || world.Local.Dead) return;
                    string text = File.ReadAllText(SignalPath("ffa-host-placed")).Trim();
                    string[] parts = text.Split(',');
                    if (parts.Length != 4
                        || !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out _guestPlacedHostX)
                        || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _guestPlacedHostZ)
                        || !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out _guestPlacedX)
                        || !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out _guestPlacedZ))
                    {
                        FailGuestNow($"guest could not parse ffa-host-placed signal: \"{text}\"");
                        return;
                    }
                    client.Input.YawRadians = MathF.Atan2(-(_guestPlacedHostX - _guestPlacedX), -(_guestPlacedHostZ - _guestPlacedZ));
                    client.Input.PitchRadians = -0.05f;
                    AdvanceGuest(GuestStep.ReadyCombat);
                    return;
                }

                case GuestStep.ReadyCombat:
                {
                    client.Input.YawRadians = MathF.Atan2(-(_guestPlacedHostX - _guestPlacedX), -(_guestPlacedHostZ - _guestPlacedZ));
                    client.Input.PitchRadians = -0.05f;
                    if (!ClientNear(world, _guestPlacedX, _guestPlacedZ) || MathF.Abs(world.LocalHp - 100f) > 0.01f || world.LocalProtected)
                        return;
                    if (++_settled < 4) return;
                    GD.Print(string.Format(CultureInfo.InvariantCulture,
                        "[ffa] guest-ready OK pos=({0:0.00},{1:0.00}) hp={2:0.#} protected={3}",
                        world.Local.X, world.Local.Z, world.LocalHp, world.LocalProtected));
                    WriteSignal("ffa-guest-ready-combat");
                    AdvanceGuest(GuestStep.WaitHit1);
                    return;
                }

                case GuestStep.WaitHit1:
                {
                    client.Input.YawRadians = MathF.Atan2(-(_guestPlacedHostX - _guestPlacedX), -(_guestPlacedHostZ - _guestPlacedZ));
                    client.Input.PitchRadians = -0.05f;
                    if (world.LocalHp >= 99.9f) return;
                    if (++_settled < 2) return;
                    _screen.Hud.Refresh();
                    int failStart = _failures.Count;
                    Check(MathF.Abs(world.LocalHp - 60f) < 0.01f, $"guest hit1 expected LocalHp == 60, got {world.LocalHp:0.##}");
                    Check(_screen.Hud.HealthText == "60", $"guest hit1 expected HUD HealthText \"60\", got \"{_screen.Hud.HealthText}\"");
                    Check(!world.Local.Dead, "guest was Dead after hit1");
                    if (_failures.Count == failStart)
                    {
                        GD.Print(string.Format(CultureInfo.InvariantCulture,
                            "[ffa] guest-hit1 OK localHp={0:0.#} hudHp=\"{1}\" dead={2}",
                            world.LocalHp, _screen.Hud.HealthText, world.Local.Dead));
                    }
                    SaveShot("ffa-guest-hit1", ViewportCrop(0f, 0.62f, 0.48f, 0.38f));
                    AdvanceGuest(GuestStep.Hit1Flush);
                    return;
                }

                case GuestStep.Hit1Flush:
                    if (_frames < 3) return;
                    WriteSignal("ffa-guest-hit1-done");
                    AdvanceGuest(GuestStep.WaitKo);
                    return;

                case GuestStep.WaitKo:
                {
                    if (!world.Local.Dead || _guestDiedEvent == null) return;
                    if (++_settled < 2) return;
                    _screen.Hud.Refresh();
                    int failStart = _failures.Count;
                    string hostName = HudText.PlayerName(world, world.Global.Host);
                    string expectedGuestFeed = $"{hostName} knocked out you";
                    Check(world.Local.Dead, "guest expected Local.Dead == true on KO");
                    Check(MathF.Abs(world.LocalHp) < 0.01f, $"guest KO expected LocalHp == 0, got {world.LocalHp:0.##}");
                    Check(_screen.Hud.HealthText == "0", $"guest KO expected HUD HealthText \"0\", got \"{_screen.Hud.HealthText}\"");
                    Check(_screen.Hud.BannerText.StartsWith("KNOCKED OUT", StringComparison.Ordinal)
                        && _screen.Hud.BannerText.Contains("back in", StringComparison.Ordinal),
                        $"guest KO expected KNOCKED OUT countdown banner, got \"{_screen.Hud.BannerText}\"");
                    Check(!_screen.Hud.WalletVisible && _screen.Hud.WalletText.Length == 0,
                        $"guest KO expected wallet hidden in FFA, got visible={_screen.Hud.WalletVisible} text=\"{_screen.Hud.WalletText}\"");
                    Check(_screen.Hud.FeedText.Contains(expectedGuestFeed, StringComparison.Ordinal),
                        $"guest KO expected feed \"{expectedGuestFeed}\", got \"{_screen.Hud.FeedText}\"");
                    Check(_guestDiedEvent.Player == world.LocalId,
                        $"guest KO PlayerDiedEvent.Player was {_guestDiedEvent.Player}, expected {world.LocalId}");
                    Check(_guestDiedEvent.KillerPlayer == world.Global.Host && !_guestDiedEvent.KillerPlayer.IsNone,
                        $"guest KO PlayerDiedEvent.KillerPlayer was {_guestDiedEvent.KillerPlayer}, expected host {world.Global.Host}");
                    Check(world.FfaKillsOf(world.Global.Host) == 1 && world.LocalFfaKills == 0,
                        $"guest KO live kill tally mismatch: host={world.FfaKillsOf(world.Global.Host)} local={world.LocalFfaKills}");
                    if (_failures.Count == failStart)
                    {
                        GD.Print(string.Format(CultureInfo.InvariantCulture,
                            "[ffa] guest-ko OK localHp={0:0.#} dead={1} killer={2} banner=\"{3}\" feed=\"{4}\"",
                            world.LocalHp, world.Local.Dead, _guestDiedEvent.KillerPlayer, _screen.Hud.BannerText, expectedGuestFeed));
                    }
                    _guestInitialKoBanner = _screen.Hud.BannerText;
                    SaveShot("ffa-guest-ko", ViewportCrop(0.12f, 0.05f, 0.76f, 0.22f));
                    AdvanceGuest(GuestStep.WaitRespawnCountdown);
                    return;
                }

                case GuestStep.WaitRespawnCountdown:
                {
                    if (!world.Local.Dead)
                    {
                        FailGuestNow($"guest respawned before respawn-countdown shot (initial=\"{_guestInitialKoBanner}\")");
                        return;
                    }
                    _screen.Hud.Refresh();
                    string banner = _screen.Hud.BannerText;
                    bool ticked = banner != _guestInitialKoBanner && banner.Contains("back in", StringComparison.Ordinal);
                    bool fallback = world.RespawnSecondsLeft <= 1.35 && banner.Contains("back in", StringComparison.Ordinal);
                    if (!ticked && !fallback) return;
                    int failStart = _failures.Count;
                    Check(banner.StartsWith("KNOCKED OUT", StringComparison.Ordinal),
                        $"respawn-countdown expected KNOCKED OUT banner, got \"{banner}\"");
                    Check(banner.Contains("back in", StringComparison.Ordinal),
                        $"respawn-countdown expected \"back in\" countdown, got \"{banner}\"");
                    Check(!_screen.Hud.WalletVisible && _screen.Hud.WalletText.Length == 0,
                        $"respawn-countdown expected wallet hidden in FFA, got visible={_screen.Hud.WalletVisible} text=\"{_screen.Hud.WalletText}\"");
                    Check(FontCheck.MissingGlyphs(_screen.Hud).Length == 0,
                        $"respawn-countdown missing HUD glyphs: {FontCheck.MissingGlyphs(_screen.Hud)}");
                    if (_failures.Count == failStart)
                    {
                        GD.Print(string.Format(CultureInfo.InvariantCulture,
                            "[ffa] respawn-countdown OK initial=\"{0}\" banner=\"{1}\" secondsLeft={2:0.00} walletVisible={3}",
                            _guestInitialKoBanner, banner, world.RespawnSecondsLeft, _screen.Hud.WalletVisible));
                    }
                    SaveShot("ffa-respawn-countdown", ViewportCrop(0.12f, 0.05f, 0.76f, 0.22f));
                    AdvanceGuest(GuestStep.CountdownFlush);
                    return;
                }

                case GuestStep.CountdownFlush:
                    if (_frames < 2) return;
                    WriteSignal("ffa-guest-ko-done");
                    AdvanceGuest(GuestStep.WaitRespawn);
                    return;

                case GuestStep.WaitRespawn:
                {
                    if (world.Local.Dead || _guestRespawnEvent == null || !world.LocalProtected || MathF.Abs(world.LocalHp - 100f) > 0.01f)
                        return;
                    if (++_settled < 2) return;
                    _screen.Hud.Refresh();
                    int failStart = _failures.Count;
                    Check(!world.Local.Dead, "guest still Dead after respawn");
                    Check(MathF.Abs(world.LocalHp - 100f) < 0.01f, $"guest respawn expected LocalHp == 100, got {world.LocalHp:0.##}");
                    Check(_screen.Hud.HealthText == "100", $"guest respawn expected HUD HealthText \"100\", got \"{_screen.Hud.HealthText}\"");
                    Check(world.LocalProtected, "guest respawn expected LocalProtected == true");
                    Check(world.LocalProtectedUntilTick == _guestRespawnEvent.ProtectedUntilTick && world.LocalProtectedUntilTick > 0,
                        $"guest respawn LocalProtectedUntilTick={world.LocalProtectedUntilTick} vs event {_guestRespawnEvent.ProtectedUntilTick}");
                    Check(_screen.Hud.BannerText.StartsWith("PROTECTED", StringComparison.Ordinal),
                        $"guest respawn expected PROTECTED banner, got \"{_screen.Hud.BannerText}\"");
                    if (_failures.Count == failStart)
                    {
                        GD.Print(string.Format(CultureInfo.InvariantCulture,
                            "[ffa] guest-respawn OK localHp={0:0.#} protected={1} protectedUntil={2} banner=\"{3}\" pos=({4:0.00},{5:0.00})",
                            world.LocalHp, world.LocalProtected, world.LocalProtectedUntilTick, _screen.Hud.BannerText, world.Local.X, world.Local.Z));
                    }
                    SaveShot("ffa-guest-respawn", ViewportCrop(0.18f, 0.05f, 0.64f, 0.22f));
                    AdvanceGuest(GuestStep.RespawnFlush);
                    return;
                }

                case GuestStep.RespawnFlush:
                    if (_frames < 3) return;
                    WriteSignal("ffa-guest-respawn-done");
                    AdvanceGuest(GuestStep.WaitResults);
                    return;

                case GuestStep.WaitResults:
                {
                    if (world.Global.Phase != RunPhase.Results || world.Results == null || !_screen.Hud.Overlay.Visible || !HasSignal("ffa-host-results-ready"))
                        return;
                    if (++_settled < 8) return;
                    _screen.Hud.Refresh();
                    var r = world.Results;
                    var ranking = HudText.FfaRankingLines(world, r);
                    string hostName = HudText.PlayerName(world, world.Global.Host);
                    string localName = HudText.PlayerName(world, world.LocalId);
                    string expectedRank1 = $"#1  {hostName}{HudText.Dot}1 kill{HudText.Dot}{HudText.FfaWinnerTag}";
                    string expectedRank2 = $"#2  {localName}{HudText.Dot}0 kills";
                    int failStart = _failures.Count;
                    Check(r.Winner == world.Global.Host && !r.Winner.IsNone,
                        $"guest results expected winner {world.Global.Host}, got {r.Winner}");
                    Check(ranking.Count == 2, $"guest results expected 2 ranking lines, got {ranking.Count}");
                    if (ranking.Count >= 2)
                    {
                        Check(ranking[0] == expectedRank1, $"guest rank1 expected \"{expectedRank1}\", got \"{ranking[0]}\"");
                        Check(ranking[1] == expectedRank2, $"guest rank2 expected \"{expectedRank2}\", got \"{ranking[1]}\"");
                        Check(_screen.Hud.OverlayText.Contains(ranking[0], StringComparison.Ordinal),
                            $"guest overlay missing rank1 \"{ranking[0]}\"");
                        Check(_screen.Hud.OverlayText.Contains(ranking[1], StringComparison.Ordinal),
                            $"guest overlay missing rank2 \"{ranking[1]}\"");
                    }
                    Check(HudText.PostOfficeTracker(world).Length == 0,
                        $"guest results expected empty PostOfficeTracker, got \"{HudText.PostOfficeTracker(world)}\"");
                    Check(_screen.Hud.PostOfficeText.Length == 0 && _screen.Hud.PostOfficeBar < 0f,
                        $"guest results expected Post Office tracker hidden, got text=\"{_screen.Hud.PostOfficeText}\" bar={_screen.Hud.PostOfficeBar:0.##}");
                    Check(!_screen.Hud.TrackerTexts.Any(t => t.Contains("Post Office", StringComparison.Ordinal)),
                        $"guest results TrackerTexts unexpectedly contained Post Office: [{string.Join(", ", _screen.Hud.TrackerTexts)}]");
                    Check(_screen.Hud.Profile != null, "guest results expected loaded Profile on HUD");
                    Check(HudText.RankTracker(world, _screen.Hud.Profile?.Profile).Length == 0,
                        $"guest results expected empty RankTracker, got \"{HudText.RankTracker(world, _screen.Hud.Profile?.Profile)}\"");
                    Check(!_screen.Hud.RankVisible && _screen.Hud.RankText.Length == 0,
                        $"guest results expected Postal Rank tracker hidden, got visible={_screen.Hud.RankVisible} text=\"{_screen.Hud.RankText}\"");
                    Check(!_screen.Hud.TrackerTexts.Any(t => t.Contains("Postal Rank", StringComparison.Ordinal)),
                        $"guest results TrackerTexts unexpectedly contained Postal Rank: [{string.Join(", ", _screen.Hud.TrackerTexts)}]");
                    Check(HudText.Wallet(world.Global).Length == 0,
                        $"guest results expected empty Wallet, got \"{HudText.Wallet(world.Global)}\"");
                    Check(!_screen.Hud.WalletVisible && _screen.Hud.WalletText.Length == 0 && _screen.Hud.EarnPopText.Length == 0,
                        $"guest results expected gold readout hidden, got visible={_screen.Hud.WalletVisible} text=\"{_screen.Hud.WalletText}\" pop=\"{_screen.Hud.EarnPopText}\"");
                    Check(!_screen.Hud.TopStack.Any(c => c.Name == "Wallet"),
                        $"guest results TopStack unexpectedly contained Wallet: [{string.Join(", ", _screen.Hud.TopStack.Select(c => c.Name.ToString()))}]");
                    Check(FontCheck.MissingGlyphs(_screen.Hud).Length == 0,
                        $"guest results missing HUD glyphs: {FontCheck.MissingGlyphs(_screen.Hud)}");
                    if (_failures.Count == failStart)
                    {
                        GD.Print($"[ffa] guest-results OK winner={r.Winner} ({hostName}) rank1=\"{ranking[0]}\" rank2=\"{ranking[1]}\" postOfficeTracker=hidden rank=hidden gold=hidden");
                    }
                    SaveShot("ffa-guest-results", ControlCrop(_screen.Hud.Overlay));
                    AdvanceGuest(GuestStep.ResultsFlush);
                    return;
                }

                case GuestStep.ResultsFlush:
                    if (_frames < FlushFrames) return;
                    WriteSignal("ffa-guest-results-done");
                    _guestStep = GuestStep.Done;
                    Harness.Finish(this, _failures, ok: "FFA GUEST OK", fail: "[ffa] FAIL ", delaySeconds: 0.5);
                    return;
            }
        }

        // ---------------------------------------------------------------- host

        private void HostProcess()
        {
            var client = _session.Client;
            var world = client.World;
            var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal || _screen.World.Map != world.Map) return;
            var hostPlayer = server.GetPlayer(world.LocalId);
            if (hostPlayer == null) return;
            _screen.Hud.Refresh();

            int limit = _hostStep is HostStep.WaitPlayers or HostStep.WaitMatch or HostStep.WaitGuestReady or HostStep.WaitGuestResults
                ? MaxWaitFrames : MaxStepFrames;
            if (++_frames > limit)
            {
                var g = _guestId.IsNone ? null : server.GetPlayer(_guestId);
                FailHostNow($"host timed out at {_hostStep} (phase={server.Run.Phase}/{world.Global.Phase}, mode={server.Run.Mode}/{world.Global.Mode}, "
                    + $"players={_session.Server!.PlayerCount}/{world.Players.Count}, tick={server.Tick}, clockStopped={server.ClockStopped}/{world.ClockStopped}, "
                    + $"hostAmmo={CountAmmo(server, hostPlayer)}/{client.CannonAmmo}, cannonReady={hostPlayer.CannonReadyTick}, shots={server.Shots.Count}, "
                    + $"guestHp={(g != null ? g.Hp.ToString("0.#", CultureInfo.InvariantCulture) : "none")}, guestDead={(g != null && g.Dead)}, "
                    + $"guestProt={(g != null && server.Protected(g))}, hostKills={hostPlayer.FfaKills})");
                return;
            }

            Player? guestPlayer = _guestId.IsNone
                ? server.Players.FirstOrDefault(p => p.Id != hostPlayer.Id)
                : server.GetPlayer(_guestId);

            switch (_hostStep)
            {
                case HostStep.WaitPlayers:
                {
                    if (WaitPlayers < 2)
                    {
                        FailHostNow($"ffa-shot requires --wait-players=2, got {WaitPlayers}");
                        return;
                    }
                    if (_session.Server!.PlayerCount < WaitPlayers || world.Players.Count < WaitPlayers
                        || server.Run.Phase != RunPhase.Lobby || world.Global.Phase != RunPhase.Lobby || client.PendingRequestCount > 0)
                    {
                        if (_frames % 60 == 0)
                            GD.Print($"[ffa] host waiting for {WaitPlayers} players in Lobby: server={_session.Server.PlayerCount} client={world.Players.Count}");
                        return;
                    }
                    if (guestPlayer == null)
                    {
                        FailHostNow("host found no guest player on server after WaitPlayers connected");
                        return;
                    }
                    _guestId = guestPlayer.Id;
                    hostPlayer.Playtest |= PlaytestFlags.NoTimer;
                    uint req = client.ToggleFfa();
                    if (req == 0)
                    {
                        FailHostNow("host ClientRuntime.ToggleFfa() returned 0 in Lobby");
                        return;
                    }
                    AdvanceHost(HostStep.WaitFfaLobby);
                    return;
                }

                case HostStep.WaitFfaLobby:
                {
                    bool settled = client.PendingRequestCount == 0
                        && server.Run.Mode == RunMode.Ffa
                        && world.Global.Mode == RunMode.Ffa
                        && server.Map.Id == WorldGenerator.SmallIsland
                        && world.Map.MapHash == server.Map.MapHash
                        && _screen.World.Map == world.Map;
                    if (!settled) return;
                    if (++_settled < 8) return;
                    _screen.Hud.Refresh();
                    int failStart = _failures.Count;
                    Check(server.Run.Mode == RunMode.Ffa && world.Global.Mode == RunMode.Ffa,
                        $"expected RunMode.Ffa, got server={server.Run.Mode} client={world.Global.Mode}");
                    Check(_screen.Hud.WorldText == "Free-for-All · mail cannon",
                        $"expected FFA lobby plate \"Free-for-All · mail cannon\", got \"{_screen.Hud.WorldText}\"");
                    Check(_screen.Hud.ModeKeysText.Contains("[I] leave FFA", StringComparison.Ordinal),
                        $"expected ModeKeysText to contain \"[I] leave FFA\", got \"{_screen.Hud.ModeKeysText}\"");
                    Check(!_screen.Hud.WalletVisible && _screen.Hud.WalletText.Length == 0,
                        $"lobby expected wallet hidden in FFA, got visible={_screen.Hud.WalletVisible} text=\"{_screen.Hud.WalletText}\"");
                    Check(_screen.Hud.RankVisible && _screen.Hud.RankText.StartsWith("Postal Rank ", StringComparison.Ordinal),
                        $"lobby expected Postal Rank tracker visible in FFA Lobby, got visible={_screen.Hud.RankVisible} text=\"{_screen.Hud.RankText}\"");
                    Check(FontCheck.MissingGlyphs(_screen.Hud).Length == 0,
                        $"lobby missing HUD glyphs: {FontCheck.MissingGlyphs(_screen.Hud)}");
                    if (_failures.Count == failStart)
                    {
                        GD.Print($"[ffa] lobby OK players={world.Players.Count} mode={world.Global.Mode} map={world.Map.Id} plate=\"{_screen.Hud.WorldText}\"");
                    }
                    SaveShot("ffa-lobby", ViewportCrop(0.56f, 0.56f, 0.44f, 0.44f));
                    _startSent = false;
                    AdvanceHost(HostStep.LobbyFlush);
                    return;
                }

                case HostStep.LobbyFlush:
                {
                    if (_frames < FlushFrames) return;
                    if (!_startSent && client.PendingRequestCount == 0)
                    {
                        uint req = client.PressGo();
                        if (req == 0)
                        {
                            FailHostNow("host ClientRuntime.PressGo() returned 0 when starting FFA run from Lobby");
                            return;
                        }
                        _startSent = true;
                        AdvanceHost(HostStep.WaitMatch);
                    }
                    return;
                }

                case HostStep.WaitMatch:
                {
                    if (server.Run.Phase == RunPhase.Generating) _sawGenerating = true;
                    if (server.Run.Phase == RunPhase.Prep) _sawCountdown = true;
                    if (server.Run.Phase != RunPhase.Delivery || world.Global.Phase != RunPhase.Delivery || !server.ClockStopped || !world.ClockStopped)
                        return;
                    if (++_settled < 6) return;
                    _screen.Hud.Refresh();
                    int failStart = _failures.Count;
                    Check(server.Run.Mode == RunMode.Ffa && world.Global.Mode == RunMode.Ffa,
                        $"match start expected RunMode.Ffa, got server={server.Run.Mode} client={world.Global.Mode}");
                    Check(server.Run.Phase == RunPhase.Delivery && world.Global.Phase == RunPhase.Delivery,
                        $"match start expected RunPhase.Delivery, got server={server.Run.Phase} client={world.Global.Phase}");
                    Check(server.ClockStopped && world.ClockStopped,
                        $"match start expected ClockStopped, got server={server.ClockStopped} client={world.ClockStopped}");
                    Check(server.FfaSpawnCount > 0 && server.FfaPickupCount > 0,
                        $"expected FFA spawns/pickups > 0, got spawns={server.FfaSpawnCount} pickups={server.FfaPickupCount}");
                    Check(_screen.Hud.PhaseText.StartsWith("FREE-FOR-ALL", StringComparison.Ordinal),
                        $"expected FREE-FOR-ALL match HUD phase text, got \"{_screen.Hud.PhaseText}\"");
                    Check(_screen.Hud.PhaseText.Contains("0 / 20", StringComparison.Ordinal),
                        $"expected match start HUD phase text to contain \"0 / 20\", got \"{_screen.Hud.PhaseText}\"");
                    Check(!_screen.Hud.WalletVisible && _screen.Hud.WalletText.Length == 0,
                        $"match start expected wallet hidden in FFA, got visible={_screen.Hud.WalletVisible} text=\"{_screen.Hud.WalletText}\"");
                    if (_failures.Count == failStart)
                    {
                        GD.Print($"[ffa] match OK phase={world.Global.Phase} mode={world.Global.Mode} sawGenerating={_sawGenerating} sawCountdown={_sawCountdown} clockStopped={world.ClockStopped} spawns={server.FfaSpawnCount} pickups={server.FfaPickupCount} phaseText=\"{_screen.Hud.PhaseText}\" walletVisible={_screen.Hud.WalletVisible}");
                    }
                    SaveShot("ffa-match", ViewportCrop(0f, 0f, 0.48f, 0.20f));
                    AdvanceHost(HostStep.MatchFlush);
                    return;
                }

                case HostStep.MatchFlush:
                    if (_frames < FlushFrames) return;
                    AdvanceHost(HostStep.PlacePlayers);
                    return;

                case HostStep.PlacePlayers:
                {
                    if (guestPlayer == null) { FailHostNow("guest player missing before placement"); return; }
                    if (!FindOpenSegment(server, hostPlayer.Move.X, hostPlayer.Move.Z, SegmentDistance, out _hostX, out _hostZ, out _guestX, out _guestZ))
                    {
                        FailHostNow($"could not find a {SegmentDistance:0.0} m clear walkable segment on {server.Map.Id}");
                        return;
                    }
                    _hostAimYaw = MathF.Atan2(-(_guestX - _hostX), -(_guestZ - _hostZ));
                    _guestAimYaw = MathF.Atan2(-(_hostX - _guestX), -(_hostZ - _guestZ));
                    ushort hostYawQ = PlayerInput.QuantizeYaw(_hostAimYaw);
                    ushort guestYawQ = PlayerInput.QuantizeYaw(_guestAimYaw);

                    hostPlayer.Move = new PlayerMoveState
                    {
                        X = _hostX,
                        Z = _hostZ,
                        Y = server.Map.HeightAt(_hostX, _hostZ),
                        Grounded = true,
                        Yaw = hostYawQ,
                    };
                    guestPlayer.Move = new PlayerMoveState
                    {
                        X = _guestX,
                        Z = _guestZ,
                        Y = server.Map.HeightAt(_guestX, _guestZ),
                        Grounded = true,
                        Yaw = guestYawQ,
                    };
                    client.Input.MoveX = 0f;
                    client.Input.MoveZ = 0f;
                    client.Input.Buttons = InputButtons.None;
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.05f;

                    EnsureCannonAmmo(server, hostPlayer, want: 4);
                    _hostDiedEvent = null;
                    _hostRespawnEvent = null;
                    _respawnAsserted = false;
                    AdvanceHost(HostStep.WaitPlacement);
                    return;
                }

                case HostStep.WaitPlacement:
                {
                    if (guestPlayer == null) { FailHostNow("guest player missing during placement wait"); return; }
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.05f;
                    hostPlayer.Move.Yaw = PlayerInput.QuantizeYaw(_hostAimYaw);

                    if (server.Protected(hostPlayer) || server.Protected(guestPlayer)) return;
                    if (!ClientNear(world, _hostX, _hostZ)) return;
                    if (client.CannonAmmo < 3 || CountAmmo(server, hostPlayer) < 3) return;
                    if (!world.Players.TryGetValue(guestPlayer.Id, out var gp)
                        || !gp.Interpolate(world.ServerTick - ClientRuntime.InterpolationDelayTicks, out float rx, out _, out float rz, out _)
                        || MathF.Abs(rx - _guestX) > 0.35f || MathF.Abs(rz - _guestZ) > 0.35f)
                        return;
                    if (++_settled < 6) return;

                    WriteSignal("ffa-host-placed", string.Format(CultureInfo.InvariantCulture,
                        "{0:R},{1:R},{2:R},{3:R}", _hostX, _hostZ, _guestX, _guestZ));
                    AdvanceHost(HostStep.WaitGuestReady);
                    return;
                }

                case HostStep.WaitGuestReady:
                {
                    if (guestPlayer == null) { FailHostNow("guest player missing while waiting for guest ready"); return; }
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.05f;
                    hostPlayer.Move.Yaw = PlayerInput.QuantizeYaw(_hostAimYaw);
                    if (!HasSignal("ffa-guest-ready-combat")) return;

                    float dist = Distance(hostPlayer.Move.X, hostPlayer.Move.Z, guestPlayer.Move.X, guestPlayer.Move.Z);
                    int ammo = CountAmmo(server, hostPlayer);
                    int failStart = _failures.Count;
                    Check(hostPlayer.Move.Grounded && guestPlayer.Move.Grounded,
                        $"expected both players grounded, got host={hostPlayer.Move.Grounded} guest={guestPlayer.Move.Grounded}");
                    Check(!server.Protected(hostPlayer) && !server.Protected(guestPlayer),
                        $"expected spawn protection ended, got host={server.Protected(hostPlayer)} guest={server.Protected(guestPlayer)}");
                    Check(MathF.Abs(dist - SegmentDistance) < 0.25f,
                        $"expected host-guest distance ~{SegmentDistance:0.0} m, got {dist:0.00} m");
                    Check(MathF.Abs(guestPlayer.Hp - 100f) < 0.001f,
                        $"expected guest start HP == 100, got {guestPlayer.Hp:0.##}");
                    Check(ammo >= 3 && client.CannonAmmo >= 3,
                        $"expected >= 3 cannon ammo, got server={ammo} client={client.CannonAmmo}");
                    if (_failures.Count == failStart)
                    {
                        GD.Print(string.Format(CultureInfo.InvariantCulture,
                            "[ffa] place OK host=({0:0.00},{1:0.00}) guest=({2:0.00},{3:0.00}) dist={4:0.00}m yaw={5:0.000}rad grounded=True protected=False ammo={6} guestHp={7:0.#}",
                            hostPlayer.Move.X, hostPlayer.Move.Z, guestPlayer.Move.X, guestPlayer.Move.Z, dist, _hostAimYaw, ammo, guestPlayer.Hp));
                    }
                    AdvanceHost(HostStep.FireHit1);
                    return;
                }

                case HostStep.FireHit1:
                {
                    if (guestPlayer == null) { FailHostNow("guest player missing before hit1"); return; }
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.05f;
                    hostPlayer.Move.Yaw = PlayerInput.QuantizeYaw(_hostAimYaw);
                    if (server.Tick < hostPlayer.CannonReadyTick || client.CannonAmmo <= 0) return;

                    _ammoBeforeShot = CountAmmo(server, hostPlayer);
                    _blastsBeforeShot = _clientBlastCount;
                    client.Input.Tapped |= InputButtons.AltAttack;
                    AdvanceHost(HostStep.WaitHit1);
                    return;
                }

                case HostStep.WaitHit1:
                {
                    if (guestPlayer == null) { FailHostNow("guest player missing during hit1"); return; }
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.05f;
                    if (guestPlayer.Hp >= 99.9f || server.Shots.Count > 0 || _clientBlastCount <= _blastsBeforeShot) return;

                    int ammoAfter = CountAmmo(server, hostPlayer);
                    int failStart = _failures.Count;
                    Check(ammoAfter == _ammoBeforeShot - 1, $"hit1 expected ammo {_ammoBeforeShot - 1}, got {ammoAfter}");
                    Check(MathF.Abs(guestPlayer.Hp - 60f) < 0.001f, $"hit1 expected exact guest HP 60, got {guestPlayer.Hp:0.###}");
                    Check(!guestPlayer.Dead, "hit1 guest unexpectedly Dead");
                    Check(guestPlayer.LastAttacker == hostPlayer.Id,
                        $"hit1 expected guest.LastAttacker == {hostPlayer.Id}, got {guestPlayer.LastAttacker}");
                    Check(MathF.Abs(hostPlayer.Hp - hostPlayer.MaxHp) < 0.001f,
                        $"hit1 host took self-damage: {hostPlayer.Hp:0.##}/{hostPlayer.MaxHp:0.##}");
                    if (_failures.Count == failStart)
                    {
                        GD.Print(string.Format(CultureInfo.InvariantCulture,
                            "[ffa] hit1 OK guestHp={0:0.#}/100 dead={1} ammo={2}->{3} lastAttacker={4}",
                            guestPlayer.Hp, guestPlayer.Dead, _ammoBeforeShot, ammoAfter, guestPlayer.LastAttacker));
                    }
                    SaveShot("ffa-hit1", ViewportCrop(0.24f, 0.18f, 0.52f, 0.62f));
                    AdvanceHost(HostStep.Hit1Flush);
                    return;
                }

                case HostStep.Hit1Flush:
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.05f;
                    if (_frames < 3 || !HasSignal("ffa-guest-hit1-done")) return;
                    AdvanceHost(HostStep.FireHit2);
                    return;

                case HostStep.FireHit2:
                {
                    if (guestPlayer == null) { FailHostNow("guest player missing before hit2"); return; }
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.05f;
                    hostPlayer.Move.Yaw = PlayerInput.QuantizeYaw(_hostAimYaw);
                    if (server.Tick < hostPlayer.CannonReadyTick || client.CannonAmmo <= 0) return;

                    Check(MathF.Abs(guestPlayer.Hp - 60f) < 0.001f,
                        $"before hit2 guest HP drifted from 60 to {guestPlayer.Hp:0.###} (regen ticks={server.Tick - guestPlayer.LastDamageTick})");
                    _ammoBeforeShot = CountAmmo(server, hostPlayer);
                    _blastsBeforeShot = _clientBlastCount;
                    client.Input.Tapped |= InputButtons.AltAttack;
                    AdvanceHost(HostStep.WaitHit2);
                    return;
                }

                case HostStep.WaitHit2:
                {
                    if (guestPlayer == null) { FailHostNow("guest player missing during hit2"); return; }
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.05f;
                    if (guestPlayer.Hp >= 59.9f || server.Shots.Count > 0 || _clientBlastCount <= _blastsBeforeShot) return;

                    int ammoAfter = CountAmmo(server, hostPlayer);
                    int failStart = _failures.Count;
                    Check(ammoAfter == _ammoBeforeShot - 1, $"hit2 expected ammo {_ammoBeforeShot - 1}, got {ammoAfter}");
                    Check(MathF.Abs(guestPlayer.Hp - 20f) < 0.001f, $"hit2 expected exact guest HP 20, got {guestPlayer.Hp:0.###}");
                    Check(!guestPlayer.Dead, "hit2 guest unexpectedly Dead");
                    Check(guestPlayer.LastAttacker == hostPlayer.Id,
                        $"hit2 expected guest.LastAttacker == {hostPlayer.Id}, got {guestPlayer.LastAttacker}");
                    if (_failures.Count == failStart)
                    {
                        GD.Print(string.Format(CultureInfo.InvariantCulture,
                            "[ffa] hit2 OK guestHp={0:0.#}/100 dead={1} ammo={2}->{3} lastAttacker={4}",
                            guestPlayer.Hp, guestPlayer.Dead, _ammoBeforeShot, ammoAfter, guestPlayer.LastAttacker));
                    }
                    SaveShot("ffa-hit2", ViewportCrop(0.24f, 0.18f, 0.52f, 0.62f));
                    AdvanceHost(HostStep.Hit2Flush);
                    return;
                }

                case HostStep.Hit2Flush:
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.05f;
                    if (_frames < 3) return;
                    AdvanceHost(HostStep.FireHit3);
                    return;

                case HostStep.FireHit3:
                {
                    if (guestPlayer == null) { FailHostNow("guest player missing before hit3"); return; }
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.05f;
                    hostPlayer.Move.Yaw = PlayerInput.QuantizeYaw(_hostAimYaw);
                    if (server.Tick < hostPlayer.CannonReadyTick || client.CannonAmmo <= 0) return;

                    Check(MathF.Abs(guestPlayer.Hp - 20f) < 0.001f,
                        $"before hit3 guest HP drifted from 20 to {guestPlayer.Hp:0.###} (regen ticks={server.Tick - guestPlayer.LastDamageTick})");
                    _ammoBeforeShot = CountAmmo(server, hostPlayer);
                    _blastsBeforeShot = _clientBlastCount;
                    client.Input.Tapped |= InputButtons.AltAttack;
                    AdvanceHost(HostStep.WaitKo);
                    return;
                }

                case HostStep.WaitKo:
                {
                    if (guestPlayer == null) { FailHostNow("guest player missing during hit3/KO"); return; }
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.05f;
                    if (!guestPlayer.Dead || _hostDiedEvent == null) return;
                    if (!world.Players.TryGetValue(guestPlayer.Id, out var gSnap) || !gSnap.Dead) return;
                    if (++_settled < 2) return;

                    _koTick = guestPlayer.LastDamageTick;
                    _expectedRespawnTick = guestPlayer.RespawnTick;
                    _screen.Hud.Refresh();

                    int ammoAfter = CountAmmo(server, hostPlayer);
                    int failStart = _failures.Count;
                    Check(ammoAfter == _ammoBeforeShot - 1, $"ko expected ammo {_ammoBeforeShot - 1}, got {ammoAfter}");
                    Check(guestPlayer.Dead && MathF.Abs(guestPlayer.Hp) < 0.001f,
                        $"ko expected guest Dead=true Hp=0, got Dead={guestPlayer.Dead} Hp={guestPlayer.Hp:0.##}");
                    Check(_hostDiedEvent.Player == guestPlayer.Id,
                        $"ko PlayerDiedEvent.Player was {_hostDiedEvent.Player}, expected {guestPlayer.Id}");
                    Check(_hostDiedEvent.KillerPlayer == hostPlayer.Id,
                        $"ko PlayerDiedEvent.KillerPlayer was {_hostDiedEvent.KillerPlayer}, expected {hostPlayer.Id}");
                    Check(_hostDiedEvent.RespawnTick == _expectedRespawnTick,
                        $"ko PlayerDiedEvent.RespawnTick was {_hostDiedEvent.RespawnTick}, expected {_expectedRespawnTick}");
                    Check(server.Bags.Count == 0, $"FFA knockout dropped {server.Bags.Count} death bags, expected 0");
                    Check(world.LocalFfaKills == 1 && world.FfaKillsOf(guestPlayer.Id) == 0,
                        $"ko expected live client kills host=1 guest=0, got host={world.LocalFfaKills} guest={world.FfaKillsOf(guestPlayer.Id)}");
                    if (_failures.Count == failStart)
                    {
                        GD.Print(string.Format(CultureInfo.InvariantCulture,
                            "[ffa] ko OK victim={0} killer={1} guestHp={2:0.#} dead={3} koTick={4} expectedRespawnTick={5} bags={6}",
                            _hostDiedEvent.Player, _hostDiedEvent.KillerPlayer, guestPlayer.Hp, guestPlayer.Dead, _koTick, _expectedRespawnTick, server.Bags.Count));
                    }
                    SaveShot("ffa-ko", ViewportCrop(0f, 0.30f, 0.72f, 0.62f));
                    AdvanceHost(HostStep.FeedShot);
                    return;
                }

                case HostStep.FeedShot:
                {
                    if (guestPlayer == null) { FailHostNow("guest player missing at feed shot"); return; }
                    if (++_settled < 1) return;
                    _screen.Hud.Refresh();
                    string expectedFeed = $"You knocked out {guestPlayer.Name}";
                    string feedText = _screen.Hud.FeedText;
                    int failStart = _failures.Count;
                    Check(feedText.Contains(expectedFeed, StringComparison.Ordinal),
                        $"feed expected \"{expectedFeed}\", got \"{feedText}\"");
                    Check(_session.Feed.Entries.Any(e => e.Text == expectedFeed && e.Good && !e.Bad),
                        $"EventFeed missing green kill entry \"{expectedFeed}\"");
                    Check(!_screen.Hud.WalletVisible && _screen.Hud.WalletText.Length == 0,
                        $"feed expected wallet hidden in FFA, got visible={_screen.Hud.WalletVisible} text=\"{_screen.Hud.WalletText}\"");
                    Check(FontCheck.MissingGlyphs(_screen.Hud).Length == 0,
                        $"feed missing HUD glyphs: {FontCheck.MissingGlyphs(_screen.Hud)}");
                    if (_failures.Count == failStart)
                    {
                        GD.Print($"[ffa] feed OK killer={hostPlayer.Name} victim={guestPlayer.Name} line=\"{expectedFeed}\" feed=\"{feedText.Replace('\n', '|')}\"");
                    }
                    SaveShot("ffa-feed", ViewportCrop(0f, 0.62f, 0.54f, 0.38f));
                    AdvanceHost(HostStep.FeedFlush);
                    return;
                }

                case HostStep.FeedFlush:
                    if (_frames < 2) return;
                    AdvanceHost(HostStep.WaitRespawn);
                    return;

                case HostStep.WaitRespawn:
                {
                    if (guestPlayer == null) { FailHostNow("guest player missing while waiting for respawn"); return; }
                    if (guestPlayer.Dead || _hostRespawnEvent == null) return;

                    uint ffaRespawnTicks = Math.Max(1u, SimConstants.SecondsToTicks(server.Content.Balance.GetDouble("ffaRespawnSeconds")));
                    uint ffaProtectionTicks = SimConstants.SecondsToTicks(server.Content.Balance.GetDouble("ffaProtectionSeconds"));
                    uint actualRespawnTick = guestPlayer.ProtectedUntilTick >= ffaProtectionTicks
                        ? guestPlayer.ProtectedUntilTick - ffaProtectionTicks : 0u;
                    uint delayTicks = actualRespawnTick >= _koTick ? actualRespawnTick - _koTick : 0u;
                    double delaySec = SimConstants.TicksToSeconds(delayTicks);
                    double protSec = SimConstants.TicksToSeconds(guestPlayer.ProtectedUntilTick >= actualRespawnTick
                        ? guestPlayer.ProtectedUntilTick - actualRespawnTick : 0u);

                    int spawnIdx = -1;
                    float bestSpawnDist = float.MaxValue;
                    for (int i = 0; i < server.FfaSpawnCount; i++)
                    {
                        var (sx, sz) = server.GetFfaSpawnPoint(i);
                        float d = Distance(guestPlayer.Move.X, guestPlayer.Move.Z, sx, sz);
                        if (d < bestSpawnDist) { bestSpawnDist = d; spawnIdx = i; }
                    }

                    int failStart = _failures.Count;
                    Check(!guestPlayer.Dead, "guest still Dead after respawn");
                    Check(MathF.Abs(guestPlayer.Hp - 100f) < 0.001f, $"respawn expected guest HP == 100, got {guestPlayer.Hp:0.##}");
                    Check(delayTicks == ffaRespawnTicks,
                        $"respawn delay was {delayTicks} ticks ({delaySec:0.00}s), expected {ffaRespawnTicks} ticks ({SimConstants.TicksToSeconds(ffaRespawnTicks):0.00}s)");
                    Check(actualRespawnTick == _expectedRespawnTick,
                        $"actual respawn tick {actualRespawnTick} != expectedRespawnTick {_expectedRespawnTick}");
                    Check(server.Protected(guestPlayer), "guest was not Protected immediately after respawn");
                    Check(guestPlayer.ProtectedUntilTick == _hostRespawnEvent.ProtectedUntilTick && guestPlayer.ProtectedUntilTick > server.Tick,
                        $"respawn ProtectedUntilTick mismatch: server={guestPlayer.ProtectedUntilTick} event={_hostRespawnEvent.ProtectedUntilTick} now={server.Tick}");
                    Check(spawnIdx >= 0 && bestSpawnDist < 0.15f,
                        $"guest respawn pos ({guestPlayer.Move.X:0.00},{guestPlayer.Move.Z:0.00}) not at any FFA spawn point (nearest idx={spawnIdx}, dist={bestSpawnDist:0.00}m)");
                    if (_failures.Count == failStart)
                    {
                        GD.Print(string.Format(CultureInfo.InvariantCulture,
                            "[ffa] respawn OK delay={0}ticks ({1:0.00}s) guestHp={2:0.#} protected={3} protectedUntil={4} ({5:0.00}s) spawnIdx={6} pos=({7:0.00},{8:0.00})",
                            delayTicks, delaySec, guestPlayer.Hp, server.Protected(guestPlayer), guestPlayer.ProtectedUntilTick, protSec, spawnIdx, guestPlayer.Move.X, guestPlayer.Move.Z));
                    }
                    _respawnAsserted = true;
                    // Look toward the direction of the respawned guest.
                    client.Input.YawRadians = MathF.Atan2(-(guestPlayer.Move.X - hostPlayer.Move.X), -(guestPlayer.Move.Z - hostPlayer.Move.Z));
                    client.Input.PitchRadians = -0.05f;
                    AdvanceHost(HostStep.RespawnShot);
                    return;
                }

                case HostStep.RespawnShot:
                    if (++_settled < 2) return;
                    _screen.Hud.Refresh();
                    SaveShot("ffa-respawn", ViewportCrop(0f, 0.62f, 0.52f, 0.38f));
                    AdvanceHost(HostStep.RespawnFlush);
                    return;

                case HostStep.RespawnFlush:
                    if (_frames < FlushFrames || !HasSignal("ffa-guest-ko-done") || !HasSignal("ffa-guest-respawn-done")) return;
                    AdvanceHost(HostStep.ScoreCheck);
                    return;

                case HostStep.ScoreCheck:
                {
                    if (guestPlayer == null) { FailHostNow("guest player missing at score check"); return; }
                    if (++_settled < 2) return;
                    _screen.Hud.Refresh();
                    int failStart = _failures.Count;
                    Check(_respawnAsserted, "respawn check did not run before score check");
                    Check(hostPlayer.FfaKills == 1, $"expected host FfaKills == 1, got {hostPlayer.FfaKills}");
                    Check(guestPlayer.FfaKills == 0, $"expected guest FfaKills == 0, got {guestPlayer.FfaKills}");
                    Check(_hostDiedEvent != null && _hostDiedEvent.Player == guestPlayer.Id && _hostDiedEvent.KillerPlayer == hostPlayer.Id,
                        $"host client PlayerDiedEvent killer mismatch: event={_hostDiedEvent?.KillerPlayer.ToString() ?? "null"}, expected {hostPlayer.Id}");
                    if (_failures.Count == failStart)
                    {
                        GD.Print($"[ffa] score OK hostKills={hostPlayer.FfaKills} guestKills={guestPlayer.FfaKills} clientSawKiller={_hostDiedEvent!.KillerPlayer} victim={_hostDiedEvent.Player}");
                    }
                    SaveShot("ffa-score", ViewportCrop(0f, 0f, 0.48f, 0.20f));
                    AdvanceHost(HostStep.ScoreFlush);
                    return;
                }

                case HostStep.ScoreFlush:
                    if (_frames < FlushFrames) return;
                    AdvanceHost(HostStep.PlateShot);
                    return;

                case HostStep.PlateShot:
                {
                    if (++_settled < 2) return;
                    _screen.Hud.Refresh();
                    var stack = _screen.Hud.TopStack;
                    var plate = _screen.Hud.TopPlate.GetGlobalRect();
                    int failStart = _failures.Count;
                    Check(_screen.Hud.PhaseText.StartsWith("FREE-FOR-ALL   MATCH", StringComparison.Ordinal),
                        $"plate expected FREE-FOR-ALL MATCH text, got \"{_screen.Hud.PhaseText}\"");
                    Check(_screen.Hud.PhaseText.Contains("1 / 20", StringComparison.Ordinal),
                        $"plate expected \"1 / 20\" kill score, got \"{_screen.Hud.PhaseText}\"");
                    Check(!_screen.Hud.WalletVisible && _screen.Hud.WalletText.Length == 0 && _screen.Hud.EarnPopText.Length == 0,
                        $"plate expected wallet/earnPop hidden in FFA, got walletVisible={_screen.Hud.WalletVisible} wallet=\"{_screen.Hud.WalletText}\" pop=\"{_screen.Hud.EarnPopText}\"");
                    Check(stack.Length == 2 && stack[0].Name == "Phase" && stack[1].Name == "TimeBar",
                        $"plate expected TopStack [Phase, TimeBar], got [{string.Join(", ", stack.Select(c => c.Name.ToString()))}]");
                    for (int i = 0; i + 1 < stack.Length; i++)
                    {
                        Rect2 upper = stack[i].GetGlobalRect(), lower = stack[i + 1].GetGlobalRect();
                        Check(upper.End.Y + 2f <= lower.Position.Y, $"plate HUD {stack[i].Name} touches {stack[i + 1].Name}");
                    }
                    for (int i = 0; i < stack.Length; i++)
                    {
                        var rect = stack[i].GetGlobalRect();
                        Check(plate.Encloses(rect), $"plate HUD {stack[i].Name} at {rect} is not inside TopPlate {plate}");
                        Check(rect.Size.X >= stack[i].GetCombinedMinimumSize().X && rect.Size.Y >= stack[i].GetCombinedMinimumSize().Y,
                            $"plate HUD {stack[i].Name} size {rect.Size} smaller than minimum {stack[i].GetCombinedMinimumSize()}");
                    }
                    Check(FontCheck.MissingGlyphs(_screen.Hud).Length == 0,
                        $"plate missing HUD glyphs: {FontCheck.MissingGlyphs(_screen.Hud)}");
                    if (_failures.Count == failStart)
                    {
                        GD.Print($"[ffa] plate OK phaseText=\"{_screen.Hud.PhaseText}\" walletVisible={_screen.Hud.WalletVisible} stack=[{string.Join(",", stack.Select(c => c.Name.ToString()))}] plate=({plate.Position.X:0},{plate.Position.Y:0},{plate.Size.X:0}x{plate.Size.Y:0})");
                    }
                    SaveShot("ffa-plate", ViewportCrop(0f, 0f, 0.48f, 0.20f));
                    AdvanceHost(HostStep.PlateFlush);
                    return;
                }

                case HostStep.PlateFlush:
                    if (_frames < FlushFrames) return;
                    AdvanceHost(HostStep.TabShot);
                    return;

                case HostStep.TabShot:
                {
                    if (guestPlayer == null) { FailHostNow("guest player missing at Tab scoreboard shot"); return; }
                    // Hold the live FFA scoreboard via the exact same held flag driven by InputActions.Scoreboard (Tab).
                    _screen.Hud.ScoreboardHeld = true;
                    _screen.Hud.Refresh();
                    if (!_screen.Hud.Overlay.Visible || ++_settled < 4) return;
                    var liveRanking = HudText.FfaLiveRankingLines(world);
                    string expectedRank1 = $"#1  {hostPlayer.Name} {HudText.FfaLocalTag}{HudText.Dot}1 kill";
                    string expectedRank2 = $"#2  {guestPlayer.Name}{HudText.Dot}0 kills";
                    var card = _screen.Hud.Overlay.GetGlobalRect();
                    var plate = _screen.Hud.TopPlate.GetGlobalRect();
                    int failStart = _failures.Count;
                    Check(InputMap.HasAction(InputActions.Scoreboard), "InputActions.Scoreboard was not registered");
                    Check(InputMap.HasAction(InputActions.FfaInventory), "InputActions.FfaInventory was not registered");
                    Check(_screen.Hud.Overlay.Visible, "tab scoreboard overlay was not visible while ScoreboardHeld == true");
                    Check(!_screen.Hud.CrosshairShown, "crosshair stayed visible over Tab scoreboard overlay");
                    Check(!_screen.Hud.WalletVisible, "wallet unexpectedly visible during Tab scoreboard");
                    Check(liveRanking.Count == 2, $"tab scoreboard expected 2 ranking lines, got {liveRanking.Count}");
                    if (liveRanking.Count >= 2)
                    {
                        Check(liveRanking[0] == expectedRank1, $"tab rank1 expected \"{expectedRank1}\", got \"{liveRanking[0]}\"");
                        Check(liveRanking[1] == expectedRank2, $"tab rank2 expected \"{expectedRank2}\", got \"{liveRanking[1]}\"");
                        Check(_screen.Hud.OverlayText.Contains(expectedRank1, StringComparison.Ordinal),
                            $"tab overlay missing rank1 \"{expectedRank1}\"; got \"{_screen.Hud.OverlayText}\"");
                        Check(_screen.Hud.OverlayText.Contains(expectedRank2, StringComparison.Ordinal),
                            $"tab overlay missing rank2 \"{expectedRank2}\"; got \"{_screen.Hud.OverlayText}\"");
                    }
                    Check(!card.Intersects(plate), $"tab overlay {card} overlaps TopPlate {plate}");
                    Check(FontCheck.MissingGlyphs(_screen.Hud).Length == 0,
                        $"tab overlay missing HUD glyphs: {FontCheck.MissingGlyphs(_screen.Hud)}");
                    if (_screen.Hud.GetParent() is Node uiLayer) _hudBounds.Check(uiLayer, _failures);
                    if (_failures.Count == failStart)
                    {
                        GD.Print($"[ffa] tab OK overlayVisible={_screen.Hud.Overlay.Visible} rank1=\"{liveRanking[0]}\" rank2=\"{liveRanking[1]}\"");
                    }
                    SaveShot("ffa-tab", ControlCrop(_screen.Hud.Overlay));
                    AdvanceHost(HostStep.TabFlush);
                    return;
                }

                case HostStep.TabFlush:
                    if (_frames < FlushFrames) return;
                    _screen.Hud.ScoreboardHeld = false;
                    _screen.Hud.Refresh();
                    Check(!_screen.Hud.Overlay.Visible, "tab scoreboard stayed visible after releasing ScoreboardHeld");
                    _continueSent = false;
                    AdvanceHost(HostStep.EndMatch);
                    return;

                case HostStep.EndMatch:
                {
                    if (!_continueSent && client.PendingRequestCount == 0)
                    {
                        Check(server.Run.Phase == RunPhase.Delivery && server.ClockStopped && world.ClockStopped,
                            $"end-match expected Delivery with ClockStopped, got phase={server.Run.Phase} clockStopped={server.ClockStopped}/{world.ClockStopped}");
                        uint req = client.PressGo();
                        if (req == 0)
                        {
                            FailHostNow("host ClientRuntime.PressGo() returned 0 when ending stopped-clock FFA match");
                            return;
                        }
                        _continueSent = true;
                        AdvanceHost(HostStep.WaitResults);
                    }
                    return;
                }

                case HostStep.WaitResults:
                {
                    if (guestPlayer == null) { FailHostNow("guest player missing at results"); return; }
                    if (server.Run.Phase != RunPhase.Results || world.Global.Phase != RunPhase.Results
                        || server.Run.Results == null || world.Results == null || !_screen.Hud.Overlay.Visible)
                        return;
                    if (++_settled < 8) return;
                    _screen.Hud.Refresh();
                    var r = world.Results;
                    var ranking = HudText.FfaRankingLines(world, r);
                    string expectedRank1 = $"#1  {hostPlayer.Name}{HudText.Dot}1 kill{HudText.Dot}{HudText.FfaWinnerTag}";
                    string expectedRank2 = $"#2  {guestPlayer.Name}{HudText.Dot}0 kills";
                    int failStart = _failures.Count;
                    Check(server.Run.Results.Winner == hostPlayer.Id,
                        $"server Results.Winner was {server.Run.Results.Winner}, expected {hostPlayer.Id}");
                    Check(r.Winner == hostPlayer.Id,
                        $"client Results.Winner was {r.Winner}, expected {hostPlayer.Id}");
                    Check(ranking.Count == 2, $"host results expected 2 ranking lines, got {ranking.Count}");
                    if (ranking.Count >= 2)
                    {
                        Check(ranking[0] == expectedRank1, $"host rank1 expected \"{expectedRank1}\", got \"{ranking[0]}\"");
                        Check(ranking[1] == expectedRank2, $"host rank2 expected \"{expectedRank2}\", got \"{ranking[1]}\"");
                        Check(_screen.Hud.OverlayText.Contains(ranking[0], StringComparison.Ordinal),
                            $"host overlay missing rank1 \"{ranking[0]}\"");
                        Check(_screen.Hud.OverlayText.Contains(ranking[1], StringComparison.Ordinal),
                            $"host overlay missing rank2 \"{ranking[1]}\"");
                    }
                    Check(HudText.PostOfficeTracker(world).Length == 0,
                        $"host results expected empty PostOfficeTracker, got \"{HudText.PostOfficeTracker(world)}\"");
                    Check(_screen.Hud.PostOfficeText.Length == 0 && _screen.Hud.PostOfficeBar < 0f,
                        $"host results expected Post Office tracker hidden, got text=\"{_screen.Hud.PostOfficeText}\" bar={_screen.Hud.PostOfficeBar:0.##}");
                    Check(!_screen.Hud.TrackerTexts.Any(t => t.Contains("Post Office", StringComparison.Ordinal)),
                        $"host results TrackerTexts unexpectedly contained Post Office: [{string.Join(", ", _screen.Hud.TrackerTexts)}]");
                    Check(_screen.Hud.Profile != null, "host results expected loaded Profile on HUD");
                    Check(HudText.RankTracker(world, _screen.Hud.Profile?.Profile).Length == 0,
                        $"host results expected empty RankTracker, got \"{HudText.RankTracker(world, _screen.Hud.Profile?.Profile)}\"");
                    Check(!_screen.Hud.RankVisible && _screen.Hud.RankText.Length == 0,
                        $"host results expected Postal Rank tracker hidden, got visible={_screen.Hud.RankVisible} text=\"{_screen.Hud.RankText}\"");
                    Check(!_screen.Hud.TrackerTexts.Any(t => t.Contains("Postal Rank", StringComparison.Ordinal)),
                        $"host results TrackerTexts unexpectedly contained Postal Rank: [{string.Join(", ", _screen.Hud.TrackerTexts)}]");
                    Check(HudText.Wallet(world.Global).Length == 0,
                        $"host results expected empty Wallet, got \"{HudText.Wallet(world.Global)}\"");
                    Check(!_screen.Hud.WalletVisible && _screen.Hud.WalletText.Length == 0 && _screen.Hud.EarnPopText.Length == 0,
                        $"host results expected gold readout hidden, got visible={_screen.Hud.WalletVisible} text=\"{_screen.Hud.WalletText}\" pop=\"{_screen.Hud.EarnPopText}\"");
                    Check(!_screen.Hud.TopStack.Any(c => c.Name == "Wallet"),
                        $"host results TopStack unexpectedly contained Wallet: [{string.Join(", ", _screen.Hud.TopStack.Select(c => c.Name.ToString()))}]");
                    Check(FontCheck.MissingGlyphs(_screen.Hud).Length == 0,
                        $"host results missing HUD glyphs: {FontCheck.MissingGlyphs(_screen.Hud)}");
                    if (_screen.Hud.GetParent() is Node uiLayer) _hudBounds.Check(uiLayer, _failures);
                    if (_failures.Count == failStart)
                    {
                        GD.Print($"[ffa] results OK winner={r.Winner} ({hostPlayer.Name}) rank1=\"{ranking[0]}\" rank2=\"{ranking[1]}\" postOfficeTracker=hidden rank=hidden gold=hidden");
                    }
                    SaveShot("ffa-results", ControlCrop(_screen.Hud.Overlay));
                    AdvanceHost(HostStep.ResultsFlush);
                    return;
                }

                case HostStep.ResultsFlush:
                    if (_frames < FlushFrames) return;
                    WriteSignal("ffa-host-results-ready");
                    AdvanceHost(HostStep.WaitGuestResults);
                    return;

                case HostStep.WaitGuestResults:
                    if (!HasSignal("ffa-guest-results-done")) return;
                    _hostStep = HostStep.Done;
                    Harness.Finish(this, _failures, ok: "FFA SHOTS OK", fail: "[ffa] FAIL ", delaySeconds: 0.5);
                    return;
            }
        }
    }
}
