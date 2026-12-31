using PerformativeMail.Client.Menu;

namespace PerformativeMail.Client
{
    public enum EscapeAction : byte
    {
        None,
        PauseMenuBack,
        ClosePerkChooser,
        CloseBuildCatalog,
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
        /// on screen (host only, not obscured by inventory/shop/map/build catalog/perk chooser/pause menu).
        /// </summary>
        public static bool IsDismissableSummaryActive(
            ClientWorld? world,
            bool inventoryOrShopOpen,
            bool mapOpen,
            bool pauseMenuOpen,
            bool buildCatalogOpen = false,
            bool perkChooserOpen = false)
        {
            if (world == null || pauseMenuOpen || perkChooserOpen || buildCatalogOpen || inventoryOrShopOpen || mapOpen) return false;
            return world.CanDismissSummary;
        }

        /// <summary>
        /// Whether <see cref="MouseCapture.SetPanelOpen"/> should be true this frame:
        /// inventory/chest/shop/filters, the Perk chooser, the Build catalog, the Pause Menu, or a
        /// host-dismissable Payday / Results summary card.
        /// </summary>
        public static bool ShouldPanelHoldMouse(
            ClientWorld? world,
            bool inventoryOrShopOpen,
            bool pauseMenuOpen,
            bool buildCatalogOpen = false,
            bool perkChooserOpen = false)
        {
            if (inventoryOrShopOpen || pauseMenuOpen || buildCatalogOpen || perkChooserOpen) return true;
            if (world == null) return false;
            return world.CanDismissSummary || world.ExitVoteVisible;
        }

        /// <summary>
        /// Priority order for Esc:
        /// 1. Open Pause Menu -> step back / close Pause Menu.
        /// 2. Open Perk chooser -> cancel Perk chooser (leaving the drop on the ground).
        /// 3. Open Build catalog -> close Build catalog (staying in Build mode).
        /// 4. Open Inventory / Container / Shop / Filters -> close overlay.
        /// 5. Open Map -> close Map.
        /// 6. Active Build mode -> leave Build mode.
        /// 7. Host-dismissable Payday / Results summary -> dismiss summary (do NOT open Pause Menu).
        /// 8. Otherwise -> open Pause Menu.
        /// </summary>
        public static EscapeAction ResolveEscape(
            ClientWorld? world,
            bool pauseMenuOpen,
            bool inventoryOrShopOpen,
            bool mapOpen,
            bool buildActive,
            bool buildCatalogOpen = false,
            bool perkChooserOpen = false)
        {
            if (pauseMenuOpen) return EscapeAction.PauseMenuBack;
            if (perkChooserOpen) return EscapeAction.ClosePerkChooser;
            if (buildCatalogOpen) return EscapeAction.CloseBuildCatalog;
            if (inventoryOrShopOpen) return EscapeAction.CloseOverlay;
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
            bool mapOpen,
            bool buildActive,
            out uint dismissRequestId,
            bool buildCatalogOpen = false,
            bool perkChooserOpen = false)
        {
            dismissRequestId = 0;
            var action = ResolveEscape(
                client.World,
                pauseMenu?.IsOpen == true,
                inventoryOrShopOpen,
                mapOpen,
                buildActive,
                buildCatalogOpen,
                perkChooserOpen);
            switch (action)
            {
                case EscapeAction.PauseMenuBack:
                case EscapeAction.OpenPauseMenu:
                    pauseMenu?.HandleEscape();
                    break;
                case EscapeAction.ClosePerkChooser:
                    client.CancelPerkChoice();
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
            out uint requestId,
            bool buildCatalogOpen = false,
            bool perkChooserOpen = false)
        {
            requestId = 0;
            if (!IsDismissableSummaryActive(client.World, inventoryOrShopOpen, mapOpen, pauseMenuOpen, buildCatalogOpen, perkChooserOpen))
                return false;
            requestId = client.DismissSummary();
            return true;
        }
    }
}
