using System.Collections.Generic;
using Godot;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// One body per enemy the snapshots list. Enemies come at 10 Hz, so they are drawn further in
    /// the past than players; a hit flashes them white, a windup raises the arm, and one that the
    /// server says died falls over and sinks instead of vanishing.
    /// </summary>
    public partial class EnemiesView : Node3D
    {
        /// <summary>The raiders are drawn this far back; the inputs tell the server so (doc 06 §4.3).</summary>
        public const double InterpolationDelayTicks = ClientRuntime.EnemyInterpolationDelayTicks;
        private const float FallSeconds = 0.7f, SinkSeconds = 0.5f;

        private sealed class View
        {
            public Node3D Root = null!;
            public CharacterModel Model = null!;
            public MeshInstance3D Bar = null!;
            /// <summary>The red mark over the head of a raider an Alarm Post has in reach, seen through walls.</summary>
            public MeshInstance3D Mark = null!;
            public ShaderMaterial BarMaterial = null!;
            public Vector3 Last;
            public bool Placed;
            public float Speed, Dying = -1f;
            public uint HurtTick;
            public byte Hp = 255;
            /// <summary>Hurt, so its bar is up unless it would lie on the HUD.</summary>
            public bool BarWanted;
            public EnemyState State;
            /// <summary>An airborne one's dark patch on the ground under it (null for the rest).</summary>
            public MeshInstance3D? Shadow;
            /// <summary>Cheap ground telegraph ring for heavy/AoE attacks (lazily created for Heavy, Fuse, Bomb).</summary>
            public Node3D? Telegraph;
            public MeshInstance3D? TelegraphRim, TelegraphFill;
            public StandardMaterial3D? TelegraphRimMat, TelegraphFillMat;
            /// <summary>Drawn as the exit boss it is; the server may name it after it is first seen.</summary>
            public bool Boss;
            /// <summary>Boss: the strike its rest was last looked for, and seconds since it came to a stop after that (-1: not yet).</summary>
            public uint RestStrike;
            public float Rested = -1f;
            public Node3D? Dazed;
        }

        public int ViewCount => _views.Count;

        /// <summary>The name of the model an enemy is drawn as ("Archer"); null for one not drawn.</summary>
        public string? ModelOf(ushort id) => _views.TryGetValue(id, out var view) ? view.Model.Name : null;
        /// <summary>How high off the ground an enemy was drawn last frame (a Hog Rider over a wall); 0 for one not drawn.</summary>
        public float LiftOf(ushort id) => _views.TryGetValue(id, out var view) ? view.Root.Position.Y : 0f;
        /// <summary>World position where an enemy's root node was drawn last frame; false for one not drawn.</summary>
        public bool TryGetPosition(ushort id, out Vector3 position)
        {
            if (_views.TryGetValue(id, out var view)) { position = view.Root.Position; return true; }
            position = Vector3.Zero;
            return false;
        }
        /// <summary>How many raiders wear the Alarm Posts' mark as of the last frame.</summary>
        public int MarksShown { get; private set; }
        /// <summary>The view, and the boxes of the HUD a bar keeps off (<see cref="WorldBarClear"/>); without them every bar is drawn.</summary>
        public Camera3D? Camera;
        public System.Func<IReadOnlyList<ScreenBox>>? KeepClear;
        /// <summary>Bars of hurt raiders held off the HUD as of the last frame.</summary>
        public int BarsHeldOff { get; private set; }

        private readonly Dictionary<ushort, View> _views = new Dictionary<ushort, View>();
        private readonly List<View> _dying = new List<View>();
        private readonly List<ushort> _gone = new List<ushort>();
        private ClientRuntime _client = null!;

        public void Setup(ClientRuntime client)
        {
            _client = client;
            client.EventReceived += OnEvent;
        }

        public override void _ExitTree()
        {
            if (_client != null) _client.EventReceived -= OnEvent;
        }

        private void OnEvent(SimEvent ev)
        {
            if (!(ev is EnemyDiedEvent died) || !_views.Remove((ushort)died.Enemy.Counter, out var view)) return;
            view.Dying = 0f;
            view.Bar.Visible = view.BarWanted = false;
            if (view.Dazed != null) view.Dazed.Visible = false;
            if (view.Telegraph != null) view.Telegraph.Visible = false;
            view.Model.Flash();
            _dying.Add(view);
        }

        public override void _Process(double delta)
        {
            var world = _client?.World;
            if (world == null) return;
            float dt = (float)delta;
            double nowTick = world.Paused ? world.ServerTick : world.ServerTick + _client!.TickFraction;
            double tick = nowTick - InterpolationDelayTicks;
            int marks = 0;

            foreach (var enemy in world.Enemies.Values)
            {
                bool isBoss = enemy == world.Boss;
                if (_views.TryGetValue(enemy.Id, out var view) && isBoss && !view.Boss)
                {
                    view.Root.QueueFree();
                    view = null;
                }
                if (view == null) _views[enemy.Id] = view = Create(enemy, isBoss);
                enemy.Interpolate(tick, out float x, out float z, out float yaw);
                float ground = EnemyGrounding.GroundY(world.Map, x, z);
                float bob = view.Shadow != null ? EnemyGrounding.AirborneBob(tick, enemy.Id) : 0f;
                float y = EnemyGrounding.DrawnY(world.Map, enemy.Def, x, z, world.Constructs, bob);
                var position = new Vector3(x, y, z);
                float moved = view.Placed ? new Vector2(view.Last.X - x, view.Last.Z - z).Length() : 0f;
                if (view.Shadow != null)
                {
                    // Aloft at its altitude, bobbing a little; its shadow on the ground under it.
                    view.Shadow.Position = new Vector3(0f, EnemyGrounding.ShadowLocalY(ground, y), 0f);
                }
                if (dt > 0f) view.Speed = Mathf.Lerp(view.Speed, moved / dt, 1f - Mathf.Exp(-10f * dt));
                view.Last = position;
                view.Placed = true;
                view.Root.Position = position;
                view.Root.Rotation = new Vector3(0f, yaw, 0f);

                // An exit boss under many turrets flashes now and then, not all the time.
                if (enemy.HurtTick != view.HurtTick && (!isBoss || enemy.HurtTick >= view.HurtTick + 24))
                {
                    view.HurtTick = enemy.HurtTick;
                    view.Model.Flash();
                }
                if (enemy.Hp != view.Hp)
                {
                    view.Hp = enemy.Hp;
                    view.BarWanted = enemy.Hp < 255;
                    view.BarMaterial.SetShaderParameter("hp", enemy.Hp / 255f);
                }
                if (enemy.State != EnemyState.Flee && world.EnemyWindups.TryGetValue(enemy.Id, out var windup))
                {
                    double span = System.Math.Max(1.0, (double)(windup.StrikeTick - windup.StartTick));
                    double afterTicks = nowTick - windup.StrikeTick;
                    float progress = afterTicks < 0.0 ? Mathf.Clamp((float)((nowTick - windup.StartTick) / span), 0f, 0.999f) : -1f;
                    float sinceStrike = afterTicks >= 0.0 ? (float)(afterTicks * SimConstants.TickDt) : -1f;
                    if (progress >= 0f || sinceStrike < CharacterModel.TelegraphRecoverSeconds)
                        view.Model.AnimateTelegraph(dt, view.Speed, progress, sinceStrike, windup.Kind);
                    else
                        view.Model.Animate(dt, view.Speed, windup: false, down: false);
                    float tx = enemy.LastTick > windup.StartTick ? enemy.X : windup.X;
                    float tz = enemy.LastTick > windup.StartTick ? enemy.Z : windup.Z;
                    if (windup.Kind == EnemyWindupKind.Charge) UpdateLane(view, world, enemy, yaw, tx, tz, windup, progress);
                    else UpdateTelegraph(view, tx, world.Map.HeightAt(tx, tz), tz, windup, progress, sinceStrike);
                }
                else
                {
                    // Fallback when joining mid-windup without an EnemyWindupEvent.
                    if (view.State == EnemyState.Windup && enemy.State != EnemyState.Windup && enemy.State != EnemyState.Flee) view.Model.Strike();
                    if (view.Telegraph != null) view.Telegraph.Visible = false;
                    view.Model.Animate(dt, view.Speed, enemy.State == EnemyState.Windup, down: false);
                }
                if (isBoss) StepRest(view, enemy, world, nowTick, dt);
                view.State = enemy.State;
                bool marked = world.Constructs.All.Count > 0 && RaidRules.Revealed(world.Constructs, x, z);
                view.Mark.Visible = marked;
                if (marked) marks++;
            }
            MarksShown = marks;
            HoldBarsOffHud();

            if (_views.Count != world.Enemies.Count)
            {
                // Not killed, just no longer there: fled through the gate, or the phase swept the street.
                _gone.Clear();
                foreach (ushort id in _views.Keys)
                    if (!world.Enemies.ContainsKey(id)) _gone.Add(id);
                foreach (ushort id in _gone)
                {
                    _views[id].Root.QueueFree();
                    _views.Remove(id);
                }
            }

            for (int i = _dying.Count - 1; i >= 0; i--)
            {
                var view = _dying[i];
                view.Dying += dt;
                if (view.Shadow != null)
                {
                    // Out of the sky as it goes, the shadow staying on the ground.
                    var at = view.Root.Position;
                    float ground = EnemyGrounding.GroundY(world.Map, at.X, at.Z);
                    float drop = Mathf.Min(Mathf.Max(0f, at.Y - ground), 9f * view.Dying * dt);
                    view.Root.Position = at - new Vector3(0f, drop, 0f);
                    view.Shadow.Position += new Vector3(0f, drop, 0f);
                }
                else view.Model.Animate(dt, 0f, windup: false, down: true);
                float sink = Mathf.Clamp((view.Dying - FallSeconds) / SinkSeconds, 0f, 1f);
                view.Root.Scale = Vector3.One * (1f - sink * sink);
                if (sink < 1f) continue;
                view.Root.QueueFree();
                _dying.RemoveAt(i);
            }
        }

        /// <summary>
        /// How high a raider that jumps walls (doc 05 §2 Hog Rider) is off the ground: a leap that
        /// clears the wall or gate it passes over at its middle, nothing away from one.
        /// </summary>
        public static float JumpLift(ConstructField constructs, float x, float z) => EnemyGrounding.JumpLift(constructs, x, z);

        private void HoldBarsOffHud()
        {
            var keepClear = Camera != null && KeepClear != null ? KeepClear() : null;
            int held = 0;
            foreach (var view in _views.Values)
            {
                bool show = view.BarWanted;
                if (show && keepClear != null && view.Bar.IsInsideTree()
                    && !WorldBarClear.Clear(Camera!, view.Bar.GlobalPosition, ((QuadMesh)view.Bar.Mesh).Size.X * view.Root.Scale.X, 0.14f, keepClear))
                {
                    show = false;
                    held++;
                }
                view.Bar.Visible = show;
            }
            BarsHeldOff = held;
        }

        private static void UpdateTelegraph(View view, float worldX, float groundY, float worldZ, in EnemyWindup windup, float progress, float sinceStrike)
        {
            bool wantsRing = windup.Kind is EnemyWindupKind.Heavy or EnemyWindupKind.Fuse or EnemyWindupKind.Bomb or EnemyWindupKind.Shockwave;
            float flash = windup.Kind == EnemyWindupKind.Shockwave ? ShockSeconds : 0.08f;
            bool flashImpact = windup.Kind is EnemyWindupKind.Heavy or EnemyWindupKind.Shockwave && sinceStrike >= 0f && sinceStrike < flash;
            if (!wantsRing || windup.Reach <= 0.05f || (progress < 0f && !flashImpact))
            {
                if (view.Telegraph != null) view.Telegraph.Visible = false;
                return;
            }
            if (view.Telegraph == null) MakeTelegraph(view, lane: false);
            view.Telegraph!.Visible = true;
            view.Telegraph.Position = new Vector3(worldX, groundY + 0.05f, worldZ);
            float r = windup.Reach;
            // The shockwave's rim runs out from the boss as it strikes.
            float rim = flashImpact && windup.Kind == EnemyWindupKind.Shockwave ? r * Mathf.Lerp(0.15f, 1f, sinceStrike / flash) : r;
            view.TelegraphRim!.Scale = new Vector3(rim, flashImpact ? 3f : 1f, rim);
            float p = flashImpact ? 1f : progress;
            float fillR = r * Mathf.Lerp(0.15f, 1f, p);
            view.TelegraphFill!.Scale = new Vector3(fillR, 1f, fillR);

            Color baseCol = windup.Kind switch
            {
                EnemyWindupKind.Fuse => new Color(1f, 0.24f, 0.12f),
                EnemyWindupKind.Bomb => new Color(1f, 0.62f, 0.18f),
                _ => new Color(1f, 0.36f, 0.16f),
            };
            float rimAlpha = flashImpact ? 0.95f * (1f - sinceStrike / flash)
                : windup.Kind == EnemyWindupKind.Bomb ? 0.52f
                : Mathf.Lerp(0.55f, 0.95f, p);
            float fillAlpha = flashImpact ? 0.45f * (1f - sinceStrike / flash)
                : windup.Kind == EnemyWindupKind.Bomb ? 0.12f
                : Mathf.Lerp(0.14f, 0.36f, p);
            view.TelegraphRimMat!.AlbedoColor = new Color(baseCol, rimAlpha);
            view.TelegraphFillMat!.AlbedoColor = new Color(baseCol, fillAlpha);
        }

        private const float ShockSeconds = 0.35f;

        private static void MakeTelegraph(View view, bool lane)
        {
            view.Telegraph = new Node3D { Name = "Telegraph", TopLevel = true };
            view.TelegraphRimMat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
            };
            view.TelegraphFillMat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
            };
            view.TelegraphRim = MeshKit.Instance(lane ? MeshKit.Box(new Vector3(1f, 0.01f, 1f)) : MeshKit.Torus(0.93f, 1.0f), view.TelegraphRimMat, Vector3.Zero);
            view.TelegraphRim.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            view.TelegraphFill = MeshKit.Instance(lane ? MeshKit.Box(new Vector3(1f, 0.015f, 1f)) : MeshKit.Cylinder(1f, 1f, 0.015f, 24), view.TelegraphFillMat, Vector3.Zero);
            view.TelegraphFill.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            view.Telegraph.AddChild(view.TelegraphRim);
            view.Telegraph.AddChild(view.TelegraphFill);
            view.Root.AddChild(view.Telegraph);
        }

        /// <summary>The lane a charge will run, filling away from the boss; it turns with it, so it is where the run goes.</summary>
        private static void UpdateLane(View view, ClientWorld world, ClientEnemy enemy, float yaw, float x, float z, in EnemyWindup windup, float progress)
        {
            if (progress < 0f || windup.Reach <= 0.05f)
            {
                if (view.Telegraph != null) view.Telegraph.Visible = false;
                return;
            }
            // A boss has one attack of its own, but its kind's ring may have been made first.
            if (view.Telegraph != null && view.Telegraph.Name != "Lane") { view.Telegraph.QueueFree(); view.Telegraph = null; }
            if (view.Telegraph == null) { MakeTelegraph(view, lane: true); view.Telegraph!.Name = "Lane"; }
            var map = world.Map;
            float length = windup.Reach;
            float from = map.HeightAt(x, z), to = map.HeightAt(x - Mathf.Sin(yaw) * length, z - Mathf.Cos(yaw) * length);
            view.Telegraph.Visible = true;
            view.Telegraph.Position = new Vector3(x, from + 0.08f, z);
            view.Telegraph.Rotation = new Vector3(Mathf.Atan2(to - from, length), yaw, 0f);
            float width = 2f * (world.Content.Waves.BodyRadius(enemy.Def, enemy.Mega) + 0.7f), filled = length * Mathf.Lerp(0.1f, 1f, progress);
            view.TelegraphRim!.Scale = new Vector3(width, 1f, length);
            view.TelegraphRim.Position = new Vector3(0f, 0f, -length / 2f);
            view.TelegraphFill!.Scale = new Vector3(width * 0.86f, 1f, filled);
            view.TelegraphFill.Position = new Vector3(0f, 0.02f, -filled / 2f);
            view.TelegraphRimMat!.AlbedoColor = new Color(1f, 0.36f, 0.16f, Mathf.Lerp(0.25f, 0.4f, progress));
            view.TelegraphFillMat!.AlbedoColor = new Color(1f, 0.3f, 0.12f, Mathf.Lerp(0.25f, 0.5f, progress));
        }

        /// <summary>Coins circle over a boss that rests after its own attack: hit it now.</summary>
        private static void StepRest(View view, ClientEnemy enemy, ClientWorld world, double nowTick, float dt)
        {
            bool dazed = false;
            if (world.ShiftBoss?.Attack is { } own && enemy.State != EnemyState.Flee && world.EnemyWindups.TryGetValue(enemy.Id, out var w)
                && w.Kind is EnemyWindupKind.Shockwave or EnemyWindupKind.Charge && nowTick >= w.StrikeTick)
            {
                if (view.RestStrike != w.StrikeTick) { view.RestStrike = w.StrikeTick; view.Rested = -1f; }
                float since = (float)((nowTick - w.StrikeTick) * SimConstants.TickDt);
                float run = w.Kind == EnemyWindupKind.Charge ? own.Reach / own.Speed : 0f;
                if (view.Rested < 0f && (since >= run || (since > 0.4f && view.Speed < 2f))) view.Rested = 0f;
                else if (view.Rested >= 0f) view.Rested += dt;
                dazed = view.Rested >= 0f && view.Rested < own.RestSeconds;
            }
            if (view.Dazed == null)
            {
                if (!dazed) return;
                view.Dazed = new Node3D { Name = "Dazed", Position = view.Bar.Position + new Vector3(0f, 0.35f, 0f) };
                for (int i = 0; i < 5; i++)
                {
                    float a = i * Mathf.Tau / 5f;
                    var coin = MeshKit.Instance(MeshKit.Cylinder(0.2f, 0.2f, 0.05f, 16), MeshKit.Glow(new Color("ffcf4a"), 1.6f), new Vector3(Mathf.Cos(a) * 0.95f, 0f, Mathf.Sin(a) * 0.95f), new Vector3(90f, 90f - Mathf.RadToDeg(a), 0f));
                    coin.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                    view.Dazed.AddChild(coin);
                }
                view.Root.AddChild(view.Dazed);
            }
            view.Dazed.Visible = dazed;
            view.Dazed.Rotation += new Vector3(0f, dt * 3.5f, 0f);
            if (dazed) view.Model.Rotation = new Vector3(-0.1f, 0f, 0.05f * Mathf.Sin(view.Rested * 5f));
            else view.Model.Rotation = Vector3.Zero;
        }

        private static StandardMaterial3D? _markMaterial;

        private static StandardMaterial3D MarkMaterial => _markMaterial ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.16f, 0.1f, 0.9f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
            BillboardKeepScale = true,
            NoDepthTest = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            RenderPriority = 2,
        };

        private static StandardMaterial3D? _shadowMaterial;

        private static StandardMaterial3D ShadowMaterial => _shadowMaterial ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.05f, 0.04f, 0.06f, 0.32f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };

        private View Create(ClientEnemy enemy, bool boss)
        {
            float scale = enemy.Def.Scale * (enemy.Mega ? 1.4f : 1f);
            var view = new View
            {
                Root = new Node3D { Name = $"Enemy{enemy.Id}" },
                Model = boss ? Characters.Boss(enemy.Def.Id) : Characters.Enemy(enemy.Def.Id, enemy.Mega),
                Boss = boss,
                BarMaterial = Shaders.HealthBar(),
                State = enemy.State,
                HurtTick = enemy.HurtTick,
            };
            view.Model.Scale = Vector3.One * scale;
            view.Root.AddChild(view.Model);
            view.Bar = new MeshInstance3D
            {
                Name = "Health",
                Mesh = new QuadMesh { Size = new Vector2(Mathf.Clamp(0.9f * scale, 0.7f, 1.8f), 0.14f) },
                MaterialOverride = view.BarMaterial,
                Position = new Vector3(0f, view.Model.Height * scale + 0.28f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Visible = false,
            };
            view.Root.AddChild(view.Bar);
            // A red arrowhead pointing down at it, facing the camera and seen through walls.
            view.Mark = new MeshInstance3D
            {
                Name = "AlarmMark",
                Mesh = new PrismMesh { Size = new Vector3(0.5f, 0.45f, 0.02f) },
                MaterialOverride = MarkMaterial,
                Position = new Vector3(0f, view.Model.Height * scale + 0.75f, 0f),
                Scale = new Vector3(1f, -1f, 1f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Visible = false,
            };
            view.Root.AddChild(view.Mark);
            if (enemy.Def.Airborne)
            {
                view.Shadow = new MeshInstance3D
                {
                    Name = "Shadow",
                    Mesh = new CylinderMesh { TopRadius = 1.3f * scale, BottomRadius = 1.3f * scale, Height = 0.02f, RadialSegments = 24 },
                    MaterialOverride = ShadowMaterial,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Position = new Vector3(0f, -enemy.Def.Altitude, 0f),
                };
                view.Root.AddChild(view.Shadow);
            }
            AddChild(view.Root);
            return view;
        }
    }
}
