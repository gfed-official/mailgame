using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.Audio;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.App
{
    /// <summary>
    /// <c>--headless -- --audio-check</c> (tools/smoke.sh): the only run that has sound without a screen. Plays a short
    /// shift over loopback in real time, records the Music and Sfx buses, and finds each song in the recording: every
    /// one came, in order, on the beat of the one before, with the raid's bell on its drums. During Prep it clicks a button, turns a page and breaks a wall and lays a belt nearby,
    /// and hears each on the Sfx bus. Then listens through every
    /// song file for clipping and silence. Prints "AUDIO OK" and exits 0, or says what is wrong and exits 1.
    /// </summary>
    public partial class AudioCheckDriver : Node
    {
        private const double PrepSeconds = 10, RaidSeconds = 4, PaydaySeconds = 7, GiveUpSeconds = 45;
        private const double OnBeat = 0.02;
        private const int Rate = 11025;

        public ContentDb Content { get; init; } = null!;

        private readonly AudioEffectRecord _music = new AudioEffectRecord(), _effects = new AudioEffectRecord();
        private readonly List<string> _wrong = new List<string>();
        private GameAudio? _audio;
        private ServerRuntime _server = null!;
        private ClientRuntime _client = null!;
        private RunPhase _phase;
        /// <summary>What is done during Prep, each heard within half a second, out of silence.</summary>
        private readonly (string What, double At)[] _acts = { ("a button's click", 4), ("a page turned", 5), ("a wall broken nearby", 6), ("a belt beside the player", 8) };
        private int _acted, _pages;
        private Button _button = null!;
        private double _now, _owed, _phaseAt, _raidAt = double.MaxValue, _quitAt = double.MaxValue;

        public override void _Ready()
        {
            AddChild(_audio = new GameAudio { Name = "Audio" });
            AudioServer.AddBusEffect(AudioServer.GetBusIndex(GameAudio.MusicBus), _music);
            AudioServer.AddBusEffect(AudioServer.GetBusIndex(GameAudio.EffectsBus), _effects);
            _music.SetRecordingActive(true);
            _effects.SetRecordingActive(true);

            AddChild(_button = new Button());
            AddChild(new Camera3D { Current = true });

            var hub = new LoopbackHub();
            _server = new ServerRuntime(Content, new SimSettings { Seed = 5 }, hub);
            _client = new ClientRuntime(Content, hub.CreateClient(), "Ada");
            for (int i = 0; i < 12; i++) Tick();
            _audio.Attach(_client, () => _pages);
            var host = _server.World.Players[0];
            host.Playtest = PlaytestFlags.RaidNow | PlaytestFlags.NoQuota;
            _client.PressGo();
            GD.Print("[audio] playing a short shift");
        }

        private void Tick()
        {
            _client.Tick();
            _server.Tick();
        }

        public override void _Process(double delta)
        {
            _now += delta;
            if (_now >= _quitAt) { GetTree().Quit(_wrong.Count == 0 ? 0 : 1); return; }
            if (_audio == null) return;
            for (_owed += delta; _owed >= 1.0 / SimConstants.TickRate; _owed -= 1.0 / SimConstants.TickRate) Tick();

            if (_acted < _acts.Length && _now >= _acts[_acted].At) Act(_acted++);

            var run = _server.World.Run;
            if (run.Phase != _phase)
            {
                (_phase, _phaseAt) = (run.Phase, _now);
                if (_phase == RunPhase.Prep) run.PhaseEndTick = _server.World.Tick + (uint)(PrepSeconds * SimConstants.TickRate);
            }
            if (_phase == RunPhase.Delivery)
            {
                if (_raidAt == double.MaxValue && _client.World!.Raid == Sim.Combat.RaidState.Active) _raidAt = _now;
                if (_now >= _raidAt + RaidSeconds) run.PhaseEndTick = _server.World.Tick + 1;
            }
            bool done = _phase == RunPhase.Payday && _now >= _phaseAt + PaydaySeconds;
            if (!done && _now < GiveUpSeconds) return;
            if (!done) _wrong.Add($"the shift got no further than {_phase} in {GiveUpSeconds} s");

            _music.SetRecordingActive(false);
            _effects.SetRecordingActive(false);
            var songs = Pcm(_music);
            var effects = Pcm(_effects);
            // Voices let go a mix or two later; quitting over them leaks.
            _audio.QueueFree();
            _audio = null;
            if (done) Listen(songs, effects);
            foreach (var (track, def) in MusicDirector.Tracks) Inspect(def);
            foreach (string wrong in _wrong) GD.PrintErr($"[audio] WRONG: {wrong}");
            if (_wrong.Count == 0) GD.Print("AUDIO OK");
            _quitAt = _now + 0.5;
        }

        private void Act(int act)
        {
            if (act == 0) _button.EmitSignal(BaseButton.SignalName.Pressed);
            else if (act == 1) _pages++;
            else if (act == 3)
            {
                var me = _client.World!.Local;
                _client.World.Constructs.Add(Content.Building("belt_mk1"), (int)(me.X / SimConstants.TileSize) + 1, (int)(me.Z / SimConstants.TileSize), 0, 10, 0);
            }
            else
            {
                var me = _server.World.Players[0].Move;
                GetViewport().GetCamera3D().GlobalPosition = new Vector3(me.X, me.Y + 1.6f, me.Z);
                int tx = (int)(me.X / SimConstants.TileSize) + 2, tz = (int)(me.Z / SimConstants.TileSize);
                _server.World.DamageConstruct(_server.World.Constructs.Add(Content.Building("wall_wood"), tx, tz, 0, 1, 0), 1000f);
            }
        }

        /// <summary>Finds each song where it must have started, to the beat.</summary>
        private void Listen(float[] songs, float[] effects)
        {
            MusicTrack[] order = { MusicTrack.Prep, MusicTrack.LeadIn, MusicTrack.Delivery, MusicTrack.WarDrums, MusicTrack.Raid, MusicTrack.Relief, MusicTrack.Payday };
            foreach (var (what, at) in _acts)
            {
                float quiet = Peak(effects, at - 0.4, at - 0.1), loud = Peak(effects, at - 0.1, at + 0.5);
                GD.Print($"[audio] {what}: peak {loud:0.000} after {quiet:0.000}");
                if (loud < 0.01f || loud < quiet * 3) _wrong.Add($"{what} was not heard (peak {loud:0.000} after {quiet:0.000})");
            }
            double before = 0;
            for (int i = 0; i < order.Length; i++)
            {
                var track = order[i];
                // After a lead-in the song comes at its end; after a song, on one of its bars; the first, at once.
                var was = i > 0 ? MusicDirector.Tracks[order[i - 1]] : null;
                double from = was == null ? 0 : was.IsLeadIn ? before + was.Length - 0.3 : before + was.Bar / 2;
                double to = was == null ? 2 : was.IsLeadIn ? before + was.Length + 0.3 : before + 16;
                var (at, match) = Find(Decode($"music/{MusicDirector.Tracks[track].File}.ogg"), songs, from, to);
                if (match < 0.7) { _wrong.Add($"{track} was not heard after {(i > 0 ? order[i - 1] : "the start")} (best match {match:0.00} at {at:0.00} s)"); return; }
                double off = was == null ? 0 : was.IsLeadIn ? at - before - was.Length : Math.IEEERemainder(at - before, was.Bar);
                GD.Print($"[audio] {track} at {at:0.000} s, {off * 1000:0} ms off the beat (match {match:0.00})");
                if (Math.Abs(off) > OnBeat) _wrong.Add($"{track} came {off * 1000:0} ms off the beat of {order[i - 1]}");
                before = at;
                if (track != MusicTrack.WarDrums) continue;
                var (bell, heard) = Find(Decode("sfx/raid_bell.wav"), effects, at - 0.3, at + 0.3);
                GD.Print($"[audio] raid_bell at {bell:0.000} s (match {heard:0.00})");
                if (heard < 0.5 || Math.Abs(bell - at) > OnBeat) _wrong.Add($"the raid's bell was not on its drums ({(bell - at) * 1000:0} ms off, match {heard:0.00})");
            }
        }

        private static float Peak(float[] recording, double from, double to)
        {
            float peak = 0;
            for (int i = Math.Max(0, (int)(from * Rate)); i < Math.Min(recording.Length, (int)(to * Rate)); i++) peak = Math.Max(peak, Math.Abs(recording[i]));
            return peak;
        }

        /// <summary>Where the file's first beat falls in the recording, and how alike the second after it is (1: the same).</summary>
        private static (double At, double Match) Find(float[] file, float[] recording, double from, double to)
        {
            // Skips the beat itself, where the song before still fades.
            int skip = (int)((MusicDirector.Lookahead + 0.2) * Rate), length = Rate;
            double power = 0;
            for (int i = 0; i < length; i++) power += file[skip + i] * file[skip + i];
            double best = 0;
            int bestAt = 0;
            int first = Math.Max(0, (int)((from + 0.2) * Rate)), last = Math.Min(recording.Length - length, (int)((to + 0.2) * Rate));
            for (int at = first; at < last; at++)
            {
                double dot = 0, here = 1e-6;
                for (int i = 0; i < length; i++)
                {
                    float r = recording[at + i];
                    dot += r * file[skip + i];
                    here += r * r;
                }
                double match = dot / Math.Sqrt(power * here);
                if (match > best) (best, bestAt) = (match, at);
            }
            return ((double)bestAt / Rate - 0.2, best);
        }

        /// <summary>A song file as it will be heard: no clipping, no hole, and neither faint nor far too loud.</summary>
        private void Inspect(MusicTrackDef def)
        {
            var song = Decode($"music/{def.File}.ogg", down: false);
            float peak = 0;
            double power = 0;
            int quiet = 0, longest = 0;
            foreach (float s in song)
            {
                float size = Math.Abs(s);
                peak = Math.Max(peak, size);
                power += s * s;
                quiet = size < 0.003f ? quiet + 1 : 0;
                longest = Math.Max(longest, quiet);
            }
            double level = 10 * Math.Log10(power / Math.Max(1, song.Length) + 1e-12), hole = longest / (double)AudioServer.GetMixRate();
            GD.Print($"[audio] {def.File}: {level:0.0} dB, peak {peak:0.00}, longest silence {hole:0.00} s");
            if (peak > 0.99f) _wrong.Add($"{def.File}.ogg clips");
            if (level is < -28 or > -12) _wrong.Add($"{def.File}.ogg is {level:0.0} dB loud; a song is between -28 and -12");
            if (hole > 1.5) _wrong.Add($"{def.File}.ogg is silent for {hole:0.0} s");
        }

        /// <summary>A file of assets/audio in mono; <paramref name="down"/>: at <see cref="Rate"/>, enough to find it by.</summary>
        private static float[] Decode(string path, bool down = true)
        {
            var stream = GD.Load<AudioStream>("res://assets/audio/" + path);
            var playback = stream.InstantiatePlayback();
            playback.Start();
            var mono = new List<float>();
            long want = (long)(stream.GetLength() * AudioServer.GetMixRate());
            while (mono.Count < want)
            {
                var frames = playback.MixAudio(1f, 4096);
                if (frames.Length == 0) break;
                foreach (var f in frames) mono.Add((f.X + f.Y) * 0.5f);
            }
            playback.Stop();
            return down ? Down(mono) : mono.ToArray();
        }

        private static float[] Pcm(AudioEffectRecord recorder)
        {
            byte[] data = recorder.GetRecording().Data;
            var mono = new List<float>(data.Length / 4);
            for (int i = 0; i + 3 < data.Length; i += 4) mono.Add((BitConverter.ToInt16(data, i) + BitConverter.ToInt16(data, i + 2)) / 65536f);
            return Down(mono);
        }

        private static float[] Down(List<float> mono)
        {
            int step = Math.Max(1, (int)Math.Round(AudioServer.GetMixRate() / Rate));
            var low = new float[mono.Count / step];
            for (int i = 0; i < low.Length; i++)
            {
                float sum = 0;
                for (int k = 0; k < step; k++) sum += mono[i * step + k];
                low[i] = sum / step;
            }
            return low;
        }
    }
}
