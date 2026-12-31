using Godot;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Sim.Content;

namespace PerformativeMail.Client.UI
{
    /// <summary>
    /// The profile's carrier, slowly turning, in what is worn (doc 10 §8). In the game a player never
    /// sees their own body, so this is where they see what the others see.
    /// </summary>
    public partial class CarrierPreview : SubViewportContainer
    {
        private const float TurnSpeed = 0.7f;
        private SubViewport? _viewport;
        private CharacterModel? _model;
        private (CosmeticDef, CosmeticDef, CosmeticDef)? _worn;
        private float _yaw = 0.35f;

        public CarrierPreview()
        {
            Stretch = true;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public void Wear(CosmeticDef uniform, CosmeticDef cap, CosmeticDef style)
        {
            if (_worn == (uniform, cap, style) || !BuildThumbnails.CanRender3D()) return;
            _worn = (uniform, cap, style);
            if (_viewport == null) Build();
            _model?.QueueFree();
            _viewport!.AddChild(_model = PlayerView.Body(0, uniform, cap, style));
            _model.Rotation = new Vector3(0f, _yaw, 0f);
        }

        private void Build()
        {
            AddChild(_viewport = new SubViewport { Name = "View", OwnWorld3D = true, TransparentBg = true, GuiDisableInput = true, Msaa3D = Viewport.Msaa.Msaa4X });
            _viewport.AddChild(new WorldEnvironment
            {
                Environment = new Environment
                {
                    BackgroundMode = Environment.BGMode.ClearColor, AmbientLightSource = Environment.AmbientSource.Color, AmbientLightColor = new Color("fff2e0"), AmbientLightEnergy = 0.5f,
                    ReflectedLightSource = Environment.ReflectionSource.Disabled, TonemapMode = Environment.ToneMapper.Filmic, TonemapWhite = 4f,
                },
            });
            // The camera stands where the carrier faces (−Z), the light over its shoulder.
            _viewport.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-38f, 150f, 0f), LightColor = new Color("fff0d8"), LightEnergy = 1.2f });
            _viewport.AddChild(new Camera3D { Position = new Vector3(0f, 1.15f, -4.6f), RotationDegrees = new Vector3(-2f, 180f, 0f), Fov = 28f, Current = true });
        }

        public override void _Process(double delta)
        {
            if (_model == null || !IsVisibleInTree()) return;
            _yaw += TurnSpeed * (float)delta;
            _model.Rotation = new Vector3(0f, _yaw, 0f);
            _model.Animate((float)delta, 0f, windup: false, down: false);
        }
    }
}
