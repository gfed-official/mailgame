using System;
using System.Collections.Generic;

namespace PerformativeMail.Client.Menu
{
    /// <summary>
    /// Decides whether the game boots into the Main Menu (doc 09 §2.1) or straight into a session.
    /// Every existing CLI flag and harness path bypasses the menu byte-for-byte; the menu appears
    /// only on a plain windowed launch with no flags, or when explicitly opted in with <c>--menu</c>.
    /// Headless and dedicated (<c>--server</c>) launches never show a menu.
    /// </summary>
    public static class LaunchPolicy
    {
        public const string MenuFlag = "--menu";

        public static bool ShouldShowMainMenu(IReadOnlyList<string> userArgs, bool isHeadless)
        {
            if (isHeadless) return false;
            int count = 0;
            bool hasMenu = false;
            for (int i = 0; i < userArgs.Count; i++)
            {
                string arg = userArgs[i];
                if (string.IsNullOrWhiteSpace(arg)) continue;
                count++;
                if (arg == "--server" || arg == "--smoke") return false;
                if (arg == MenuFlag) hasMenu = true;
            }
            return count == 0 || hasMenu;
        }

        /// <summary>True when <c>--menu</c> is paired with <c>--shots=DIR</c> in a windowed run to capture menu screenshots.</summary>
        public static bool ShouldRunMenuShots(IReadOnlyList<string> userArgs, bool isHeadless, string? shotsDir)
        {
            if (string.IsNullOrWhiteSpace(shotsDir) || !ShouldShowMainMenu(userArgs, isHeadless)) return false;
            for (int i = 0; i < userArgs.Count; i++)
                if (userArgs[i] == MenuFlag) return true;
            return false;
        }
    }
}
