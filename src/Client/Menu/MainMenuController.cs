using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using PerformativeMail.Client.Meta;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Net;

namespace PerformativeMail.Client.Menu
{
    public enum MainMenuView : byte
    {
        Home,
        Play,
        Profile,
        Perks,
        Settings,
        Credits,
        Connecting,
    }

    /// <summary>
    /// Godot-free state machine for the Main Menu (doc 09 §2.1): Play (Host Arcade, Join with
    /// validation, Free Play locked), Profile (name, stats, unlocked cosmetics), Perks (codex of
    /// every perk in content grouped by rarity, doc 09 §2.14), Settings (shared with the Pause
    /// Menu), Credits, Quit, and the version + protocol hash readout.
    /// </summary>
    public sealed class MainMenuController
    {
        public const int MaxDisplayNameLength = 24;

        private readonly ContentDb _content;
        private readonly MetaProfile _profile;
        private readonly IProfileStore _profileStore;
        private readonly int _defaultPort;
        private IReadOnlyList<PerkCodexGroup>? _perkCodexGroups;

        public MainMenuView View { get; private set; } = MainMenuView.Home;
        public string JoinInput { get; set; } = "";
        public string? JoinError { get; private set; }
        public string? StatusNotice { get; private set; }
        public string? ConnectingTo { get; private set; }
        public string? ProfileSaveProblem { get; private set; }

        public bool FreePlayLocked => true;
        public string FreePlayNote => "Locked in v1 build";
        public string VersionLine { get; }
        public MetaProfile Profile => _profile;
        public ContentDb Content => _content;
        public IReadOnlyList<PerkCodexGroup> PerkCodexGroups => _perkCodexGroups ??= PerkCodex.Build(_content);

        public event Action? HostArcadeRequested;
        public event Action<string, int>? JoinRequested;
        public event Action? CancelConnectRequested;
        public event Action? QuitRequested;
        public event Action? StateChanged;

        public MainMenuController(ContentDb content, MetaProfile profile, IProfileStore profileStore, int defaultPort = JoinAddress.DefaultPort)
        {
            _content = content;
            _profile = profile;
            _profileStore = profileStore;
            _defaultPort = defaultPort;
            VersionLine = FormatVersionLine(content);
        }

        public static string FormatVersionLine(ContentDb content) =>
            $"v1 ({Protocol.Version})   ·   protocol {Protocol.Hash(content):x8}";

        public void OpenPlay()
        {
            StatusNotice = null;
            View = MainMenuView.Play;
            StateChanged?.Invoke();
        }

        public void OpenProfile()
        {
            StatusNotice = null;
            View = MainMenuView.Profile;
            StateChanged?.Invoke();
        }

        public void OpenPerks()
        {
            StatusNotice = null;
            View = MainMenuView.Perks;
            StateChanged?.Invoke();
        }

        public void OpenSettings()
        {
            StatusNotice = null;
            View = MainMenuView.Settings;
            StateChanged?.Invoke();
        }

        public void OpenCredits()
        {
            StatusNotice = null;
            View = MainMenuView.Credits;
            StateChanged?.Invoke();
        }

        public void Back()
        {
            if (View == MainMenuView.Home) return;
            if (View == MainMenuView.Connecting)
            {
                CancelConnect();
                return;
            }
            JoinError = null;
            View = MainMenuView.Home;
            StateChanged?.Invoke();
        }

        public void HandleEscape()
        {
            if (View != MainMenuView.Home) Back();
        }

        public void RequestHostArcade()
        {
            JoinError = null;
            StatusNotice = null;
            HostArcadeRequested?.Invoke();
        }

        public bool TryRequestJoin(string? rawAddress)
        {
            JoinInput = rawAddress ?? "";
            if (!JoinAddress.TryParse(JoinInput, _defaultPort, out string host, out int port, out string? error))
            {
                JoinError = error;
                StateChanged?.Invoke();
                return false;
            }
            JoinError = null;
            StatusNotice = null;
            ConnectingTo = JoinAddress.Format(host, port);
            View = MainMenuView.Connecting;
            StateChanged?.Invoke();
            JoinRequested?.Invoke(host, port);
            return true;
        }

        public void CancelConnect()
        {
            if (View != MainMenuView.Connecting) return;
            ConnectingTo = null;
            View = MainMenuView.Play;
            StateChanged?.Invoke();
            CancelConnectRequested?.Invoke();
        }

        public void OnConnectionFailed(string reason)
        {
            ConnectingTo = null;
            JoinError = reason;
            View = MainMenuView.Play;
            StateChanged?.Invoke();
        }

        public void OnReturnedFromSession(string? notice = null)
        {
            ConnectingTo = null;
            JoinError = null;
            StatusNotice = notice;
            View = MainMenuView.Home;
            StateChanged?.Invoke();
        }

        public void RequestQuit() => QuitRequested?.Invoke();

        // --- Profile (name, rank/stats, existing cosmetics) --------------------------------------

        public int Rank => _profile.Rank(HudText.RankXpPerRank(_content));

        public string RankLine => HudText.Rank(_profile, HudText.RankXpPerRank(_content));

        public string StatsLine => string.Create(CultureInfo.InvariantCulture,
            $"Runs: {_profile.Runs}   ·   Wins: {_profile.Wins}   ·   Deliveries: {_profile.Deliveries}   ·   Best: {HudText.Gold(_profile.BestScore)}");

        public CosmeticDef CurrentUniform => FindWorn(_content.Uniforms, _profile.Uniform);
        public CosmeticDef CurrentCap => FindWorn(_content.Caps, _profile.Cap);

        public int OpenUniformCount => CountOpen(_content.Uniforms);
        public int OpenCapCount => CountOpen(_content.Caps);

        public bool TrySetDisplayName(string? raw, out string? error)
        {
            error = null;
            string name = raw?.Trim() ?? "";
            if (name.Length == 0)
            {
                error = "Display name cannot be empty";
                return false;
            }
            if (name.Length > MaxDisplayNameLength)
            {
                error = $"Display name can be at most {MaxDisplayNameLength} characters";
                return false;
            }
            for (int i = 0; i < name.Length; i++)
            {
                if (char.IsControl(name[i]))
                {
                    error = "Display name cannot contain control characters";
                    return false;
                }
            }
            _profile.DisplayName = name;
            SaveProfile();
            StateChanged?.Invoke();
            return true;
        }

        public bool CycleCosmetic(CosmeticKind kind, int step = 1)
        {
            var list = kind == CosmeticKind.Uniform ? _content.Uniforms : _content.Caps;
            int rank = Rank;
            int from = (kind == CosmeticKind.Uniform ? CurrentUniform : CurrentCap).Index;
            int dir = step < 0 ? -1 : 1;
            for (int i = 1; i < list.Count; i++)
            {
                int idx = ((from + dir * i) % list.Count + list.Count) % list.Count;
                var candidate = list[idx];
                if (!Looks.IsOpen(candidate, rank, _profile.Achievements)) continue;
                if (kind == CosmeticKind.Uniform) _profile.Uniform = candidate.Index == 0 ? "" : candidate.Id;
                else _profile.Cap = candidate.Index == 0 ? "" : candidate.Id;
                SaveProfile();
                StateChanged?.Invoke();
                return true;
            }
            return false;
        }

        private CosmeticDef FindWorn(IReadOnlyList<CosmeticDef> list, string id)
        {
            int rank = Rank;
            foreach (var c in list)
                if (c.Id == id && Looks.IsOpen(c, rank, _profile.Achievements)) return c;
            return list[0];
        }

        private int CountOpen(IReadOnlyList<CosmeticDef> list)
        {
            int rank = Rank, n = 0;
            foreach (var c in list)
                if (Looks.IsOpen(c, rank, _profile.Achievements)) n++;
            return n;
        }

        private void SaveProfile()
        {
            try
            {
                _profileStore.Write(_profile.ToJson());
                ProfileSaveProblem = null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                ProfileSaveProblem = e.Message;
            }
        }
    }
}
