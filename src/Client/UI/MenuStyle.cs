using Godot;
using PerformativeMail.Client.Presentation;

namespace PerformativeMail.Client.UI
{
    public enum MenuButtonTone : byte
    {
        Secondary,
        Primary,
        Danger,
        Locked,
    }

    /// <summary>
    /// Shared visual helpers for the Main Menu, Pause Menu, and Settings panel matching the game's
    /// warm kraft/postal HUD palette (<c>content/ui/theme.tres</c>, <see cref="UiTheme"/>, <see cref="Palette"/>).
    /// Uses only StyleBoxes and filled rects (no DrawLine/DrawPolyline, ADR-0018/0019).
    /// </summary>
    internal static class MenuStyle
    {
        public static readonly Color Cream = new Color("f6f0e4");
        public static readonly Color Muted = new Color(0.92f, 0.88f, 0.80f, 0.72f);
        public static readonly Color CardBack = new Color(0.29f, 0.21f, 0.14f, 0.96f);
        public static readonly Color InsetBack = new Color(0.11f, 0.08f, 0.06f, 0.92f);
        public static readonly Color TanRim = new Color(0.79f, 0.65f, 0.42f, 0.85f);
        public static readonly Color SoftRim = new Color(0.54f, 0.45f, 0.31f, 0.85f);
        public static readonly Color Scrim = new Color(0.05f, 0.04f, 0.03f, 0.58f);

        private static readonly Color PrimaryBg = new Color("b83c2c");
        private static readonly Color PrimaryHover = new Color("d14c3a");
        private static readonly Color PrimaryPressed = new Color("8c2b1e");
        private static readonly Color SecondaryHover = new Color(0.38f, 0.28f, 0.19f, 1.0f);
        private static readonly Color SecondaryPressed = new Color(0.19f, 0.13f, 0.09f, 1.0f);
        private static readonly Color DangerBg = new Color("8f2924");
        private static readonly Color DangerHover = new Color("b0342d");
        private static readonly Color DangerPressed = new Color("691c18");
        private static readonly Color LockedBg = new Color(0.16f, 0.13f, 0.10f, 0.72f);

        public static Button MakeButton(string name, string text, MenuButtonTone tone = MenuButtonTone.Secondary, int fontSize = 18, float minHeight = 42f)
        {
            var button = new Button
            {
                Name = name,
                Text = text,
                FocusMode = Control.FocusModeEnum.None,
                CustomMinimumSize = new Vector2(0f, minHeight),
                MouseDefaultCursorShape = tone == MenuButtonTone.Locked ? Control.CursorShape.Arrow : Control.CursorShape.PointingHand,
                Disabled = tone == MenuButtonTone.Locked,
            };
            button.AddThemeFontSizeOverride("font_size", fontSize);
            if (UiTheme.DisplayFont != null && (tone == MenuButtonTone.Primary || fontSize >= 18))
                button.AddThemeFontOverride("font", UiTheme.DisplayFont);

            Color bg, hover, pressed, border, hoverBorder;
            switch (tone)
            {
                case MenuButtonTone.Primary:
                    bg = PrimaryBg; hover = PrimaryHover; pressed = PrimaryPressed;
                    border = Palette.Gold; hoverBorder = Cream;
                    break;
                case MenuButtonTone.Danger:
                    bg = DangerBg; hover = DangerHover; pressed = DangerPressed;
                    border = Palette.Mismatch; hoverBorder = Cream;
                    break;
                case MenuButtonTone.Locked:
                    bg = LockedBg; hover = LockedBg; pressed = LockedBg;
                    border = new Color(SoftRim, 0.45f); hoverBorder = border;
                    break;
                default:
                    bg = CardBack; hover = SecondaryHover; pressed = SecondaryPressed;
                    border = SoftRim; hoverBorder = Palette.Amber;
                    break;
            }

            button.AddThemeStyleboxOverride("normal", ButtonBox(bg, border, tone == MenuButtonTone.Primary ? 2 : 1));
            button.AddThemeStyleboxOverride("hover", ButtonBox(hover, hoverBorder, 2));
            button.AddThemeStyleboxOverride("pressed", ButtonBox(pressed, hoverBorder, 2));
            button.AddThemeStyleboxOverride("disabled", ButtonBox(LockedBg, new Color(SoftRim, 0.4f), 1));
            button.AddThemeColorOverride("font_color", Cream);
            button.AddThemeColorOverride("font_hover_color", Colors.White);
            button.AddThemeColorOverride("font_pressed_color", Cream);
            button.AddThemeColorOverride("font_disabled_color", new Color(Cream, 0.45f));
            return button;
        }

        public static LineEdit MakeLineEdit(string name, string placeholder, int maxLength = 64)
        {
            var edit = new LineEdit
            {
                Name = name,
                PlaceholderText = placeholder,
                MaxLength = maxLength,
                CustomMinimumSize = new Vector2(0f, 38f),
                FocusMode = Control.FocusModeEnum.Click,
            };
            edit.AddThemeFontSizeOverride("font_size", 16);
            edit.AddThemeStyleboxOverride("normal", FieldBox(InsetBack, SoftRim, 1));
            edit.AddThemeStyleboxOverride("focus", FieldBox(InsetBack, Palette.Amber, 2));
            edit.AddThemeColorOverride("font_color", Cream);
            edit.AddThemeColorOverride("font_placeholder_color", new Color(Cream, 0.42f));
            edit.AddThemeColorOverride("caret_color", Palette.Gold);
            return edit;
        }

        public static HSlider MakeSlider(string name, double min, double max, double step)
        {
            var slider = new HSlider
            {
                Name = name,
                MinValue = min,
                MaxValue = max,
                Step = step,
                FocusMode = Control.FocusModeEnum.None,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                CustomMinimumSize = new Vector2(180f, 24f),
            };
            var track = new StyleBoxFlat { BgColor = InsetBack, BorderColor = SoftRim, AntiAliasing = true };
            track.SetCornerRadiusAll(4);
            track.SetBorderWidthAll(1);
            track.ContentMarginTop = track.ContentMarginBottom = 5f;
            var fill = new StyleBoxFlat { BgColor = Palette.Amber, AntiAliasing = true };
            fill.SetCornerRadiusAll(4);
            fill.ContentMarginTop = fill.ContentMarginBottom = 5f;
            slider.AddThemeStyleboxOverride("slider", track);
            slider.AddThemeStyleboxOverride("grabber_area", fill);
            slider.AddThemeStyleboxOverride("grabber_area_highlight", fill);
            return slider;
        }

        public static PanelContainer MakeInsetBox(string name, Color? border = null)
        {
            var panel = new PanelContainer { Name = name };
            var box = new StyleBoxFlat { BgColor = InsetBack, BorderColor = border ?? SoftRim, AntiAliasing = true };
            box.SetCornerRadiusAll(8);
            box.SetBorderWidthAll(1);
            box.ContentMarginLeft = box.ContentMarginRight = 14f;
            box.ContentMarginTop = box.ContentMarginBottom = 10f;
            panel.AddThemeStyleboxOverride("panel", box);
            return panel;
        }

        public static PanelContainer MakeBadge(string name, string text, Color colour, out Label label)
        {
            var panel = new PanelContainer
            {
                Name = name,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            };
            var box = new StyleBoxFlat { BgColor = new Color(colour, 0.16f), BorderColor = new Color(colour, 0.78f), AntiAliasing = true };
            box.SetCornerRadiusAll(6);
            box.SetBorderWidthAll(1);
            box.ContentMarginLeft = box.ContentMarginRight = 10f;
            box.ContentMarginTop = box.ContentMarginBottom = 3f;
            panel.AddThemeStyleboxOverride("panel", box);
            label = Hud.MakeLabel("Text", 13, HorizontalAlignment.Center);
            label.Text = text;
            label.Modulate = colour;
            panel.AddChild(label);
            return panel;
        }

        public static ColorRect MakeDivider(string name = "Divider") => new ColorRect
        {
            Name = name,
            Color = new Color(TanRim, 0.35f),
            CustomMinimumSize = new Vector2(0f, 2f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };

        private static StyleBoxFlat ButtonBox(Color bg, Color border, int borderWidth)
        {
            var box = new StyleBoxFlat { BgColor = bg, BorderColor = border, AntiAliasing = true };
            box.SetCornerRadiusAll(8);
            box.SetBorderWidthAll(borderWidth);
            box.ContentMarginLeft = box.ContentMarginRight = 18f;
            box.ContentMarginTop = box.ContentMarginBottom = 8f;
            return box;
        }

        private static StyleBoxFlat FieldBox(Color bg, Color border, int borderWidth)
        {
            var box = new StyleBoxFlat { BgColor = bg, BorderColor = border, AntiAliasing = true };
            box.SetCornerRadiusAll(6);
            box.SetBorderWidthAll(borderWidth);
            box.ContentMarginLeft = box.ContentMarginRight = 12f;
            box.ContentMarginTop = box.ContentMarginBottom = 6f;
            return box;
        }
    }
}
