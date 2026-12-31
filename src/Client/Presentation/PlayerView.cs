using Godot;
using PerformativeMail.Sim;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// Another carrier: a <see cref="CharacterModel"/> in the player's colour with a name tag, a
    /// letter in the hand when mail is held, the tool they hold (an Axe, a Pickaxe, a Shovel) for
    /// as long as they hold it, and the hammer or cannon out for a moment after it was used. The local player's view has no meshes: the game is first person, and the node only
    /// marks where the feet are for the camera to sit on.
    /// </summary>
    public partial class PlayerView : Node3D
    {
        /// <summary>How long a weapon stays in the hand after its last use.</summary>
        private const float WeaponSeconds = 2.5f;

        /// <summary>True for the local player, whose body is not drawn.</summary>
        public bool Bodiless { get; private set; }

        private CharacterModel? _model;
        private Node3D? _held, _hammer, _cannon, _tool;
        private byte _toolItem;
        private SizedLabel3D? _nameTag;
        private bool _away;
        private Vector3 _last;
        private bool _placed;
        private float _speed, _weaponLeft;
        private uint _attackTick, _hurtTick;

        /// <summary>Whom this view shows.</summary>
        public ClientPlayer? Carrier;

        /// <summary>The name of the tool drawn in the hand ("Axe"); empty when none is.</summary>
        public string ToolInHand => _tool != null && _tool.Visible ? _tool.Name : "";

        /// <summary>What stands over the head right now; empty for the local player, who has no tag.</summary>
        public string NameTagText => _nameTag?.Text ?? "";

        /// <summary>The look the body is drawn in (doc 10 §8): uniform index | cap index &lt;&lt; 4 | style index &lt;&lt; 8.</summary>
        public ushort Look { get; private set; }

        /// <summary>The body of the carrier in place <paramref name="slot"/> wearing these; null or a default uniform is the team colour.</summary>
        public static CharacterModel Body(int slot, Sim.Content.CosmeticDef? uniform, Sim.Content.CosmeticDef? cap, Sim.Content.CosmeticDef? style) => Characters.Carrier(
            uniform?.Colour.Length > 0 ? new Color(uniform.Colour) : Palette.PlayerColour(slot),
            cap?.Colour.Length > 0 ? new Color(cap.Colour) : null,
            style != null ? ArtStyles.Of(style) : ArtStyle.Today);

        public void Setup(string playerName, int slot, bool local, ushort look = 0, Sim.Content.ContentDb? content = null)
        {
            Bodiless = local;
            Look = look;
            if (local) return;

            // The uniform's tint, else the colour of the carrier's place in the team; the cap's, else a shade darker.
            Sim.Content.CosmeticDef? Worn(Sim.Content.CosmeticKind kind, int index)
            {
                var list = content?.Cosmetics(kind);
                return list != null && index < list.Count ? list[index] : null;
            }
            _model = Body(slot, Worn(Sim.Content.CosmeticKind.Uniform, look & 0x0F), Worn(Sim.Content.CosmeticKind.Cap, look >> 4 & 0x0F), Worn(Sim.Content.CosmeticKind.Style, look >> 8 & 0x0F));
            AddChild(_model);
            // Yaw 0 faces −Z (the sim's convention and Godot's): the letter is held out in front.
            _held = WeaponModels.Letter();
            _held.Position = new Vector3(0.02f, _model.Hand.Position.Y - 0.02f, -0.12f);
            _held.Rotation = new Vector3(0.3f, 0f, 0f);
            _held.Visible = false;
            _model.ArmL.AddChild(_held);
            _hammer = WeaponModels.Hammer();
            // In the fist the handle points forward and a little along the arm; the cannon's barrel continues the arm.
            _hammer.Rotation = new Vector3(-2.1f, 0f, 0f);
            _hammer.Visible = false;
            _model.Hand.AddChild(_hammer);
            _cannon = WeaponModels.Cannon();
            _cannon.Rotation = new Vector3(-Mathf.Pi * 0.5f, 0f, 0f);
            _cannon.Visible = false;
            _model.Hand.AddChild(_cannon);

            _nameTag = new SizedLabel3D
            {
                Name = "NameTag",
                Text = playerName,
                Position = new Vector3(0f, 2.25f, 0f),
                FontSize = 48,
                PixelSize = 0.008f,
                OutlineSize = 8,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                // Who somebody is matters more than an address behind them.
                Rank = 2,
                // And up close, where the name would stand on the HUD's top lines, it is drawn under them.
                Slides = true,
            };
            AddChild(_nameTag);
        }

        /// <summary>Moves a drawn carrier to its interpolated pose and plays what the snapshots and events say it does.</summary>
        public void Show(ClientPlayer player, Vector3 position, float yaw, float delta, Sim.Content.ContentDb? content = null)
        {
            if (_model == null) return;
            if (player.HeldTool != _toolItem && content != null)
            {
                _toolItem = player.HeldTool;
                _tool?.QueueFree();
                _tool = _toolItem > 0 && _toolItem <= content.Items.Count ? WeaponModels.Tool(content.Items[_toolItem - 1].Id) : null;
                if (_tool != null)
                {
                    _tool.Name = content.Items[_toolItem - 1].Name;
                    _tool.Rotation = _hammer!.Rotation;
                    _model.Hand.AddChild(_tool);
                }
            }
            // A respawn is a jump, not a sprint across the map.
            float moved = _placed ? new Vector2(position.X - _last.X, position.Z - _last.Z).Length() : 0f;
            if (delta > 0f && moved < 3f) _speed = Mathf.Lerp(_speed, moved / delta, 1f - Mathf.Exp(-12f * delta));
            _last = position;
            _placed = true;
            Position = position;
            Rotation = new Vector3(0f, yaw, 0f);

            if (player.AttackTick != _attackTick)
            {
                _attackTick = player.AttackTick;
                _weaponLeft = WeaponSeconds;
                bool hammer = player.AttackWeapon == Weapon.Hammer;
                // A tool in the hand is what swings.
                _hammer!.Visible = hammer && _tool == null;
                _cannon!.Visible = !hammer;
                if (hammer) _model.Strike();
            }
            else if (_weaponLeft > 0f && (_weaponLeft -= delta) <= 0f) _hammer!.Visible = _cannon!.Visible = false;
            if (player.HurtTick != _hurtTick)
            {
                _hurtTick = player.HurtTick;
                _model.Flash();
            }
            // One who has lost their connection stands marked for as long as they may come back.
            if (player.Away != _away)
            {
                _away = player.Away;
                _nameTag!.Text = HudText.NameTag(player);
            }
            _model.Aiming = _cannon!.Visible;
            _model.Animate(delta, _speed, windup: false, down: player.Dead);
            _held!.Visible = player.HeldSlot > 0 && !player.Dead && _weaponLeft <= 0f && _tool == null;
            if (_tool != null) _tool.Visible = !player.Dead && !_cannon.Visible;
        }
    }
}
