using System.Collections.Generic;
using System.IO;
using Godot;

namespace PerformativeMail.App
{
    /// <summary>Shared scaffolding (failures, screenshots, host/guest signal files, verdict exit) for flag-gated shot drivers.</summary>
    public abstract partial class ShotDriverBase : Node
    {
        public string? ShotDir;
        public int WaitPlayers = 1;
        public bool Guest;

        protected GameSession _session = null!;
        protected GameScreen _screen = null!;
        protected readonly List<string> _failures = new List<string>();
        private readonly HashSet<string> _savedShots = new HashSet<string>();

        protected abstract string Tag { get; }

        public virtual void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            EnsureShotDir();
        }

        protected void EnsureShotDir()
        {
            if (!string.IsNullOrWhiteSpace(ShotDir)) DirAccess.MakeDirRecursiveAbsolute(ShotDir);
        }

        protected void Check(bool ok, string failure)
        {
            if (!ok) _failures.Add(failure);
        }

        protected string SignalPath(string name) =>
            Path.Combine(string.IsNullOrWhiteSpace(ShotDir) ? "/tmp" : ShotDir, name);

        protected void WriteSignal(string name, string content = "ok") =>
            File.WriteAllText(SignalPath(name), content);

        protected bool HasSignal(string name) => File.Exists(SignalPath(name));

        protected void ClearSignals(params string[] names)
        {
            if (Guest) return;
            foreach (string name in names)
            {
                string path = SignalPath(name);
                try { if (File.Exists(path)) File.Delete(path); }
                catch (IOException) { }
            }
        }

        protected void SaveShot(string name, Rect2I? crop = null)
        {
            if (string.IsNullOrWhiteSpace(ShotDir)) return;
            EnsureShotDir();
            string path = Path.Combine(ShotDir, name + ".png");
            string? cropPath = crop.HasValue ? Path.Combine(ShotDir, name + "-crop.png") : null;
            if (DisplayServer.GetName() == "headless")
            {
                GD.Print($"[{Tag}] headless (no PNG rendered): {path}");
                return;
            }
            Harness.SaveFrame(this, path, crop, cropPath);
            GD.Print($"[{Tag}] saved {path}" + (cropPath != null ? $" (+ {cropPath})" : ""));
        }

        protected void SaveShotOnce(string name)
        {
            if (_savedShots.Add(name)) SaveShot(name);
        }

        protected void Finish(string? ok = null, string? fail = null, double delaySeconds = 0.0)
        {
            ok ??= Guest ? "GUEST OK" : "SHOTS OK";
            fail ??= Guest ? "GUEST FAIL: " : "SHOTS FAIL: ";
            Harness.Finish(this, _failures, ok: ok, fail: fail, delaySeconds: delaySeconds);
        }
    }
}
