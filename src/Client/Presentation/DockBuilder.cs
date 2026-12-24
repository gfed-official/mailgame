using Godot;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// A Business Dock (doc 02 §3.5; design choice 114) the way the concept video's harbour reads
    /// next to its cottages: a ribbed steel warehouse on a concrete yard, a wide amber roll-up door
    /// facing the quay, a lamp over it, pallets of crates beside it, the unloading zone painted in
    /// yellow at the quay's edge with iron bollards either side and a jib crane over the water.
    /// </summary>
    public static class DockBuilder
    {
        private const float Tile = SimConstants.TileSize;
        private const float WallHeight = 4.2f, Foundation = BuildingSeating.DockFoundation;
        private static readonly Color Steel = new Color("5d7383");
        private static readonly Color Rib = new Color("4b5f6e");
        private static readonly Color Amber = new Color("d89a2b");
        private static readonly Color Yellow = new Color("e8c13a");
        private static readonly Color Iron = new Color("2c2f33");
        public static readonly Color LampLight = new Color(1.0f, 0.82f, 0.5f);

        /// <returns>Where the lamp over the door sits, in world space.</returns>
        public static Vector3 Build(MeshBatch batch, WorldMap map, DestinationDef dest)
        {
            var dockPad = BuildingSeating.ComputeDockPad(map, dest, out float w, out float d);
            var dockDeck = Shaders.DockWood(alongZ: false, tile: 2.4f);
            var foundation = Shaders.StoneMasonry(new Color("c2beb6"), wet: false, desaturate: 0.50f, tile: 1.8f);
            var steel = MeshKit.Mat(Steel, MeshKit.PaintedMetal);
            var rib = MeshKit.Mat(Rib, MeshKit.PaintedMetal);
            var amber = MeshKit.Mat(Amber, MeshKit.PaintedMetal);
            var yellow = MeshKit.Mat(Yellow, MeshKit.Satin);
            var iron = MeshKit.Mat(Iron, MeshKit.Iron);
            var palletWood = Shaders.DockWood(tile: 1.8f);
            var crateLight = Shaders.TrimWood(new Color("ebd7be"), tile: 1.6f);
            var crateDark = Shaders.TrimWood(new Color("d2bea6"), tile: 1.6f);

            // The yard: weathered timber dock decking over the whole lot on a grounded stone pier skirt.
            var lot = dest.Lot;
            batch.Frame = Transform3D.Identity;
            batch.Box(new Vector3(lot.CenterX, dockPad.YardY + 0.03f, lot.CenterZ), new Vector3(lot.W * Tile - 0.1f, 0.06f, lot.H * Tile - 0.1f), dockDeck, 0.02f);
            HouseBuilder.AddPlinth(batch, lot.CenterX, lot.CenterZ, lot.W * Tile - 0.14f, lot.H * Tile - 0.14f,
                dockPad.YardY + 0.02f, dockPad.PlinthBottomY, foundation);

            Scenery.Front(dest, out int fx, out int fz);
            var frame = new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(fx, fz)), new Vector3(dest.Building.CenterX, dockPad.PadY, dest.Building.CenterZ));
            batch.Frame = frame;
            float hw = w * 0.5f, hd = d * 0.5f, top = Foundation + WallHeight;
            float plinthBotLocal = dockPad.PlinthBottomY - dockPad.PadY;
            batch.Box(new Vector3(0f, Foundation * 0.5f, 0f), new Vector3(w + 0.2f, Foundation, d + 0.2f), foundation, 0.04f);
            HouseBuilder.AddPlinth(batch, 0f, 0f, w + 0.18f, d + 0.18f, 0.06f, plinthBotLocal, foundation);
            batch.Box(new Vector3(0f, Foundation + WallHeight * 0.5f, 0f), new Vector3(w, WallHeight, d), steel, 0.03f);
            // Ribs down every wall.
            for (float x = -hw + 0.3f; x <= hw - 0.3f; x += 0.6f)
                for (int sz = -1; sz <= 1; sz += 2)
                    batch.Box(new Vector3(x, Foundation + WallHeight * 0.5f, sz * (hd + 0.03f)), new Vector3(0.08f, WallHeight, 0.06f), rib, 0.01f);
            for (float z = -hd + 0.3f; z <= hd - 0.3f; z += 0.6f)
                for (int sx = -1; sx <= 1; sx += 2)
                    batch.Box(new Vector3(sx * (hw + 0.03f), Foundation + WallHeight * 0.5f, z), new Vector3(0.06f, WallHeight, 0.08f), rib, 0.01f);
            // A shallow roof: steel gable ends, two slabs meeting at a dark ridge cap.
            const float rise = 0.9f, overhang = 0.35f, thick = 0.12f;
            batch.Add(MeshKit.Gable(w, rise, d), steel, new Vector3(0f, top, 0f));
            var roof = MeshKit.Mat(new Color("3b4148"), MeshKit.PaintedMetal);
            float alpha = Mathf.Atan2(rise, hw), run = hw + overhang, length = run / Mathf.Cos(alpha) + 0.06f;
            for (int side = -1; side <= 1; side += 2)
            {
                var basis = new Basis(Vector3.Back, -side * alpha);
                var normal = new Vector3(side * Mathf.Sin(alpha), Mathf.Cos(alpha), 0f);
                var mid = new Vector3(side * run * 0.5f, top + rise - run * 0.5f * Mathf.Tan(alpha), 0f);
                batch.Add(MeshKit.RoundedBox(new Vector3(length, thick, d + 0.5f), 0.03f), roof, new Transform3D(basis, mid + normal * thick * 0.5f));
            }
            batch.Box(new Vector3(0f, top + rise + 0.1f, 0f), new Vector3(0.3f, 0.12f, d + 0.56f), iron, 0.03f);
            // The roll-up door facing the quay, with its frame and a band of the post's red over it.
            float doorW = Mathf.Min(w - 1.2f, 3.6f);
            batch.Box(new Vector3(0f, Foundation + 1.6f, hd + 0.05f), new Vector3(doorW, 3.2f, 0.06f), amber, 0.01f);
            for (float y = Foundation + 0.2f; y < Foundation + 3.2f; y += 0.3f)
                batch.Box(new Vector3(0f, y, hd + 0.09f), new Vector3(doorW - 0.06f, 0.03f, 0.02f), MeshKit.Mat(Amber.Darkened(0.25f), MeshKit.PaintedMetal), 0.005f);
            for (int sx = -1; sx <= 1; sx += 2)
                batch.Box(new Vector3(sx * (doorW * 0.5f + 0.1f), Foundation + 1.7f, hd + 0.08f), new Vector3(0.2f, 3.4f, 0.12f), iron, 0.02f);
            batch.Box(new Vector3(0f, Foundation + 3.55f, hd + 0.08f), new Vector3(w * 0.8f, 0.4f, 0.08f), MeshKit.Mat(new Color("c8322c"), MeshKit.PaintedMetal), 0.02f);
            var lamp = new Vector3(0f, Foundation + 3.95f, hd + 0.35f);
            batch.Box(lamp, new Vector3(0.5f, 0.12f, 0.3f), iron, 0.03f);
            batch.Box(lamp + new Vector3(0f, -0.1f, 0f), new Vector3(0.36f, 0.06f, 0.2f), MeshKit.Glow(LampLight, 3f), 0.02f);

            // Pallets of crates beside the warehouse, on the yard.
            for (int i = 0; i < 3; i++)
            {
                var at = new Vector3(-hw + 0.7f + i * 0.05f, 0f, hd + 1.2f + i * 1.15f);
                if (Mathf.Abs(at.X) > hw + 0.5f) continue;
                batch.Box(at + new Vector3(0f, 0.08f, 0f), new Vector3(1.1f, 0.14f, 1.0f), palletWood, 0.01f);
                batch.Box(at + new Vector3(0f, 0.5f, 0f), new Vector3(0.95f, 0.7f, 0.85f), crateLight, 0.03f);
                if (i != 1) batch.Box(at + new Vector3(0.05f, 1.15f, 0f), new Vector3(0.8f, 0.6f, 0.7f), crateDark, 0.03f);
            }

            // The unloading zone, in world space: a yellow frame round its middle at the quay's edge, hatched.
            batch.Frame = Transform3D.Identity;
            var zone = new Vector3(dest.MailboxX, dockPad.ZoneY, dest.MailboxZ);
            const float zw = 3.6f, zd = 1.6f;
            for (int s = -1; s <= 1; s += 2)
            {
                batch.Box(zone + new Vector3(0f, 0.075f, s * zd * 0.5f), new Vector3(zw, 0.03f, 0.12f), yellow, 0.005f);
                batch.Box(zone + new Vector3(s * zw * 0.5f, 0.075f, 0f), new Vector3(0.12f, 0.03f, zd), yellow, 0.005f);
            }
            for (int i = -3; i <= 3; i++)
                batch.Box(zone + new Vector3(i * 0.5f, 0.07f, 0f), new Vector3(0.1f, 0.02f, zd - 0.1f), yellow, 0.005f, new Vector3(0f, 35f, 0f));
            // Bollards either side, a jib crane leaning out over the water — each grounded on deck, shore, or water pier.
            for (int s = -1; s <= 1; s += 2)
            {
                float bx = dest.MailboxX + s * (zw * 0.5f + 0.5f), bz = dest.MailboxZ + 0.4f;
                float by = BuildingSeating.ComputeDockFixtureBaseY(map, dockPad, dest, bx, bz, out float bBot);
                var b = new Vector3(bx, by, bz);
                HouseBuilder.AddPlinth(batch, bx, bz, 0.52f, 0.52f, by + 0.04f, bBot, foundation);
                batch.Add(MeshKit.Cylinder(0.16f, 0.2f, 0.6f, 12), iron, b + new Vector3(0f, 0.3f, 0f));
                batch.Add(MeshKit.Cylinder(0.24f, 0.24f, 0.08f, 12), iron, b + new Vector3(0f, 0.62f, 0f));
            }
            float mx = dest.MailboxX + zw * 0.5f + 1.3f, mz = dest.MailboxZ - 0.2f;
            float my = BuildingSeating.ComputeDockFixtureBaseY(map, dockPad, dest, mx, mz, out float mBot);
            var mast = new Vector3(mx, my, mz);
            HouseBuilder.AddPlinth(batch, mx, mz, 0.68f, 0.68f, my + 0.06f, mBot, foundation);
            batch.Box(mast + new Vector3(0f, 2.2f, 0f), new Vector3(0.28f, 4.4f, 0.28f), yellow, 0.03f);
            // The jib out over the water (+Z from the quay), its hook hanging above where a boat lies.
            batch.Box(mast + new Vector3(0f, 4.3f, 1.4f), new Vector3(0.18f, 0.18f, 3.2f), yellow, 0.02f);
            batch.Box(mast + new Vector3(0f, 3.5f, 2.8f), new Vector3(0.03f, 1.6f, 0.03f), iron, 0.005f);
            batch.Box(mast + new Vector3(0f, 2.65f, 2.8f), new Vector3(0.22f, 0.18f, 0.12f), iron, 0.02f);
            batch.Frame = Transform3D.Identity;
            return frame * lamp;
        }
    }
}
