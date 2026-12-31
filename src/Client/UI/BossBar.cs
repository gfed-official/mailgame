using Godot;
using PerformativeMail.Client.Presentation;

namespace PerformativeMail.Client.UI
{
    /// <summary>An exit boss's name and health across the top of the view (doc 05 §3.5), marked where it calls for help.</summary>
    public partial class BossBar : Control
    {
        private const float BarWidth = 480f, BarHeight = 14f, BarTop = 28f;
        private static readonly Color Ink = new Color(0.08f, 0.04f, 0.06f, 0.9f), Lag = new Color(1f, 0.85f, 0.55f);
        private Label _name = null!;
        private ColorRect _fill = null!, _lag = null!;
        private float _shown = 1f;
        private ushort _boss;

        public override void _Ready()
        {
            Name = "BossBar";
            Visible = false;
            MouseFilter = MouseFilterEnum.Ignore;
            AnchorLeft = AnchorRight = 0.5f;
            OffsetLeft = -BarWidth / 2f;
            OffsetRight = BarWidth / 2f;
            CustomMinimumSize = Size = new Vector2(BarWidth, BarTop + BarHeight);
            _name = Hud.MakeDisplayLabel("BossName", 20, HorizontalAlignment.Center);
            _name.Size = new Vector2(BarWidth, 24f);
            AddChild(_name);
            Bar(new Vector2(-3f, BarTop - 3f), new Vector2(BarWidth + 6f, BarHeight + 6f), Ink);
            _lag = Bar(new Vector2(0f, BarTop), new Vector2(BarWidth, BarHeight), Lag);
            _fill = Bar(new Vector2(0f, BarTop), new Vector2(BarWidth, BarHeight), Palette.Mismatch);
            foreach (float at in new[] { 1f / 3f, 2f / 3f }) Bar(new Vector2(BarWidth * at - 1f, BarTop), new Vector2(2f, BarHeight), Ink);
        }

        private ColorRect Bar(Vector2 at, Vector2 size, Color colour)
        {
            var r = new ColorRect { Position = at, Size = size, Color = colour, MouseFilter = MouseFilterEnum.Ignore };
            AddChild(r);
            return r;
        }

        public void Refresh(ClientWorld world, bool hidden, float delta)
        {
            var boss = world.Boss;
            Visible = boss != null && !hidden;
            if (boss == null) return;
            float share = boss.Hp / 255f;
            if (boss.Id != _boss)
            {
                _boss = boss.Id;
                _shown = share;
                _name.Text = (world.ShiftBoss?.Name ?? boss.Def.Name).ToUpperInvariant();
            }
            _shown = Mathf.Max(share, Mathf.MoveToward(_shown, share, delta * 0.25f));
            _fill.Size = new Vector2(BarWidth * share, BarHeight);
            _lag.Size = new Vector2(BarWidth * _shown, BarHeight);
        }
    }
}
