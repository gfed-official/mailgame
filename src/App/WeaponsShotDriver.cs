using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.App
{
    /// <summary>
    /// Flag-gated two-client verification and screenshot driver for ML-52 part 1 (4 new shop weapons).
    /// Host (<c>--weapons-shot [--port=N --wait-players=2] --shots=DIR</c>):
    /// 1. waits for 2 players in Lobby, toggles FFA, starts the run with <see cref="PlaytestFlags.NoTimer"/>,
    ///    waits through Generating + countdown into Delivery;
    /// 2. places host and guest on an open, flat, walkable segment facing each other (1.5 m for Letter Opener
    ///    melee reach, 6.0 m for Stamp Shooter, Bulk Mailer, and Boomerang Parcel), gives the host all four
    ///    new weapons in the hotbar plus Stone ammo, waits for protection to clear and guest readiness;
    /// 3. selects each weapon in turn and fires through the real <see cref="InputButtons.Attack"/> input path,
    ///    asserting exact guest HP drops (<c>ffaDamage</c>; Bulk Mailer <c>hits * ffaDamage</c> with <c>hits &gt;= 1</c>),
    ///    capturing host VFX shots (<c>weapon-letter-opener.png</c>, <c>weapon-stamp-shooter.png</c>,
    ///    <c>weapon-bulk-mailer.png</c>, <c>weapon-boomerang-out.png</c>, <c>weapon-boomerang-return.png</c>) and
    ///    resetting guest HP to 100 between weapons so nobody gets knocked out;
    /// 4. restarts to Lobby, toggles FFA off, starts a Normal co-op run on shift 2 with 2000 gold, opens
    ///    ShopPanel at the Post Office counter, verifies all four new weapon entries are visible, and saves
    ///    <c>weapon-shop.png</c>.
    /// Guest (<c>--weapons-guest --join=127.0.0.1:N --shots=DIR</c>) holds still facing the host and saves
    /// its view of each weapon hit (<c>weapon-guest-letter-opener.png</c>, <c>weapon-guest-stamp-shooter.png</c>,
    /// <c>weapon-guest-bulk-mailer.png</c>, <c>weapon-guest-boomerang.png</c>).
    /// </summary>
    public partial class WeaponsShotDriver : Node
    {
        private enum HostStep
        {
            WaitPlayers,
            WaitFfaLobby,
            WaitMatch,
            PlaceAndArm,
            WaitPlacement,
            WaitGuestReady,
            ArmLetterOpener,
            FireLetterOpener,
            WaitLetterOpenerHit,
            WaitGuestLetterOpenerDone,
            MoveToRanged,
            WaitRangedReady,
            ArmStampShooter,
            FireStampShooter,
            WaitStampShooterHit,
            WaitGuestStampShooterDone,
            ArmBulkMailer,
            FireBulkMailer,
            WaitBulkMailerHit,
            WaitGuestBulkMailerDone,
            ArmBoomerang,
            FireBoomerang,
            WaitBoomerangOut,
            WaitBoomerangReturn,
            WaitBoomerangCaught,
            WaitGuestBoomerangDone,
            RestartToLobby,
            WaitCoopLobby,
            ToggleFfaOff,
            WaitNormalLobby,
            StartCoopShift2,
            WaitCoopPrep,
            MoveToShop,
            OpenShop,
            ShopFlush,
            Done,
        }

        private enum GuestStep
        {
            WaitHostReady,
            SettleReady,
            WaitLetterOpenerHit,
            LetterOpenerFlush,
            WaitRangedStage,
            WaitStampShooterHit,
            StampShooterFlush,
            WaitBulkStage,
            WaitBulkMailerHit,
            BulkMailerFlush,
            WaitBoomerangStage,
            WaitBoomerangHit,
            BoomerangFlush,
            WaitAllDone,
            Done,
        }

        private const int MaxStepFrames = 1800;
        private const int MaxWaitFrames = 60 * 180;
        private const int FlushFrames = 4;
        private const float RangedDistance = 6.0f;
        private const float MeleeDistance = 1.5f;
        private const float ShopStandOff = 1.0f;

        private static readonly string[] SignalFiles =
        {
            "weapons-host-ready",
            "weapons-guest-ready",
            "weapons-guest-letter-opener-done",
            "weapons-stage-stamp",
            "weapons-guest-stamp-ready",
            "weapons-guest-stamp-shooter-done",
            "weapons-stage-bulk",
            "weapons-guest-bulk-ready",
            "weapons-guest-bulk-mailer-done",
            "weapons-stage-boomerang",
            "weapons-guest-boomerang-ready",
            "weapons-guest-boomerang-done",
            "weapons-all-done",
        };

        public string? ShotDir;
        public int WaitPlayers = 2;
        public bool Guest;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private readonly HudBounds _hudBounds = new HudBounds();

        private HostStep _hostStep = HostStep.WaitPlayers;
        private GuestStep _guestStep = GuestStep.WaitHostReady;
        private int _frames;
        private int _settled;

        private EntityId _guestId;
        private float _rangedHostX, _rangedHostZ, _meleeHostX, _meleeHostZ, _guestX, _guestZ;
        private float _hostAimYaw, _guestAimYaw;
        private bool _startSent;
        private bool _boomerangOutShotSaved;
        private float _boomerangOutElapsedSec;
        private float _boomerangReturnElapsedSec;

        private WeaponFiredEvent? _lastWeaponFired;
        private BoomerangEvent? _lastBoomerangThrown;
        private BoomerangEvent? _lastBoomerangHit;
        private BoomerangEvent? _lastBoomerangReturn;
        private BoomerangEvent? _lastBoomerangGone;
        private int _weaponFiredSeq;
        private int _weaponFiredMark;
        private int _boomerangHitSeq;
        private int _boomerangHitMark;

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
            if (ev is WeaponFiredEvent wf)
            {
                _lastWeaponFired = wf;
                _weaponFiredSeq++;
            }
            else if (ev is BoomerangEvent be)
            {
                switch (be.Stage)
                {
                    case BoomerangStage.Thrown:
                        _lastBoomerangThrown = be;
                        _boomerangOutElapsedSec = 0f;
                        break;
                    case BoomerangStage.Hit:
                        _lastBoomerangHit = be;
                        _boomerangHitSeq++;
                        break;
                    case BoomerangStage.Return:
                        _lastBoomerangReturn = be;
                        _boomerangReturnElapsedSec = 0f;
                        break;
                    case BoomerangStage.Gone: _lastBoomerangGone = be; break;
                }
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

        private void SaveShot(string name)
        {
            if (string.IsNullOrWhiteSpace(ShotDir)) return;
            string path = System.IO.Path.Combine(ShotDir, name + ".png");
            Action? save = null;
            save = () =>
            {
                RenderingServer.FramePostDraw -= save;
                if (!IsInsideTree()) return;
                using var img = GetViewport().GetTexture().GetImage();
                img.SavePng(path);
            };
            RenderingServer.FramePostDraw += save;
            GD.Print($"[weapons] saved {path}");
        }

        private static bool ClientNear(ClientWorld world, float x, float z, float tol = 0.35f) =>
            MathF.Abs(world.Local.X - x) <= tol && MathF.Abs(world.Local.Z - z) <= tol;

        private static float Distance(float x0, float z0, float x1, float z1)
        {
            float dx = x1 - x0, dz = z1 - z0;
            return MathF.Sqrt(dx * dx + dz * dz);
        }

        private static void TeleportPlayer(SimWorld server, Player p, float x, float z, float yaw)
        {
            p.Move = new PlayerMoveState
            {
                X = x,
                Z = z,
                Y = server.Map.HeightAt(x, z),
                Grounded = true,
                Yaw = PlayerInput.QuantizeYaw(yaw),
            };
        }

        private static bool IsPointClear(SimWorld server, float wx, float wz)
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
            return true;
        }

        private static bool IsSegmentClear(SimWorld server, float hx, float hz, float dx, float dz, float distance, float clearLength, bool preferStreet)
        {
            var map = server.Map;
            const float tile = SimConstants.TileSize;
            float gx = hx + dx * distance, gz = hz + dz * distance;
            if (!IsPointClear(server, hx, hz) || !IsPointClear(server, gx, gz)) return false;
            float h0 = map.HeightAt(hx, hz);
            if (MathF.Abs(map.HeightAt(gx, gz) - h0) > 0.25f) return false;

            int samples = Math.Max(16, (int)MathF.Ceiling(clearLength / 0.45f));
            for (int s = 0; s <= samples; s++)
            {
                float dist = clearLength * s / samples;
                float sx = hx + dx * dist;
                float sz = hz + dz * dist;
                if (!IsPointClear(server, sx, sz)) return false;
                if (MathF.Abs(map.HeightAt(sx, sz) - h0) > 0.35f) return false;
                if (preferStreet && dist <= distance)
                {
                    int tx = (int)MathF.Floor(sx / tile);
                    int tz = (int)MathF.Floor(sz / tile);
                    if (map.GetTile(tx, tz) != TileType.Street) return false;
                }
            }
            return true;
        }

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

            // Pass 0: long clear street (14 m so boomerang flies well past guest); Pass 1: long clear land (12 m); Pass 2: 7 m fallback.
            float[] clearLengths = { 14f, 12f, 7f };
            bool[] streetPrefs = { true, false, false };
            for (int pass = 0; pass < clearLengths.Length; pass++)
            {
                bool preferStreet = streetPrefs[pass];
                float clearLen = clearLengths[pass];
                for (int i = 0; i < candidates.Count; i++)
                {
                    var (tx, tz, _) = candidates[i];
                    if (preferStreet && map.GetTile(tx, tz) != TileType.Street) continue;
                    float cx = (tx + 0.5f) * tile;
                    float cz = (tz + 0.5f) * tile;
                    for (int a = 0; a < angles.Length; a++)
                    {
                        float dirX = MathF.Cos(angles[a]);
                        float dirZ = MathF.Sin(angles[a]);
                        if (IsSegmentClear(server, cx, cz, dirX, dirZ, distance, clearLen, preferStreet))
                        {
                            hx = cx;
                            hz = cz;
                            gx = cx + dirX * distance;
                            gz = cz + dirZ * distance;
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
            Harness.Finish(this, _failures, ok: "[weapons] WEAPONS OK", fail: "[weapons] WEAPONS FAIL: ");
        }

        private void FailGuestNow(string reason)
        {
            _failures.Add(reason);
            _guestStep = GuestStep.Done;
            Harness.Finish(this, _failures, ok: "[weapons] WEAPONS GUEST OK", fail: "[weapons] WEAPONS FAIL: ");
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
                HostProcess(delta);
            }
        }

        // ---------------------------------------------------------------- guest

        private void GuestProcess()
        {
            var client = _session.Client;
            var world = client.World;
            if (world == null || !world.HasLocal || _screen.World.Map != world.Map) return;
            _screen.Hud.Refresh();

            client.Input.MoveX = 0f;
            client.Input.MoveZ = 0f;
            client.Input.Buttons = InputButtons.None;

            int limit = _guestStep is GuestStep.WaitHostReady or GuestStep.WaitAllDone
                ? MaxWaitFrames : MaxStepFrames;
            if (++_frames > limit)
            {
                FailGuestNow($"guest timed out at {_guestStep} (phase={world.Global.Phase}, hp={world.LocalHp:0.#}, pos=({world.Local.X:0.0},{world.Local.Z:0.0}))");
                return;
            }

            switch (_guestStep)
            {
                case GuestStep.WaitHostReady:
                {
                    if (!HasSignal("weapons-host-ready") || world.Global.Phase != RunPhase.Delivery || world.Local.Dead) return;
                    string text = File.ReadAllText(SignalPath("weapons-host-ready")).Trim();
                    string[] parts = text.Split(',');
                    if (parts.Length != 6
                        || !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out _meleeHostX)
                        || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _meleeHostZ)
                        || !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out _rangedHostX)
                        || !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out _rangedHostZ)
                        || !float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out _guestX)
                        || !float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out _guestZ))
                    {
                        FailGuestNow($"guest could not parse weapons-host-ready signal: \"{text}\"");
                        return;
                    }
                    _guestAimYaw = MathF.Atan2(-(_rangedHostX - _guestX), -(_rangedHostZ - _guestZ));
                    client.Input.YawRadians = _guestAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    AdvanceGuest(GuestStep.SettleReady);
                    return;
                }

                case GuestStep.SettleReady:
                {
                    client.Input.YawRadians = _guestAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (!ClientNear(world, _guestX, _guestZ) || MathF.Abs(world.LocalHp - 100f) > 0.01f || world.LocalProtected)
                        return;
                    if (++_settled < 4) return;
                    _weaponFiredMark = _weaponFiredSeq;
                    WriteSignal("weapons-guest-ready");
                    AdvanceGuest(GuestStep.WaitLetterOpenerHit);
                    return;
                }

                case GuestStep.WaitLetterOpenerHit:
                {
                    client.Input.YawRadians = _guestAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (_weaponFiredSeq <= _weaponFiredMark || world.LocalHp >= 99.9f) return;
                    Check(MathF.Abs(world.LocalHp - 93f) < 0.05f, $"guest letter_opener expected HP 93, got {world.LocalHp:0.##}");
                    GD.Print(string.Format(CultureInfo.InvariantCulture, "[weapons] guest letter-opener OK hp={0:0.#}", world.LocalHp));
                    SaveShot("weapon-guest-letter-opener");
                    AdvanceGuest(GuestStep.LetterOpenerFlush);
                    return;
                }

                case GuestStep.LetterOpenerFlush:
                    if (_frames < FlushFrames) return;
                    WriteSignal("weapons-guest-letter-opener-done");
                    AdvanceGuest(GuestStep.WaitRangedStage);
                    return;

                case GuestStep.WaitRangedStage:
                {
                    client.Input.YawRadians = _guestAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (!HasSignal("weapons-stage-stamp") || MathF.Abs(world.LocalHp - 100f) > 0.01f) return;
                    if (++_settled < 4) return;
                    _weaponFiredMark = _weaponFiredSeq;
                    WriteSignal("weapons-guest-stamp-ready");
                    AdvanceGuest(GuestStep.WaitStampShooterHit);
                    return;
                }

                case GuestStep.WaitStampShooterHit:
                {
                    client.Input.YawRadians = _guestAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (_weaponFiredSeq <= _weaponFiredMark || world.LocalHp >= 99.9f) return;
                    Check(MathF.Abs(world.LocalHp - 96f) < 0.05f, $"guest stamp_shooter expected HP 96, got {world.LocalHp:0.##}");
                    GD.Print(string.Format(CultureInfo.InvariantCulture, "[weapons] guest stamp-shooter OK hp={0:0.#}", world.LocalHp));
                    SaveShot("weapon-guest-stamp-shooter");
                    AdvanceGuest(GuestStep.StampShooterFlush);
                    return;
                }

                case GuestStep.StampShooterFlush:
                    if (_frames < FlushFrames) return;
                    WriteSignal("weapons-guest-stamp-shooter-done");
                    AdvanceGuest(GuestStep.WaitBulkStage);
                    return;

                case GuestStep.WaitBulkStage:
                {
                    client.Input.YawRadians = _guestAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (!HasSignal("weapons-stage-bulk") || MathF.Abs(world.LocalHp - 100f) > 0.01f) return;
                    if (++_settled < 4) return;
                    _weaponFiredMark = _weaponFiredSeq;
                    WriteSignal("weapons-guest-bulk-ready");
                    AdvanceGuest(GuestStep.WaitBulkMailerHit);
                    return;
                }

                case GuestStep.WaitBulkMailerHit:
                {
                    client.Input.YawRadians = _guestAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (_weaponFiredSeq <= _weaponFiredMark || world.LocalHp >= 99.9f) return;
                    Check(world.LocalHp <= 96.05f, $"guest bulk_mailer expected HP <= 96, got {world.LocalHp:0.##}");
                    GD.Print(string.Format(CultureInfo.InvariantCulture, "[weapons] guest bulk-mailer OK hp={0:0.#}", world.LocalHp));
                    SaveShot("weapon-guest-bulk-mailer");
                    AdvanceGuest(GuestStep.BulkMailerFlush);
                    return;
                }

                case GuestStep.BulkMailerFlush:
                    if (_frames < FlushFrames) return;
                    WriteSignal("weapons-guest-bulk-mailer-done");
                    AdvanceGuest(GuestStep.WaitBoomerangStage);
                    return;

                case GuestStep.WaitBoomerangStage:
                {
                    client.Input.YawRadians = _guestAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (!HasSignal("weapons-stage-boomerang") || MathF.Abs(world.LocalHp - 100f) > 0.01f) return;
                    if (++_settled < 4) return;
                    _boomerangHitMark = _boomerangHitSeq;
                    WriteSignal("weapons-guest-boomerang-ready");
                    AdvanceGuest(GuestStep.WaitBoomerangHit);
                    return;
                }

                case GuestStep.WaitBoomerangHit:
                {
                    client.Input.YawRadians = _guestAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (_boomerangHitSeq <= _boomerangHitMark || world.LocalHp >= 99.9f) return;
                    Check(MathF.Abs(world.LocalHp - 80f) < 0.05f, $"guest boomerang expected HP 80, got {world.LocalHp:0.##}");
                    GD.Print(string.Format(CultureInfo.InvariantCulture, "[weapons] guest boomerang OK hp={0:0.#}", world.LocalHp));
                    SaveShot("weapon-guest-boomerang");
                    AdvanceGuest(GuestStep.BoomerangFlush);
                    return;
                }

                case GuestStep.BoomerangFlush:
                    if (_frames < FlushFrames) return;
                    WriteSignal("weapons-guest-boomerang-done");
                    AdvanceGuest(GuestStep.WaitAllDone);
                    return;

                case GuestStep.WaitAllDone:
                    if (!HasSignal("weapons-all-done")) return;
                    _guestStep = GuestStep.Done;
                    Harness.Finish(this, _failures, ok: "[weapons] WEAPONS GUEST OK", fail: "[weapons] WEAPONS FAIL: ", delaySeconds: 0.4);
                    return;
            }
        }

        // ---------------------------------------------------------------- host

        private byte SlotOf(ClientWorld world, string itemId)
        {
            var def = world.Content.Item(itemId);
            var entry = world.Hotbar.Entries.FirstOrDefault(e => e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == def.Index);
            return entry != null ? (byte)entry.X : (byte)0;
        }

        private void HostProcess(double delta)
        {
            var client = _session.Client;
            var world = client.World;
            var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal || _screen.World.Map != world.Map) return;
            var hostPlayer = server.GetPlayer(world.LocalId);
            if (hostPlayer == null) return;
            _screen.Hud.Refresh();

            int limit = _hostStep is HostStep.WaitPlayers or HostStep.WaitMatch or HostStep.WaitGuestReady
                or HostStep.WaitGuestLetterOpenerDone or HostStep.WaitGuestStampShooterDone
                or HostStep.WaitGuestBulkMailerDone or HostStep.WaitGuestBoomerangDone
                ? MaxWaitFrames : MaxStepFrames;
            if (++_frames > limit)
            {
                var g = _guestId.IsNone ? null : server.GetPlayer(_guestId);
                FailHostNow($"host timed out at {_hostStep} (phase={server.Run.Phase}/{world.Global.Phase}, mode={server.Run.Mode}/{world.Global.Mode}, "
                    + $"guestHp={(g != null ? g.Hp.ToString("0.#", CultureInfo.InvariantCulture) : "none")}, boomerangs={server.Boomerangs.Count}, shopOpen={world.ShopOpen})");
                return;
            }

            Player? guestPlayer = _guestId.IsNone
                ? server.Players.FirstOrDefault(p => p.Id != hostPlayer.Id)
                : server.GetPlayer(_guestId);

            switch (_hostStep)
            {
                case HostStep.WaitPlayers:
                {
                    if (_session.Server!.PlayerCount < WaitPlayers || world.Players.Count < WaitPlayers
                        || server.Run.Phase != RunPhase.Lobby || world.Global.Phase != RunPhase.Lobby || client.PendingRequestCount > 0)
                        return;
                    if (guestPlayer == null) { FailHostNow("guest player missing in Lobby"); return; }
                    _guestId = guestPlayer.Id;
                    hostPlayer.Playtest |= PlaytestFlags.NoTimer;
                    if (client.ToggleFfa() == 0) { FailHostNow("ToggleFfa() returned 0 in Lobby"); return; }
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
                    if (!settled || ++_settled < 6) return;
                    if (client.PressGo() == 0) { FailHostNow("PressGo() returned 0 starting FFA"); return; }
                    AdvanceHost(HostStep.WaitMatch);
                    return;
                }

                case HostStep.WaitMatch:
                {
                    if (server.Run.Phase != RunPhase.Delivery || world.Global.Phase != RunPhase.Delivery || !server.ClockStopped)
                        return;
                    if (++_settled < 6) return;
                    AdvanceHost(HostStep.PlaceAndArm);
                    return;
                }

                case HostStep.PlaceAndArm:
                {
                    if (guestPlayer == null) { FailHostNow("guest player missing at PlaceAndArm"); return; }
                    if (!FindOpenSegment(server, hostPlayer.Move.X, hostPlayer.Move.Z, RangedDistance, out _rangedHostX, out _rangedHostZ, out _guestX, out _guestZ))
                    {
                        FailHostNow($"could not find {RangedDistance:0.0} m clear walkable segment on {server.Map.Id}");
                        return;
                    }
                    float dirX = (_guestX - _rangedHostX) / RangedDistance;
                    float dirZ = (_guestZ - _rangedHostZ) / RangedDistance;
                    _meleeHostX = _guestX - dirX * MeleeDistance;
                    _meleeHostZ = _guestZ - dirZ * MeleeDistance;
                    _hostAimYaw = MathF.Atan2(-(_guestX - _rangedHostX), -(_guestZ - _rangedHostZ));
                    _guestAimYaw = MathF.Atan2(-(_rangedHostX - _guestX), -(_rangedHostZ - _guestZ));

                    TeleportPlayer(server, hostPlayer, _meleeHostX, _meleeHostZ, _hostAimYaw);
                    TeleportPlayer(server, guestPlayer, _guestX, _guestZ, _guestAimYaw);
                    guestPlayer.Hp = 100f;
                    hostPlayer.Hp = 100f;

                    // Clear starting FFA Small Packages from hotbar so all 4 new weapons fit in hotbar slots 1..7.
                    foreach (var e in hostPlayer.Hotbar.Entries.ToList()) hostPlayer.Hotbar.Remove(e.EntryId);
                    foreach (string id in new[] { "letter_opener", "stamp_shooter", "bulk_mailer", "boomerang_parcel" })
                    {
                        Check(server.Give(hostPlayer.Hotbar, ItemStack.OfItem(server.Content.Item(id), 1)),
                            $"failed to give {id} to host hotbar");
                    }
                    Check(server.Give(hostPlayer.Inventory, ItemStack.OfItem(server.Content.Item("stone"), 10)),
                        "failed to give Stone ammo to host inventory");

                    client.Input.MoveX = 0f;
                    client.Input.MoveZ = 0f;
                    client.Input.Buttons = InputButtons.None;
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    AdvanceHost(HostStep.WaitPlacement);
                    return;
                }

                case HostStep.WaitPlacement:
                {
                    if (guestPlayer == null) { FailHostNow("guest missing at WaitPlacement"); return; }
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (server.Protected(hostPlayer) || server.Protected(guestPlayer)) return;
                    if (!ClientNear(world, _meleeHostX, _meleeHostZ)) return;
                    if (SlotOf(world, "letter_opener") == 0 || SlotOf(world, "stamp_shooter") == 0
                        || SlotOf(world, "bulk_mailer") == 0 || SlotOf(world, "boomerang_parcel") == 0)
                        return;
                    if (!world.Players.TryGetValue(guestPlayer.Id, out var gp)
                        || !gp.Interpolate(world.ServerTick - ClientRuntime.InterpolationDelayTicks, out float rx, out _, out float rz, out _)
                        || MathF.Abs(rx - _guestX) > 0.35f || MathF.Abs(rz - _guestZ) > 0.35f)
                        return;
                    if (++_settled < 6) return;

                    WriteSignal("weapons-host-ready", string.Format(CultureInfo.InvariantCulture,
                        "{0:R},{1:R},{2:R},{3:R},{4:R},{5:R}", _meleeHostX, _meleeHostZ, _rangedHostX, _rangedHostZ, _guestX, _guestZ));
                    AdvanceHost(HostStep.WaitGuestReady);
                    return;
                }

                case HostStep.WaitGuestReady:
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (!HasSignal("weapons-guest-ready")) return;
                    AdvanceHost(HostStep.ArmLetterOpener);
                    return;

                // --- 1. Letter Opener ---
                case HostStep.ArmLetterOpener:
                {
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    client.Input.HeldSlot = SlotOf(world, "letter_opener");
                    if (++_settled < 6) return;
                    _screen.Hud.Refresh();
                    Check(_screen.Hud.WeaponsText.Contains("letter opener", StringComparison.OrdinalIgnoreCase),
                        $"letter_opener HUD weapons line unexpected: \"{_screen.Hud.WeaponsText}\"");
                    AdvanceHost(HostStep.FireLetterOpener);
                    return;
                }

                case HostStep.FireLetterOpener:
                {
                    if (guestPlayer == null) { FailHostNow("guest missing before Letter Opener"); return; }
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    _weaponFiredMark = _weaponFiredSeq;
                    client.Input.Tapped |= InputButtons.Attack;
                    AdvanceHost(HostStep.WaitLetterOpenerHit);
                    return;
                }

                case HostStep.WaitLetterOpenerHit:
                {
                    if (guestPlayer == null) { FailHostNow("guest missing on Letter Opener hit"); return; }
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (_weaponFiredSeq <= _weaponFiredMark || guestPlayer.Hp >= 99.9f) return;
                    float expectedHp = 100f - server.Content.Item("letter_opener").Weapon!.FfaDamage;
                    Check(MathF.Abs(guestPlayer.Hp - expectedHp) < 0.01f,
                        $"letter_opener expected guest HP {expectedHp:0.#}, got {guestPlayer.Hp:0.##}");
                    Check(MathF.Abs(hostPlayer.Hp - 100f) < 0.01f,
                        $"letter_opener self-damaged host: {hostPlayer.Hp:0.##}");
                    GD.Print(string.Format(CultureInfo.InvariantCulture,
                        "[weapons] letter-opener OK guestHp={0:0.#}/100 hud=\"{1}\"", guestPlayer.Hp, _screen.Hud.WeaponsText));
                    SaveShot("weapon-letter-opener");
                    AdvanceHost(HostStep.WaitGuestLetterOpenerDone);
                    return;
                }

                case HostStep.WaitGuestLetterOpenerDone:
                    if (_frames < FlushFrames || !HasSignal("weapons-guest-letter-opener-done")) return;
                    AdvanceHost(HostStep.MoveToRanged);
                    return;

                case HostStep.MoveToRanged:
                {
                    if (guestPlayer == null) { FailHostNow("guest missing at MoveToRanged"); return; }
                    TeleportPlayer(server, hostPlayer, _rangedHostX, _rangedHostZ, _hostAimYaw);
                    guestPlayer.Hp = 100f;
                    hostPlayer.Hp = 100f;
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    AdvanceHost(HostStep.WaitRangedReady);
                    return;
                }

                case HostStep.WaitRangedReady:
                {
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (!ClientNear(world, _rangedHostX, _rangedHostZ)) return;
                    if (++_settled < 5) return;
                    WriteSignal("weapons-stage-stamp");
                    AdvanceHost(HostStep.ArmStampShooter);
                    return;
                }

                // --- 2. Stamp Shooter ---
                case HostStep.ArmStampShooter:
                {
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    client.Input.HeldSlot = SlotOf(world, "stamp_shooter");
                    if (!HasSignal("weapons-guest-stamp-ready") || ++_settled < 6) return;
                    _screen.Hud.Refresh();
                    Check(_screen.Hud.WeaponsText.Contains("stamp shooter", StringComparison.OrdinalIgnoreCase),
                        $"stamp_shooter HUD weapons line unexpected: \"{_screen.Hud.WeaponsText}\"");
                    AdvanceHost(HostStep.FireStampShooter);
                    return;
                }

                case HostStep.FireStampShooter:
                {
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    _weaponFiredMark = _weaponFiredSeq;
                    client.Input.Tapped |= InputButtons.Attack;
                    AdvanceHost(HostStep.WaitStampShooterHit);
                    return;
                }

                case HostStep.WaitStampShooterHit:
                {
                    if (guestPlayer == null) { FailHostNow("guest missing on Stamp Shooter hit"); return; }
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (_weaponFiredSeq <= _weaponFiredMark || guestPlayer.Hp >= 99.9f) return;
                    float expectedHp = 100f - server.Content.Item("stamp_shooter").Weapon!.FfaDamage;
                    Check(MathF.Abs(guestPlayer.Hp - expectedHp) < 0.01f,
                        $"stamp_shooter expected guest HP {expectedHp:0.#}, got {guestPlayer.Hp:0.##}");
                    Check(MathF.Abs(hostPlayer.Hp - 100f) < 0.01f,
                        $"stamp_shooter self-damaged host: {hostPlayer.Hp:0.##}");
                    GD.Print(string.Format(CultureInfo.InvariantCulture,
                        "[weapons] stamp-shooter OK guestHp={0:0.#}/100 loaded={1} hud=\"{2}\"",
                        guestPlayer.Hp, client.WeaponLoaded(server.Content.Item("stamp_shooter")), _screen.Hud.WeaponsText));
                    SaveShot("weapon-stamp-shooter");
                    AdvanceHost(HostStep.WaitGuestStampShooterDone);
                    return;
                }

                case HostStep.WaitGuestStampShooterDone:
                    if (_frames < FlushFrames || !HasSignal("weapons-guest-stamp-shooter-done")) return;
                    if (guestPlayer != null) guestPlayer.Hp = 100f;
                    WriteSignal("weapons-stage-bulk");
                    AdvanceHost(HostStep.ArmBulkMailer);
                    return;

                // --- 3. Bulk Mailer ---
                case HostStep.ArmBulkMailer:
                {
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    client.Input.HeldSlot = SlotOf(world, "bulk_mailer");
                    if (!HasSignal("weapons-guest-bulk-ready") || ++_settled < 6) return;
                    _screen.Hud.Refresh();
                    Check(_screen.Hud.WeaponsText.Contains("bulk mailer", StringComparison.OrdinalIgnoreCase),
                        $"bulk_mailer HUD weapons line unexpected: \"{_screen.Hud.WeaponsText}\"");
                    AdvanceHost(HostStep.FireBulkMailer);
                    return;
                }

                case HostStep.FireBulkMailer:
                {
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    _weaponFiredMark = _weaponFiredSeq;
                    client.Input.Tapped |= InputButtons.Attack;
                    AdvanceHost(HostStep.WaitBulkMailerHit);
                    return;
                }

                case HostStep.WaitBulkMailerHit:
                {
                    if (guestPlayer == null) { FailHostNow("guest missing on Bulk Mailer hit"); return; }
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (_weaponFiredSeq <= _weaponFiredMark || guestPlayer.Hp >= 99.9f || _lastWeaponFired == null) return;
                    var w = server.Content.Item("bulk_mailer").Weapon!;
                    int pelletsHit = _lastWeaponFired.Hits;
                    Check(_lastWeaponFired.Rays.Count == w.Pellets,
                        $"bulk_mailer expected {w.Pellets} rays, got {_lastWeaponFired.Rays.Count}");
                    Check(pelletsHit >= 1, $"bulk_mailer expected >= 1 pellet hit, got {pelletsHit}");
                    float expectedHp = 100f - pelletsHit * w.FfaDamage;
                    Check(MathF.Abs(guestPlayer.Hp - expectedHp) < 0.01f,
                        $"bulk_mailer expected guest HP {expectedHp:0.#} ({pelletsHit} x {w.FfaDamage}), got {guestPlayer.Hp:0.##}");
                    Check(MathF.Abs(hostPlayer.Hp - 100f) < 0.01f,
                        $"bulk_mailer self-damaged host: {hostPlayer.Hp:0.##}");
                    GD.Print(string.Format(CultureInfo.InvariantCulture,
                        "[weapons] bulk-mailer OK pelletsHit={0}/{1} guestHp={2:0.#}/100 hud=\"{3}\"",
                        pelletsHit, w.Pellets, guestPlayer.Hp, _screen.Hud.WeaponsText));
                    SaveShot("weapon-bulk-mailer");
                    AdvanceHost(HostStep.WaitGuestBulkMailerDone);
                    return;
                }

                case HostStep.WaitGuestBulkMailerDone:
                    if (_frames < FlushFrames || !HasSignal("weapons-guest-bulk-mailer-done")) return;
                    if (guestPlayer != null) guestPlayer.Hp = 100f;
                    WriteSignal("weapons-stage-boomerang");
                    AdvanceHost(HostStep.ArmBoomerang);
                    return;

                // --- 4. Boomerang Parcel ---
                case HostStep.ArmBoomerang:
                {
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    client.Input.HeldSlot = SlotOf(world, "boomerang_parcel");
                    if (!HasSignal("weapons-guest-boomerang-ready") || ++_settled < 6) return;
                    _screen.Hud.Refresh();
                    Check(_screen.Hud.WeaponsText.Contains("boomerang parcel", StringComparison.OrdinalIgnoreCase),
                        $"boomerang_parcel HUD weapons line unexpected: \"{_screen.Hud.WeaponsText}\"");
                    AdvanceHost(HostStep.FireBoomerang);
                    return;
                }

                case HostStep.FireBoomerang:
                {
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    _lastBoomerangThrown = null;
                    _lastBoomerangHit = null;
                    _lastBoomerangReturn = null;
                    _lastBoomerangGone = null;
                    _boomerangOutShotSaved = false;
                    _boomerangOutElapsedSec = 0f;
                    _boomerangReturnElapsedSec = 0f;
                    _boomerangHitMark = _boomerangHitSeq;
                    client.Input.Tapped |= InputButtons.Attack;
                    AdvanceHost(HostStep.WaitBoomerangOut);
                    return;
                }

                case HostStep.WaitBoomerangOut:
                {
                    if (guestPlayer == null) { FailHostNow("guest missing during Boomerang outward"); return; }
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    // Capture the spinning outward parcel mid-flight clearly between host and guest, timed from speed and distance.
                    var boomDef = server.Content.Item("boomerang_parcel").Weapon!;
                    float stepPerTick = boomDef.Speed * SimConstants.TickDt;
                    const float throwStartOffset = 0.35f;
                    float clampedDt = MathF.Min((float)delta, 5f * SimConstants.TickDt);
                    float frameStep = boomDef.Speed * clampedDt;
                    float outTargetDist = RangedDistance * 0.52f;
                    double outTargetTicks = Math.Max(1.0, (outTargetDist - throwStartOffset) / stepPerTick);
                    if (_lastBoomerangThrown != null
                        && _screen.Effects.TryGetBoomerangVisual(_lastBoomerangThrown.BoomerangId, out var visPos, out bool visReturning))
                    {
                        _boomerangOutElapsedSec += clampedDt;
                        double outElapsedTicks = _boomerangOutElapsedSec * SimConstants.TickRate;
                        float visDist = Distance(visPos.X, visPos.Z, _rangedHostX, _rangedHostZ);
                        bool nextWouldReachGuest = visDist >= RangedDistance * 0.36f && visDist + frameStep >= RangedDistance - 1.05f;
                        if (!_boomerangOutShotSaved && !visReturning
                            && (outElapsedTicks >= outTargetTicks || visDist >= outTargetDist || nextWouldReachGuest))
                        {
                            _boomerangOutShotSaved = true;
                            GD.Print(string.Format(CultureInfo.InvariantCulture,
                                "[weapons] boomerang-out shot ticks={0:0.0}/{1:0.0} visDist={2:0.00}m dt={3:0.000}s",
                                outElapsedTicks, outTargetTicks, visDist, delta));
                            SaveShot("weapon-boomerang-out");
                        }
                    }
                    // Wait for the outward hit on guest and assert exact ffaDamage.
                    if (_boomerangHitSeq <= _boomerangHitMark || guestPlayer.Hp >= 99.9f) return;
                    if (!_boomerangOutShotSaved)
                    {
                        _boomerangOutShotSaved = true;
                        SaveShot("weapon-boomerang-out");
                    }
                    float expectedHp = 100f - boomDef.FfaDamage;
                    Check(MathF.Abs(guestPlayer.Hp - expectedHp) < 0.01f,
                        $"boomerang expected guest HP {expectedHp:0.#}, got {guestPlayer.Hp:0.##}");
                    Check(client.LocalBoomerangOut, "expected LocalBoomerangOut == true during outward flight");
                    GD.Print(string.Format(CultureInfo.InvariantCulture,
                        "[weapons] boomerang-out OK guestHp={0:0.#}/100 activeBoomerangs={1} hud=\"{2}\"",
                        guestPlayer.Hp, server.Boomerangs.Count, _screen.Hud.WeaponsText));
                    AdvanceHost(HostStep.WaitBoomerangReturn);
                    return;
                }

                case HostStep.WaitBoomerangReturn:
                {
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (_lastBoomerangReturn == null) return;
                    var boomDef = server.Content.Item("boomerang_parcel").Weapon!;
                    float stepPerTick = boomDef.Speed * SimConstants.TickDt;
                    float clampedDt = MathF.Min((float)delta, 5f * SimConstants.TickDt);
                    float frameStep = boomDef.Speed * clampedDt;
                    float turnDist = Distance(_lastBoomerangReturn.X, _lastBoomerangReturn.Z, _rangedHostX, _rangedHostZ);
                    // Capture on its way back toward the host, roughly halfway between guest and host and cleanly in frame.
                    float returnTargetDist = RangedDistance * 0.42f;
                    double returnTargetTicks = Math.Max(1.0, MathF.Max(0f, turnDist - returnTargetDist) / stepPerTick);
                    _boomerangReturnElapsedSec += clampedDt;
                    double returnElapsedTicks = _boomerangReturnElapsedSec * SimConstants.TickRate;

                    bool hasVis = _screen.Effects.TryGetBoomerangVisual(_lastBoomerangReturn.BoomerangId, out var visPos, out bool visReturning);
                    float visDist = hasVis ? Distance(visPos.X, visPos.Z, _rangedHostX, _rangedHostZ) : 0f;
                    float serverDist = server.Boomerangs.Count > 0
                        ? Distance(server.Boomerangs[0].X, server.Boomerangs[0].Z, hostPlayer.Move.X, hostPlayer.Move.Z)
                        : 0f;

                    bool nextWouldOvershoot = visDist < RangedDistance - 0.8f && (visDist - frameStep) <= 1.45f;
                    bool ready = hasVis && visReturning
                        && (returnElapsedTicks >= returnTargetTicks || visDist <= returnTargetDist || nextWouldOvershoot || server.Boomerangs.Count == 0);
                    if (!ready && _lastBoomerangGone == null) return;
                    GD.Print(string.Format(CultureInfo.InvariantCulture,
                        "[weapons] boomerang-return OK ticks={0:0.0}/{1:0.0} turnDist={2:0.0}m visDist={3:0.00}m serverDist={4:0.00}m activeBoomerangs={5} effectsActive={6}",
                        returnElapsedTicks, returnTargetTicks, turnDist, visDist, serverDist, server.Boomerangs.Count, _screen.Effects.BoomerangsActive));
                    SaveShot("weapon-boomerang-return");
                    AdvanceHost(HostStep.WaitBoomerangCaught);
                    return;
                }

                case HostStep.WaitBoomerangCaught:
                {
                    if (guestPlayer == null) { FailHostNow("guest missing while waiting for boomerang catch"); return; }
                    client.Input.YawRadians = _hostAimYaw;
                    client.Input.PitchRadians = -0.04f;
                    if (_lastBoomerangGone == null || server.Boomerangs.Count > 0 || client.LocalBoomerangOut) return;
                    // Verify once-per-throw hit cap (guest stayed at 80 HP on return) and zero self-damage.
                    Check(MathF.Abs(guestPlayer.Hp - 80f) < 0.01f,
                        $"boomerang damaged rival a second time on return: guestHp={guestPlayer.Hp:0.##}");
                    Check(MathF.Abs(hostPlayer.Hp - 100f) < 0.01f,
                        $"boomerang self-damaged host on catch: hostHp={hostPlayer.Hp:0.##}");
                    AdvanceHost(HostStep.WaitGuestBoomerangDone);
                    return;
                }

                case HostStep.WaitGuestBoomerangDone:
                    if (_frames < FlushFrames || !HasSignal("weapons-guest-boomerang-done")) return;
                    AdvanceHost(HostStep.RestartToLobby);
                    return;

                // --- 5. Co-op shift-2 ShopPanel shot ---
                case HostStep.RestartToLobby:
                {
                    if (client.PendingRequestCount > 0) return;
                    if (client.RestartRun() == 0) { FailHostNow("RestartRun() returned 0"); return; }
                    AdvanceHost(HostStep.WaitCoopLobby);
                    return;
                }

                case HostStep.WaitCoopLobby:
                {
                    if (server.Run.Phase != RunPhase.Lobby || world.Global.Phase != RunPhase.Lobby || client.PendingRequestCount > 0)
                        return;
                    if (++_settled < 5) return;
                    AdvanceHost(HostStep.ToggleFfaOff);
                    return;
                }

                case HostStep.ToggleFfaOff:
                {
                    if (server.Run.Mode == RunMode.Ffa)
                    {
                        if (client.ToggleFfa() == 0) { FailHostNow("ToggleFfa() off returned 0"); return; }
                    }
                    AdvanceHost(HostStep.WaitNormalLobby);
                    return;
                }

                case HostStep.WaitNormalLobby:
                {
                    if (server.Run.Mode != RunMode.Normal || world.Global.Mode != RunMode.Normal || client.PendingRequestCount > 0)
                        return;
                    if (++_settled < 5) return;
                    server.SetPlaytest(hostPlayer, PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, startShift: 2, startWallet: 2000);
                    _startSent = false;
                    AdvanceHost(HostStep.StartCoopShift2);
                    return;
                }

                case HostStep.StartCoopShift2:
                {
                    if (!_startSent && client.PendingRequestCount == 0)
                    {
                        if (client.PressGo() == 0) { FailHostNow("PressGo() returned 0 starting shift-2 co-op"); return; }
                        _startSent = true;
                        AdvanceHost(HostStep.WaitCoopPrep);
                    }
                    return;
                }

                case HostStep.WaitCoopPrep:
                {
                    if (server.Run.Phase != RunPhase.Prep || world.Global.Phase != RunPhase.Prep || server.Run.Shift < 2)
                        return;
                    if (++_settled < 5) return;
                    AdvanceHost(HostStep.MoveToShop);
                    return;
                }

                case HostStep.MoveToShop:
                {
                    var po = server.Map.PostOffice;
                    if (_frames == 1)
                    {
                        TeleportPlayer(server, hostPlayer, po.ShopX + ShopStandOff, po.ShopZ, MathF.PI * 0.5f);
                        client.Input.YawRadians = MathF.PI * 0.5f;
                        client.Input.PitchRadians = -0.15f;
                        return;
                    }
                    if (!ClientNear(world, po.ShopX + ShopStandOff, po.ShopZ)) return;
                    AdvanceHost(HostStep.OpenShop);
                    return;
                }

                case HostStep.OpenShop:
                {
                    if (!world.ShopOpen)
                    {
                        Check(client.OpenShop(), "host could not open shop at PO counter");
                        return;
                    }
                    if (!_screen.Inventory.Visible || !_screen.Inventory.Shop.Visible) return;
                    if (++_settled < 5) return;
                    string shopText = _screen.Inventory.Shop.Text;
                    Check(shopText.Contains("Letter Opener", StringComparison.Ordinal), $"shop missing Letter Opener: \"{shopText}\"");
                    Check(shopText.Contains("Stamp Shooter", StringComparison.Ordinal), $"shop missing Stamp Shooter: \"{shopText}\"");
                    Check(shopText.Contains("Bulk Mailer", StringComparison.Ordinal), $"shop missing Bulk Mailer: \"{shopText}\"");
                    Check(shopText.Contains("Boomerang Parcel", StringComparison.Ordinal), $"shop missing Boomerang Parcel: \"{shopText}\"");
                    GD.Print($"[weapons] shop OK shift={server.Run.Shift} wallet={server.Economy.Wallet} cards={_screen.Inventory.Shop.CardCount}");
                    SaveShot("weapon-shop");
                    AdvanceHost(HostStep.ShopFlush);
                    return;
                }

                case HostStep.ShopFlush:
                    if (_frames < FlushFrames) return;
                    WriteSignal("weapons-all-done");
                    _hostStep = HostStep.Done;
                    Harness.Finish(this, _failures, ok: "[weapons] WEAPONS OK", fail: "[weapons] WEAPONS FAIL: ", delaySeconds: 0.4);
                    return;
            }
        }
    }
}
