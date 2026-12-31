using System.Collections.Generic;
using Godot;

namespace PerformativeMail.Client.InputHandling
{
    /// <summary>
    /// Default input map (doc 09 §4), registered at boot so the project file stays free of
    /// serialized input events. An action that already exists (defined in the project or rebound)
    /// is left alone.
    /// </summary>
    public static class InputActions
    {
        public const string MoveForward = "move_forward";
        public const string MoveBack = "move_back";
        public const string MoveLeft = "move_left";
        public const string MoveRight = "move_right";
        public const string Sprint = "sprint";
        public const string Jump = "jump";
        public const string Interact = "interact";
        public const string DeliverAll = "deliver_all";
        /// <summary>Inventory panel (doc 09 §4: Tab / pad Y); while Build mode is active, opens/closes the Build catalog instead.</summary>
        public const string Inventory = "inventory";
        /// <summary>Hold in Free-for-All match phases to show the live scoreboard overlay (Tab).</summary>
        public const string Scoreboard = "scoreboard";
        /// <summary>Inventory panel key during Free-for-All match phases where Tab holds the live scoreboard (I).</summary>
        public const string FfaInventory = "ffa_inventory";
        public const string Pause = "pause";
        /// <summary>Start the run / ready / continue. Doc 09 §4 has no key for it; R is Rotate and Enter is Chat there, so G ("go").</summary>
        public const string Go = "go";
        /// <summary>Turns the stack on the cursor a quarter (doc 09 §4: R).</summary>
        public const string Rotate = "rotate";
        /// <summary>The hammer: left mouse button, right trigger (the concept video's melee).</summary>
        public const string Attack = "attack";
        /// <summary>The mail cannon: right mouse button, left trigger.</summary>
        public const string AltAttack = "alt_attack";
        /// <summary>Uses the held consumable. Doc 09 §4 has no key for it and the mouse buttons are the weapons, so Q.</summary>
        public const string Use = "use";
        /// <summary>
        /// Puts the cards of the shop up or down without aiming at its counter: at the counter in
        /// Prep, anywhere at Payday. Doc 09 §4 has no key for it and B is Build mode there, so C.
        /// </summary>
        public const string Shop = "shop";

        /// <summary>Build mode and Build catalog (doc 09 §4: B / pad LB — enters Build mode + opens catalog; while open, closes catalog and leaves Build mode).</summary>
        public const string Build = "build";
        /// <summary>The next starting kit, in the Lobby. Doc 09 §4 has no key for it; K.</summary>
        public const string Kit = "kit";
        /// <summary>Host, Lobby: the next world, and a new seed for it. Doc 09 §4 has no keys for them; V and N.</summary>
        public const string World = "world", Seed = "seed";
        /// <summary>Host, Lobby: the next set of Postage Stamps (doc 01 §6). Doc 09 §4 has no key for it; T.</summary>
        public const string Stamps = "stamps";
        /// <summary>Host, Lobby: the stamp at the <see cref="Stamps"/> key's pointer on or off. Y.</summary>
        public const string StampToggle = "stamp_toggle";
        /// <summary>Host, Lobby: the practice run (doc 09 §6), the Daily Seed (doc 01 §5.3), Free-for-All, and Perk choice on or off. Doc 09 §4 has no keys for them; P, O, I, and L.</summary>
        public const string Practice = "practice", Daily = "daily", Ffa = "ffa", PerkChoice = "perk_choice";
        /// <summary>The Lobby's "How to play" card, and in a run the onboarding tip put away (doc 09 §6). Doc 09 §4 has no key for it; H.</summary>
        public const string Help = "help";
        /// <summary>Lobby: the next uniform, cap and carrier style open to the profile (doc 10 §8). Doc 09 §4 has no keys for them; U, J and /.</summary>
        public const string UniformLook = "look_uniform", CapLook = "look_cap", StyleLook = "look_style";
        /// <summary>The map overlay (doc 09 §4: M).</summary>
        public const string Map = "map";
        /// <summary>The map's filter chips while it is up (doc 09 §2.6 has no keys for them): Z Mail, X Routes, V Resources.</summary>
        public const string MapMail = "map_mail", MapRoutes = "map_routes", MapResources = "map_resources";
        /// <summary>A ping for the team (doc 09 §4: middle mouse, held for the wheel; RS click).</summary>
        public const string Ping = "ping";
        /// <summary>Hot reload of the content in a debug build (doc 07 §6: F6).</summary>
        public const string ReloadContent = "reload_content";

        private static readonly HashSet<string> Created = new HashSet<string>();

        public static void Register()
        {
            BindKey(MoveForward, Key.W);
            BindKey(MoveBack, Key.S);
            BindKey(MoveLeft, Key.A);
            BindKey(MoveRight, Key.D);
            BindKey(Sprint, Key.Shift);
            BindKey(Jump, Key.Space);
            BindKey(Interact, Key.E);
            BindKey(DeliverAll, Key.F);
            BindKey(Inventory, Key.Tab);
            BindKey(Scoreboard, Key.Tab);
            BindKey(FfaInventory, Key.I);
            BindKey(Pause, Key.Escape);
            BindKey(Go, Key.G);
            BindKey(Rotate, Key.R);
            BindKey(Use, Key.Q);
            BindKey(Shop, Key.C);
            BindKey(Build, Key.B);
            BindKey(Map, Key.M);
            BindKey(MapMail, Key.Z);
            BindKey(MapRoutes, Key.X);
            BindKey(MapResources, Key.V);
            BindKey(Kit, Key.K);
            BindKey(World, Key.V);
            BindKey(Seed, Key.N);
            BindKey(Stamps, Key.T);
            BindKey(StampToggle, Key.Y);
            BindKey(Practice, Key.P);
            BindKey(Daily, Key.O);
            BindKey(Ffa, Key.I);
            BindKey(PerkChoice, Key.L);
            BindKey(Help, Key.H);
            BindKey(UniformLook, Key.U);
            BindKey(CapLook, Key.J);
            BindKey(StyleLook, Key.Slash);
            BindKey(ReloadContent, Key.F6);
            BindMouse(Attack, MouseButton.Left);
            BindMouse(AltAttack, MouseButton.Right);
            BindMouse(Ping, MouseButton.Middle);

            BindAxis(MoveForward, JoyAxis.LeftY, -1f);
            BindAxis(MoveBack, JoyAxis.LeftY, 1f);
            BindAxis(MoveLeft, JoyAxis.LeftX, -1f);
            BindAxis(MoveRight, JoyAxis.LeftX, 1f);
            BindButton(Sprint, JoyButton.LeftStick);
            BindButton(Jump, JoyButton.A);
            BindButton(Interact, JoyButton.X);
            BindButton(Inventory, JoyButton.Y);
            BindButton(Pause, JoyButton.Start);
            BindButton(Go, JoyButton.Back);
            BindButton(Use, JoyButton.B);
            BindButton(Shop, JoyButton.DpadUp);
            BindButton(Build, JoyButton.LeftShoulder);
            BindButton(Rotate, JoyButton.RightShoulder);
            BindButton(Map, JoyButton.DpadDown);
            BindButton(Ping, JoyButton.RightStick);
            BindAxis(Attack, JoyAxis.TriggerRight, 1f);
            BindAxis(AltAttack, JoyAxis.TriggerLeft, 1f);
        }

        /// <summary>True if the action is ours to fill in.</summary>
        private static bool Ensure(string action)
        {
            if (Created.Contains(action)) return true;
            if (InputMap.HasAction(action)) return false;
            InputMap.AddAction(action, 0.3f);
            Created.Add(action);
            return true;
        }

        private static void BindKey(string action, Key key)
        {
            if (Ensure(action)) InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = key });
        }

        private static void BindMouse(string action, MouseButton button)
        {
            if (Ensure(action)) InputMap.ActionAddEvent(action, new InputEventMouseButton { ButtonIndex = button });
        }

        private static void BindAxis(string action, JoyAxis axis, float value)
        {
            if (Ensure(action)) InputMap.ActionAddEvent(action, new InputEventJoypadMotion { Axis = axis, AxisValue = value });
        }

        private static void BindButton(string action, JoyButton button)
        {
            if (Ensure(action)) InputMap.ActionAddEvent(action, new InputEventJoypadButton { ButtonIndex = button });
        }
    }
}
