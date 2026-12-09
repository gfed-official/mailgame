using PerformativeMail.Client.Menu;

namespace PerformativeMail.Client
{
    public enum EscapeAction : byte
    {
        None,
        PauseMenuBack,
        CloseOverlay,
        CloseMap,
        LeaveBuild,
        DismissSummary,
        OpenPauseMenu,
    }

    /// <summary>
    /// Godot-free cursor/panel and Esc/Enter/Space input routing policy for the Payday and Results
    /// summary cards. Keeps the cursor visible and clickable while a host-dismissable summary is up,
    /// routes Esc to close the summary instead of opening the Pause Menu (and returns Esc to Pause
    /// once the summary is gone), and routes Enter/Space to dismiss instead of chat/jump.
    /// </summary>
    public static class SummaryDismissPolicy
    {
        /// <summary>
        /// True while a Payday or Results summary card that the local player can dismiss is actively
        /// on screen (host only, not obscured by inventory/shop/map/pause menu).
        /// </summary>
        public static bool IsDismissableSummaryActive(
            ClientWorld? world,
            bool inventoryOrShopOpen,
            bool mapOpen,
            bool pauseMenuOpen)
        {
            if (world == null || pauseMenuOpen || inventoryOrShopOpen || mapOpen) return false;
            return world.CanDismissSummary;
        }

        /// <summary>
        /// Whether <see cref="MouseCapture.SetPanelOpen"/> should be true this frame:
        /// inventory/chest/shop/filters, the Draft while picking, the Pause Menu, or a
        /// host-dismissable Payday / Results summary card.
        /// </summary>
        public static bool ShouldPanelHoldMouse(
            ClientWorld? world,
            bool inventoryOrShopOpen,
            bool draftAside,
            bool pauseMenuOpen)
        {
            if (inventoryOrShopOpen || pauseMenuOpen) return true;
            if (world == null) return false;
            if (world.ChoosingCard && !draftAside) return true;
            return world.CanDismissSummary;
        }

        /// <summary>
        /// Priority order for Esc:
        /// 1. Open Pause Menu -> step back / close Pause Menu.
        /// 2. Open Inventory / Container / Shop / Filters / active Draft -> close overlay.
        /// 3. Open Map -> close Map.
        /// 4. Active Build mode -> leave Build mode.
        /// 5. Host-dismissable Payday / Results summary -> dismiss summary (do NOT open Pause Menu).
        /// 6. Otherwise -> open Pause Menu.
        /// </summary>
        public static EscapeAction ResolveEscape(
            ClientWorld? world,
            bool pauseMenuOpen,
            bool inventoryOrShopOpen,
            bool draftChoosingActive,
            bool mapOpen,
            bool buildActive)
        {
            if (pauseMenuOpen) return EscapeAction.PauseMenuBack;
            if (inventoryOrShopOpen || draftChoosingActive) return EscapeAction.CloseOverlay;
            if (mapOpen) return EscapeAction.CloseMap;
            if (buildActive) return EscapeAction.LeaveBuild;
            if (world != null && world.CanDismissSummary) return EscapeAction.DismissSummary;
            return EscapeAction.OpenPauseMenu;
        }

        /// <summary>
        /// Applies <see cref="ResolveEscape"/> to <paramref name="client"/> and
        /// <paramref name="pauseMenu"/> (Godot-free execution path shared by tests and input wiring).
        /// </summary>
        public static EscapeAction HandleEscape(
            ClientRuntime client,
            PauseMenuController? pauseMenu,
            bool inventoryOrShopOpen,
            bool draftChoosingActive,
            bool mapOpen,
            bool buildActive,
            out uint dismissRequestId)
        {
            dismissRequestId = 0;
            var action = ResolveEscape(
                client.World,
                pauseMenu?.IsOpen == true,
                inventoryOrShopOpen,
                draftChoosingActive,
                mapOpen,
                buildActive);
            switch (action)
            {
                case EscapeAction.PauseMenuBack:
                case EscapeAction.OpenPauseMenu:
                    pauseMenu?.HandleEscape();
                    break;
                case EscapeAction.DismissSummary:
                    dismissRequestId = client.DismissSummary();
                    break;
            }
            return action;
        }

        /// <summary>
        /// Handles Enter or Space while a host-dismissable summary card is actively showing.
        /// Returns true when the key belongs to the summary (suppressing chat / jump).
        /// </summary>
        public static bool TryHandleSummaryConfirmKey(
            ClientRuntime client,
            bool pauseMenuOpen,
            bool inventoryOrShopOpen,
            bool mapOpen,
            out uint requestId)
        {
            requestId = 0;
            if (!IsDismissableSummaryActive(client.World, inventoryOrShopOpen, mapOpen, pauseMenuOpen))
                return false;
            requestId = client.DismissSummary();
            return true;
        }
    }
}
