using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Client.Meta;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// The world as the concept video shows it (design/reference/higgsfield-01), built from the
    /// WorldMap (doc 07 §5): a dirt-and-cobble street through grass, clapboard houses with lit
    /// lanterns, mailboxes, the Post Office and its Intake counter, the map's props, and the island
    /// around it all. Nothing here is read by the simulation.
    /// </summary>
    public partial class WorldView : Node3D
    {
        private const float Tile = SimConstants.TileSize;
        /// <summary>The ground texture reaches this far past the map, so streets run on to the harbour and the gate.</summary>
        private const float GroundMargin = 24f;
        private const int TexelsPerMetre = 2;
        private const float GroundChunk = 16f;
        /// <summary>
        /// A mailbox's address is for the last steps to it; the number over the house is what is read
        /// from down the street, and past half the street even that is only clutter (nit 15).
        /// </summary>
        public const float AddressFadeStart = 9f, AddressFadeEnd = 15f;
        public const float NumberFadeStart = 34f, NumberFadeEnd = 46f;

        private static readonly Color PostOfficeWall = new Color("efe2c4");
        private static readonly Color PostOfficeRed = new Color("b23a34");
        private static readonly Color ShopTop = new Color("2f9c7a");

        public int MailboxCount { get; private set; }
        public Atmosphere Atmosphere { get; private set; } = null!;

        /// <summary>Lamps, porch lights and torches with their energy by day and by night.</summary>
        private readonly List<(OmniLight3D Light, float Day, float Night)> _lights = new List<(OmniLight3D, float, float)>();
        private float _litFor = -1f;
        private readonly List<(DestinationDef Dest, Label3D Label)> _mailboxLabels = new List<(DestinationDef, Label3D)>();
        private WorldMap? _map;
        /// <summary>The map this view was built for.</summary>
        public WorldMap? Map => _map;
        private int _districtsFor = -1, _districtsEarly;

        /// <summary>Mailboxes whose district is not open yet in the shift last shown (doc 01 §1.2 district unlock).</summary>
        public int LockedMailboxes { get; private set; }

        /// <summary>
        /// Draw the world without what costs a renderer most: lamp and porch lights, shadows, bloom
        /// and anti-aliasing, and with coarser shapes (<see cref="MeshKit.LowDetail"/>). For "--low"
        /// and for the smoke under a software renderer.
        /// </summary>
        public static bool Cheap;

        /// <summary>True when running on Godot's Forward+ renderer (not Compatibility, Mobile, or dummy).</summary>
        public static bool IsForwardPlus
        {
            get
            {
                string method = RenderingServer.GetCurrentRenderingMethod() ?? "";
                return method != "gl_compatibility" && method != "mobile" && method != "dummy";
            }
        }

        private static readonly List<WorldView> ActiveWorlds = new List<WorldView>();
        private static GraphicsSettings? _lastSettings;
        public static EffectiveGraphics CurrentGraphics { get; private set; }

        private ShaderMaterial? _ground;
        /// <summary>Live terrain <see cref="ShaderMaterial"/> for diagnostics and play tests.</summary>
        public ShaderMaterial? GroundMaterial => _ground;

        /// <summary>Resolves effective graphics for the active renderer and <see cref="Cheap"/> / <paramref name="forceLowOverride"/>.</summary>
        public static EffectiveGraphics ResolveCurrentGraphics(bool forceLowOverride = false)
        {
            var source = _lastSettings ?? GraphicsSettings.Defaults();
            return source.ResolveEffective(IsForwardPlus, Cheap || forceLowOverride);
        }

        /// <summary>Applies user graphics settings live to Shaders and every active WorldView / Atmosphere.</summary>
        public static EffectiveGraphics ApplySettings(GameSettings settings)
        {
            _lastSettings = (settings.Graphics ?? GraphicsSettings.Defaults()).Clone();
            var gfx = ResolveCurrentGraphics();
            CurrentGraphics = gfx;
            Shaders.ApplyGraphics(gfx);
            for (int i = ActiveWorlds.Count - 1; i >= 0; i--)
            {
                var world = ActiveWorlds[i];
                if (!GodotObject.IsInstanceValid(world))
                {
                    ActiveWorlds.RemoveAt(i);
                    continue;
                }
                world.ApplyGraphics(gfx);
            }
            return gfx;
        }

        public void ApplyGraphics(EffectiveGraphics gfx)
        {
            Atmosphere?.ApplyGraphics(gfx);
            if (IsInsideTree() && DisplayServer.GetName() != "headless")
            {
                var vp = GetViewport();
                if (vp != null)
                    vp.Msaa3D = gfx.Msaa ? Viewport.Msaa.Msaa2X : Viewport.Msaa.Disabled;
            }
        }

        public override void _EnterTree()
        {
            if (!ActiveWorlds.Contains(this)) ActiveWorlds.Add(this);
            var gfx = ResolveCurrentGraphics();
            CurrentGraphics = gfx;
            Shaders.ApplyGraphics(gfx);
            ApplyGraphics(gfx);
        }

        public override void _ExitTree()
        {
            ActiveWorlds.Remove(this);
            _ground?.Dispose();
            _ground = null;
        }

        /// <param name="nodes">The props of the map that <see cref="NodesView"/> draws, if one does.</param>
        public void Build(WorldMap map, NodeField? nodes = null)
        {
            _map = map;
            var gfx = ResolveCurrentGraphics();
            CurrentGraphics = gfx;
            Shaders.ApplyGraphics(gfx);
            MeshKit.LowDetail = Cheap;
            Atmosphere = new Atmosphere { Name = "Atmosphere" };
            AddChild(Atmosphere);
            Atmosphere.Build(gfx);

            // Ground textures are released immediately; the ground ShaderMaterial stays live until _ExitTree so live PBR toggles update it.
            using var groundMap = GroundMap(map);
            _ground?.Dispose();
            _ground = Shaders.Ground(
                groundMap,
                new Vector2(-GroundMargin, -GroundMargin),
                new Vector2(map.WidthM + GroundMargin * 2f, map.DepthM + GroundMargin * 2f),
                IslandView.SeaLevelOf(map),
                new Vector2(map.WidthM, map.DepthM));
            if (map.Terrain is IslandTerrain island)
            {
                using var biomeMap = BiomeMap(island);
                Shaders.GroundBiomes(_ground, biomeMap, new Vector2(-island.TownX * Tile, -island.TownZ * Tile), new Vector2(island.Cols * Tile, island.Rows * Tile), new Vector2(map.WidthM, map.DepthM));
            }
            AddGround(map, _ground);
            RoadMeshBuilder.Build(this, map);
            IslandView.Basin(this, map);

            var batch = new MeshBatch();
            foreach (var dest in map.Destinations)
            {
                if (dest.IsDock)
                {
                    AddLight(DockBuilder.Build(batch, map, dest), DockBuilder.LampLight, 10f, 0.4f, 3.2f);
                    AddDockSign(map, dest);
                    continue;
                }
                if (dest.IsPoBoxBank)
                {
                    // Its boxes stand at the street before the Post Office's hall: no house of its own.
                    AddMailbox(batch, map, dest);
                    continue;
                }
                if (dest.IsApartment)
                {
                    AddLight(ApartmentBuilder.Build(batch, map, dest), HouseBuilder.LanternLight, 9f, 0.6f, 3.0f);
                    AddApartmentSign(map, dest);
                    AddMailbox(batch, map, dest);
                    continue;
                }
                AddLight(HouseBuilder.Build(batch, map, dest), HouseBuilder.LanternLight, 7f, 0.5f, 2.6f);
                AddHouseNumber(map, dest);
                AddMailbox(batch, map, dest);
            }
            foreach (var (sx, sz) in map.OilSeeps) AddSeep(batch, map, sx, sz);
            AddPostOffice(batch, map);
            foreach (var street in map.Streets) AddStreetSign(batch, map, street);
            foreach (var lamp in SceneryView.Build(batch, map, nodes)) AddLight(lamp + new Vector3(0f, -0.3f, 0f), SceneryView.LampLight, 12f, 0.8f, 4.5f);
            foreach (var torch in IslandView.Build(this, batch, map, _ground)) AddLight(torch + new Vector3(-0.4f, 0.2f, 0f), new Color(1.0f, 0.6f, 0.25f), 12f, 0.8f, 3.0f);
            batch.Flush(this, "Batch");
            ApplyNight();
        }

        public override void _Process(double delta) => ApplyNight();

        /// <summary>
        /// The houses of a district not open yet by <paramref name="shift"/> say when it opens, in
        /// grey under their address; the others read as always. Cheap to call every frame.
        /// </summary>
        public void ShowDistricts(int shift, int early = 0)
        {
            if ((shift, early) == (_districtsFor, _districtsEarly) || _map == null) return;
            _districtsFor = shift;
            _districtsEarly = early;
            int locked = 0;
            foreach (var (dest, label) in _mailboxLabels)
            {
                int opens = HudText.DistrictOpensAt(_map, dest, early);
                bool closed = opens > shift;
                if (closed) locked++;
                string name = dest.IsDock ? dest.Label + "  ·  Cargo" : dest.Units > 0 ? HudText.UnitsLabel(dest) : dest.Label;
                label.Text = closed ? $"{name}\n{HudText.OpensInShift(opens)}" : name;
                label.Modulate = closed ? new Color(0.78f, 0.78f, 0.8f, 0.6f) : Colors.White;
            }
            LockedMailboxes = locked;
        }

        /// <summary>The lamps come up as the light goes down.</summary>
        private void ApplyNight()
        {
            float night = Atmosphere.Night;
            if (Mathf.IsEqualApprox(night, _litFor)) return;
            _litFor = night;
            foreach (var (light, day, dark) in _lights) light.LightEnergy = Mathf.Lerp(day, dark, night);
        }

        private void AddLight(Vector3 at, Color colour, float range, float day, float night)
        {
            if (Cheap) return;
            var light = new OmniLight3D
            {
                Position = at,
                LightColor = colour,
                OmniRange = range,
                OmniAttenuation = 1.4f,
                LightEnergy = day,
                ShadowEnabled = false,
                DistanceFadeEnabled = true,
                DistanceFadeBegin = 70f,
                DistanceFadeLength = 20f,
            };
            AddChild(light);
            _lights.Add((light, day, night));
        }

        /// <summary>
        /// What the ground is made of, as a texture the ground shader reads: red where a path runs
        /// (streets, and the walk from each front door), green on the lots' lawns, blue on the Post
        /// Office yard, alpha on the beach. Blurred, so edges are soft and the shader can tell a
        /// path's middle from its rim.
        /// </summary>
        private const int Channels = 4;

        private static ImageTexture GroundMap(WorldMap map)
        {
            int width = Mathf.CeilToInt((map.WidthM + GroundMargin * 2f) * TexelsPerMetre), height = Mathf.CeilToInt((map.DepthM + GroundMargin * 2f) * TexelsPerMetre);
            var data = new float[width * height * Channels];
            for (int py = 0; py < height; py++)
            {
                for (int px = 0; px < width; px++)
                {
                    float x = (px + 0.5f) / TexelsPerMetre - GroundMargin, z = (py + 0.5f) / TexelsPerMetre - GroundMargin;
                    int tx = Mathf.FloorToInt(x / Tile), tz = Mathf.FloorToInt(z / Tile);
                    int at = (py * width + px) * Channels;
                    if (map.InBounds(tx, tz))
                    {
                        switch (map.GetTile(tx, tz))
                        {
                            case TileType.Street: data[at] = 1f; break;
                            case TileType.Lot: case TileType.Building: data[at + 1] = 1f; break;
                            case TileType.Yard: data[at + 2] = 1f; break;
                            case TileType.Beach: data[at + 3] = 1f; break;
                        }
                        continue;
                    }
                    // Past the edge a street carries on in a straight line.
                    foreach (var street in map.Streets)
                    {
                        var r = street.Rect;
                        bool alongX = r.W >= r.H;
                        if (alongX ? tz >= r.Y && tz < r.Y + r.H && (r.X == 0 && tx < 0 || r.X + r.W == map.Cols && tx >= map.Cols)
                                   : tx >= r.X && tx < r.X + r.W && (r.Y == 0 && tz < 0 || r.Y + r.H == map.Rows && tz >= map.Rows))
                            data[at] = 1f;
                    }
                }
            }
            foreach (var dest in map.Destinations)
            {
                if (dest.IsDock) continue;
                Scenery.Walkway(dest, out float x0, out float z0, out float x1, out float z1);
                var line = new Prop(PropKind.Fence, x0, z0, x1, z1, 0f, 1f, 0, 0f, 0f);
                int minX = Mathf.FloorToInt((Mathf.Min(x0, x1) - 1f + GroundMargin) * TexelsPerMetre), maxX = Mathf.CeilToInt((Mathf.Max(x0, x1) + 1f + GroundMargin) * TexelsPerMetre);
                int minY = Mathf.FloorToInt((Mathf.Min(z0, z1) - 1f + GroundMargin) * TexelsPerMetre), maxY = Mathf.CeilToInt((Mathf.Max(z0, z1) + 1f + GroundMargin) * TexelsPerMetre);
                for (int py = Mathf.Max(0, minY); py < Mathf.Min(height, maxY); py++)
                    for (int px = Mathf.Max(0, minX); px < Mathf.Min(width, maxX); px++)
                        if (line.Distance((px + 0.5f) / TexelsPerMetre - GroundMargin, (py + 0.5f) / TexelsPerMetre - GroundMargin, out _, out _) < 0.7f)
                            data[(py * width + px) * Channels] = 0.8f;
            }
            for (int pass = 0; pass < 2; pass++) data = Blur(data, width, height);

            var bytes = new byte[data.Length];
            for (int i = 0; i < data.Length; i++) bytes[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(data[i] * 255f), 0, 255);
            using var image = Image.CreateFromData(width, height, false, Image.Format.Rgba8, bytes);
            return ImageTexture.CreateFromImage(image);
        }

        /// <summary>
        /// The island's biomes a texel a tile, for the ground shader: red beach, green forest, blue rocky,
        /// alpha coastal proximity (1 at water, fading to 0 over 4 tiles inland so low inland valleys
        /// never turn into beach or wet sand).
        /// </summary>
        private static ImageTexture BiomeMap(IslandTerrain island)
        {
            int cols = island.Cols, rows = island.Rows, n = cols * rows;
            const int coastSpan = 4;
            var toWater = new int[n];
            var queue = new int[n];
            int qh = 0, qt = 0;
            for (int i = 0; i < n; i++)
            {
                if (IslandTerrain.IsWater(island.Biomes[i]))
                {
                    toWater[i] = 0;
                    queue[qt++] = i;
                }
                else
                {
                    toWater[i] = coastSpan;
                }
            }
            while (qh < qt)
            {
                int cur = queue[qh++];
                int d = toWater[cur];
                if (d >= coastSpan - 1) continue;
                int ix = cur % cols, iz = cur / cols;
                int nd = d + 1;
                for (int oz = -1; oz <= 1; oz++)
                {
                    int z = iz + oz;
                    if (z < 0 || z >= rows) continue;
                    int zrow = z * cols;
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        if (ox == 0 && oz == 0) continue;
                        int x = ix + ox;
                        if (x < 0 || x >= cols) continue;
                        int j = zrow + x;
                        if (toWater[j] > nd)
                        {
                            toWater[j] = nd;
                            queue[qt++] = j;
                        }
                    }
                }
            }

            var bytes = new byte[n * 4];
            for (int i = 0; i < n; i++)
            {
                int at = i * 4;
                switch (island.Biomes[i])
                {
                    case Biome.Beach: bytes[at] = 255; break;
                    case Biome.Forest: bytes[at + 1] = 255; break;
                    case Biome.Rocky: bytes[at + 2] = 255; break;
                }
                bytes[at + 3] = (byte)Mathf.Clamp((coastSpan - toWater[i]) * 255 / coastSpan, 0, 255);
            }
            using var image = Image.CreateFromData(cols, rows, false, Image.Format.Rgba8, bytes);
            return ImageTexture.CreateFromImage(image);
        }

        /// <summary>A 5×5 box blur (one metre each way), done as two passes of five.</summary>
        private static float[] Blur(float[] source, int width, int height)
        {
            var across = new float[source.Length];
            var result = new float[source.Length];
            for (int pass = 0; pass < 2; pass++)
            {
                var from = pass == 0 ? source : across;
                var to = pass == 0 ? across : result;
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        for (int c = 0; c < Channels; c++)
                        {
                            float sum = 0f;
                            for (int k = -2; k <= 2; k++)
                            {
                                int sx = pass == 0 ? Mathf.Clamp(x + k, 0, width - 1) : x, sy = pass == 0 ? y : Mathf.Clamp(y + k, 0, height - 1);
                                sum += from[(sy * width + sx) * Channels + c];
                            }
                            to[(y * width + x) * Channels + c] = sum / 5f;
                        }
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// Continuous world-space unit normal at heightfield corner <c>(cx, cz)</c>, computed across the
        /// full map so adjacent terrain chunks and the town-to-island border shade without seams.
        /// </summary>
        internal static Vector3 CornerNormal(WorldMap map, int cx, int cz)
        {
            if (map.Relief == null) return Vector3.Up;
            float hL = map.CornerHeightCm(cx - 1, cz) * 0.01f;
            float hR = map.CornerHeightCm(cx + 1, cz) * 0.01f;
            float hU = map.CornerHeightCm(cx, cz - 1) * 0.01f;
            float hD = map.CornerHeightCm(cx, cz + 1) * 0.01f;
            float dx = cx > 0 && cx < map.Cols ? 2f * Tile : Tile;
            float dz = cz > 0 && cz < map.Rows ? 2f * Tile : Tile;
            return new Vector3(-(hR - hL) / dx, 1f, -(hD - hU) / dz).Normalized();
        }

        /// <summary>
        /// Playable ground built once at map load as corner-aligned height-mesh chunks sampled from
        /// <see cref="WorldMap.HeightAt"/>, with crisp cliff faces where <see cref="WorldMap.IsCliff"/> holds
        /// and rock bluff skirts where elevated coast borders water (ADR-0019: zero steady-state nodes).
        /// </summary>
        private void AddGround(WorldMap map, ShaderMaterial material)
        {
            // Water tiles are left open to IslandView.Basin's bed and BasinWater plane below coast (no z-fighting).
            int chunkTiles = Mathf.Max(1, Mathf.RoundToInt(GroundChunk / Tile));
            int landRows = map.LandRows;
            float invSplatW = 1f / (map.WidthM + GroundMargin * 2f);
            float invSplatD = 1f / (map.DepthM + GroundMargin * 2f);
            Vector2 SplatUv(float wx, float wz) => new Vector2((wx + GroundMargin) * invSplatW, (wz + GroundMargin) * invSplatD);
            var castShadow = map.Relief != null && !Cheap
                ? GeometryInstance3D.ShadowCastingSetting.On
                : GeometryInstance3D.ShadowCastingSetting.Off;

            for (int tz0 = 0; tz0 < landRows; tz0 += chunkTiles)
            {
                int tz1 = Mathf.Min(landRows, tz0 + chunkTiles);
                for (int tx0 = 0; tx0 < map.Cols; tx0 += chunkTiles)
                {
                    int tx1 = Mathf.Min(map.Cols, tx0 + chunkTiles);
                    if (!AnyLand(map, tx0, tx1, tz0, tz1)) continue;
                    var origin = new Vector3((tx0 + tx1) * 0.5f * Tile, 0f, (tz0 + tz1) * 0.5f * Tile);
                    var mesh = BuildGroundChunkMesh(map, tx0, tx1, tz0, tz1, origin, SplatUv);
                    AddChild(new MeshInstance3D
                    {
                        Name = $"Ground{tx0 * Tile:0}_{tz0 * Tile:0}",
                        Mesh = mesh,
                        MaterialOverride = material,
                        Position = origin,
                        CastShadow = castShadow,
                    });
                }
            }
        }

        private static bool AnyLand(WorldMap map, int tx0, int tx1, int tz0, int tz1)
        {
            for (int tz = tz0; tz < tz1; tz++)
                for (int tx = tx0; tx < tx1; tx++)
                    if (!map.IsWater(tx, tz)) return true;
            return false;
        }

        private static ArrayMesh BuildGroundChunkMesh(
            WorldMap map, int tx0, int tx1, int tz0, int tz1, Vector3 origin, Func<float, float, Vector2> splatUv)
        {
            var b = new MeshBuilder();
            int cw = tx1 - tx0 + 1, ch = tz1 - tz0 + 1;
            var smoothIdx = new int[cw * ch];
            for (int i = 0; i < smoothIdx.Length; i++) smoothIdx[i] = -1;

            int SmoothVertex(int cx, int cz)
            {
                int slot = (cz - tz0) * cw + (cx - tx0);
                int idx = smoothIdx[slot];
                if (idx >= 0) return idx;
                float wx = cx * Tile, wz = cz * Tile;
                float wy = map.HeightAt(wx, wz);
                idx = b.Add(new Vector3(wx - origin.X, wy, wz - origin.Z), CornerNormal(map, cx, cz), splatUv(wx, wz));
                smoothIdx[slot] = idx;
                return idx;
            }

            void AddCliffTri(Vector3 a, Vector3 bPt, Vector3 c)
            {
                var n = (c - a).Cross(bPt - a);
                if (n.Y < 0f) n = -n;
                n = n.LengthSquared() > 1e-10f ? n.Normalized() : Vector3.Up;
                int ia = b.Add(a - origin, n, splatUv(a.X, a.Z));
                int ib = b.Add(bPt - origin, n, splatUv(bPt.X, bPt.Z));
                int ic = b.Add(c - origin, n, splatUv(c.X, c.Z));
                b.Tri(ia, ib, ic);
            }

            void AddBluffSkirt(Vector3 a, Vector3 bPt, Vector3 outNormal)
            {
                float bottomY = IslandView.BasinLevel - 1.2f;
                var aBot = new Vector3(a.X, bottomY, a.Z);
                var bBot = new Vector3(bPt.X, bottomY, bPt.Z);
                int i0 = b.Add(a - origin, outNormal, splatUv(a.X, a.Z));
                int i1 = b.Add(bPt - origin, outNormal, splatUv(bPt.X, bPt.Z));
                int i2 = b.Add(bBot - origin, outNormal, splatUv(bPt.X, bPt.Z));
                int i3 = b.Add(aBot - origin, outNormal, splatUv(a.X, a.Z));
                b.Quad(i0, i1, i2, i3);
            }

            for (int tz = tz0; tz < tz1; tz++)
            {
                float z0 = tz * Tile, z1 = (tz + 1) * Tile;
                for (int tx = tx0; tx < tx1; tx++)
                {
                    if (map.IsWater(tx, tz)) continue;
                    float x0 = tx * Tile, x1 = (tx + 1) * Tile;
                    var p00 = new Vector3(x0, map.HeightAt(x0, z0), z0);
                    var p10 = new Vector3(x1, map.HeightAt(x1, z0), z0);
                    var p01 = new Vector3(x0, map.HeightAt(x0, z1), z1);
                    var p11 = new Vector3(x1, map.HeightAt(x1, z1), z1);

                    bool split00To11 = Mathf.Abs(p00.Y - p11.Y) <= Mathf.Abs(p10.Y - p01.Y);
                    if (map.IsCliff(tx, tz))
                    {
                        if (split00To11)
                        {
                            AddCliffTri(p00, p10, p11);
                            AddCliffTri(p00, p11, p01);
                        }
                        else
                        {
                            AddCliffTri(p10, p11, p01);
                            AddCliffTri(p10, p01, p00);
                        }
                    }
                    else
                    {
                        int v00 = SmoothVertex(tx, tz);
                        int v10 = SmoothVertex(tx + 1, tz);
                        int v01 = SmoothVertex(tx, tz + 1);
                        int v11 = SmoothVertex(tx + 1, tz + 1);
                        if (split00To11) b.Quad(v00, v10, v11, v01);
                        else b.Quad(v10, v11, v01, v00);
                    }

                    // Drop a vertical coastal bluff skirt where elevated ground meets water (normal y=0 shore uses Basin's quay).
                    const float BluffThreshold = 0.15f;
                    if (map.IsWater(tx, tz - 1) && Mathf.Max(p00.Y, p10.Y) > BluffThreshold)
                        AddBluffSkirt(p00, p10, new Vector3(0f, 0f, -1f));
                    if (map.IsWater(tx, tz + 1) && Mathf.Max(p01.Y, p11.Y) > BluffThreshold)
                        AddBluffSkirt(p11, p01, new Vector3(0f, 0f, 1f));
                    if (map.IsWater(tx - 1, tz) && Mathf.Max(p00.Y, p01.Y) > BluffThreshold)
                        AddBluffSkirt(p01, p00, new Vector3(-1f, 0f, 0f));
                    if (map.IsWater(tx + 1, tz) && Mathf.Max(p10.Y, p11.Y) > BluffThreshold)
                        AddBluffSkirt(p10, p11, new Vector3(1f, 0f, 0f));
                }
            }
            return b.Build();
        }

        private void AddHouseNumber(WorldMap map, DestinationDef dest)
        {
            var colour = Palette.HouseColour(dest.Variant);
            var frame = HouseBuilder.Frame(map, dest, out float width, out float depth);
            // The number floats above the gable that faces the mailbox: up close the label is small
            // (SizedLabel3D), and over the middle of the house the roof would hide it.
            var number = AddLabel(dest.Address.Number.ToString(), frame * new Vector3(0f, HouseBuilder.RidgeHeight(width) + BuildingSeating.HouseNumberAboveRidge, depth * 0.5f), 160, colour.Lightened(0.5f));
            number.Name = $"Number{dest.Address.Number}";
            Fade(number, NumberFadeStart, NumberFadeEnd, 0);
        }

        /// <summary>The complex's number and "APARTMENTS" over its door, in place of a house number on the gable.</summary>
        private void AddApartmentSign(WorldMap map, DestinationDef dest)
        {
            var frame = HouseBuilder.Frame(map, dest, out _, out float depth);
            var colour = Palette.HouseColour(dest.Variant);
            AddLabel($"{dest.Address.Number}  APARTMENTS", frame * new Vector3(0f, ApartmentBuilder.Height + BuildingSeating.ApartmentSignAboveRoof, depth * 0.5f + 0.3f), 140, colour.Lightened(0.5f));
        }

        private void AddMailbox(MeshBatch batch, WorldMap map, DestinationDef dest)
        {
            var colour = Palette.HouseColour(dest.Variant);
            var seating = BuildingSeating.ComputeMailboxSeating(map, dest);
            Scenery.Front(dest, out int fx, out int fz);
            var at = new Vector3(dest.MailboxX, seating.GroundY, dest.MailboxZ);
            if (dest.IsApartment || dest.IsPoBoxBank)
            {
                // A bank of boxes, one a unit, its label saying how many (doc 03 §2.1 "one interaction point").
                ApartmentBuilder.MailRoomBoxes(batch, map, dest, colour);
                var bank = MakeLabel(HudText.UnitsLabel(dest), new Vector3(dest.MailboxX, seating.LabelY, dest.MailboxZ), 56, Colors.White, flat: false);
                bank.Name = $"Mailbox{dest.Address.Number}";
                Fade(bank, AddressFadeStart, AddressFadeEnd, 1);
                AddChild(bank);
                _mailboxLabels.Add((dest, bank));
                MailboxCount++;
                return;
            }
            batch.Frame = new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(fx, fz)), at);
            float postTopLocal = 1.0f;
            float postBotLocal = seating.PostBottomY - seating.GroundY;
            float postH = Mathf.Max(1.0f, postTopLocal - postBotLocal);
            batch.Add(
                MeshKit.RoundedBox(new Vector3(0.12f, 1f, 0.12f), 0.03f),
                Shaders.TrimWood(vertical: true, tile: 1.8f),
                new Transform3D(Basis.FromScale(new Vector3(1f, postH, 1f)), new Vector3(0f, 0.5f * (postTopLocal + postBotLocal), 0f)));
            batch.Box(new Vector3(0f, 0.98f, 0.05f), new Vector3(0.3f, 0.06f, 0.5f), Shaders.TrimWood(vertical: false, tile: 1.8f), 0.02f);
            // The box itself: round-topped, in the colour of its house, the flag up.
            batch.Box(new Vector3(0f, 1.17f, 0.05f), new Vector3(0.34f, 0.34f, 0.62f), MeshKit.Mat(colour, MeshKit.PaintedMetal), 0.15f);
            batch.Box(new Vector3(0f, 1.15f, 0.37f), new Vector3(0.28f, 0.26f, 0.03f), MeshKit.Mat(colour.Darkened(0.25f), MeshKit.PaintedMetal), 0.012f);
            batch.Box(new Vector3(0.19f, 1.3f, 0.1f), new Vector3(0.025f, 0.26f, 0.05f), MeshKit.Mat(new Color("d6332c"), MeshKit.PaintedMetal), 0.01f);
            batch.Box(new Vector3(0.19f, 1.4f, 0.16f), new Vector3(0.025f, 0.1f, 0.14f), MeshKit.Mat(new Color("d6332c"), MeshKit.PaintedMetal), 0.01f);
            batch.Frame = Transform3D.Identity;
            var label = MakeLabel(dest.Label, new Vector3(dest.MailboxX, seating.LabelY, dest.MailboxZ), 56, Colors.White, flat: false);
            label.Name = $"Mailbox{dest.Address.Number}";
            Fade(label, AddressFadeStart, AddressFadeEnd, 1);
            AddChild(label);
            _mailboxLabels.Add((dest, label));
            MailboxCount++;
        }

        /// <summary>
        /// An oil seep (doc 02 §3.9; design choice 116): a black, glossy pool on its tile in a ring
        /// of stained ground, with a few bubbles, where an Oil Pump is to stand.
        /// </summary>
        private void AddSeep(MeshBatch batch, WorldMap map, int tx, int tz)
        {
            float x = (tx + 0.5f) * Tile, z = (tz + 0.5f) * Tile, y = RoadGeometry.SurfaceMaxY(map, x, z);
            var stain = MeshKit.Mat(new Color("2e2a22"), MeshKit.MatteRough);
            var oil = MeshKit.Mat(new Color("0c0a08"), MeshKit.Glass);
            batch.Frame = Transform3D.Identity;
            batch.Add(MeshKit.Cylinder(0.95f, 0.98f, 0.02f, 20), stain, new Vector3(x, y + 0.015f, z));
            batch.Add(MeshKit.Cylinder(0.62f, 0.64f, 0.02f, 20), oil, new Vector3(x + 0.08f, y + 0.03f, z - 0.05f));
            batch.Add(MeshKit.Cylinder(0.3f, 0.32f, 0.02f, 14), oil, new Vector3(x - 0.45f, y + 0.028f, z + 0.42f));
            foreach (var (bx, bz, r) in new[] { (0.2f, 0.1f, 0.05f), (-0.15f, -0.2f, 0.035f), (0.32f, -0.25f, 0.03f) })
                batch.Add(MeshKit.Sphere(r, 8), oil, new Vector3(x + bx, y + 0.04f, z + bz));
            var label = MakeLabel("Oil seep", new Vector3(x, y + 0.9f, z), 44, new Color("d8c9a8"), flat: false);
            label.Name = $"Seep{tx}_{tz}";
            Fade(label, AddressFadeStart, AddressFadeEnd, 1);
            AddChild(label);
            _seepLabels.Add((tx, tz, label));
        }

        private readonly List<(int X, int Z, Label3D Label)> _seepLabels = new List<(int, int, Label3D)>();

        /// <summary>A seep says so only while nothing stands on it. Cheap to call every frame.</summary>
        public void ShowSeeps(Sim.World.ConstructField constructs)
        {
            foreach (var (x, z, label) in _seepLabels) label.Visible = constructs.At(x, z) == null;
        }

        /// <summary>A Business Dock's name over its door, and its address over the unloading zone (the mailbox's label: it greys while the dock is shut).</summary>
        private void AddDockSign(WorldMap map, DestinationDef dest)
        {
            var dockPad = BuildingSeating.ComputeDockPad(map, dest, out _, out float depth);
            var frame = HouseBuilder.Frame(map, dest, out _, out _);
            AddLabel("BUSINESS DOCK", frame * new Vector3(0f, BuildingSeating.DockSignHeight, depth * 0.5f), 120, new Color("f6f0e4"));
            var label = MakeLabel(dest.Label + "  ·  Cargo", new Vector3(dest.MailboxX, dockPad.ZoneY + BuildingSeating.DockCargoLabelOffset, dest.MailboxZ), 56, new Color("e8c13a"), flat: false);
            label.Name = $"Dock{dest.Address.Number}";
            Fade(label, AddressFadeStart, AddressFadeEnd, 1);
            AddChild(label);
            _mailboxLabels.Add((dest, label));
            MailboxCount++;
        }

        private void AddPostOffice(MeshBatch batch, WorldMap map)
        {
            var po = map.PostOffice;
            var siding = Shaders.Clapboard(PostOfficeWall);
            var redH = Shaders.PaintedWood(PostOfficeRed, vertical: false);
            var redV = Shaders.PaintedWood(PostOfficeRed, vertical: true);
            var trimH = Shaders.TrimWood(vertical: false);
            var trimV = Shaders.TrimWood(vertical: true);
            var cream = MeshKit.Mat(new Color("f6f0e4"), MeshKit.Satin);
            var roof = Shaders.Shingles(new Color("7a2c2a"));
            var ridge = Shaders.Shingles(new Color("5d2220"));
            var foundationMat = Shaders.StoneMasonry(new Color("b8b2be"), wet: false, desaturate: 0.45f, tile: 1.6f);
            const float foundation = BuildingSeating.PostOfficeFoundation, wall = 4.2f;
            float intakeYaw = 0f;
            foreach (var solid in po.Solid)
            {
                // The hall faces the Intake: its long roof runs along that front.
                float dx = po.IntakeX - solid.CenterX, dz = po.IntakeZ - solid.CenterZ;
                bool frontX = Mathf.Abs(dx) / solid.W > Mathf.Abs(dz) / solid.H;
                float yaw = frontX ? (dx < 0 ? -Mathf.Pi * 0.5f : Mathf.Pi * 0.5f) : (dz < 0 ? Mathf.Pi : 0f);
                float w = (frontX ? solid.H : solid.W) * Tile, d = (frontX ? solid.W : solid.H) * Tile;
                var pad = BuildingSeating.ComputeBuildingPad(map, solid, foundation);
                var frame = new Transform3D(new Basis(Vector3.Up, yaw), new Vector3(solid.CenterX, pad.PadY, solid.CenterZ));
                intakeYaw = yaw;
                batch.Frame = frame;
                float hw = w * 0.5f, hd = d * 0.5f, top = foundation + wall, rise = hd * 0.62f;

                batch.Box(new Vector3(0f, foundation * 0.5f, 0f), new Vector3(w + 0.16f, foundation, d + 0.16f), foundationMat, 0.05f);
                HouseBuilder.AddPlinth(batch, 0f, 0f, w + 0.14f, d + 0.14f, 0.06f, pad.PlinthBottomY - pad.PadY, foundationMat);
                batch.Add(MeshKit.Box(new Vector3(w, wall, d)), siding, new Vector3(0f, foundation + wall * 0.5f, 0f));
                batch.Add(MeshKit.Gable(d, rise, w), siding, new Vector3(0f, top, 0f), new Vector3(0f, 90f, 0f));
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                        batch.Box(new Vector3(sx * hw, foundation + wall * 0.5f, sz * hd), new Vector3(0.24f, wall, 0.24f), redV, 0.03f);
                batch.Box(new Vector3(0f, foundation + 0.5f, hd + 0.02f), new Vector3(w, 1.0f, 0.08f), redH, 0.03f);

                const float overhang = 0.6f, thick = 0.18f;
                float alpha = Mathf.Atan2(rise, hd), run = hd + overhang, length = run / Mathf.Cos(alpha) + 0.06f;
                for (int side = -1; side <= 1; side += 2)
                {
                    var basis = new Basis(Vector3.Up, -side * Mathf.Pi * 0.5f) * new Basis(Vector3.Back, -alpha);
                    var normal = new Vector3(0f, Mathf.Cos(alpha), side * Mathf.Sin(alpha));
                    var mid = new Vector3(0f, top + rise - run * 0.5f * Mathf.Tan(alpha), side * run * 0.5f);
                    batch.Add(MeshKit.RoundedBox(new Vector3(length, thick, w + 1.0f), 0.05f), roof, new Transform3D(basis, mid + normal * thick * 0.5f));
                    for (int end = -1; end <= 1; end += 2)
                        batch.Add(MeshKit.RoundedBox(new Vector3(length, 0.24f, 0.1f), 0.03f), trimH, new Transform3D(basis, mid - normal * 0.05f + new Vector3(end * (hw + 0.47f), 0f, 0f)));
                }
                batch.Box(new Vector3(0f, top + rise + thick / Mathf.Cos(alpha) - 0.02f, 0f), new Vector3(w + 1.06f, 0.18f, 0.36f), ridge, 0.08f);

                // The front: the sign over the counter, lit windows, the staff door.
                var local = frame.AffineInverse() * new Vector3(po.IntakeX, pad.PadY, po.IntakeZ);
                float ix = Mathf.Clamp(local.X, -hw + 2.6f, hw - 2.6f);
                batch.Box(new Vector3(ix, BuildingSeating.PostOfficeWallSignHeight, hd + 0.06f), new Vector3(5.4f, 0.95f, 0.14f), redH, 0.05f);
                batch.Box(new Vector3(ix, BuildingSeating.PostOfficeWallSignHeight, hd + 0.1f), new Vector3(5.1f, 0.7f, 0.1f), MeshKit.Mat(new Color("f3e6c4"), MeshKit.Satin), 0.04f);
                AddChild(new Label3D
                {
                    Name = "PostOfficeSign",
                    Text = "POST OFFICE",
                    FontSize = 96,
                    PixelSize = 0.006f,
                    OutlineSize = 0,
                    Modulate = new Color("8f2a26"),
                    DoubleSided = false,
                    Transform = frame * new Transform3D(Basis.Identity, new Vector3(ix, BuildingSeating.PostOfficeWallSignHeight, hd + 0.16f)),
                });
                foreach (float wx in new[] { ix - 4.1f, ix + 4.1f })
                {
                    if (wx < -hw + 0.9f || wx > hw - 0.9f) continue;
                    if (wx > ix)
                    {
                        batch.Box(new Vector3(wx, foundation + 1.15f, hd + 0.03f), new Vector3(1.3f, 2.35f, 0.12f), trimV, 0.03f);
                        batch.Box(new Vector3(wx, foundation + 1.07f, hd + 0.07f), new Vector3(1.04f, 2.12f, 0.1f), redV, 0.03f);
                        batch.Box(new Vector3(wx, foundation + 1.6f, hd + 0.11f), new Vector3(0.55f, 0.6f, 0.05f), MeshKit.Glow(new Color("ffd98a"), 1.4f), 0.02f);
                    }
                    else HouseBuilder.Window(batch, frame, new Vector3(wx, foundation + 1.9f, hd), 0f, 1.2f, 1.4f, true);
                    batch.Frame = frame;
                }
                HouseBuilder.Window(batch, frame, new Vector3(hw, foundation + 1.9f, 0f), 90f, 1.4f, 1.4f, true);
                HouseBuilder.Window(batch, frame, new Vector3(-hw, foundation + 1.9f, 0f), -90f, 1.4f, 1.4f, true);
                batch.Frame = frame;

                // The service window and its striped awning.
                batch.Box(new Vector3(ix, 1.78f, hd + 0.03f), new Vector3(3.3f, 1.55f, 0.12f), redH, 0.03f);
                batch.Box(new Vector3(ix, 1.78f, hd + 0.06f), new Vector3(3.0f, 1.3f, 0.1f), MeshKit.Glow(new Color("ffcf87"), 0.9f), 0.02f);
                for (int i = 0; i < 9; i++)
                    batch.Box(new Vector3(ix + (i - 4) * 0.5f, 2.95f, hd + 0.72f), new Vector3(0.5f, 0.07f, 1.6f), i % 2 == 0 ? MeshKit.Mat(PostOfficeRed, MeshKit.Satin) : cream, 0.02f, new Vector3(22f, 0f, 0f));
                AddLight(frame * new Vector3(ix, 2.4f, hd + 1.0f), HouseBuilder.LanternLight, 8f, 0.5f, 1.8f);
                // The landmark of the street: read from anywhere.
                Fade(AddLabel("POST OFFICE", frame * new Vector3(0f, top + rise + BuildingSeating.PostOfficeLandmarkAboveRidge, 0f), 160, Colors.White), 0f, 0f, 1);
                batch.Frame = Transform3D.Identity;
            }

            // The Intake: a counter at waist height with its sign above; together they fill its aim box.
            var wood = Shaders.TrimWood(vertical: false, tile: 1.8f);
            var intakeSeating = BuildingSeating.ComputeCounterSeating(map, po.IntakeX, po.IntakeZ, intakeYaw, 2.9f, 1.6f);
            var intake = new Vector3(po.IntakeX, intakeSeating.BaseY, po.IntakeZ);
            batch.Frame = new Transform3D(new Basis(Vector3.Up, intakeYaw), intake);
            HouseBuilder.AddPlinth(batch, 0f, 0f, 2.96f, 1.66f, 0.04f, intakeSeating.PlinthBottomY - intakeSeating.BaseY, foundationMat);
            batch.Box(new Vector3(0f, 0.48f, 0f), new Vector3(2.9f, 0.96f, 1.6f), wood, 0.05f);
            batch.Box(new Vector3(0f, 1.0f, 0f), new Vector3(3.1f, 0.1f, 1.8f), MeshKit.Mat(Palette.Intake, MeshKit.Satin), 0.04f);
            var parcel = MeshKit.Mat(new Color("c89a62"), MeshKit.Matte);
            batch.Box(new Vector3(0.9f, 1.23f, 0.35f), new Vector3(0.6f, 0.36f, 0.5f), parcel, 0.04f, new Vector3(0f, 18f, 0f));
            batch.Box(new Vector3(-0.95f, 1.15f, 0.4f), new Vector3(0.34f, 0.2f, 0.42f), MeshKit.Mat(new Color("fff8e7"), MeshKit.Matte), 0.03f, new Vector3(0f, -12f, 0f));
            batch.Frame = Transform3D.Identity;
            // The outfeed (doc 04 §2.6): a steel chute out of the counter's north end down to the
            // tile a belt is fed on, and a yellow arrow painted there the way the belt has to run.
            {
                const float T = SimConstants.TileSize;
                int itx = (int)Mathf.Floor(po.IntakeX / T), itz = (int)Mathf.Floor(po.IntakeZ / T);
                float ox = (itx + 0.5f) * T, oz = (itz - 0.5f) * T;
                var steel = MeshKit.Mat(new Color("8d939b"), MeshKit.Steel);
                var hazard = MeshKit.Mat(new Color("e0a526"), MeshKit.PaintedMetal);
                float gy = RoadGeometry.SurfaceMaxY(map, ox, oz);
                float chuteY = Mathf.Max(gy, intakeSeating.BaseY);
                batch.Frame = Transform3D.Identity;
                batch.Box(new Vector3(ox, chuteY + 0.62f, itz * T + 0.05f), new Vector3(1.1f, 0.5f, 0.5f), steel, 0.04f, new Vector3(-25f, 0f, 0f));
                batch.Box(new Vector3(ox, chuteY + 0.9f, itz * T + 0.15f), new Vector3(1.2f, 0.12f, 0.3f), hazard, 0.02f);
                for (int arm = -1; arm <= 1; arm += 2)
                    batch.Box(new Vector3(ox + arm * 0.22f, gy + 0.015f, oz + 0.2f), new Vector3(0.12f, 0.02f, 0.75f), hazard, 0.01f, new Vector3(0f, arm * 40f, 0f));
                batch.Box(new Vector3(ox, gy + 0.015f, oz + 0.25f), new Vector3(0.12f, 0.02f, 0.9f), hazard, 0.01f);
            }

            // Out from the wall, so the billboard does not turn into it.
            var sign = AddLabel("INTAKE", intake + new Basis(Vector3.Up, intakeYaw) * new Vector3(0f, BuildingSeating.CounterLabelOffset, 0.7f), 72, Colors.White);
            sign.Name = "Intake";
            Fade(sign, 30f, 42f, 1);

            if (po.HasShop)
            {
                // The shop: a shorter counter along the same wall with its goods laid out; it fills its aim box too.
                var shopSeating = BuildingSeating.ComputeCounterSeating(map, po.ShopX, po.ShopZ, intakeYaw, 1.7f, 1.5f);
                var shop = new Vector3(po.ShopX, shopSeating.BaseY, po.ShopZ);
                batch.Frame = new Transform3D(new Basis(Vector3.Up, intakeYaw), shop);
                HouseBuilder.AddPlinth(batch, 0f, 0f, 1.76f, 1.56f, 0.04f, shopSeating.PlinthBottomY - shopSeating.BaseY, foundationMat);
                batch.Box(new Vector3(0f, 0.48f, 0f), new Vector3(1.7f, 0.96f, 1.5f), wood, 0.05f);
                batch.Box(new Vector3(0f, 1.0f, 0f), new Vector3(1.86f, 0.1f, 1.66f), MeshKit.Mat(ShopTop, MeshKit.Satin), 0.04f);
                // Bandages, a bundle of planks, an oil can.
                batch.Box(new Vector3(-0.55f, 1.16f, 0.4f), new Vector3(0.36f, 0.22f, 0.3f), MeshKit.Mat(new Color("fff8e7"), MeshKit.Matte), 0.03f, new Vector3(0f, 14f, 0f));
                batch.Box(new Vector3(-0.55f, 1.275f, 0.4f), new Vector3(0.2f, 0.02f, 0.07f), MeshKit.Mat(PostOfficeRed, MeshKit.Satin), 0f, new Vector3(0f, 14f, 0f));
                batch.Box(new Vector3(-0.55f, 1.275f, 0.4f), new Vector3(0.07f, 0.02f, 0.2f), MeshKit.Mat(PostOfficeRed, MeshKit.Satin), 0f, new Vector3(0f, 14f, 0f));
                for (int i = 0; i < 3; i++)
                    batch.Box(new Vector3(0.1f, 1.09f + i * 0.075f, 0.2f), new Vector3(0.24f, 0.07f, 1.0f), Shaders.TrimWood(new Color("ecd8be").Darkened(i * 0.06f), vertical: false, tile: 1.4f), 0.01f, new Vector3(0f, -8f + i * 5f, 0f));
                batch.Add(MeshKit.Cylinder(0.11f, 0.13f, 0.3f, 14), MeshKit.Mat(new Color("4d6f8a"), MeshKit.Steel), new Vector3(0.6f, 1.2f, 0.45f));
                batch.Frame = Transform3D.Identity;
                var shopSign = AddLabel("SHOP", shop + new Basis(Vector3.Up, intakeYaw) * new Vector3(0f, BuildingSeating.CounterLabelOffset, 0.7f), 72, Colors.White);
                shopSign.Name = "Shop";
                Fade(shopSign, 30f, 42f, 1);
            }

            var padSeating = BuildingSeating.ComputeSpawnPadSeating(map, po.SpawnPadX, po.SpawnPadZ, 1.4f);
            if (padSeating.NeedsSkirt)
            {
                float skirtTop = padSeating.BaseY + 0.02f;
                float skirtH = Mathf.Max(0.1f, skirtTop - padSeating.PlinthBottomY);
                batch.Add(
                    MeshKit.Cylinder(1.44f, 1.44f, 1f, 24),
                    foundationMat,
                    new Transform3D(Basis.FromScale(new Vector3(1f, skirtH, 1f)), new Vector3(po.SpawnPadX, 0.5f * (skirtTop + padSeating.PlinthBottomY), po.SpawnPadZ)));
            }
            AddChild(MeshKit.Instance(MeshKit.Cylinder(1.4f, 1.4f, 0.05f, 40), MeshKit.Mat(new Color("d9c9a3"), MeshKit.MatteRough), new Vector3(po.SpawnPadX, padSeating.BaseY + 0.025f, po.SpawnPadZ), name: "SpawnPad"));
            batch.Add(MeshKit.Cylinder(1.15f, 1.15f, 0.06f, 40), MeshKit.Mat(new Color("b23a34"), MeshKit.Matte), new Vector3(po.SpawnPadX, padSeating.BaseY + 0.026f, po.SpawnPadZ));
            batch.Add(MeshKit.Cylinder(1.0f, 1.0f, 0.07f, 40), MeshKit.Mat(new Color("d9c9a3"), MeshKit.MatteRough), new Vector3(po.SpawnPadX, padSeating.BaseY + 0.027f, po.SpawnPadZ));
        }

        /// <summary>A signpost with the street's name where the street starts.</summary>
        private void AddStreetSign(MeshBatch batch, WorldMap map, StreetDef street)
        {
            var r = street.Rect;
            bool alongX = r.W >= r.H;
            // A fifth of the way along, on the low side's verge, turned across the street so walkers read it.
            float along = (alongX ? r.X + r.W * 0.2f : r.Y + r.H * 0.2f) * Tile + 0.5f, side = (alongX ? r.Y : r.X) * Tile - 1.25f;
            float wx = alongX ? along : side, wz = alongX ? side : along;
            RoadGeometry.ComputeStreetSignHeights(map, wx, wz, (ox, oz) => IslandView.Height(map, ox, oz), out float groundY, out float postBottomY);
            var at = new Vector3(wx, groundY, wz);
            var basis = new Basis(Vector3.Up, alongX ? Mathf.Pi * 0.5f : 0f);
            float postTopLocal = 2.5f;
            float postBotLocal = postBottomY - groundY;
            float postHeight = Mathf.Max(2.5f, postTopLocal - postBotLocal);
            batch.Frame = new Transform3D(basis, at);
            batch.Add(
                MeshKit.RoundedBox(new Vector3(0.12f, 1f, 0.12f), 0.03f),
                Shaders.TrimWood(vertical: true, tile: 1.8f),
                new Transform3D(Basis.FromScale(new Vector3(1f, postHeight, 1f)), new Vector3(0f, (postTopLocal + postBotLocal) * 0.5f, 0f)));
            batch.Box(new Vector3(0f, 2.2f, 0f), new Vector3(1.9f, 0.42f, 0.07f), MeshKit.Mat(new Color("2f4858"), MeshKit.Satin), 0.04f);
            batch.Frame = Transform3D.Identity;
            for (int face = -1; face <= 1; face += 2)
            {
                AddChild(new Label3D
                {
                    Name = $"StreetSign{street.Id}{(face < 0 ? "a" : "b")}",
                    Text = street.Name,
                    FontSize = 64,
                    PixelSize = 0.004f,
                    OutlineSize = 0,
                    Modulate = new Color("f6f0e4"),
                    DoubleSided = false,
                    Transform = new Transform3D(basis * new Basis(Vector3.Up, face < 0 ? Mathf.Pi : 0f), at + new Vector3(0f, 2.2f, 0f) + basis * new Vector3(0f, 0f, face * 0.045f)),
                });
            }
        }

        /// <summary>From how far a label is read (nit 15) and which one stays where two would cover each other.</summary>
        private static void Fade(Label3D label, float start, float end, int rank)
        {
            if (label is not SizedLabel3D sized) return;
            sized.FadeStart = start;
            sized.FadeEnd = end;
            sized.Rank = rank;
        }

        private Label3D AddLabel(string text, Vector3 position, int fontSize, Color colour, bool flat = false)
        {
            var label = MakeLabel(text, position, fontSize, colour, flat);
            AddChild(label);
            return label;
        }

        private static Label3D MakeLabel(string text, Vector3 position, int fontSize, Color colour, bool flat)
        {
            // A flat label lies on the ground, readable from above; the others face the camera and
            // are capped on screen so that walking up to one does not fill the view with it.
            var label = flat ? new Label3D() : new SizedLabel3D();
            label.Text = text;
            label.Position = position;
            label.FontSize = fontSize;
            label.PixelSize = 0.01f;
            label.OutlineSize = fontSize / 6;
            label.Modulate = colour;
            label.Billboard = flat ? BaseMaterial3D.BillboardModeEnum.Disabled : BaseMaterial3D.BillboardModeEnum.Enabled;
            if (flat) label.RotationDegrees = new Vector3(-90f, 0f, 0f);
            return label;
        }
    }
}
