using Godot;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// The houses of the concept video: tall clapboard cottages in strong colours with white trim, a
    /// steep shingle gable facing the street, a porch with posts and a pair of lit lanterns at the
    /// door. Everything goes into a <see cref="MeshBatch"/>, so ten houses cost what one does.
    /// </summary>
    public static class HouseBuilder
    {
        private const float Tile = SimConstants.TileSize;
        public const float Foundation = BuildingSeating.HouseFoundation;
        public const float WallHeight = BuildingSeating.HouseWallHeight;

        private static readonly Color[] Roofs = { new Color("2d2a3c"), new Color("3a2a30"), new Color("27333d"), new Color("402c2a") };
        private static readonly Color[] Doors = { new Color("5a2e22"), new Color("2f4858"), new Color("6b3a2a"), new Color("3d5a3a") };
        public static readonly Color LanternLight = new Color(1.0f, 0.78f, 0.42f);

        /// <summary>
        /// The frame a building is built in: origin at its deterministic terrain pad elevation over the middle
        /// of its footprint, +Z out of the front door.
        /// </summary>
        public static Transform3D Frame(WorldMap map, DestinationDef dest, out float width, out float depth)
        {
            var pad = BuildingSeating.ComputeDestinationPad(map, dest, out width, out depth);
            Scenery.Front(dest, out int fx, out int fz);
            var b = dest.Building;
            return new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(fx, fz)), new Vector3(b.CenterX, pad.PadY, b.CenterZ));
        }

        /// <summary>
        /// Adds a vertical masonry/concrete plinth box in the current <see cref="MeshBatch.Frame"/> using
        /// a shared unit box mesh scaled per instance so all foundation skirts batch cleanly (ADR-0019).
        /// </summary>
        internal static void AddPlinth(
            MeshBatch batch, float cx, float cz, float width, float depth,
            float topLocalY, float bottomLocalY, Material material)
        {
            float height = topLocalY - bottomLocalY;
            if (height <= 0.005f || width <= 0.005f || depth <= 0.005f) return;
            batch.Add(
                MeshKit.Box(Vector3.One),
                material,
                new Transform3D(
                    Basis.FromScale(new Vector3(width, height, depth)),
                    new Vector3(cx, 0.5f * (topLocalY + bottomLocalY), cz)));
        }

        /// <summary>Height of the ridge above the pad origin for a house this wide.</summary>
        public static float RidgeHeight(float width) => BuildingSeating.HouseRidgeHeight(width);

        private static float Rise(float width) => width * 0.5f * 1.05f;

        /// <returns>Where the porch light sits, in world space.</returns>
        public static Vector3 Build(MeshBatch batch, WorldMap map, DestinationDef dest)
        {
            var pad = BuildingSeating.ComputeHousePad(map, dest, out float w, out float d);
            Scenery.Front(dest, out int fx, out int fz);
            var frame = new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(fx, fz)), new Vector3(dest.Building.CenterX, pad.PadY, dest.Building.CenterZ));
            batch.Frame = frame;
            int variant = dest.Variant;
            var colour = Palette.HouseColour(variant);
            var siding = Shaders.Clapboard(colour);
            var trimH = Shaders.TrimWood(vertical: false);
            var trimV = Shaders.TrimWood(vertical: true);
            var roofColour = Roofs[Mod(variant, Roofs.Length)];
            var roof = Shaders.Shingles(roofColour);
            var roofRidge = Shaders.Shingles(roofColour.Darkened(0.25f));
            var foundationMat = Shaders.StoneMasonry(new Color("b8b2be"), wet: false, desaturate: 0.45f, tile: 1.6f);
            float hw = w * 0.5f, hd = d * 0.5f, top = Foundation + WallHeight, rise = Rise(w);
            float plinthBotLocal = pad.PlinthBottomY - pad.PadY;

            batch.Box(new Vector3(0f, Foundation * 0.5f, 0f), new Vector3(w + 0.16f, Foundation, d + 0.16f), foundationMat, 0.05f);
            AddPlinth(batch, 0f, 0f, w + 0.14f, d + 0.14f, 0.06f, plinthBotLocal, foundationMat);
            batch.Add(MeshKit.Box(new Vector3(w, WallHeight, d)), siding, new Vector3(0f, Foundation + WallHeight * 0.5f, 0f));
            batch.Add(MeshKit.Gable(w, rise, d), siding, new Vector3(0f, top, 0f));
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    batch.Box(new Vector3(sx * hw, Foundation + WallHeight * 0.5f, sz * hd), new Vector3(0.2f, WallHeight, 0.2f), trimV, 0.03f);
            // The timber band under the gable, front and back.
            for (int sz = -1; sz <= 1; sz += 2)
                batch.Box(new Vector3(0f, top, sz * (hd + 0.02f)), new Vector3(w + 0.22f, 0.24f, 0.12f), trimH, 0.03f);

            // Roof: two shingled slabs meeting at the ridge, timber bargeboards under their street ends.
            const float overhang = 0.45f, overhangZ = 0.4f, thick = 0.16f;
            float alpha = Mathf.Atan2(rise, hw);
            float run = hw + overhang, length = run / Mathf.Cos(alpha) + 0.06f;
            for (int side = -1; side <= 1; side += 2)
            {
                var basis = new Basis(Vector3.Back, -side * alpha);
                var normal = new Vector3(side * Mathf.Sin(alpha), Mathf.Cos(alpha), 0f);
                var mid = new Vector3(side * run * 0.5f, top + rise - run * 0.5f * Mathf.Tan(alpha), 0f);
                batch.Add(MeshKit.RoundedBox(new Vector3(length, thick, d + overhangZ * 2f), 0.05f), roof, new Transform3D(basis, mid + normal * thick * 0.5f));
                for (int sz = -1; sz <= 1; sz += 2)
                    batch.Add(MeshKit.RoundedBox(new Vector3(length, 0.22f, 0.1f), 0.03f), trimH, new Transform3D(basis, mid - normal * 0.05f + new Vector3(0f, 0f, sz * (hd + overhangZ - 0.03f))));
            }
            batch.Box(new Vector3(0f, top + rise + thick / Mathf.Cos(alpha) - 0.02f, 0f), new Vector3(0.34f, 0.16f, d + overhangZ * 2f + 0.06f), roofRidge, 0.07f);
            if (Mod(variant, 3) != 1)
            {
                // A masonry chimney through the back of the roof.
                float cx = (Mod(variant, 2) == 0 ? -1f : 1f) * hw * 0.5f;
                float cy = top + rise * 0.5f;
                batch.Box(new Vector3(cx, cy + 0.5f, -hd * 0.45f), new Vector3(0.62f, 2.0f, 0.62f), Shaders.StoneMasonry(new Color("b47462"), wet: false, desaturate: 0.55f, tile: 1.4f), 0.04f);
                batch.Box(new Vector3(cx, cy + 1.55f, -hd * 0.45f), new Vector3(0.78f, 0.16f, 0.78f), Shaders.StoneMasonry(new Color("8f8896"), wet: false, desaturate: 0.60f, tile: 1.6f), 0.04f);
            }

            // Windows: one in the gable, one each side of the door, one on each side wall.
            bool lit = Mod(variant, 2) == 0;
            Window(batch, frame, new Vector3(0f, top + rise * 0.36f, hd), 0f, 0.95f, 1.15f, !lit);
            float doorX = BuildingSeating.HouseDoorLocalX(variant, w);
            if (doorX <= 0f) Window(batch, frame, new Vector3(hw * 0.55f, Foundation + 1.75f, hd), 0f, 1.0f, 1.25f, lit);
            if (doorX >= 0f) Window(batch, frame, new Vector3(-hw * 0.55f, Foundation + 1.75f, hd), 0f, 1.0f, 1.25f, lit);
            Window(batch, frame, new Vector3(hw, Foundation + 1.75f, 0f), 90f, 1.0f, 1.25f, !lit);
            Window(batch, frame, new Vector3(-hw, Foundation + 1.75f, 0f), -90f, 1.0f, 1.25f, lit);
            Window(batch, frame, new Vector3(0f, Foundation + 1.75f, -hd), 180f, 1.0f, 1.25f, false);
            batch.Frame = frame;

            // Door, with a lantern either side: the lights the street is known by at dusk.
            float doorBase = Foundation;
            batch.Box(new Vector3(doorX, doorBase + 1.12f, hd + 0.02f), new Vector3(1.24f, 2.3f, 0.12f), trimV, 0.03f);
            batch.Box(new Vector3(doorX, doorBase + 1.04f, hd + 0.06f), new Vector3(0.98f, 2.08f, 0.1f), Shaders.PaintedWood(Doors[Mod(variant, Doors.Length)], vertical: true), 0.03f);
            batch.Box(new Vector3(doorX, doorBase + 1.55f, hd + 0.1f), new Vector3(0.5f, 0.6f, 0.05f), MeshKit.Glow(new Color("ffd98a"), 1.4f), 0.02f);
            batch.Add(MeshKit.Sphere(0.05f, 12), MeshKit.Mat(new Color("d9b45a"), MeshKit.Brass), new Vector3(doorX + 0.36f, doorBase + 1.0f, hd + 0.14f));
            var iron = MeshKit.Mat(new Color("26222b"), MeshKit.Iron);
            var lantern = MeshKit.Glow(LanternLight, 3.2f);
            for (int side = -1; side <= 1; side += 2)
            {
                var at = new Vector3(doorX + side * 0.92f, doorBase + 2.0f, hd + 0.2f);
                batch.Box(at + new Vector3(0f, 0.02f, -0.1f), new Vector3(0.06f, 0.06f, 0.2f), iron, 0.02f);
                batch.Box(at, new Vector3(0.17f, 0.26f, 0.17f), lantern, 0.04f);
                batch.Add(MeshKit.Cone(0.16f, 0.14f, 4), iron, at + new Vector3(0f, 0.2f, 0f), new Vector3(0f, 45f, 0f));
                batch.Box(at + new Vector3(0f, -0.15f, 0f), new Vector3(0.2f, 0.04f, 0.2f), iron, 0.015f);
            }

            // Porch: a weathered timber deck on a grounded stone plinth, with terrain-seated steps, timber posts, railings and a lean-to shingled roof.
            const float porchDepth = BuildingSeating.HousePorchDepth, deckTop = BuildingSeating.HousePorchDeckTop, postTop = 2.62f;
            float pw = w * BuildingSeating.HousePorchWidthFactor;
            var deckWood = Shaders.DockWood(alongZ: false, tile: 2.0f);
            batch.Box(new Vector3(0f, deckTop * 0.5f, hd + porchDepth * 0.5f), new Vector3(pw, deckTop, porchDepth), deckWood, 0.03f);
            AddPlinth(batch, 0f, hd + porchDepth * 0.5f, pw - 0.08f, porchDepth - 0.06f, 0.04f, plinthBotLocal, foundationMat);

            var steps = BuildingSeating.PlanHousePorchSteps(map, dest, pad, w, d);
            const float stepTreadThick = 0.08f;
            var stepTreadMesh = MeshKit.RoundedBox(new Vector3(BuildingSeating.HouseStepWidth, stepTreadThick, 1f), 0.025f);
            for (int i = 0; i < steps.Length; i++)
            {
                var st = steps[i];
                float topLocal = st.TopY - pad.PadY;
                float botLocal = st.PlinthBottomY - pad.PadY;
                batch.Add(stepTreadMesh, deckWood,
                    new Transform3D(Basis.FromScale(new Vector3(1f, 1f, st.Depth)), new Vector3(doorX, topLocal - stepTreadThick * 0.5f, st.LocalZ)));
                AddPlinth(batch, doorX, st.LocalZ - 0.02f, BuildingSeating.HouseStepWidth - 0.04f, st.Depth,
                    topLocal - stepTreadThick + 0.02f, botLocal, foundationMat);
            }
            for (int side = -1; side <= 1; side += 2)
            {
                float px = side * (pw * 0.5f - 0.1f), pz = hd + porchDepth - 0.1f;
                batch.Box(new Vector3(px, (deckTop + postTop) * 0.5f, pz), new Vector3(0.15f, postTop - deckTop, 0.15f), trimV, 0.03f);
                // A rail from the corner post to the wall, and along the front up to the steps.
                batch.Box(new Vector3(px, deckTop + 0.85f, hd + porchDepth * 0.5f - 0.05f), new Vector3(0.07f, 0.07f, porchDepth - 0.2f), trimH, 0.02f);
                float railEnd = doorX + side * 0.8f, railLength = Mathf.Abs(px - railEnd);
                if (railLength > 0.4f)
                {
                    float railX = (px + railEnd) * 0.5f;
                    batch.Box(new Vector3(railX, deckTop + 0.85f, pz), new Vector3(railLength, 0.07f, 0.07f), trimH, 0.02f);
                    batch.Box(new Vector3(railEnd, deckTop + 0.45f, pz), new Vector3(0.1f, 0.9f, 0.1f), trimV, 0.03f);
                    for (float x = 0.22f; x < railLength - 0.1f; x += 0.22f)
                        batch.Box(new Vector3(px - side * x, deckTop + 0.43f, pz), new Vector3(0.04f, 0.8f, 0.04f), trimV, 0.015f);
                }
            }
            batch.Box(new Vector3(0f, postTop + 0.09f, hd + porchDepth - 0.1f), new Vector3(pw + 0.1f, 0.18f, 0.17f), trimH, 0.03f);
            const float tilt = 0.24f;
            var porchBasis = new Basis(Vector3.Up, -Mathf.Pi * 0.5f) * new Basis(Vector3.Back, -tilt);
            float slab = porchDepth + 0.45f;
            batch.Add(MeshKit.RoundedBox(new Vector3(slab / Mathf.Cos(tilt), 0.12f, pw + 0.4f), 0.04f), roof,
                new Transform3D(porchBasis, new Vector3(0f, postTop + 0.24f + slab * 0.5f * Mathf.Tan(tilt), hd + slab * 0.5f)));

            batch.Frame = Transform3D.Identity;
            return frame * new Vector3(doorX, 2.2f, hd + porchDepth * 0.6f);
        }

        /// <summary>A timber-framed window on a wall. <paramref name="at"/> is on the wall's surface; <paramref name="yawDegrees"/> turns it to face out.</summary>
        public static void Window(MeshBatch batch, Transform3D frame, Vector3 at, float yawDegrees, float width, float height, bool lit, Color? trimColour = null)
        {
            batch.Frame = frame * new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(yawDegrees)), at);
            Material trimH = trimColour.HasValue ? Shaders.PaintedWood(trimColour.Value, vertical: false) : Shaders.TrimWood(vertical: false);
            Material trimV = trimColour.HasValue ? Shaders.PaintedWood(trimColour.Value, vertical: true) : Shaders.TrimWood(vertical: true);
            var glass = lit ? MeshKit.Glow(new Color("ffd58a"), 1.5f) : MeshKit.Mat(new Color("162636"), MeshKit.Glass);
            batch.Box(new Vector3(0f, 0f, 0.02f), new Vector3(width + 0.24f, height + 0.24f, 0.12f), trimH, 0.03f);
            batch.Box(new Vector3(0f, 0f, 0.05f), new Vector3(width, height, 0.1f), glass, 0.02f);
            batch.Box(new Vector3(0f, 0f, 0.09f), new Vector3(0.05f, height, 0.05f), trimV, 0.015f);
            batch.Box(new Vector3(0f, 0f, 0.09f), new Vector3(width, 0.05f, 0.05f), trimH, 0.015f);
            batch.Box(new Vector3(0f, -height * 0.5f - 0.14f, 0.1f), new Vector3(width + 0.36f, 0.08f, 0.22f), trimH, 0.03f);
        }

        private static int Mod(int v, int n) => ((v % n) + n) % n;
    }
}
