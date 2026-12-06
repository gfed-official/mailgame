using System;
using System.Globalization;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Client.Menu
{
    public enum PauseMenuView : byte
    {
        Closed,
        Root,
        Settings,
        Invite,
        ConfirmLeave,
    }

    /// <summary>
    /// Godot-free state machine for the Pause Menu (doc 09 §2.12). Replaces the "Esc frees the mouse"
    /// stopgap: opening pauses the server ONLY in solo (<see cref="ClientWorld.CanPause"/>); in
    /// multiplayer it stays an overlay while the world keeps running. Confirming Leave disconnects
    /// through the existing <see cref="ClientRuntime.Disconnect"/> path so the server's 120 s grace
    /// and inventory-drop rules apply unchanged.
    /// </summary>
    public sealed class PauseMenuController : IDisposable
    {
        private readonly ClientRuntime _client;
        private readonly bool _isListenHost;
        private readonly Func<InviteInfo> _inviteProvider;
        private uint _pauseRequest;
        private bool _pauseOwned;
        private bool _disposed;

        public PauseMenuView View { get; private set; } = PauseMenuView.Closed;
        public bool IsOpen => View != PauseMenuView.Closed;

        /// <summary>True when this client is allowed to pause the server (solo host, no other seats held).</summary>
        public bool CanPauseWorld => _client.State == ClientState.Joined && _client.World != null && _client.World.CanPause;

        /// <summary>True when opening the pause menu should keep the server paused (solo only).</summary>
        public bool ShouldPauseWorld => IsOpen && CanPauseWorld;

        /// <summary>True when the server currently reports the world as paused.</summary>
        public bool WorldIsPaused => _client.World?.Paused == true;

        /// <summary>True during an active run (Prep / Delivery / Payday / Draft / Results / Generating).</summary>
        public bool InRun => _client.World != null && _client.World.Global.Phase != RunPhase.Lobby;

        public string HeaderTitle => WorldIsPaused ? HudText.PausedTitle : "PAUSE MENU";

        public string StatusLine
        {
            get
            {
                if (_client.State == ClientState.Disconnected) return "Host lost   ·   connection ended";
                if (WorldIsPaused) return "Game paused (solo)";
                if (!CanPauseWorld) return "Multiplayer   ·   world keeps running";
                return "Game paused (solo)";
            }
        }

        public string LeaveButtonLabel => InRun ? "Leave Run" : "Leave Lobby";

        public string LeaveConfirmTitle => InRun ? "Leave Run?" : "Leave Lobby?";

        public string LeaveConfirmBody
        {
            get
            {
                int grace = (int)Math.Round(_client.Content.Balance.GetDouble("disconnectGraceSeconds"));
                bool hostWithGuests = _isListenHost && _client.World != null && _client.World.Players.Count > 1;
                string hostLine = hostWithGuests ? "\nYou are hosting this session — leaving disconnects other players." : "";
                if (!InRun)
                    return "Leave the lobby and return to the main menu?" + hostLine;
                return string.Create(CultureInfo.InvariantCulture,
                    $"Leave the run and return to the main menu?\nYour carrier stays protected for {grace} s so you can rejoin. After {grace} s your inventory drops as a bag.") + hostLine;
            }
        }

        public InviteInfo CurrentInvite => _inviteProvider();

        public event Action? StateChanged;
        /// <summary>Raised after <see cref="ConfirmLeave"/> calls <see cref="ClientRuntime.Disconnect"/>.</summary>
        public event Action? LeftSession;

        public PauseMenuController(ClientRuntime client, bool isListenHost = false, Func<InviteInfo>? inviteProvider = null)
        {
            _client = client;
            _isListenHost = isListenHost;
            _inviteProvider = inviteProvider ?? (() => new InviteInfo("Not available", null, ""));
            _client.RequestCompleted += OnRequestCompleted;
        }

        private void OnRequestCompleted(SimRequest request, OpResult _)
        {
            if (request.RequestId == _pauseRequest) _pauseRequest = 0;
        }

        public void Open()
        {
            if (IsOpen) return;
            View = PauseMenuView.Root;
            _pauseOwned = true;
            SyncPause();
            StateChanged?.Invoke();
        }

        public void Close()
        {
            if (!IsOpen) return;
            View = PauseMenuView.Closed;
            SyncPause();
            StateChanged?.Invoke();
        }

        public void Resume() => Close();

        /// <summary>Esc opens the pause menu when closed, steps back from a subview, or resumes from Root.</summary>
        public void HandleEscape()
        {
            switch (View)
            {
                case PauseMenuView.Closed: Open(); break;
                case PauseMenuView.Root: Close(); break;
                default:
                    View = PauseMenuView.Root;
                    StateChanged?.Invoke();
                    break;
            }
        }

        public void OpenSettings()
        {
            if (!IsOpen) return;
            View = PauseMenuView.Settings;
            StateChanged?.Invoke();
        }

        public void OpenInvite()
        {
            if (!IsOpen) return;
            View = PauseMenuView.Invite;
            StateChanged?.Invoke();
        }

        public void RequestLeave()
        {
            if (!IsOpen) return;
            View = PauseMenuView.ConfirmLeave;
            StateChanged?.Invoke();
        }

        /// <summary>Cancels Leave: returns to the Pause Menu root with no disconnect or state change.</summary>
        public void CancelLeave()
        {
            if (View != PauseMenuView.ConfirmLeave) return;
            View = PauseMenuView.Root;
            StateChanged?.Invoke();
        }

        /// <summary>
        /// Confirms Leave: closes the menu, disconnects via the existing <see cref="ClientRuntime.Disconnect"/>
        /// path (triggering the server's 120 s disconnect grace during a run), and notifies the host shell.
        /// </summary>
        public bool ConfirmLeave()
        {
            if (View != PauseMenuView.ConfirmLeave) return false;
            View = PauseMenuView.Closed;
            _pauseOwned = false;
            _client.Disconnect();
            StateChanged?.Invoke();
            LeftSession?.Invoke();
            return true;
        }

        /// <summary>
        /// Synchronises solo server pause with menu visibility. Never requests a pause in multiplayer
        /// (when another player is connected or holding an away seat, <see cref="ClientWorld.CanPause"/> is false),
        /// and never undoes a pause that was not initiated by this menu.
        /// </summary>
        public void SyncPause()
        {
            var world = _client.World;
            if (_client.State != ClientState.Joined || world == null || _pauseRequest != 0) return;
            if (!IsOpen)
            {
                if (!_pauseOwned) return;
                if (!world.Paused) { _pauseOwned = false; return; }
                _pauseRequest = _client.SetPaused(false);
                return;
            }
            bool want = ShouldPauseWorld;
            if (want == world.Paused) return;
            if (want && !world.CanPause) return;
            _pauseOwned = true;
            _pauseRequest = _client.SetPaused(want);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _client.RequestCompleted -= OnRequestCompleted;
        }
    }
}
