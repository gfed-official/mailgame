using Godot;
using PerformativeMail.Client.Meta;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// Sky, sun and air (concept video): a low golden sun under a pink-to-purple sky with haze and
    /// bloom, and a blue moonlit night for the raids. <see cref="Night"/> blends between the two.
    /// Supports live graphics settings updates (AgX/Filmic tonemap, glow, SSAO, sky ambient, shadows,
    /// and Forward+-only SSR, SSIL, and volumetric fog).
    /// </summary>
    public partial class Atmosphere : Node3D
    {
        /// <summary>Night blends in and out at this rate (per second), so a raid's dusk takes a few seconds.</summary>
        private const float BlendRate = 0.35f;

        private static readonly Color DaySun = new Color(1.0f, 0.74f, 0.52f);
        private static readonly Color NightSun = new Color(0.50f, 0.62f, 1.0f);
        private static readonly Color DayAmbient = new Color(0.40f, 0.48f, 0.66f);
        private static readonly Color NightAmbient = new Color(0.24f, 0.30f, 0.52f);
        private static readonly Color DayFog = new Color(0.84f, 0.69f, 0.59f);
        private static readonly Color NightFog = new Color(0.06f, 0.10f, 0.22f);
        /// <summary>Towards the evening sun: low in the south-east, so it rakes along the street.</summary>
        private static readonly Vector3 ToSun = new Vector3(0.80f, 0.33f, 0.50f).Normalized();
        private static readonly Vector3 ToMoon = new Vector3(-0.35f, 0.75f, 0.55f).Normalized();

        /// <summary>0 = golden hour, 1 = night. What it is heading for; <see cref="Night"/> follows.</summary>
        public float TargetNight;
        /// <summary>0 = clear, 1 = doc 10 §6's Sea Fog. What it is heading for; <see cref="Fog"/> follows.</summary>
        public float TargetFog;
        public float Fog { get; private set; }
        private static readonly Color SeaFogColour = new Color(0.78f, 0.80f, 0.84f);
        private const float ClearDensity = 0.0045f, SeaFogDensity = 0.06f, FogBlendRate = 0.25f;
        private const float ClearVolumetricDensity = 0.008f, SeaFogVolumetricDensity = 0.028f;
        public float Night { get; private set; }
        public DirectionalLight3D Sun { get; private set; } = null!;
        public EffectiveGraphics ActiveGraphics { get; private set; }

        private Environment _environment = null!;
        private ShaderMaterial _sky = null!;
        private float _skyNight = -1f;

        /// <param name="cheap">No shadows and no bloom (see <see cref="WorldView.Cheap"/>).</param>
        public void Build(bool cheap = false) => Build(WorldView.ResolveCurrentGraphics(cheap));

        public void Build(EffectiveGraphics gfx)
        {
            _sky = Shaders.Sky();
            _environment = new Environment
            {
                BackgroundMode = Environment.BGMode.Sky,
                Sky = new Sky { SkyMaterial = _sky, ProcessMode = Sky.ProcessModeEnum.Incremental, RadianceSize = Sky.RadianceSizeEnum.Size128 },
                FogEnabled = true,
                FogDensity = ClearDensity,
                FogAerialPerspective = 0.4f,
                FogSkyAffect = 0.15f,
                FogSunScatter = 0.25f,
                AdjustmentEnabled = true,
            };
            AddChild(new WorldEnvironment { Name = "Environment", Environment = _environment });
            Sun = new DirectionalLight3D
            {
                Name = "Sun",
                DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
                // 90 m cuts off town/harbour shadows in elevated views (above.png, harbour.png); keep 110 m.
                DirectionalShadowMaxDistance = 110f,
                DirectionalShadowSplit1 = 0.15f,
                DirectionalShadowBlendSplits = true,
                ShadowBias = 0.05f,
                ShadowNormalBias = 1.5f,
                ShadowBlur = 1.5f,
            };
            AddChild(Sun);
            ApplyGraphics(gfx);
        }

        /// <summary>Applies resolved graphics settings immediately to the live environment, sun, and viewport MSAA.</summary>
        public void ApplyGraphics(EffectiveGraphics gfx)
        {
            ActiveGraphics = gfx;
            if (_environment == null || Sun == null) return;

            // Sun shadows & directional PCSS (Forward+ only).
            Sun.ShadowEnabled = gfx.SunShadows;
            Sun.LightAngularDistance = gfx.IsForwardPlus && gfx.SunShadows ? 1.2f : 0f;

            // Sky ambient and sky reflections.
            var wantAmbient = gfx.SkyAmbient ? Environment.AmbientSource.Sky : Environment.AmbientSource.Color;
            var wantReflect = gfx.SkyAmbient ? Environment.ReflectionSource.Sky : Environment.ReflectionSource.Disabled;
            if (_environment.AmbientLightSource != wantAmbient) _environment.AmbientLightSource = wantAmbient;
            _environment.AmbientLightSkyContribution = gfx.SkyAmbient ? 0.75f : 0f;
            if (_environment.ReflectedLightSource != wantReflect) _environment.ReflectedLightSource = wantReflect;

            // Tonemap & colour grading: AgX photoreal default or classic Filmic.
            _environment.AdjustmentEnabled = true;
            if (gfx.Tonemap == TonemapChoice.AgX)
            {
                _environment.TonemapMode = Environment.ToneMapper.Agx;
                _environment.TonemapExposure = 1.0f;
                _environment.TonemapWhite = 3.0f;
                _environment.TonemapAgxWhite = 8.0f;
                _environment.TonemapAgxContrast = 1.20f;
                _environment.AdjustmentSaturation = 1.05f;
                _environment.AdjustmentContrast = 1.04f;
            }
            else
            {
                _environment.TonemapMode = Environment.ToneMapper.Filmic;
                _environment.TonemapExposure = 1.0f;
                _environment.TonemapWhite = 6.0f;
                _environment.AdjustmentSaturation = 1.12f;
                _environment.AdjustmentContrast = 1.04f;
            }

            // Glow / bloom: conservative photoreal halo.
            _environment.GlowEnabled = gfx.Glow;
            _environment.GlowIntensity = 0.35f;
            _environment.GlowStrength = 0.85f;
            _environment.GlowBloom = 0.06f;
            _environment.GlowHdrThreshold = 1.15f;
            _environment.GlowBlendMode = Environment.GlowBlendModeEnum.Screen;
            _environment.SetGlowLevel(0, 0.0f);
            _environment.SetGlowLevel(1, 0.70f);
            _environment.SetGlowLevel(2, 0.45f);
            _environment.SetGlowLevel(3, 0.25f);
            _environment.SetGlowLevel(4, 0.12f);
            _environment.SetGlowLevel(5, 0.0f);
            _environment.SetGlowLevel(6, 0.0f);

            // SSAO: tight contact darkening with conservative cost.
            _environment.SsaoEnabled = gfx.Ssao;
            _environment.SsaoRadius = 0.9f;
            _environment.SsaoIntensity = 1.3f;
            _environment.SsaoPower = 1.5f;
            _environment.SsaoDetail = 0.3f;
            _environment.SsaoLightAffect = 0.1f;

            // Forward+-only passes (strictly off on Compatibility or when --low / ForceLow is active).
            bool forwardPlus = gfx.IsForwardPlus && !gfx.ForceLow;

            _environment.SsrEnabled = forwardPlus && gfx.Ssr;
            _environment.SsrMaxSteps = gfx.QualityTier == GraphicsPreset.Ultra ? 48 : 32;
            _environment.SsrFadeIn = 0.15f;
            _environment.SsrFadeOut = 2.0f;
            _environment.SsrDepthTolerance = 0.25f;

            _environment.SsilEnabled = forwardPlus && gfx.Ssil;
            _environment.SsilRadius = 3.5f;
            _environment.SsilIntensity = 0.65f;
            _environment.SsilSharpness = 0.9f;
            _environment.SsilNormalRejection = 1.0f;

            _environment.VolumetricFogEnabled = forwardPlus && gfx.VolumetricFog;
            _environment.VolumetricFogLength = 96f;
            _environment.VolumetricFogDetailSpread = 2.0f;
            _environment.VolumetricFogAnisotropy = 0.45f;
            _environment.VolumetricFogAmbientInject = 0.35f;
            _environment.VolumetricFogSkyAffect = 0.2f;
            _environment.VolumetricFogTemporalReprojectionEnabled = true;
            _environment.VolumetricFogTemporalReprojectionAmount = 0.7f;

            ApplyViewportMsaa(gfx);
            Apply();
        }

        private void ApplyViewportMsaa(EffectiveGraphics gfx)
        {
            if (!IsInsideTree() || DisplayServer.GetName() == "headless") return;
            var vp = GetViewport();
            if (vp != null)
                vp.Msaa3D = gfx.Msaa ? Viewport.Msaa.Msaa2X : Viewport.Msaa.Disabled;
        }

        public override void _Process(double delta)
        {
            if (Mathf.IsEqualApprox(Night, TargetNight) && Mathf.IsEqualApprox(Fog, TargetFog)) return;
            Night = Mathf.MoveToward(Night, TargetNight, BlendRate * (float)delta);
            // The fog rolls in over four seconds.
            Fog = Mathf.MoveToward(Fog, TargetFog, FogBlendRate * (float)delta);
            Apply();
        }

        /// <summary>Jumps to the target without the blend (the first frame, tests, screenshots).</summary>
        public void Snap()
        {
            Night = TargetNight;
            Fog = TargetFog;
            Apply();
        }

        private void Apply()
        {
            float n = Mathf.SmoothStep(0f, 1f, Night);
            // The light swings from the sun to the moon; halfway it is dim, so the swing is not seen.
            var toLight = ToSun.Lerp(ToMoon, n).Normalized();
            Sun.Basis = Basis.LookingAt(-toLight, Vector3.Up);
            Sun.LightColor = DaySun.Lerp(NightSun, n);
            Sun.LightEnergy = Mathf.Lerp(1.7f, 0.4f, n) * (1f - 0.6f * Mathf.Sin(n * Mathf.Pi));
            _environment.AmbientLightColor = DayAmbient.Lerp(NightAmbient, n);
            _environment.AmbientLightEnergy = Mathf.Lerp(0.56f, 1.38f, n * n);
            float f = Mathf.SmoothStep(0f, 1f, Fog);
            var fogColor = DayFog.Lerp(NightFog, n).Lerp(SeaFogColour.Lerp(NightFog, n * 0.8f), f);
            _environment.FogLightColor = fogColor;
            _environment.FogDensity = Mathf.Lerp(ClearDensity, SeaFogDensity, f);
            _environment.FogSkyAffect = Mathf.Lerp(0.15f, 0.9f, f);
            // Its own grey, not the sky's colour behind it.
            _environment.FogAerialPerspective = Mathf.Lerp(0.4f, 0f, f);
            _environment.FogLightEnergy = Mathf.Lerp(1.0f, 0.8f, n);
            if (_environment.VolumetricFogEnabled)
            {
                _environment.VolumetricFogDensity = Mathf.Lerp(ClearVolumetricDensity, SeaFogVolumetricDensity, f);
                _environment.VolumetricFogAlbedo = fogColor.Lerp(Colors.White, 0.35f);
                _environment.VolumetricFogEmission = fogColor;
                _environment.VolumetricFogEmissionEnergy = Mathf.Lerp(0.15f, 0.06f, n) + f * 0.12f;
                _environment.VolumetricFogAmbientInject = Mathf.Lerp(0.35f, 0.25f, n);
                _environment.VolumetricFogSkyAffect = Mathf.Lerp(0.20f, 0.55f, f);
            }
            if (!Mathf.IsEqualApprox(n, _skyNight))
            {
                _skyNight = n;
                _sky.SetShaderParameter("night", n);
            }
        }
    }
}
