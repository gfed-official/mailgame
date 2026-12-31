using System.Collections.Generic;
using Godot;
using PerformativeMail.Client.Presentation;

namespace PerformativeMail.App
{
    /// <summary>
    /// The art styles side by side (scenes/ArtLab.tscn). Keys 1–4 pick a style, dragging turns the
    /// view, the wheel zooms, Space makes the people walk and strike. With "-- --out=DIR" it saves
    /// the same pictures of every style and quits.
    /// </summary>
    public partial class ArtLab : Node3D
    {
        private static readonly (string Name, Vector3 Eye, Vector3 Target, float Fov)[] Views =
        {
            ("scene", new Vector3(-1.2f, 2.1f, -7.6f), new Vector3(0.15f, 1.45f, 0.6f), 40f),
            ("people", new Vector3(0f, 1.35f, -5.0f), new Vector3(0f, 1.02f, -1.2f), 38f),
            ("carrier", new Vector3(-1.0f, 1.45f, -4.2f), new Vector3(0f, 1.02f, -1.2f), 40f),
            ("props", new Vector3(0f, 1.3f, -4.8f), new Vector3(0f, 0.8f, -1.2f), 29f),
            ("back", new Vector3(1.9f, 1.8f, 2.4f), new Vector3(0f, 0.98f, -1.2f), 42f),
        };

        private readonly List<CharacterModel> _people = new List<CharacterModel>();
        private Node3D? _stage;
        private Camera3D _camera = null!;
        private Label _title = null!;
        private string? _out;
        private ArtStyle _style = ArtStyle.Storybook;
        private int _view, _frame;
        private string _set = "";
        private float _yaw = 0.12f, _pitch = 0.1f, _distance = 7.4f, _time;
        private bool _moving = true;

        public override void _Ready()
        {
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--out=")) _out = arg.Substring(6);
            var sky = new ProceduralSkyMaterial { SkyTopColor = new Color("3f8fe0"), SkyHorizonColor = new Color("bfe3f5"), GroundHorizonColor = new Color("bfe3f5"), SkyEnergyMultiplier = 1.25f, GroundBottomColor = new Color("9aa86a"), SkyCurve = 0.1f };
            AddChild(new WorldEnvironment
            {
                Environment = new Environment
                {
                    BackgroundMode = Environment.BGMode.Sky, Sky = new Sky { SkyMaterial = sky }, AmbientLightSource = Environment.AmbientSource.Sky, AmbientLightColor = new Color("ffe9d2"), AmbientLightSkyContribution = 0.35f, AmbientLightEnergy = 0.7f,
                    TonemapMode = Environment.ToneMapper.Filmic, TonemapWhite = 4f, SsaoEnabled = true, SsaoRadius = 0.4f, SsaoIntensity = 1.6f, AdjustmentEnabled = true, AdjustmentSaturation = 1.08f,
                },
            });
            AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-42f, 148f, 0f), LightColor = new Color("fff0d8"), LightEnergy = 1.25f, ShadowEnabled = true, ShadowBlur = 1.2f, ShadowNormalBias = 2.5f, DirectionalShadowMaxDistance = 30f });
            AddChild(_camera = new Camera3D { Current = true });
            GetViewport().Msaa3D = Viewport.Msaa.Msaa4X;
            var layer = new CanvasLayer();
            AddChild(layer);
            layer.AddChild(_title = new Label { Position = new Vector2(24f, 18f), Visible = _out == null });
            _title.AddThemeFontSizeOverride("font_size", 24);
            _title.AddThemeConstantOverride("outline_size", 8);
            _title.AddThemeColorOverride("font_outline_color", new Color("2a2422"));
            if (_out != null) { DirAccess.MakeDirRecursiveAbsolute(_out); _style = ArtStyle.Today; }
            else Stage("scene");
        }

        private void Stage(string set)
        {
            _set = set;
            _stage?.QueueFree();
            _people.Clear();
            AddChild(_stage = new Node3D());
            var ulong0 = Time.GetTicksMsec();
            var ground = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 60f, BottomRadius = 60f, Height = 0.1f }, Position = new Vector3(0f, -0.05f, 0f), MaterialOverride = Ground() };
            _stage.AddChild(ground);
            if (set == "carrier")
            {
                Person("carrier", new Vector3(0f, 0f, -1.2f), 0f);
            }
            else if (set != "props")
            {
                Person("raider", new Vector3(-1.05f, 0f, -1.2f), -6f);
                Person("carrier", new Vector3(0f, 0f, set == "scene" ? -1.7f : -1.3f), 4f);
                Person("archer", new Vector3(1.05f, 0f, -1.2f), 12f);
            }
            if (set == "scene")
            {
                Prop("cottage", new Vector3(1.9f, 0f, 2.7f), 14f);
                Prop("tree", new Vector3(-2.7f, 0f, 1.9f), 0f);
                Prop("mailbox", new Vector3(-2.05f, 0f, -0.5f), 22f);
                Prop("parcels", new Vector3(2.05f, 0f, -0.55f), -8f);
            }
            if (set == "props")
            {
                Prop("mailbox", new Vector3(0.55f, 0f, -1.2f), 32f);
                Prop("parcels", new Vector3(-0.45f, 0f, -1.2f), -8f);
            }
            _title.Text = $"{(int)_style + 1}  {_style}\n1 today   2 storybook   3 carved   4 inked   ·   drag to turn, wheel to zoom, Space to stop or move";
            GD.Print($"[artlab] {_style} {set}: {Time.GetTicksMsec() - ulong0} ms");
        }

        private Material Ground() => _style switch
        {
            ArtStyle.Storybook or ArtStyle.Inked => ArtStyles.Mat(ArtStyle.Storybook, _style == ArtStyle.Inked ? new Color("a3c266") : new Color("8fb05a")),
            _ => new StandardMaterial3D { AlbedoColor = new Color("8fb05a"), Roughness = 1f },
        };

        private void Person(string id, Vector3 at, float yaw)
        {
            var colour = Palette.PlayerColour(2);
            var was = ArtStyles.Current;
            ArtStyles.Current = _style;
            var m = id == "carrier" ? Characters.Carrier(colour) : Characters.Enemy(id, false);
            ArtStyles.Current = was;
            m.Position = at;
            m.RotationDegrees = new Vector3(0f, yaw, 0f);
            _stage!.AddChild(m);
            _people.Add(m);
        }

        private void Prop(string id, Vector3 at, float yaw)
        {
            var colour = Palette.HouseColour(3);
            var node = _style == ArtStyle.Today ? TodayProp(id, colour) : ArtStyles.Prop(_style, id, colour);
            node.Position = at;
            node.RotationDegrees = new Vector3(0f, yaw, 0f);
            _stage!.AddChild(node);
        }

        /// <summary>What the game draws now, for the "today" column; the cottage has no stand-in, houses are part of the street.</summary>
        private static Node3D TodayProp(string id, Color colour)
        {
            var root = new Node3D();
            if (id == "tree" && AssetLibrary.Default.TryInstantiate("prop.tree_01") is Node3D tree) root.AddChild(tree);
            else if (id == "parcels")
            {
                void P(float size, Vector3 at, float yaw) { var p = WeaponModels.Parcel(size); p.Position = at; p.RotationDegrees = new Vector3(0f, yaw, 0f); root.AddChild(p); }
                P(0.62f, new Vector3(0f, 0.217f, 0f), 6f);
                P(0.42f, new Vector3(0.03f, 0.58f, 0.02f), -14f);
                P(0.34f, new Vector3(-0.52f, 0.12f, -0.12f), 24f);
            }
            else if (id == "mailbox")
            {
                // As WorldView.AddMailbox, turned to face −Z.
                var batch = new MeshBatch { Frame = new Transform3D(new Basis(Vector3.Up, Mathf.Pi), Vector3.Zero) };
                batch.Box(new Vector3(0f, 0.5f, 0f), new Vector3(0.12f, 1f, 0.12f), Shaders.TrimWood(vertical: true, tile: 1.8f), 0.03f);
                batch.Box(new Vector3(0f, 0.98f, 0.05f), new Vector3(0.3f, 0.06f, 0.5f), Shaders.TrimWood(vertical: false, tile: 1.8f), 0.02f);
                batch.Box(new Vector3(0f, 1.17f, 0.05f), new Vector3(0.34f, 0.34f, 0.62f), MeshKit.Mat(colour, MeshKit.PaintedMetal), 0.15f);
                batch.Box(new Vector3(0f, 1.15f, 0.37f), new Vector3(0.28f, 0.26f, 0.03f), MeshKit.Mat(colour.Darkened(0.25f), MeshKit.PaintedMetal), 0.012f);
                batch.Box(new Vector3(0.19f, 1.3f, 0.1f), new Vector3(0.025f, 0.26f, 0.05f), MeshKit.Mat(new Color("d6332c"), MeshKit.PaintedMetal), 0.01f);
                batch.Box(new Vector3(0.19f, 1.4f, 0.16f), new Vector3(0.025f, 0.1f, 0.14f), MeshKit.Mat(new Color("d6332c"), MeshKit.PaintedMetal), 0.01f);
                batch.Flush(root, "mailbox");
            }
            return root;
        }

        public override void _UnhandledInput(InputEvent e)
        {
            if (e is InputEventMouseMotion move && (move.ButtonMask & MouseButtonMask.Left) != 0) { _yaw -= move.Relative.X * 0.008f; _pitch = Mathf.Clamp(_pitch + move.Relative.Y * 0.006f, -0.05f, 1.2f); }
            if (e is InputEventMouseButton { Pressed: true } button) _distance = Mathf.Clamp(_distance * (button.ButtonIndex == MouseButton.WheelUp ? 0.9f : button.ButtonIndex == MouseButton.WheelDown ? 1.1f : 1f), 2f, 14f);
            if (e is InputEventKey { Pressed: true, Echo: false } key)
            {
                if (key.Keycode >= Key.Key1 && key.Keycode <= Key.Key4) { _style = (ArtStyle)(int)(key.Keycode - Key.Key1); Stage("scene"); }
                if (key.Keycode == Key.Space) _moving = !_moving;
                if (key.Keycode == Key.Escape) GetTree().Quit();
            }
        }

        public override void _Process(double delta)
        {
            float dt = (float)delta;
            if (_out == null)
            {
                _time += dt;
                for (int i = 0; i < _people.Count; i++)
                {
                    if (_moving && Mathf.PosMod(_time + i * 0.8f, 3.2f) < dt) _people[i].Strike();
                    _people[i].Animate(dt, _moving ? 2.2f : 0f, windup: false, down: false);
                }
                var about = new Vector3(0f, 1.2f, -0.6f);
                _camera.Fov = 42f;
                _camera.LookAtFromPosition(about + new Vector3(-Mathf.Sin(_yaw) * Mathf.Cos(_pitch), Mathf.Sin(_pitch), -Mathf.Cos(_yaw) * Mathf.Cos(_pitch)) * _distance, about, Vector3.Up);
                return;
            }
            if (_view >= Views.Length) { _view = 0; if (++_style > ArtStyle.Inked) { GetTree().Quit(0); SetProcess(false); return; } }
            var view = Views[_view];
            if (_frame == 0)
            {
                string set = view.Name is "scene" or "props" or "carrier" ? view.Name : "people";
                if (set != _set || _view == 0) Stage(set);
                foreach (var m in _people) for (int k = 0; k < 9; k++) m.Animate(0.03f, 2.2f, false, false);
                _camera.Fov = view.Fov;
                _camera.LookAtFromPosition(view.Eye, view.Target, Vector3.Up);
            }
            if (++_frame < 6) return;
            _frame = 0;
            _view++;
            Harness.SaveFrame(this, $"{_out}/{_style.ToString().ToLowerInvariant()}-{view.Name}.png");
        }
    }
}
