using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.App
{
    /// <summary>
    /// Flag-gated verification and screenshot driver for ground belts crossing streets and forming
    /// street corners (design choice 236).
    /// Host (<c>--belt-street-shot [--map=debug_world] [--port=N --wait-players=2] --shots=DIR</c>):
    /// 1. asserts ground belts across streets, on T-junctions, and on L-corners are <see cref="OpResult.Ok"/>
    ///    in all 4 rotations while walls remain <see cref="OpResult.OnStreet"/>;
    /// 2. builds a straight ground belt line crossing the street to a mailbox on the far side, saves
    ///    <c>belt-street-crossing.png</c> with mail riding it, and asserts <see cref="DeliveredEvent"/>;
    /// 3. builds a ground belt line along the street with a curved corner on a street tile turning across
    ///    the street to a far-side mailbox, checks the derived corner turn, saves
    ///    <c>belt-street-corner-delivery.png</c>, and asserts <see cref="DeliveredEvent"/>;
    /// 4. stands the host carrier on a street belt and checks drift is ~0;
    /// 5. when <c>--wait-players=2</c>, coordinates with a remote <c>--belt-street-guest</c> via signal files
    ///    (<c>host-ready-for-guest</c> / <c>guest-done</c>) in <c>DIR</c> so the guest verifies the same
    ///    crossing, street corner, and live belt mail and saves <c>guest-view.png</c> (<c>GUEST OK</c>).
    /// </summary>
    public partial class BeltStreetShotDriver : Node
    {
        private enum Step
        {
            WaitPlayers,
            CheckRules,
            PlaceCrossing,
            WaitCrossingBuild,
            PlaceCorner,
            WaitCornerBuild,
            FeedAndShotCrossing,
            FeedAndShotCorner,
            Stand,
            GuestShot,
            Done,
        }

        private readonly struct Layout
        {
            public readonly int CrossX, CrossZ0, CrossZ1;
            public readonly string CrossStreet;
            public readonly int CrossNumber;
            public readonly float CrossShotMinPos;
            public readonly int CornerX0, CornerX1, CornerX, CornerZ0, CornerZ1;
            public readonly string CornerStreet;
            public readonly int CornerNumber;
            public readonly float CornerShotMinPos;
            public readonly int StandX, StandZ;
            public readonly string DisplayStreet;
            public readonly int DisplayNumber;
            public readonly int GuestStandX, GuestStandZ;
            public readonly Vector3 CrossEye, CrossTarget;
            public readonly Vector3 CornerEye, CornerTarget;
            public readonly Vector3 GuestEye, GuestTarget;
            public readonly Vector3 GuestCrossEye, GuestCrossTarget;
            public readonly Vector3 GuestCornerEye, GuestCornerTarget;

            public Layout(string mapId)
            {
                if (mapId == "debug_world")
                {
                    // Beacon Road (z=18..19 EW): open grass north (z=16..17), mailboxes south at z=20.
                    CrossX = 10; CrossZ0 = 16; CrossZ1 = 19; // -> 3 Beacon Road mailbox (10, 20)
                    CrossStreet = "Beacon Road"; CrossNumber = 3; CrossShotMinPos = 4.2f;
                    CornerX0 = 13; CornerX1 = 15; CornerX = 16; CornerZ0 = 18; CornerZ1 = 19; // -> 1 Beacon Road mailbox (16, 20)
                    CornerStreet = "Beacon Road"; CornerNumber = 1; CornerShotMinPos = 6.2f;
                    StandX = 10; StandZ = 18;
                    DisplayStreet = "Cobble Hill"; DisplayNumber = 1;
                    GuestStandX = 8; GuestStandZ = 16;
                    // Straight-on views from just north of the crossing and of the corner (the guest's overview looks
                    // straight south too), so the belt across the street reads as across, not along.
                    CrossEye = V(C(10) + 1.0f, 7.0f, C(16) - 6.0f);
                    CrossTarget = V(C(10), 0.3f, C(18));
                    CornerEye = V(C(16), 6.5f, C(18) - 5.5f);
                    CornerTarget = V(C(16) - 1.0f, 0.3f, C(19));
                    GuestEye = V(C(13), 7.5f, C(18) - 10.0f);
                    GuestTarget = V(C(13), 0.4f, C(19));
                    GuestCrossEye = V(C(10) + 1.0f, 7.0f, C(16) - 6.0f);
                    GuestCrossTarget = V(C(10), 0.3f, C(18));
                    GuestCornerEye = V(C(16), 6.5f, C(18) - 5.5f);
                    GuestCornerTarget = V(C(16) - 1.0f, 0.3f, C(19));
                }
                else
                {
                    // test_street: Larch Lane (z=13..14 EW), 2 Larch Lane mailbox (12, 15), 4 Larch Lane mailbox (19, 15).
                    CrossX = 12; CrossZ0 = 13; CrossZ1 = 14;
                    CrossStreet = "Larch Lane"; CrossNumber = 2; CrossShotMinPos = 1.6f;
                    CornerX0 = 16; CornerX1 = 18; CornerX = 19; CornerZ0 = 13; CornerZ1 = 14;
                    CornerStreet = "Larch Lane"; CornerNumber = 4; CornerShotMinPos = 6.2f;
                    StandX = 12; StandZ = 13;
                    DisplayStreet = "Larch Lane"; DisplayNumber = 5;
                    GuestStandX = 14; GuestStandZ = 12;
                    CrossEye = V(C(12) + 5.5f, 5.0f, C(13) - 5.0f);
                    CrossTarget = V(C(12), 0.4f, C(14));
                    CornerEye = V(C(16) - 1.5f, 5.5f, C(13) - 6.0f);
                    CornerTarget = V(C(18) + 1.0f, 0.4f, C(14));
                    GuestEye = V(C(15) + 1.0f, 8.0f, C(13) - 10.0f);
                    GuestTarget = V(C(15) + 1.0f, 0.4f, C(14));
                    GuestCrossEye = V(C(12) + 0.5f, 7.0f, C(11) - 5.0f);
                    GuestCrossTarget = V(C(12), 0.3f, C(14));
                    GuestCornerEye = V(C(19), 6.5f, C(13) - 5.5f);
                    GuestCornerTarget = V(C(19) - 1.0f, 0.3f, C(14));
                }
            }

            public int CrossTileCount => CrossZ1 - CrossZ0 + 1;
            public int CornerTileCount => (CornerX1 - CornerX0 + 1) + (CornerZ1 - CornerZ0 + 1);
        }

        private const int East = 0, South = 1, West = 2, North = 3;
        private const int MaxStepFrames = 1200;
        private const int MaxWaitFrames = 60 * 180;
        private const uint CrossMailBase = 0xB5000001u;
        private const uint CornerMailBase = 0xB5000101u;
        private const uint DisplayMailBase = 0xB5000201u;

        public string? ShotDir;
        /// <summary>Two-client runs (<c>--wait-players=2</c>): wait until this many players have joined before building.</summary>
        public int WaitPlayers = 1;
        /// <summary>Set by <c>--belt-street-guest</c> for the second client in a two-client run.</summary>
        public bool Guest;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private readonly List<(uint MailId, ushort DestId, DeliveryMachine Machine)> _beltDeliveries = new List<(uint, ushort, DeliveryMachine)>();

        private Step _step = Step.WaitPlayers;
        private Layout _layout;
        private bool _layoutReady;
        private int _frames;
        private int _cornerBuildStage;
        private DestinationDef _crossDest = null!;
        private DestinationDef _cornerDest = null!;
        private DestinationDef _displayDest = null!;
        private ushort _deliveriesBefore;
        private uint _lastFeedTick;
        private int _fed;
        private bool _shotSaved;
        private int _shotFrame;
        private bool _standRecorded;
        private uint _standTick0;
        private float _standStartX, _standStartZ, _clientStandStartX, _clientStandStartZ;
        private bool _guestDisplayFed, _guestSignalled;
        private int _guestStage;

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            // In solo mode speed up ticks per frame for xvfb; in two-client mode keep real-time sync over ENet.
            if (!Guest && WaitPlayers <= 1) _session.FixedTicksPerFrame = 3;
            if (!string.IsNullOrWhiteSpace(ShotDir))
            {
                DirAccess.MakeDirRecursiveAbsolute(ShotDir);
                if (!Guest)
                {
                    TryDelete(SignalPath("host-ready-for-guest"));
                    TryDelete(SignalPath("guest-done"));
                }
            }
            session.Client.EventReceived += ev =>
            {
                if (ev is DeliveredEvent d && d.Machine == DeliveryMachine.Belt)
                    _beltDeliveries.Add((d.MailId, d.DestId, d.Machine));
            };
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { }
        }

        private string SignalPath(string name) => System.IO.Path.Combine(string.IsNullOrWhiteSpace(ShotDir) ? "/tmp" : ShotDir, name);

        private static float C(int t) => BuildRules.TileCentre(t);
        private static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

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
            string path = System.IO.Path.Combine(ShotDir, name + ".png");
            Harness.SaveFrame(this, path);
            GD.Print($"[belt-street-shot] saved {path}");
        }

        private RecipeDef BeltRecipe => _session.Content.Recipes.First(r => r.Building.Id == "belt_mk1");
        private RecipeDef WallRecipe => _session.Content.Recipes.First(r => r.Building.Id == "wall_wood");

        private bool ServerHasBelt(int x, int z) => _session.Server!.World.Constructs.At(x, z)?.Def.Id == "belt_mk1";
        private static bool ClientHasBelt(ClientWorld w, int x, int z) => w.Constructs.At(x, z)?.Def.Id == "belt_mk1";

        private static void Teleport(Player p, float x, float z)
        {
            p.Move.X = x;
            p.Move.Z = z;
        }

        private MailItem MakeMail(uint id, DestinationDef dest, string kindId, int shift)
        {
            var kind = _session.Content.MailKind(kindId);
            return new MailItem
            {
                Id = id,
                Kind = kind.Index,
                Address = dest.Address,
                Value = (ushort)kind.BaseValue,
                SpawnShift = (byte)shift,
                DeadlineShift = (byte)(shift + kind.DeadlineOffsetShifts),
            };
        }

        private void EnsureLayout(ClientWorld world)
        {
            if (_layoutReady) return;
            _layout = new Layout(world.Map.Id);
            _layoutReady = true;
        }

        public override void _Process(double delta)
        {
            if (_step == Step.Done) return;
            if (Guest) { GuestProcess(); return; }
            HostProcess();
        }

        // ---------------------------------------------------------------- guest

        private void GuestProcess()
        {
            var world = _session.Client.World;
            if (world == null || !world.HasLocal) return;
            EnsureLayout(world);
            _screen.Hud.Refresh();

            if (_guestStage == 0)
            {
                if (!File.Exists(SignalPath("host-ready-for-guest")))
                {
                    if (++_frames > MaxWaitFrames)
                    {
                        _failures.Add("guest: host never signalled host-ready-for-guest");
                        _step = Step.Done;
                        Harness.Finish(this, _failures, ok: "GUEST OK", fail: "GUEST FAIL: ");
                    }
                    return;
                }
                _screen.Camera.LookFrom(_layout.GuestEye, _layout.GuestTarget);
                _guestStage = 1;
                _frames = 0;
                return;
            }

            if (_guestStage == 1)
            {
                if (++_frames < 20) return;
                _screen.Constructs.Refresh();
                _screen.BeltItems.Refresh();

                var crossSeg = world.Belts.SegmentAt(_layout.CrossX, _layout.CrossZ0);
                var cornerSeg = world.Belts.SegmentAt(_layout.CornerX0, _layout.CornerZ0);
                int streetItems = (crossSeg?.Items.Count ?? 0) + (cornerSeg?.Items.Count ?? 0);
                if (streetItems < 2 && _frames < 90) return;

                int crossBelts = 0;
                for (int z = _layout.CrossZ0; z <= _layout.CrossZ1; z++)
                    if (ClientHasBelt(world, _layout.CrossX, z)) crossBelts++;
                int cornerBelts = 0;
                for (int x = _layout.CornerX0; x <= _layout.CornerX1; x++)
                    if (ClientHasBelt(world, x, _layout.CornerZ0)) cornerBelts++;
                for (int z = _layout.CornerZ0; z <= _layout.CornerZ1; z++)
                    if (ClientHasBelt(world, _layout.CornerX, z)) cornerBelts++;

                sbyte turn = world.Belts.TurnAt(_layout.CornerX, _layout.CornerZ0);

                Check(crossBelts == _layout.CrossTileCount, $"guest sees {crossBelts}/{_layout.CrossTileCount} crossing belt tiles");
                Check(cornerBelts == _layout.CornerTileCount, $"guest sees {cornerBelts}/{_layout.CornerTileCount} street-corner belt tiles");
                Check(turn == BeltNetwork.TurnRight, $"guest corner tile ({_layout.CornerX}, {_layout.CornerZ0}) turn={turn}, expected TurnRight");
                Check(cornerSeg != null && cornerSeg.HasCorners && cornerSeg.End == BeltEndKind.Mailbox,
                    $"guest corner segment hasCorners={cornerSeg?.HasCorners}, end={cornerSeg?.End}");
                Check(crossSeg != null && crossSeg.End == BeltEndKind.Mailbox,
                    $"guest crossing segment end={crossSeg?.End}, expected Mailbox");
                Check(streetItems >= 2 && _screen.BeltItems.Drawn >= 2,
                    $"guest sees streetItems={streetItems}, drawn={_screen.BeltItems.Drawn} (expected >= 2)");
                Check(world.Global.Deliveries >= 2, $"guest sees deliveries={world.Global.Deliveries}, expected >= 2");

                SaveShot("guest-view");
                GD.Print($"[belt-street-guest] map={world.Map.Id} players={world.Players.Count} crossBelts={crossBelts}/{_layout.CrossTileCount} cornerBelts={cornerBelts}/{_layout.CornerTileCount} cornerTurn={turn} streetItems={streetItems} drawn={_screen.BeltItems.Drawn} deliveries={world.Global.Deliveries}");
                _guestStage = 2;
                _frames = 0;
                return;
            }

            if (_guestStage == 2)
            {
                if (++_frames < 4) return;
                _screen.Camera.LookFrom(_layout.GuestCrossEye, _layout.GuestCrossTarget);
                _guestStage = 3;
                _frames = 0;
                return;
            }

            if (_guestStage == 3)
            {
                if (++_frames < 20) return;
                _screen.Constructs.Refresh();
                _screen.BeltItems.Refresh();
                SaveShot("guest-crossing");
                _guestStage = 4;
                _frames = 0;
                return;
            }

            if (_guestStage == 4)
            {
                if (++_frames < 4) return;
                _screen.Camera.LookFrom(_layout.GuestCornerEye, _layout.GuestCornerTarget);
                _guestStage = 5;
                _frames = 0;
                return;
            }

            if (_guestStage == 5)
            {
                if (++_frames < 20) return;
                _screen.Constructs.Refresh();
                _screen.BeltItems.Refresh();
                SaveShot("guest-corner-delivery");
                _guestStage = 6;
                _frames = 0;
                return;
            }

            // Wait a few rendered frames so FramePostDraw flushes the last guest shot to disk before exiting.
            if (++_frames < 4) return;
            File.WriteAllText(SignalPath("guest-done"), $"map={world.Map.Id} players={world.Players.Count} items={world.Belts.ItemCount} deliveries={world.Global.Deliveries}");
            _step = Step.Done;
            Harness.Finish(this, _failures, ok: "GUEST OK", fail: "GUEST FAIL: ", delaySeconds: 0.5);
        }

        // ---------------------------------------------------------------- host

        private void HostProcess()
        {
            var client = _session.Client;
            var world = client.World;
            var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal) return;
            EnsureLayout(world);
            var hud = _screen.Hud;
            var player = server.GetPlayer(world.LocalId);
            if (player == null) return;
            hud.Refresh();

            if (_step == Step.WaitPlayers && (_session.Server!.PlayerCount < WaitPlayers || world.Players.Count < WaitPlayers))
            {
                if (_frames % 60 == 0) GD.Print($"[belt-street-shot] waiting for {WaitPlayers} players: server={_session.Server!.PlayerCount} client={world.Players.Count}");
                if (++_frames > MaxWaitFrames)
                {
                    _failures.Add($"timed out waiting for {WaitPlayers} players (server={_session.Server!.PlayerCount}, client={world.Players.Count})");
                    _step = Step.Done;
                    Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                }
                return;
            }

            int limit = _step == Step.GuestShot ? MaxWaitFrames : MaxStepFrames;
            if (++_frames > limit)
            {
                var cCross = world.Belts.SegmentAt(_layout.CrossX, _layout.CrossZ0);
                var cCorner = world.Belts.SegmentAt(_layout.CornerX0, _layout.CornerZ0);
                _failures.Add($"step {_step} timed out (map={server.Map.Id}, phase={server.Run.Phase}, cross={cCross?.Tiles.Count ?? 0}/{cCross?.Items.Count ?? 0}, corner={cCorner?.Tiles.Count ?? 0}/{cCorner?.Items.Count ?? 0}, deliveries={_beltDeliveries.Count}, drawn={_screen.BeltItems.Drawn})");
                _step = Step.Done;
                Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                return;
            }

            switch (_step)
            {
                case Step.WaitPlayers:
                {
                    if (server.Run.Phase == RunPhase.Prep)
                    {
                        foreach (var p in server.Players) p.Ready = true;
                        client.SetReady(true);
                        return;
                    }
                    if (server.Run.Phase != RunPhase.Delivery || _frames < 10) return;
                    GD.Print($"[belt-street-shot] ready on {server.Map.Id}: players={server.Players.Count}/{world.Players.Count}, phase={server.Run.Phase}");
                    Advance(Step.CheckRules);
                    return;
                }

                case Step.CheckRules:
                {
                    var belt1 = _session.Content.Building("belt_mk1");
                    var belt2 = _session.Content.Building("belt_mk2");
                    var wall = _session.Content.Building("wall_wood");

                    // 1. Straight street tile on active map: ground belts OK in all 4 rotations (along & across); walls OnStreet.
                    Check(server.Map.GetTile(_layout.CrossX, _layout.CrossZ1) == TileType.Street,
                        $"({_layout.CrossX}, {_layout.CrossZ1}) is not a street tile");
                    for (int rot = 0; rot < 4; rot++)
                    {
                        Check(BuildRules.CheckPlacement(server.Map, server.Constructs, belt1, _layout.CrossX, _layout.CrossZ1, rot) == OpResult.Ok,
                            $"belt_mk1 rot {rot} at street ({_layout.CrossX}, {_layout.CrossZ1}) was not Ok");
                        Check(BuildRules.CheckPlacement(server.Map, server.Constructs, belt2, _layout.CrossX, _layout.CrossZ1, rot) == OpResult.Ok,
                            $"belt_mk2 rot {rot} at street ({_layout.CrossX}, {_layout.CrossZ1}) was not Ok");
                    }
                    Check(BuildRules.CheckPlacement(server.Map, server.Constructs, wall, _layout.CrossX, _layout.CrossZ1, East) == OpResult.OnStreet,
                        $"wall on street ({_layout.CrossX}, {_layout.CrossZ1}) was not OnStreet");

                    // 2. Junction (28, 18) and L-corner (20, 4) on debug_world: ground belts OK in all 4 rotations; walls OnStreet.
                    var dbgMap = server.Map.Id == "debug_world" ? server.Map : _session.Content.Map("debug_world");
                    var dbgConstructs = server.Map.Id == "debug_world" ? server.Constructs : new ConstructField(dbgMap);
                    Check(dbgMap.StreetAxis(28, 18) == StreetAxisKind.Junction, "debug_world (28, 18) expected T-junction");
                    Check(dbgMap.StreetAxis(20, 4) == StreetAxisKind.Junction, "debug_world (20, 4) expected L-corner");
                    foreach (var (jx, jz) in new[] { (28, 18), (20, 4) })
                    {
                        for (int rot = 0; rot < 4; rot++)
                        {
                            Check(BuildRules.CheckPlacement(dbgMap, dbgConstructs, belt1, jx, jz, rot) == OpResult.Ok,
                                $"belt_mk1 rot {rot} at junction/corner ({jx}, {jz}) was not Ok");
                            Check(BuildRules.CheckPlacement(dbgMap, dbgConstructs, belt2, jx, jz, rot) == OpResult.Ok,
                                $"belt_mk2 rot {rot} at junction/corner ({jx}, {jz}) was not Ok");
                        }
                        Check(BuildRules.CheckPlacement(dbgMap, dbgConstructs, wall, jx, jz, East) == OpResult.OnStreet,
                            $"wall at junction/corner ({jx}, {jz}) was not OnStreet");
                    }

                    _crossDest = server.Map.Destinations.Single(d => d.Street.Name == _layout.CrossStreet && d.Address.Number == _layout.CrossNumber);
                    _cornerDest = server.Map.Destinations.Single(d => d.Street.Name == _layout.CornerStreet && d.Address.Number == _layout.CornerNumber);
                    _displayDest = server.Map.Destinations.Single(d => d.Street.Name == _layout.DisplayStreet && d.Address.Number == _layout.DisplayNumber);

                    if (!server.Unlimited)
                    {
                        server.Give(player.Inventory, ItemStack.OfItem(_session.Content.Item("plank"), 40));
                        server.Give(player.Inventory, ItemStack.OfItem(_session.Content.Item("iron_ingot"), 40));
                    }
                    Teleport(player, C(_layout.CrossX), C(_layout.CrossZ0));
                    foreach (var p in server.Players)
                        if (p.Id != player.Id) Teleport(p, C(_layout.GuestStandX), C(_layout.GuestStandZ));

                    GD.Print($"[belt-street-shot] RULES OK: across-street, T-junction (28,18) & L-corner (20,4) all Ok for belt_mk1/belt_mk2 in 4 rotations; wall OnStreet");
                    Advance(Step.PlaceCrossing);
                    return;
                }

                case Step.PlaceCrossing:
                {
                    if (MathF.Abs(world.Local.X - C(_layout.CrossX)) > 0.25f || MathF.Abs(world.Local.Z - C(_layout.CrossZ0)) > 0.25f) return;
                    if (!world.Unlimited && BuildRules.Have(world.Hotbar, world.Inventory, _session.Content.Item("plank"), backpack: world.ActiveBackpack) < 10) return;

                    Check(world.PlaceState(BeltRecipe, _layout.CrossX, _layout.CrossZ1, South) == OpResult.Ok,
                        $"client PlaceState across street was {world.PlaceState(BeltRecipe, _layout.CrossX, _layout.CrossZ1, South)}, expected Ok");
                    Check(world.PlaceState(WallRecipe, _layout.CrossX, _layout.CrossZ1, East) == OpResult.OnStreet,
                        $"client PlaceState wall on street was {world.PlaceState(WallRecipe, _layout.CrossX, _layout.CrossZ1, East)}, expected OnStreet");

                    uint id = client.PlaceLine(BeltRecipe, _layout.CrossX, _layout.CrossZ0, _layout.CrossX, _layout.CrossZ1, South);
                    Check(id != 0, "client did not send PlaceLine for street crossing");
                    Advance(Step.WaitCrossingBuild);
                    return;
                }

                case Step.WaitCrossingBuild:
                {
                    for (int z = _layout.CrossZ0; z <= _layout.CrossZ1; z++)
                        if (!ServerHasBelt(_layout.CrossX, z) || !ClientHasBelt(world, _layout.CrossX, z)) return;
                    var sSeg = server.Belts.SegmentAt(_layout.CrossX, _layout.CrossZ0);
                    var cSeg = world.Belts.SegmentAt(_layout.CrossX, _layout.CrossZ0);
                    if (client.PendingRequestCount > 0 || sSeg == null || cSeg == null || sSeg.Tiles.Count != _layout.CrossTileCount || cSeg.Tiles.Count != _layout.CrossTileCount) return;

                    Check(sSeg.End == BeltEndKind.Mailbox && sSeg.DestId == _crossDest.Id,
                        $"server crossing belt ends in {sSeg.End} dest {sSeg.DestId}, expected Mailbox {_crossDest.Id}");
                    Check(cSeg.End == BeltEndKind.Mailbox && cSeg.DestId == _crossDest.Id,
                        $"client crossing belt ends in {cSeg.End} dest {cSeg.DestId}, expected Mailbox {_crossDest.Id}");
                    GD.Print($"[belt-street-shot] CROSSING BUILT: ({_layout.CrossX}, {_layout.CrossZ0}..{_layout.CrossZ1}) South -> {_crossDest.Street.Name} {_crossDest.Address.Number}");

                    Teleport(player, C(_layout.CornerX1), C(_layout.CornerZ0));
                    _cornerBuildStage = 0;
                    Advance(Step.PlaceCorner);
                    return;
                }

                case Step.PlaceCorner:
                {
                    if (MathF.Abs(world.Local.X - C(_layout.CornerX1)) > 0.25f || MathF.Abs(world.Local.Z - C(_layout.CornerZ0)) > 0.25f) return;
                    if (_cornerBuildStage == 0)
                    {
                        uint a = client.PlaceLine(BeltRecipe, _layout.CornerX0, _layout.CornerZ0, _layout.CornerX1, _layout.CornerZ0, East);
                        Check(a != 0, "client did not send PlaceLine for street-corner feeder");
                        _cornerBuildStage = 1;
                        return;
                    }
                    if (client.PendingRequestCount > 0) return;
                    uint b = client.PlaceLine(BeltRecipe, _layout.CornerX, _layout.CornerZ0, _layout.CornerX, _layout.CornerZ1, South);
                    Check(b != 0, "client did not send PlaceLine for street-corner crossing");
                    Advance(Step.WaitCornerBuild);
                    return;
                }

                case Step.WaitCornerBuild:
                {
                    for (int x = _layout.CornerX0; x <= _layout.CornerX1; x++)
                        if (!ServerHasBelt(x, _layout.CornerZ0) || !ClientHasBelt(world, x, _layout.CornerZ0)) return;
                    for (int z = _layout.CornerZ0; z <= _layout.CornerZ1; z++)
                        if (!ServerHasBelt(_layout.CornerX, z) || !ClientHasBelt(world, _layout.CornerX, z)) return;
                    var sSeg = server.Belts.SegmentAt(_layout.CornerX0, _layout.CornerZ0);
                    var cSeg = world.Belts.SegmentAt(_layout.CornerX0, _layout.CornerZ0);
                    if (client.PendingRequestCount > 0 || sSeg == null || cSeg == null
                        || sSeg.Tiles.Count != _layout.CornerTileCount || cSeg.Tiles.Count != _layout.CornerTileCount) return;

                    Check(server.Map.GetTile(_layout.CornerX, _layout.CornerZ0) == TileType.Street,
                        $"corner tile ({_layout.CornerX}, {_layout.CornerZ0}) is not a street tile");
                    Check(server.Belts.TurnAt(_layout.CornerX, _layout.CornerZ0) == BeltNetwork.TurnRight,
                        $"server corner tile turn={server.Belts.TurnAt(_layout.CornerX, _layout.CornerZ0)}, expected TurnRight");
                    Check(world.Belts.TurnAt(_layout.CornerX, _layout.CornerZ0) == BeltNetwork.TurnRight,
                        $"client corner tile turn={world.Belts.TurnAt(_layout.CornerX, _layout.CornerZ0)}, expected TurnRight");
                    Check(sSeg.HasCorners && cSeg.HasCorners,
                        $"corner segment HasCorners server={sSeg.HasCorners} client={cSeg.HasCorners}");
                    Check(sSeg.End == BeltEndKind.Mailbox && sSeg.DestId == _cornerDest.Id,
                        $"server corner belt ends in {sSeg.End} dest {sSeg.DestId}, expected Mailbox {_cornerDest.Id}");
                    Check(cSeg.End == BeltEndKind.Mailbox && cSeg.DestId == _cornerDest.Id,
                        $"client corner belt ends in {cSeg.End} dest {cSeg.DestId}, expected Mailbox {_cornerDest.Id}");
                    GD.Print($"[belt-street-shot] CORNER BUILT: ({_layout.CornerX0}..{_layout.CornerX1}, {_layout.CornerZ0}) East -> corner ({_layout.CornerX}, {_layout.CornerZ0}) South -> ({_layout.CornerX}, {_layout.CornerZ1}) -> {_cornerDest.Street.Name} {_cornerDest.Address.Number}");

                    // Park host out of the crossing camera, aim at crossing.
                    Teleport(player, C(_layout.CornerX0), C(_layout.CornerZ0 - 1));
                    _screen.Camera.LookFrom(_layout.CrossEye, _layout.CrossTarget);
                    _deliveriesBefore = server.GetGlobalState().Deliveries;
                    _fed = 0;
                    _lastFeedTick = 0;
                    _shotSaved = false;
                    _shotFrame = 0;
                    Advance(Step.FeedAndShotCrossing);
                    return;
                }

                case Step.FeedAndShotCrossing:
                {
                    if (_frames < 4) return;
                    var sSeg = server.Belts.SegmentAt(_layout.CrossX, _layout.CrossZ0);
                    var cSeg = world.Belts.SegmentAt(_layout.CrossX, _layout.CrossZ0);
                    if (sSeg == null || cSeg == null) return;

                    bool needMore = _fed == 0 || (!_shotSaved && _fed < 8 && server.Tick >= _lastFeedTick + 12 && (_fed < 3 || sSeg.Items.Count < 2));
                    if (needMore)
                    {
                        var mail = MakeMail(CrossMailBase + (uint)_fed, _crossDest, _fed % 2 == 0 ? "letter" : "small", server.Run.Shift);
                        if (server.PutOnBelt(sSeg, mail))
                        {
                            _fed++;
                            _lastFeedTick = server.Tick;
                        }
                    }

                    _screen.Constructs.Refresh();
                    _screen.BeltItems.Refresh();

                    if (!_shotSaved && cSeg.Items.Count >= 2 && _screen.BeltItems.Drawn >= 2 && cSeg.Items[0].Pos >= _layout.CrossShotMinPos)
                    {
                        Check(FontCheck.MissingGlyphs(hud).Length == 0, $"missing HUD glyphs: {FontCheck.MissingGlyphs(hud)}");
                        SaveShot("belt-street-crossing");
                        _shotSaved = true;
                        _shotFrame = _frames;
                    }

                    bool delivered = _beltDeliveries.Any(d => d.MailId == CrossMailBase && d.DestId == _crossDest.Id);
                    if (!_shotSaved || _frames < _shotFrame + 3 || !delivered) return;

                    ushort now = server.GetGlobalState().Deliveries;
                    Check(now > _deliveriesBefore, $"crossing delivery did not increment Deliveries ({_deliveriesBefore} -> {now})");
                    GD.Print($"[belt-street-shot] CROSSING DELIVERED: mail {CrossMailBase:x} delivered by belt to {_crossDest.Street.Name} {_crossDest.Address.Number} (deliveries {_deliveriesBefore} -> {now})");

                    // Move host onto the crossing street belt (out of the corner shot, ready for walker check) and aim at corner.
                    Teleport(player, C(_layout.StandX), C(_layout.StandZ));
                    _screen.Camera.LookFrom(_layout.CornerEye, _layout.CornerTarget);
                    _deliveriesBefore = now;
                    _fed = 0;
                    _lastFeedTick = 0;
                    _shotSaved = false;
                    _shotFrame = 0;
                    Advance(Step.FeedAndShotCorner);
                    return;
                }

                case Step.FeedAndShotCorner:
                {
                    if (_frames < 4) return;
                    var sSeg = server.Belts.SegmentAt(_layout.CornerX0, _layout.CornerZ0);
                    var cSeg = world.Belts.SegmentAt(_layout.CornerX0, _layout.CornerZ0);
                    if (sSeg == null || cSeg == null) return;

                    bool needMore = _fed == 0 || (!_shotSaved && _fed < 8 && server.Tick >= _lastFeedTick + 14 && (_fed < 3 || sSeg.Items.Count < 2));
                    if (needMore)
                    {
                        var mail = MakeMail(CornerMailBase + (uint)_fed, _cornerDest, _fed % 2 == 0 ? "letter" : "small", server.Run.Shift);
                        if (server.PutOnBelt(sSeg, mail))
                        {
                            _fed++;
                            _lastFeedTick = server.Tick;
                        }
                    }

                    _screen.Constructs.Refresh();
                    _screen.BeltItems.Refresh();

                    if (!_shotSaved && cSeg.Items.Count >= 2 && _screen.BeltItems.Drawn >= 2 && cSeg.Items[0].Pos >= _layout.CornerShotMinPos)
                    {
                        SaveShot("belt-street-corner-delivery");
                        _shotSaved = true;
                        _shotFrame = _frames;
                    }

                    bool delivered = _beltDeliveries.Any(d => d.MailId == CornerMailBase && d.DestId == _cornerDest.Id);
                    if (!_shotSaved || _frames < _shotFrame + 3 || !delivered) return;

                    ushort now = server.GetGlobalState().Deliveries;
                    Check(now > _deliveriesBefore, $"corner delivery did not increment Deliveries ({_deliveriesBefore} -> {now})");
                    GD.Print($"[belt-street-shot] CORNER DELIVERED: mail {CornerMailBase:x} rode street corner ({_layout.CornerX}, {_layout.CornerZ0}) and delivered to {_cornerDest.Street.Name} {_cornerDest.Address.Number} (deliveries {_deliveriesBefore} -> {now})");

                    _standRecorded = false;
                    Advance(Step.Stand);
                    return;
                }

                case Step.Stand:
                {
                    if (!_standRecorded)
                    {
                        if (MathF.Abs(world.Local.X - C(_layout.StandX)) > 0.15f || MathF.Abs(world.Local.Z - C(_layout.StandZ)) > 0.15f)
                        {
                            Teleport(player, C(_layout.StandX), C(_layout.StandZ));
                            return;
                        }
                        _standRecorded = true;
                        _standTick0 = server.Tick;
                        _standStartX = player.Move.X;
                        _standStartZ = player.Move.Z;
                        _clientStandStartX = world.Local.X;
                        _clientStandStartZ = world.Local.Z;
                        return;
                    }
                    if (server.Tick < _standTick0 + 90) return;

                    float sdx = MathF.Abs(player.Move.X - _standStartX), sdz = MathF.Abs(player.Move.Z - _standStartZ);
                    float cdx = MathF.Abs(world.Local.X - _clientStandStartX), cdz = MathF.Abs(world.Local.Z - _clientStandStartZ);
                    Check(server.Map.GetTile(_layout.StandX, _layout.StandZ) == TileType.Street, "stand tile is not street");
                    Check(sdx < 0.05f && sdz < 0.05f, $"carrier on street belt moved on server by ({sdx:0.000}, {sdz:0.000}) m");
                    Check(cdx < 0.05f && cdz < 0.05f, $"carrier on street belt moved on client by ({cdx:0.000}, {cdz:0.000}) m");
                    GD.Print($"[belt-street-shot] WALKER OK: stood on street belt ({_layout.StandX}, {_layout.StandZ}) for 90 ticks, drift server=({sdx:0.000},{sdz:0.000})m client=({cdx:0.000},{cdz:0.000})m");

                    if (WaitPlayers <= 1)
                    {
                        _step = Step.Done;
                        Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ", delaySeconds: 0.25);
                        return;
                    }

                    _guestDisplayFed = false;
                    _guestSignalled = false;
                    Advance(Step.GuestShot);
                    return;
                }

                case Step.GuestShot:
                {
                    if (!_guestDisplayFed)
                    {
                        var sCross = server.Belts.SegmentAt(_layout.CrossX, _layout.CrossZ0);
                        var sCorner = server.Belts.SegmentAt(_layout.CornerX0, _layout.CornerZ0);
                        if (sCross != null)
                        {
                            server.PutOnBelt(sCross, MakeMail(DisplayMailBase + 0u, _displayDest, "letter", server.Run.Shift));
                            server.PutOnBelt(sCross, MakeMail(DisplayMailBase + 1u, _displayDest, "small", server.Run.Shift));
                        }
                        if (sCorner != null)
                        {
                            server.PutOnBelt(sCorner, MakeMail(DisplayMailBase + 2u, _displayDest, "letter", server.Run.Shift));
                            server.PutOnBelt(sCorner, MakeMail(DisplayMailBase + 3u, _displayDest, "small", server.Run.Shift));
                        }
                        _guestDisplayFed = true;
                        return;
                    }
                    if (!_guestSignalled)
                    {
                        if (_frames < 15) return;
                        File.WriteAllText(SignalPath("host-ready-for-guest"), "go");
                        _guestSignalled = true;
                        GD.Print("[belt-street-shot] signalled host-ready-for-guest");
                        return;
                    }
                    if (!File.Exists(SignalPath("guest-done"))) return;
                    GD.Print($"[belt-street-shot] GUEST DONE: {File.ReadAllText(SignalPath("guest-done"))}");
                    _step = Step.Done;
                    Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ", delaySeconds: 0.5);
                    return;
                }
            }
        }
    }
}
