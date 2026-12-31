using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Client.Menu;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.App
{
    /// <summary>
    /// Triggered only by the explicit opt-in <c>--menu --shots=DIR</c> launch (never by existing harnesses).
    /// Walks through every Main Menu and Pause Menu screen, verifies <see cref="FontCheck.MissingGlyphs"/>
    /// and the solo pause rule, saves PNGs via <see cref="Harness.SaveFrame"/>, and exits with "SHOTS OK".
    /// </summary>
    public partial class MenuShotDriver : Node
    {
        private enum Step
        {
            MainHome,
            MainPlay,
            MainProfile,
            MainSettings,
            MainCredits,
            LaunchHost,
            WaitJoin,
            StartRun,
            WaitDelivery,
            PauseRoot,
            PauseInvite,
            PauseSettings,
            PauseRestart,
            PauseLeave,
            ConfirmLeave,
            VerifyReturned,
            Done,
        }

        private const int SettleFrames = 4;

        private string _shotDir = "";
        private MainMenuController _mainController = null!;
        private MainMenuPanel _mainPanel = null!;
        private Func<GameSession?> _sessionOf = null!;
        private Func<GameScreen?> _screenOf = null!;

        private readonly List<string> _failures = new List<string>();
        private Step _step = Step.MainHome;
        private int _frames;
        private uint _pausedTick;

        public void Setup(string shotDir, MainMenuController mainController, MainMenuPanel mainPanel,
            Func<GameSession?> sessionOf, Func<GameScreen?> screenOf)
        {
            _shotDir = shotDir;
            _mainController = mainController;
            _mainPanel = mainPanel;
            _sessionOf = sessionOf;
            _screenOf = screenOf;
            DirAccess.MakeDirRecursiveAbsolute(_shotDir);
            GD.Print($"[menu-shots] capturing Main Menu and Pause Menu into {_shotDir}");
        }

        private void Check(bool ok, string failure)
        {
            if (!ok) _failures.Add(failure);
        }

        private void Advance(Step next)
        {
            _step = next;
            _frames = 0;
        }

        private void CheckGlyphs(Node root, string screenName)
        {
            string missing = FontCheck.MissingGlyphs(root);
            Check(missing.Length == 0, $"{screenName}: missing glyphs \"{missing}\"");
        }

        private void SaveShot(string fileName)
        {
            string path = $"{_shotDir}/{fileName}.png";
            Harness.SaveFrame(this, path);
            GD.Print($"[menu-shots] saved {path}");
        }

        public override void _Process(double delta)
        {
            if (_step == Step.Done) return;
            _frames++;

            switch (_step)
            {
                case Step.MainHome:
                    if (_frames == SettleFrames)
                    {
                        Check(_mainPanel.Visible && _mainController.View == MainMenuView.Home, "main menu home is not visible");
                        CheckGlyphs(_mainPanel, "main-menu-home");
                        SaveShot("01-main-menu-home");
                    }
                    else if (_frames == SettleFrames + 1)
                    {
                        _mainController.OpenPlay();
                        _mainPanel.SetJoinPreviewText("192.168.1.20:24565");
                        Advance(Step.MainPlay);
                    }
                    return;

                case Step.MainPlay:
                    if (_frames == SettleFrames)
                    {
                        Check(_mainController.View == MainMenuView.Play, "main menu Play view did not open");
                        CheckGlyphs(_mainPanel, "main-menu-play");
                        SaveShot("02-main-menu-play");
                    }
                    else if (_frames == SettleFrames + 1)
                    {
                        _mainController.OpenProfile();
                        Advance(Step.MainProfile);
                    }
                    return;

                case Step.MainProfile:
                    if (_frames == SettleFrames)
                    {
                        Check(_mainController.View == MainMenuView.Profile, "main menu Profile view did not open");
                        CheckGlyphs(_mainPanel, "main-menu-profile");
                        SaveShot("03-main-menu-profile");
                    }
                    else if (_frames == SettleFrames + 1)
                    {
                        _mainController.OpenSettings();
                        Advance(Step.MainSettings);
                    }
                    return;

                case Step.MainSettings:
                    if (_frames == SettleFrames)
                    {
                        Check(_mainController.View == MainMenuView.Settings, "main menu Settings view did not open");
                        CheckGlyphs(_mainPanel, "main-menu-settings");
                        SaveShot("04-main-menu-settings");
                    }
                    else if (_frames == SettleFrames + 1)
                    {
                        _mainController.OpenCredits();
                        Advance(Step.MainCredits);
                    }
                    return;

                case Step.MainCredits:
                    if (_frames == SettleFrames)
                    {
                        Check(_mainController.View == MainMenuView.Credits, "main menu Credits view did not open");
                        CheckGlyphs(_mainPanel, "main-menu-credits");
                        SaveShot("04a-main-menu-credits");
                    }
                    else if (_frames == SettleFrames + 1)
                    {
                        _mainController.Back();
                        Advance(Step.LaunchHost);
                    }
                    return;

                case Step.LaunchHost:
                    if (_frames < 2) return;
                    _mainController.RequestHostArcade();
                    Advance(Step.WaitJoin);
                    return;

                case Step.WaitJoin:
                {
                    var session = _sessionOf();
                    var screen = _screenOf();
                    if (session == null || screen == null || !session.HasJoined)
                    {
                        if (_frames > 240) FinishWithError("timed out waiting for hosted session to join");
                        return;
                    }
                    session.FixedTicksPerFrame = 3;
                    Check(!_mainPanel.Visible, "main menu stayed visible after hosting");
                    Advance(Step.StartRun);
                    return;
                }

                case Step.StartRun:
                {
                    var session = _sessionOf()!;
                    var world = session.Client.World!;
                    if (_frames == 2 && world.Global.Phase == RunPhase.Lobby) session.Client.PressGo();
                    if (world.Global.Phase == RunPhase.Prep && !world.LocalReady) session.Client.PressGo();
                    if (world.Global.Phase == RunPhase.Delivery)
                    {
                        Advance(Step.WaitDelivery);
                        return;
                    }
                    if (_frames > 240) FinishWithError($"did not reach Delivery ({world.Global.Phase})");
                    return;
                }

                case Step.WaitDelivery:
                {
                    if (_frames < 8) return;
                    var screen = _screenOf()!;
                    var pause = screen.PauseController!;
                    pause.Open();
                    Advance(Step.PauseRoot);
                    return;
                }

                case Step.PauseRoot:
                {
                    var session = _sessionOf()!;
                    var screen = _screenOf()!;
                    var pause = screen.PauseController!;
                    if (_frames == 6)
                    {
                        Check(pause.IsOpen && screen.PauseMenu!.Visible, "pause menu did not open");
                        Check(session.Server!.World.Paused && session.Client.World!.Paused, "solo pause menu did not pause the server");
                        _pausedTick = session.Server.World.Tick;
                    }
                    else if (_frames == 12)
                    {
                        Check(session.Server!.World.Tick == _pausedTick, $"solo server tick moved from {_pausedTick} to {session.Server.World.Tick} while paused");
                        CheckGlyphs(screen.PauseMenu!, "pause-menu-root");
                        SaveShot("05-pause-menu");
                    }
                    else if (_frames == 13)
                    {
                        pause.OpenInvite();
                        Advance(Step.PauseInvite);
                    }
                    return;
                }

                case Step.PauseInvite:
                {
                    var screen = _screenOf()!;
                    if (_frames == SettleFrames)
                    {
                        CheckGlyphs(screen.PauseMenu!, "pause-menu-invite");
                        SaveShot("06-pause-menu-invite");
                    }
                    else if (_frames == SettleFrames + 1)
                    {
                        screen.PauseController!.HandleEscape();
                        screen.PauseController.OpenSettings();
                        Advance(Step.PauseSettings);
                    }
                    return;
                }

                case Step.PauseSettings:
                {
                    var screen = _screenOf()!;
                    if (_frames == SettleFrames)
                    {
                        CheckGlyphs(screen.PauseMenu!, "pause-menu-settings");
                        SaveShot("07-pause-menu-settings");
                    }
                    else if (_frames == SettleFrames + 1)
                    {
                        screen.PauseController!.HandleEscape();
                        Check(screen.PauseController.CanRestart, "the solo host cannot restart a run from the pause menu");
                        screen.PauseController.RequestRestart();
                        Advance(Step.PauseRestart);
                    }
                    return;
                }

                case Step.PauseRestart:
                {
                    var screen = _screenOf()!;
                    if (_frames == SettleFrames)
                    {
                        Check(screen.PauseController!.View == PauseMenuView.ConfirmRestart, "Restart confirmation did not open");
                        CheckGlyphs(screen.PauseMenu!, "pause-menu-restart");
                        SaveShot("08a-pause-menu-restart");
                    }
                    else if (_frames == SettleFrames + 1)
                    {
                        screen.PauseController!.CancelRestart();
                        screen.PauseController.RequestLeave();
                        Advance(Step.PauseLeave);
                    }
                    return;
                }

                case Step.PauseLeave:
                {
                    var screen = _screenOf()!;
                    if (_frames == SettleFrames)
                    {
                        Check(screen.PauseController!.View == PauseMenuView.ConfirmLeave, "Leave confirmation did not open");
                        CheckGlyphs(screen.PauseMenu!, "pause-menu-leave");
                        SaveShot("08-pause-menu-leave");
                    }
                    else if (_frames == SettleFrames + 1)
                    {
                        Advance(Step.ConfirmLeave);
                    }
                    return;
                }

                case Step.ConfirmLeave:
                {
                    if (_frames < 3) return;
                    var screen = _screenOf()!;
                    Check(screen.PauseController!.ConfirmLeave(), "ConfirmLeave returned false");
                    Advance(Step.VerifyReturned);
                    return;
                }

                case Step.VerifyReturned:
                {
                    if (_frames < 4) return;
                    Check(_mainPanel.Visible && _mainController.View == MainMenuView.Home, "leaving did not return to Main Menu home");
                    Check(_sessionOf() == null && _screenOf() == null, "leaving did not tear down the active session");
                    _step = Step.Done;
                    Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ", delaySeconds: 0.15);
                    return;
                }
            }
        }

        private void FinishWithError(string message)
        {
            _failures.Add(message);
            _step = Step.Done;
            Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
        }
    }
}
