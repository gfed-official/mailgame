using System;
using System.Linq;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.Meta;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.App
{
    /// <summary>
    /// The host's world in the Lobby after the run (doc 01 §5.3, doc 06 §5, doc 09 §2.2): the
    /// Lobby's plates name the world, its seed and the kit, and the host's keys; the world key
    /// puts the game on the seed's Small Island — the screen is built anew for it, the host
    /// stands on its pad —, the seed key draws another town, and the host goes back to the test
    /// street from the smoke's seed for the stages that follow.
    /// </summary>
    public partial class SmokeDriver
    {
        private int _worldStep, _worldFrames;
        private ulong _worldHash;
        private uint _worldSeed;
        private ulong _worldHashStreet;
        private string _worldIslandText = "", _worldDailyText = "";
        private byte _worldStamps;
        private bool _worldLargeRefused;

        private void StepWorld()
        {
            var client = _session.Client;
            var world = client.World!;
            var server = _session.Server!.World;
            var hud = _screen.Hud;
            // What a player's own frames do: the prompt is of what is in view now.
            _session.Interaction.Update(1.0 / 30.0, false, false);
            hud.Refresh();
            if (++_worldFrames > 240)
            {
                Fail($"the world's visit stopped at step {_worldStep}: the host has {world.Map.Id} #{world.Seed}, the server {server.Map.Id} #{server.Settings.Seed}");
                StartInventory();
                return;
            }
            bool settled = client.PendingRequestCount == 0 && world.Map.MapHash == server.Map.MapHash && _screen.World.Map == world.Map && _worldFrames > 3;
            switch (_worldStep)
            {
                case 0:
                {
                    _worldHash = _worldHashStreet = world.Map.MapHash;
                    _worldSeed = server.Settings.Seed;
                    _worldStamps = server.Stamps;
                    Check(hud.ModeKeysText == "[P] practice · [O] daily · [I] FFA · [L] turn perk choice on", $"the host's practice / daily / FFA / perk choice plate reads \"{hud.ModeKeysText}\"");
                    foreach (string tracker in hud.TrackerOverflows)
                        Check(false, $"the Lobby tracker line \"{tracker}\" runs past its plate");
                    string want = $"Test Street (M0) · {HudText.SeedString("test_street", server.Settings.Seed)}";
                    Check(hud.WorldText == want, $"in the Lobby the world plate reads \"{hud.WorldText}\", not \"{want}\"");
                    Check(hud.KitText == "Kit: Land   ·   [K]", $"in the Lobby the kit plate reads \"{hud.KitText}\"");
                    Check(hud.WorldKeysText == HudText.WorldKeys, $"the host's keys plate reads \"{hud.WorldKeysText}\"");
                    Check(client.CycleWorld() != 0, "the host's world key asked for nothing");
                    _worldStep = 1;
                    _worldFrames = 0;
                    break;
                }
                case 1:
                {
                    if (world.Map.Id != WorldGenerator.SmallIsland || !settled) break;
                    // The prediction comes to the new pad with the next snapshots.
                    world.Map.PostOffice.Seat(0, out float x, out float z);
                    if (MathF.Abs(world.Local.X - x) + MathF.Abs(world.Local.Z - z) > 0.5f) break;
                    Check(hud.WorldText.StartsWith("Small Island · PM1-SMALL-", StringComparison.Ordinal), $"on the island the world plate reads \"{hud.WorldText}\"");
                    Check(!world.Local.Riding && world.Vehicles.Count == 0, "on the island the host is still in a saddle");
                    Check(_session.Feed.Entries.Any(e => e.Text.StartsWith("You chose Small Island · PM1-SMALL-", StringComparison.Ordinal)), "the feed does not say the host chose the island");
                    CheckPbrMaterials();
                    Shot("lobby-island");
                    _worldHash = world.Map.MapHash;
                    // Doc 01 §2.1 "Preview": the map outlines the district that opens next shift.
                    if (!_screen.Map.Visible) _screen.Map.Toggle();
                    _worldStep = 10;
                    _worldFrames = 0;
                    break;
                }
                case 10:
                {
                    if (_worldFrames < 4) break;
                    if (_worldFrames == 4)
                    {
                        Check(_screen.Map.IncomingOutlineSegments > 0, "on the Small Island the map draws no outline round the district opening next shift");
                        // The 24cbd0a playtest's N19: "Opens in shift N" off the street names and off each other; no crosshair on the map.
                        var opens = _screen.Map.OpensLabelRects;
                        Check(opens.Count > 0, "on the Small Island the map says of no district when it opens");
                        for (int i = 0; i < opens.Count; i++)
                        {
                            foreach (var street in _screen.Map.StreetLabelRects)
                                Check(!opens[i].Intersects(street), $"the map's \"Opens in shift\" label at {opens[i]} lies on a street name at {street}");
                            for (int j = i + 1; j < opens.Count; j++)
                                Check(!opens[i].Intersects(opens[j]), $"the map's \"Opens in shift\" labels at {opens[i]} and {opens[j]} lie on each other");
                        }
                        hud.Refresh();
                        Check(!hud.CrosshairShown, "the crosshair is drawn over the map");
                        // The ec62063 playtest's N22: the Lobby's plates stood on the open map.
                        var mapArea = _screen.Map.PanelArea();
                        foreach (var row in hud.TrackerRects)
                            Check(!row.Intersects(mapArea), $"a Lobby plate at {row} stands on the open map at {mapArea}");
                        Shot("map-incoming");
                        break;
                    }
                    _screen.Map.Toggle();
                    Check(client.NewSeed() != 0, "the host's seed key asked for nothing");
                    _worldStep = 2;
                    _worldFrames = 0;
                    break;
                }
                case 2:
                {
                    if (world.Map.MapHash == _worldHash || !settled) break;
                    _worldIslandText = hud.WorldText;
                    Check(world.Map.Id == WorldGenerator.SmallIsland && world.Seed == server.Settings.Seed, $"after a new seed the host has {world.Map.Id} #{world.Seed}, the server #{server.Settings.Seed}");
                    // Doc 01 §5.3: today's Daily Seed, its date and its fixed stamps.
                    Check(client.ToggleDaily() != 0, "the host's daily key asked for nothing");
                    _worldStep = 3;
                    _worldFrames = 0;
                    break;
                }
                case 3:
                {
                    if (world.Global.Mode != RunMode.Daily || world.Map.MapHash == _worldHash || !settled) break;
                    string day = RunModes.DayText(RunModes.Day(DateTime.UtcNow));
                    _worldDailyText = hud.WorldText;
                    Check(server.Run.Mode == RunMode.Daily && server.Stamps == RunModes.DailyStamps(server.Content) && world.Global.Stamps == server.Stamps,
                        $"with the Daily Seed the server is in {server.Run.Mode} with stamps {server.Stamps}");
                    Check(world.Seed == RunModes.DailySeed(RunModes.Day(DateTime.UtcNow)) && hud.WorldText.StartsWith($"Daily {day} · PM1-SMALL-", StringComparison.Ordinal),
                        $"with the Daily Seed the world plate reads \"{hud.WorldText}\" (seed {world.Seed})");
                    Check(hud.StampsText == HudText.StampsTracker(world) && hud.StampPickText.Length == 0 && hud.ModeKeysText == "[P] practice · [O] leave daily · [I] FFA · [L] turn perk choice on",
                        $"with the Daily Seed the plates read \"{hud.StampsText}\", \"{hud.StampPickText}\", \"{hud.ModeKeysText}\"");
                    foreach (string tracker in hud.TrackerOverflows)
                        Check(false, $"the Lobby tracker line \"{tracker}\" runs past its plate");
                    Shot("lobby-daily");
                    // Doc 09 §6: the practice run, on the test street from its seed.
                    Check(client.TogglePractice() != 0, "the host's practice key asked for nothing");
                    _worldStep = 4;
                    _worldFrames = 0;
                    break;
                }
                case 4:
                {
                    if (world.Global.Mode != RunMode.Practice || world.Map.Id != "test_street" || !settled) break;
                    Check(server.Settings.Seed == RunModes.PracticeSeed(server.Content) && server.Stamps == 0 && server.ShiftCount == 2,
                        $"in practice the server has seed {server.Settings.Seed}, stamps {server.Stamps}, {server.ShiftCount} shifts");
                    Check(hud.WorldText == "Practice · 2 shifts, no raid, no XP" && hud.ModeKeysText.StartsWith("[P] leave practice", StringComparison.Ordinal),
                        $"in practice the plates read \"{hud.WorldText}\", \"{hud.ModeKeysText}\"");
                    foreach (string tracker in hud.TrackerOverflows)
                        Check(false, $"the Lobby tracker line \"{tracker}\" runs past its plate");
                    // Doc 01 §5.2: the Large Island is rank 3's; a fresh profile's host cannot paste one (nor step onto it with [V]).
                    if (!client.WorldOpen(LargeIslandGenerator.LargeIsland))
                    {
                        string refused = client.PasteSeed("PM1-LARGE-00000007");
                        Check(refused == "Not pasted: the Large Island needs Postal Rank 3", $"pasting a Large Island at rank 1 says \"{refused}\"");
                        _worldLargeRefused = true;
                    }
                    // Doc 01 §5.3: back by the run's own seed string, pasted, with its stamps.
                    string text = SeedStrings.Format(server.Content, "test_street", _worldSeed, _worldStamps);
                    string line = client.PasteSeed(text.ToLowerInvariant());
                    Check(line == $"Seed {text} pasted", $"pasting \"{text}\" says \"{line}\"");
                    _worldStep = 5;
                    _worldFrames = 0;
                    break;
                }
                default:
                {
                    if (world.Map.Id != "test_street" || world.Global.Mode != RunMode.Normal || world.Global.Stamps != _worldStamps || !settled) break;
                    Check(world.Seed == _worldSeed && server.Settings.Seed == _worldSeed && world.Map.MapHash == _worldHashStreet, $"back on the test street the seed is {world.Seed}");
                    Check(server.Stamps == _worldStamps && world.Global.Stamps == _worldStamps, $"after the paste the stamps are {server.Stamps}, not {_worldStamps}");
                    GD.Print($"[smoke] world: Test Street, then Small Island (\"{_worldIslandText}\" after a new seed), the Daily Seed (\"{_worldDailyText}\"), practice, drawn anew each time, and back to the test street by its pasted seed string{(_worldLargeRefused ? "; the Large Island refused below Postal Rank 3" : "")}");
                    StartInventory();
                    break;
                }
            }
        }

        private void CheckPbrMaterials()
        {
            Check(PbrMaterials.Grass.IsComplete, "PbrMaterials.Grass failed to load both packed textures");
            Check(PbrMaterials.Dirt.IsComplete, "PbrMaterials.Dirt failed to load both packed textures");
            Check(PbrMaterials.Paths.IsComplete, "PbrMaterials.Paths failed to load both packed textures");
            Check(PbrMaterials.Rock.IsComplete, "PbrMaterials.Rock failed to load both packed textures");
            Check(PbrMaterials.Sand.IsComplete, "PbrMaterials.Sand failed to load both packed textures");
            Check(PbrMaterials.ForestFloor.IsComplete, "PbrMaterials.ForestFloor failed to load both packed textures");
            Check(PbrMaterials.LiveMaterialCount > 0, "PbrMaterials has no live registered materials");

            var ground = _screen.World.GroundMaterial;
            Check(ground != null, "WorldView.GroundMaterial is null on Small Island");
            if (ground == null) return;

            var saved = PbrMaterials.CurrentConfig;
            try
            {
                PbrMaterials.ApplyConfig(PbrRenderConfig.Full);
                Check(Mathf.IsEqualApprox(ground.GetShaderParameter("pbr_enabled").AsSingle(), 1f), "ground pbr_enabled did not switch to 1 on Full");
                Check(Mathf.IsEqualApprox(ground.GetShaderParameter("pbr_high_detail").AsSingle(), 1f), "ground pbr_high_detail did not switch to 1 on Full");

                PbrMaterials.ApplyConfig(PbrRenderConfig.Reduced);
                Check(Mathf.IsEqualApprox(ground.GetShaderParameter("pbr_enabled").AsSingle(), 1f), "ground pbr_enabled did not stay 1 on Reduced");
                Check(Mathf.IsEqualApprox(ground.GetShaderParameter("pbr_high_detail").AsSingle(), 0f), "ground pbr_high_detail did not switch to 0 on Reduced");

                PbrMaterials.ApplyConfig(PbrRenderConfig.Disabled);
                Check(Mathf.IsEqualApprox(ground.GetShaderParameter("pbr_enabled").AsSingle(), 0f), "ground pbr_enabled did not switch to 0 on Disabled");
                Check(Mathf.IsEqualApprox(ground.GetShaderParameter("pbr_high_detail").AsSingle(), 0f), "ground pbr_high_detail did not stay 0 on Disabled");
            }
            finally
            {
                PbrMaterials.ApplyConfig(saved);
            }
        }
    }
}
