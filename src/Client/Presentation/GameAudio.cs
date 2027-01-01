using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Client.Audio;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Inventory;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// Plays what <see cref="MusicDirector"/> and <see cref="SoundDirector"/> decide (doc 13). Lives beside the
    /// screen, so the songs carry on when the island is replaced, and menus have their clicks without a session.
    /// </summary>
    public partial class GameAudio : Node
    {
        public const string MusicBus = "Music", EffectsBus = "Sfx";
        private const string Folder = "res://assets/audio/";
        /// <summary>Every music file opens this long before its first beat.</summary>
        private const double PreRoll = MusicDirector.Lookahead;
        /// <summary>The music sits under the effects even with both sliders full.</summary>
        private const float MusicBase = 0.5f;
        private const double FadeOut = 0.15, FadeOutAlone = 1.2;
        /// <summary>A song comes up just before its beat, so the beat itself is whole.</summary>
        private const double FadeInBefore = 0.02;
        private const float HeardAt = 9f, HeardWithin = 65f;

        private sealed class Voice
        {
            public AudioStreamPlayer Player = null!;
            /// <summary>Seconds until it is let up; then it is at full, until <see cref="Leaving"/>.</summary>
            public double Wait;
            public bool Leaving;
            public double LeaveIn, FadeSeconds;
            public float Level;
        }

        private readonly MusicDirector _music = new MusicDirector();
        private SoundDirector _sounds = null!;
        private readonly Voice[] _voices = new Voice[3];
        private Voice? _voice;
        private readonly Dictionary<MusicTrack, AudioStream> _tracks = new Dictionary<MusicTrack, AudioStream>();
        private readonly Dictionary<string, AudioStream[]> _effects = new Dictionary<string, AudioStream[]>();
        private readonly AudioStreamPlayer[] _near = new AudioStreamPlayer[14];
        private readonly AudioStreamPlayer3D[] _far = new AudioStreamPlayer3D[18];
        private int _nextNear, _nextFar;
        private readonly Dictionary<string, AudioStreamPlayer> _rides = new Dictionary<string, AudioStreamPlayer>();
        private AudioStreamPlayer3D _belt = null!;
        private readonly List<(double At, SoundCue Cue)> _waiting = new List<(double, SoundCue)>();
        private double _now, _dipUntil;
        private float _dipTo = 1f, _dip = 1f;

        private ClientRuntime? _client;
        private Func<int>? _pages;
        private int _pagesWere;

        public override void _Ready()
        {
            ProcessMode = ProcessModeEnum.Always;
            _sounds = new SoundDirector(Hear);
            foreach (var (track, def) in MusicDirector.Tracks) _tracks[track] = GD.Load<AudioStream>($"{Folder}music/{def.File}.ogg");
            foreach (var (name, _) in SoundTable.All)
            {
                var takes = new List<AudioStream>();
                foreach (string file in SoundTable.Files(name)) takes.Add(GD.Load<AudioStream>($"{Folder}sfx/{file}.wav"));
                _effects[name] = takes.ToArray();
            }
            for (int i = 0; i < _voices.Length; i++) _voices[i] = new Voice { Player = Add(new AudioStreamPlayer { Bus = MusicBus }) };
            for (int i = 0; i < _near.Length; i++) _near[i] = Add(new AudioStreamPlayer { Bus = EffectsBus });
            for (int i = 0; i < _far.Length; i++) _far[i] = Add(Far());
            foreach (string loop in SoundTable.Loops)
                if (loop != "belt_loop") _rides[loop] = Add(new AudioStreamPlayer { Bus = EffectsBus, Stream = GD.Load<AudioStream>($"{Folder}sfx/{loop}.wav") });
            _belt = Add(Far());
            _belt.Stream = GD.Load<AudioStream>($"{Folder}sfx/belt_loop.wav");
            GetTree().NodeAdded += OnNodeAdded;
        }

        private T Add<T>(T player) where T : Node
        {
            AddChild(player);
            return player;
        }

        private static AudioStreamPlayer3D Far() => new AudioStreamPlayer3D
        {
            Bus = EffectsBus,
            UnitSize = HeardAt,
            MaxDistance = HeardWithin,
            AttenuationFilterCutoffHz = 20500f,
        };

        public override void _ExitTree()
        {
            GetTree().NodeAdded -= OnNodeAdded;
            Detach();
            foreach (var v in _voices) v.Player.Stop();
            foreach (var p in _near) p.Stop();
        }

        public void Attach(ClientRuntime client, Func<int> pages)
        {
            Detach();
            _client = client;
            _pages = pages;
            _pagesWere = pages();
            client.EventReceived += OnEvent;
            client.RequestCompleted += OnAnswered;
        }

        /// <summary>The session is over: whatever still sounds of it fades or stops.</summary>
        public void Detach()
        {
            if (_client == null) return;
            _client.EventReceived -= OnEvent;
            _client.RequestCompleted -= OnAnswered;
            _client = null;
            _pages = null;
            _waiting.Clear();
            _sounds.Forget();
            foreach (var p in _far) p.Stop();
        }

        private void OnEvent(SimEvent ev)
        {
            if (_client?.World is { } world) _sounds.Heard(world, ev);
        }

        private void OnAnswered(SimRequest request, OpResult result) => _sounds.Answered(request, result);

        /// <summary>Every button of every menu clicks; a node may enter the tree more than once.</summary>
        private void OnNodeAdded(Node node)
        {
            if (node is not BaseButton button || button.HasMeta("clicks")) return;
            button.SetMeta("clicks", true);
            button.Pressed += () => _sounds.Interface("ui");
        }

        public override void _Process(double delta)
        {
            _now += delta;
            var world = _client?.World;
            _sounds.Frame(world, delta);
            if (_pages != null)
            {
                int pages = _pages();
                if (pages != _pagesWere) _sounds.Interface("page");
                _pagesWere = pages;
            }
            for (int i = 0; i < _waiting.Count; i++)
                if (_waiting[i].At <= _now)
                {
                    Emit(_waiting[i].Cue);
                    _waiting.RemoveAt(i--);
                }
            Loops(world, (float)delta);
            Music(world != null ? MusicInput.From(world) : default, delta);
        }

        // ---- effects ----

        private void Hear(SoundCue cue)
        {
            if (cue.Delay > 0) _waiting.Add((_now + cue.Delay, cue));
            else Emit(cue);
        }

        private void Emit(SoundCue cue)
        {
            var takes = _effects[cue.Name];
            var stream = takes[Math.Clamp(cue.Variant - 1, 0, takes.Length - 1)];
            bool close = true;
            if (!cue.Placed)
            {
                var player = Free(_near, ref _nextNear, p => p.Playing);
                player.Stream = stream;
                player.VolumeDb = cue.VolumeDb;
                player.PitchScale = cue.Pitch;
                player.Play((float)Math.Max(0, cue.From));
            }
            else
            {
                if (_client?.World is not { } world) return;
                var at = Place(world, cue.X, cue.Z);
                float away = GetViewport().GetCamera3D() is { } camera ? camera.GlobalPosition.DistanceTo(at) : 0f;
                if (away > HeardWithin) return;
                close = away < HeardAt;
                var player = Free(_far, ref _nextFar, p => p.Playing);
                player.Position = at;
                player.Stream = stream;
                player.VolumeDb = cue.VolumeDb;
                player.PitchScale = cue.Pitch;
                player.Play();
            }
            float dip = SoundTable.All[cue.Name].MusicDip;
            if (dip >= 1f || !close) return;
            if (_now >= _dipUntil || dip < _dipTo) _dipTo = dip;
            _dipUntil = Math.Max(_dipUntil, _now + Math.Min(stream.GetLength() * 0.6, 1.2));
        }

        private static Vector3 Place(ClientWorld world, float x, float z) => new Vector3(x, world.Map.HeightAt(x, z) + 1f, z);

        /// <summary>An idle player, or the one that has played longest.</summary>
        private static T Free<T>(T[] players, ref int next, Func<T, bool> busy)
        {
            for (int i = 0; i < players.Length; i++)
            {
                int at = (next + i) % players.Length;
                if (busy(players[at])) continue;
                next = (at + 1) % players.Length;
                return players[at];
            }
            var oldest = players[next];
            next = (next + 1) % players.Length;
            return oldest;
        }

        private void Loops(ClientWorld? world, float seconds)
        {
            foreach (var (name, player) in _rides)
            {
                bool on = name == _sounds.RideLoop;
                float target = on ? Mathf.Lerp(0.45f, 1f, _sounds.RideEffort) : 0f;
                float level = player.Playing ? Mathf.MoveToward(player.VolumeLinear, target, seconds * 4f) : 0f;
                if (on && !player.Playing) player.Play();
                else if (!on && player.Playing && level <= 0.001f) player.Stop();
                player.VolumeLinear = level;
                if (on) player.PitchScale = Mathf.Lerp(0.8f, 1.25f, _sounds.RideEffort);
            }
            if (world != null && _sounds.Belt is { } belt)
            {
                _belt.Position = Place(world, belt.X, belt.Z);
                if (!_belt.Playing) _belt.Play();
            }
            else if (_belt.Playing) _belt.Stop();
        }

        // ---- music ----

        private void Music(in MusicInput input, double seconds)
        {
            if (_music.Playing != MusicTrack.None && _voice is not { Player.Playing: true }) _music.Reset();
            // Read the old voice and start the new one between the same two mixes: the beat holds to the sample.
            AudioServer.Lock();
            double position = _voice != null && _voice.Player.Playing ? _voice.Player.GetPlaybackPosition() - PreRoll : 0;
            if (_music.Update(input, position) is { } cue) Play(cue);
            AudioServer.Unlock();

            float target = _now < _dipUntil ? _dipTo : 1f;
            _dip = Mathf.MoveToward(_dip, target, (float)seconds * (target < _dip ? 12f : 1.2f));
            foreach (var v in _voices)
            {
                if (!v.Player.Playing) continue;
                v.Wait -= seconds;
                v.LeaveIn -= seconds;
                if (v.Leaving && v.LeaveIn <= 0)
                {
                    v.Level = Mathf.MoveToward(v.Level, 0f, (float)(seconds / v.FadeSeconds));
                    if (v.Level <= 0f) { v.Player.Stop(); continue; }
                }
                else if (v.Wait <= FadeInBefore) v.Level = 1f;
                v.Player.VolumeLinear = v.Level * MusicBase * _dip;
            }
        }

        private void Play(MusicCue cue)
        {
            if (_voice != null)
            {
                _voice.Leaving = true;
                _voice.LeaveIn = cue.FadeAt;
                _voice.FadeSeconds = cue.Track == MusicTrack.None ? FadeOutAlone : FadeOut;
            }
            _voice = null;
            if (cue.Track == MusicTrack.None) return;
            var next = Array.Find(_voices, v => !v.Player.Playing) ?? Array.Find(_voices, v => v.Leaving)!;
            next.Wait = cue.FadeAt;
            next.Leaving = false;
            next.Level = 0f;
            next.Player.Stream = _tracks[cue.Track];
            next.Player.VolumeLinear = 0f;
            next.Player.Play((float)Math.Max(0, cue.From + PreRoll));
            _voice = next;
            if (cue.Track == MusicTrack.WarDrums) _sounds.RaidBegins(cue.FadeAt);
        }
    }
}
