using Godot;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// The two weapons of the concept video, built once for the hands of the first-person view and
    /// once (smaller in the picture) for the other carriers. Each has its origin at the grip.
    /// </summary>
    public static class WeaponModels
    {
        private static readonly Color Stone = new Color("9a9aa6");
        private static readonly Color Band = new Color("c23a2e");
        private static readonly Color Wood = new Color("8a5a34");
        private static readonly Color Cream = new Color("f1e6cf");
        private static readonly Color Ring = new Color("ff8a2a");

        /// <summary>The stamp hammer: a block of grey stone with two red bands on a wooden handle that points up (+Y).</summary>
        public static Node3D Hammer()
        {
            if (AssetLibrary.Default.TryInstantiate("weapon.hammer") is Node3D imported)
            {
                imported.Name = "Hammer";
                return imported;
            }
            var root = new Node3D { Name = "Hammer" };
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.026f, 0.03f, 0.72f, 12), MeshKit.Mat(Wood, MeshKit.SatinSoft), new Vector3(0f, 0.3f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.Sphere(0.04f, 12), MeshKit.Mat(Wood.Darkened(0.3f), MeshKit.SatinSoft), new Vector3(0f, -0.06f, 0f)));
            // The head lies along Z: it strikes with the face that points away from the carrier.
            var stone = MeshKit.Mat(Stone, MeshKit.MatteRough);
            var band = MeshKit.Mat(Band, MeshKit.Satin);
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.2f, 0.2f, 0.36f), 0.04f), stone, new Vector3(0f, 0.68f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.215f, 0.215f, 0.05f), 0.02f), band, new Vector3(0f, 0.68f, -0.1f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.215f, 0.215f, 0.05f), 0.02f), band, new Vector3(0f, 0.68f, 0.1f)));
            return root;
        }

        private static readonly Color Iron = new Color("6f737c");
        private static readonly Color Edge = new Color("c9ccd2");

        /// <summary>
        /// A harvesting tool by its item id, built like the hammer (grip at the origin, the handle
        /// up +Y, the working end striking towards −Z); null for an item that has no model.
        /// </summary>
        public static Node3D? Tool(string itemId) => itemId switch
        {
            "axe" => Axe(),
            "pickaxe" => Pickaxe(),
            "shovel" => Shovel(),
            "repair_hammer" => RepairHammer(),
            "slingshot" => Slingshot(),
            "letter_opener" => LetterOpener(),
            "stamp_shooter" => StampShooter(),
            "bulk_mailer" => BulkMailer(),
            "boomerang_parcel" => BoomerangParcel(),
            _ => null,
        };

        /// <summary>Letter Opener (ML-52): slim silver blade with a red handle and brass guard.</summary>
        public static Node3D LetterOpener()
        {
            if (AssetLibrary.Default.TryInstantiate("weapon.letter_opener") is Node3D imported)
            {
                imported.Name = "Letter Opener";
                return imported;
            }
            var root = new Node3D { Name = "Letter Opener" };
            var red = MeshKit.Mat(Band, MeshKit.Satin);
            var pommel = MeshKit.Mat(Band.Darkened(0.28f), MeshKit.Satin);
            var brass = MeshKit.Mat(new Color("d9a441"), MeshKit.Brass);
            var silver = MeshKit.Mat(new Color("dce3ec"), MeshKit.Silver);
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.022f, 0.026f, 0.24f, 12), red, new Vector3(0f, 0.09f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.Sphere(0.028f, 10), pommel, new Vector3(0f, -0.04f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.09f, 0.026f, 0.036f), 0.008f), brass, new Vector3(0f, 0.22f, 0f)));
            // Slim double-edged silver blade tapering to a sharp point.
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.036f, 0.34f, 0.012f), 0.004f), silver, new Vector3(0f, 0.40f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.Cone(0.019f, 0.13f, 6), silver, new Vector3(0f, 0.63f, 0f)));
            return root;
        }

        /// <summary>Stamp Shooter (ML-52): small blocky pistol with a perforated stamp-coloured magazine.</summary>
        public static Node3D StampShooter()
        {
            if (AssetLibrary.Default.TryInstantiate("weapon.stamp_shooter") is Node3D imported)
            {
                imported.Name = "Stamp Shooter";
                return imported;
            }
            var root = new Node3D { Name = "Stamp Shooter" };
            var dark = MeshKit.Mat(new Color("2c303a"), MeshKit.Iron);
            var steel = MeshKit.Mat(Iron.Lightened(0.18f), MeshKit.Steel);
            var stampRed = MeshKit.Mat(new Color("d63b3b"), MeshKit.Satin);
            var stampCream = MeshKit.Mat(Cream, MeshKit.Matte);
            var sight = MeshKit.Mat(Ring, MeshKit.PaintedMetal);
            // Compact pistol grip angled back; blocky receiver and short barrel along +Y (tilts forward in hand).
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.048f, 0.18f, 0.068f), 0.012f), dark, new Vector3(0f, 0.06f, -0.04f), new Vector3(-24f, 0f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.072f, 0.26f, 0.105f), 0.014f), steel, new Vector3(0f, 0.26f, 0.01f)));
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.024f, 0.028f, 0.14f, 12), dark, new Vector3(0f, 0.45f, 0.025f)));
            root.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.018f, 0.032f, 0.03f)), sight, new Vector3(0f, 0.47f, 0.072f)));
            // Perforated postage-stamp magazine on the inward (-X) side so it reads clearly in first person.
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.058f, 0.14f, 0.095f), 0.008f), stampCream, new Vector3(-0.048f, 0.25f, 0.015f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.064f, 0.105f, 0.068f), 0.006f), stampRed, new Vector3(-0.048f, 0.25f, 0.015f)));
            // Stamp perforations along the top and bottom borders of the magazine.
            for (int k = -2; k <= 2; k++)
                root.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.068f, 0.012f, 0.012f)), dark, new Vector3(-0.048f, 0.25f + k * 0.028f, 0.062f)));
            return root;
        }

        /// <summary>Bulk Mailer (ML-52): wide blue mail-slot blunderbuss with flared mouth and brass bands.</summary>
        public static Node3D BulkMailer()
        {
            if (AssetLibrary.Default.TryInstantiate("weapon.bulk_mailer") is Node3D imported)
            {
                imported.Name = "Bulk Mailer";
                return imported;
            }
            var root = new Node3D { Name = "Bulk Mailer" };
            var wood = MeshKit.Mat(Wood, MeshKit.SatinSoft);
            var postalBlue = MeshKit.Mat(new Color("2457a6"), MeshKit.PaintedMetal);
            var blueRim = MeshKit.Mat(new Color("3a78d4"), MeshKit.PaintedMetal);
            var brass = MeshKit.Mat(new Color("d9a441"), MeshKit.Brass);
            var dark = MeshKit.Mat(new Color("1e222a"), MeshKit.Iron);
            // Wooden grip/stock, chunky postal-blue receiver, and wide flat mail-slot blunderbuss bell.
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.056f, 0.24f, 0.078f), 0.014f), wood, new Vector3(0f, 0.08f, 0.03f), new Vector3(16f, 0f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.11f, 0.24f, 0.11f), 0.02f), postalBlue, new Vector3(0f, 0.28f, -0.01f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.125f, 0.035f, 0.125f), 0.01f), brass, new Vector3(0f, 0.39f, -0.01f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.18f, 0.14f, 0.105f), 0.018f), postalBlue, new Vector3(0f, 0.48f, -0.015f)));
            // Flared mail-slot muzzle with dark letter-slot bore.
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.24f, 0.06f, 0.11f), 0.014f), blueRim, new Vector3(0f, 0.57f, -0.015f)));
            root.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.18f, 0.02f, 0.05f)), dark, new Vector3(0f, 0.602f, -0.015f)));
            return root;
        }

        /// <summary>
        /// Boomerang Parcel (ML-52): bent kraft brown-paper parcel boomerang wrapped with a darker string band
        /// and a small red stamp. Set <paramref name="flat"/> to orient horizontally around its centre of mass
        /// for spinning flight VFX.
        /// </summary>
        public static Node3D BoomerangParcel(float scale = 1f, bool flat = false)
        {
            if (AssetLibrary.Default.TryInstantiate("weapon.boomerang_parcel") is Node3D imported)
            {
                var importedRoot = new Node3D { Name = "Boomerang Parcel" };
                var importedBody = new Node3D { Name = "Body" };
                imported.Scale = Vector3.One * scale;
                importedBody.AddChild(imported);
                if (flat)
                {
                    importedBody.Position = new Vector3(0f, 0f, -0.205f * scale);
                    importedBody.RotationDegrees = new Vector3(90f, 0f, 0f);
                }
                importedRoot.AddChild(importedBody);
                return importedRoot;
            }
            var root = new Node3D { Name = "Boomerang Parcel" };
            var body = new Node3D { Name = "Body" };
            var paper = MeshKit.Glow(new Color("d4a466"), 0.24f);
            var paperEdge = MeshKit.Glow(new Color("b68244"), 0.18f);
            var twine = MeshKit.Mat(new Color("3a2210"), MeshKit.Matte);
            var stampBorder = MeshKit.Glow(new Color("f4ead2"), 0.18f);
            var stamp = MeshKit.Glow(new Color("dc2828"), 0.26f);
            // Two angled parcel wings joined at a crisp 100° elbow (~0.67 m tip-to-tip span at scale 1.60).
            float s = scale;
            var wingA = new Node3D { Position = new Vector3(0f, 0.14f * s, 0f), RotationDegrees = new Vector3(0f, 0f, 50f) };
            wingA.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.105f * s, 0.29f * s, 0.068f * s), 0.014f * s), paper, new Vector3(0f, 0.13f * s, 0f)));
            wingA.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.116f * s, 0.036f * s, 0.077f * s), 0.005f * s), twine, new Vector3(0f, 0.14f * s, 0f)));
            wingA.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.028f * s, 0.296f * s, 0.077f * s), 0.005f * s), twine, new Vector3(0f, 0.13f * s, 0f)));
            wingA.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.064f * s, 0.074f * s, 0.074f * s)), stampBorder, new Vector3(0.022f * s, 0.222f * s, 0f)));
            wingA.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.050f * s, 0.058f * s, 0.078f * s)), stamp, new Vector3(0.022f * s, 0.222f * s, 0f)));
            body.AddChild(wingA);

            var wingB = new Node3D { Position = new Vector3(0f, 0.14f * s, 0f), RotationDegrees = new Vector3(0f, 0f, -50f) };
            wingB.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.105f * s, 0.29f * s, 0.068f * s), 0.014f * s), paper, new Vector3(0f, 0.13f * s, 0f)));
            wingB.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.116f * s, 0.036f * s, 0.077f * s), 0.005f * s), twine, new Vector3(0f, 0.14f * s, 0f)));
            wingB.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.028f * s, 0.296f * s, 0.077f * s), 0.005f * s), twine, new Vector3(0f, 0.13f * s, 0f)));
            body.AddChild(wingB);

            // Joint wrap and twine knot at the elbow.
            body.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.118f * s, 0.118f * s, 0.072f * s), 0.018f * s), paperEdge, new Vector3(0f, 0.14f * s, 0f)));
            body.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.040f * s, 0.040f * s, 0.080f * s), 0.006f * s), twine, new Vector3(0f, 0.14f * s, 0f)));

            if (flat)
            {
                // Lay flat in XZ centred on the boomerang's centre of mass so Y rotation spins cleanly.
                // Rotating +90° around X maps local (0, +y, 0) to (0, 0, +y), so shift back by -0.205s in Z.
                body.Position = new Vector3(0f, 0f, -0.205f * s);
                body.RotationDegrees = new Vector3(90f, 0f, 0f);
            }
            root.AddChild(body);
            return root;
        }

        /// <summary>
        /// The Slingshot (doc 05 §1.2): a forked branch with a leather-wrapped grip, the band strung
        /// between the tips of the fork and a pouch in the middle of it, held up with the fork ahead.
        /// </summary>
        public static Node3D Slingshot()
        {
            if (AssetLibrary.Default.TryInstantiate("weapon.slingshot") is Node3D imported)
            {
                imported.Name = "Slingshot";
                return imported;
            }
            var root = new Node3D { Name = "Slingshot" };
            var wood = MeshKit.Mat(Wood.Lightened(0.1f), MeshKit.SatinSoft);
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.022f, 0.026f, 0.26f, 10), wood, new Vector3(0f, 0.1f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.029f, 0.029f, 0.12f, 10), MeshKit.Mat(new Color("5a3a22"), MeshKit.Matte), new Vector3(0f, 0.04f, 0f)));
            for (int k = -1; k <= 1; k += 2)
                root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.016f, 0.02f, 0.2f, 8), wood, new Vector3(k * 0.05f, 0.31f, 0f), new Vector3(0f, 0f, -k * 24f)));
            // The band from tip to tip, drawn back a little towards the carrier, and the pouch at its middle.
            var band = MeshKit.Mat(Band.Darkened(0.1f), MeshKit.Satin);
            for (int k = -1; k <= 1; k += 2)
                root.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.012f, 0.012f, 0.12f)), band, new Vector3(k * 0.06f, 0.4f, 0.05f), new Vector3(0f, k * 35f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.05f, 0.03f, 0.03f), 0.01f), MeshKit.Mat(new Color("6b4a2e"), MeshKit.Matte), new Vector3(0f, 0.4f, 0.1f)));
            return root;
        }

        /// <summary>
        /// The Repair Hammer: a short handle wrapped in safety orange at the grip, a squared steel head
        /// with a striking face one way and a split claw the other, and a band of tape at its neck.
        /// </summary>
        public static Node3D RepairHammer()
        {
            if (AssetLibrary.Default.TryInstantiate("weapon.repair_hammer") is Node3D imported)
            {
                imported.Name = "Repair Hammer";
                return imported;
            }
            var root = new Node3D { Name = "Repair Hammer" };
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.022f, 0.026f, 0.56f, 12), MeshKit.Mat(Wood.Lightened(0.15f), MeshKit.SatinSoft), new Vector3(0f, 0.24f, 0f)));
            var grip = MeshKit.Mat(new Color("e8742a"), MeshKit.Satin);
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.031f, 0.031f, 0.2f, 12), grip, new Vector3(0f, 0.02f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.028f, 0.028f, 0.04f, 12), MeshKit.Mat(new Color("f2c230"), MeshKit.Satin), new Vector3(0f, 0.43f, 0f)));
            var steel = MeshKit.Mat(Iron.Lightened(0.2f), MeshKit.Steel);
            // The head across the top of the handle: the face towards −Z (the way it strikes), the claw behind.
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.06f, 0.07f, 0.12f), 0.012f), steel, new Vector3(0f, 0.54f, -0.03f)));
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.04f, 0.04f, 0.06f, 14), MeshKit.Mat(Edge, MeshKit.Silver), new Vector3(0f, 0.54f, -0.11f), new Vector3(90f, 0f, 0f)));
            for (int k = -1; k <= 1; k += 2)
                root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.02f, 0.035f, 0.13f), 0.008f), steel, new Vector3(k * 0.017f, 0.52f, 0.09f), new Vector3(-22f, 0f, 0f)));
            return root;
        }

        /// <summary>The Axe: a long ash handle and a wedge of a head with a bright edge.</summary>
        public static Node3D Axe()
        {
            if (AssetLibrary.Default.TryInstantiate("weapon.axe") is Node3D imported)
            {
                imported.Name = "Axe";
                return imported;
            }
            var root = new Node3D { Name = "Axe" };
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.024f, 0.028f, 0.78f, 12), MeshKit.Mat(Wood, MeshKit.SatinSoft), new Vector3(0f, 0.32f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.Sphere(0.036f, 12), MeshKit.Mat(Wood.Darkened(0.3f), MeshKit.SatinSoft), new Vector3(0f, -0.07f, 0f)));
            var iron = MeshKit.Mat(Iron, MeshKit.Iron);
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.05f, 0.13f, 0.2f), 0.015f), iron, new Vector3(0f, 0.66f, -0.06f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.035f, 0.2f, 0.05f), 0.012f), MeshKit.Mat(Edge, MeshKit.Silver), new Vector3(0f, 0.66f, -0.17f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.06f, 0.06f, 0.07f), 0.015f), iron, new Vector3(0f, 0.66f, 0.06f)));
            return root;
        }

        /// <summary>The Pickaxe: a curved iron head across the top of the handle, a point each way.</summary>
        public static Node3D Pickaxe()
        {
            if (AssetLibrary.Default.TryInstantiate("weapon.pickaxe") is Node3D imported)
            {
                imported.Name = "Pickaxe";
                return imported;
            }
            var root = new Node3D { Name = "Pickaxe" };
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.025f, 0.029f, 0.74f, 12), MeshKit.Mat(Wood, MeshKit.SatinSoft), new Vector3(0f, 0.3f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.Sphere(0.036f, 12), MeshKit.Mat(Wood.Darkened(0.3f), MeshKit.SatinSoft), new Vector3(0f, -0.07f, 0f)));
            var iron = MeshKit.Mat(Iron, MeshKit.Iron);
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.06f, 0.07f, 0.09f), 0.015f), iron, new Vector3(0f, 0.66f, 0f)));
            for (int side = -1; side <= 1; side += 2)
            {
                // Each half of the head bends down a little towards its point.
                root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.03f, 0.008f, 0.24f, 8), iron, new Vector3(0f, 0.63f, side * 0.15f), new Vector3(side * 72f, 0f, 0f)));
            }
            return root;
        }

        /// <summary>The Shovel: a long handle with a D-grip and a rounded steel blade.</summary>
        public static Node3D Shovel()
        {
            if (AssetLibrary.Default.TryInstantiate("weapon.shovel") is Node3D imported)
            {
                imported.Name = "Shovel";
                return imported;
            }
            var root = new Node3D { Name = "Shovel" };
            var wood = MeshKit.Mat(Wood, MeshKit.SatinSoft);
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.022f, 0.025f, 0.86f, 12), wood, new Vector3(0f, 0.35f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.1f, 0.03f, 0.03f), 0.01f), wood, new Vector3(0f, -0.1f, 0f)));
            var steel = MeshKit.Mat(Iron.Lightened(0.25f), MeshKit.Steel);
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.03f, 0.024f, 0.08f, 10), steel, new Vector3(0f, 0.8f, 0f)));
            // The blade faces −Z, the way it digs, with its tip rounded.
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.2f, 0.22f, 0.025f), 0.01f), steel, new Vector3(0f, 0.94f, -0.015f), new Vector3(-8f, 0f, 0f)));
            var tip = MeshKit.Instance(MeshKit.Sphere(0.1f, 12), steel, new Vector3(0f, 1.04f, -0.03f));
            tip.Scale = new Vector3(1f, 0.55f, 0.13f);
            root.AddChild(tip);
            return root;
        }

        /// <summary>The mail cannon: a cream barrel along −Z with red trim and a glowing geared ring at the muzzle.</summary>
        public static Node3D Cannon()
        {
            if (AssetLibrary.Default.TryInstantiate("weapon.cannon") is Node3D imported)
            {
                imported.Name = "Cannon";
                return imported;
            }
            var root = new Node3D { Name = "Cannon" };
            var cream = MeshKit.Mat(Cream, MeshKit.PaintedMetal);
            var red = MeshKit.Mat(Band, MeshKit.PaintedMetal);
            var dark = MeshKit.Mat(new Color("2a2c33"), MeshKit.Iron);
            var lying = new Vector3(90f, 0f, 0f);
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.1f, 0.085f, 0.5f), cream, new Vector3(0f, 0.12f, -0.2f), lying));
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.115f, 0.115f, 0.06f), red, new Vector3(0f, 0.12f, 0.02f), lying));
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.105f, 0.105f, 0.04f), red, new Vector3(0f, 0.12f, -0.26f), lying));
            root.AddChild(MeshKit.Instance(MeshKit.Sphere(0.1f, 16), cream, new Vector3(0f, 0.12f, 0.05f)));
            // The muzzle: a dark bore inside the orange ring and its gear teeth.
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.07f, 0.07f, 0.03f), dark, new Vector3(0f, 0.12f, -0.455f), lying));
            root.AddChild(MeshKit.Instance(MeshKit.Torus(0.085f, 0.125f), MeshKit.Glow(Ring, 2.2f), new Vector3(0f, 0.12f, -0.44f), lying));
            var tooth = MeshKit.RoundedBox(new Vector3(0.035f, 0.045f, 0.035f), 0.01f);
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.Tau / 8f;
                root.AddChild(MeshKit.Instance(tooth, MeshKit.Glow(Ring, 2.2f), new Vector3(Mathf.Cos(a) * 0.135f, 0.12f + Mathf.Sin(a) * 0.135f, -0.44f), new Vector3(0f, 0f, Mathf.RadToDeg(a) + 90f)));
            }
            // The grip, a little behind the middle, and the hopper the packages go in.
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.05f, 0.17f, 0.06f), 0.02f), dark, new Vector3(0f, -0.03f, 0f), new Vector3(-14f, 0f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.13f, 0.1f, 0.16f), 0.03f), red, new Vector3(0f, 0.24f, -0.08f)));
            return root;
        }

        /// <summary>A parcel as it flies from the cannon or lies in the loot: brown paper and string.</summary>
        public static Node3D Parcel(float size = 0.3f)
        {
            var root = new Node3D { Name = "Parcel" };
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(size, size * 0.7f, size * 0.8f), size * 0.08f), MeshKit.Mat(new Color("c79a62"), MeshKit.Matte), Vector3.Zero));
            var twine = MeshKit.Mat(new Color("f3ead6"), MeshKit.Matte);
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(size * 1.02f, size * 0.72f, size * 0.07f), size * 0.02f), twine, Vector3.Zero));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(size * 0.07f, size * 0.72f, size * 0.82f), size * 0.02f), twine, Vector3.Zero));
            return root;
        }

        /// <summary>A letter in the hand: cream paper with a red stamp.</summary>
        public static Node3D Letter()
        {
            var root = new Node3D { Name = "Letter" };
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.3f, 0.2f, 0.02f), 0.008f), MeshKit.Mat(new Color("fff8e7"), MeshKit.Matte), Vector3.Zero));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.05f, 0.06f, 0.024f), 0.006f), MeshKit.Mat(Band, MeshKit.Satin), new Vector3(0.1f, 0.05f, 0f)));
            // Doc 05 §6: cursed mail's glowing purple label, shown only while the letter in the hand is cursed.
            var curse = MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.18f, 0.05f, 0.026f), 0.006f), MeshKit.Glow(new Color("b65cff"), 3f), new Vector3(-0.04f, -0.05f, 0f), default, "Curse");
            curse.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            curse.Visible = false;
            root.AddChild(curse);
            return root;
        }
    }
}
