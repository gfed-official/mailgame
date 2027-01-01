using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// Doc 13 §3: the effects' files as they are heard, none silent, clipped, or louder or softer than its group in
    /// tools/audio/levels.py. The songs are listened through by the play test (src/App/AudioCheckDriver.cs), which can decode them.
    /// </summary>
    public class SoundFileTests
    {
        private const int Rate = 44100;
        /// <summary>levels.py's limiter holds a sharp blow under full scale, which leaves a few softer than their group.</summary>
        private const double Softer = 3, Louder = 1;

        [Fact]
        public void EveryEffect_IsClean_AndAsLoudAsItsGroup()
        {
            string root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root, "project.godot"))) root = Path.GetDirectoryName(root)!;
            var targets = new Dictionary<string, double>();
            foreach (Match group in Regex.Matches(File.ReadAllText(Path.Combine(root, "tools", "audio", "levels.py")), @"(-\d+):'([^']+)'"))
                foreach (string name in group.Groups[2].Value.Split(' ')) targets[name] = double.Parse(group.Groups[1].Value, CultureInfo.InvariantCulture);

            var wrong = new List<string>();
            foreach (string path in Directory.GetFiles(Path.Combine(root, "assets", "audio", "sfx"), "*.wav"))
            {
                string name = Path.GetFileNameWithoutExtension(path);
                if (!targets.Remove(name, out double target)) { wrong.Add($"{name}: in no group of levels.py"); continue; }
                float[]? sound = Read(path);
                if (sound == null) { wrong.Add($"{name}: not 16-bit mono at {Rate} Hz"); continue; }
                float peak = sound.Max(Math.Abs);
                if (peak > 0.95f) wrong.Add($"{name}: clips (peak {peak:0.00})");
                double level = Loudness(sound, name.EndsWith("_loop"));
                if (!(level >= target - Softer && level <= target + Louder)) wrong.Add($"{name}: {level:0.0} LUFS, its group is at {target}");
            }
            wrong.AddRange(targets.Keys.Select(name => $"{name}: in levels.py, but has no file"));
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        /// <summary>The meter itself, against the standard: a full-scale 997 Hz sine in one channel reads -3.01 LUFS.</summary>
        [Fact]
        public void TheMeter_ReadsAsTheStandardSays()
        {
            float[] sine = Enumerable.Range(0, Rate).Select(i => MathF.Sin(2 * MathF.PI * 997 * i / Rate)).ToArray();
            Assert.Equal(-3.01, Loudness(sine, false), 1);
            Assert.Equal(-23.01, Loudness(sine.Select(s => s * 0.1f).ToArray(), false), 1);
            Assert.True(Loudness(new float[Rate], false) < -100);
        }

        /// <summary>The samples, -1 to 1; null for any other format than the game's.</summary>
        private static float[]? Read(string path)
        {
            byte[] wav = File.ReadAllBytes(path);
            float[]? samples = null;
            for (int at = 12; at + 8 <= wav.Length;)
            {
                string id = System.Text.Encoding.ASCII.GetString(wav, at, 4);
                int size = BitConverter.ToInt32(wav, at + 4);
                at += 8;
                if (id == "fmt " && (BitConverter.ToInt16(wav, at + 2), BitConverter.ToInt32(wav, at + 4), BitConverter.ToInt16(wav, at + 14)) != (1, Rate, 16)) return null;
                if (id == "data")
                {
                    samples = new float[Math.Min(size, wav.Length - at) / 2];
                    for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(wav, at + 2 * i) / 32768f;
                }
                at += size + (size & 1);
            }
            return samples;
        }

        /// <summary>The loudest 0.4 s in LUFS, as levels.py measures it (ITU-R BS.1770: a high shelf, a low cut, the mean power).</summary>
        private static double Loudness(float[] sound, bool loops)
        {
            int window = Rate * 4 / 10, hop = Rate / 10;
            // A short sound is measured with silence after it, a loop going round.
            var x = new double[Math.Max(sound.Length, window) + window];
            for (int i = 0; i < x.Length; i++) x[i] = loops ? sound[i % sound.Length] : i < sound.Length ? sound[i] : 0;

            double k = Math.Tan(Math.PI * 1681.974450955533 / Rate), q = 0.7071752369554196;
            double vh = Math.Pow(10, 3.999843853973347 / 20), vb = Math.Pow(vh, 0.4996667741545416), a0 = 1 + k / q + k * k;
            Filter(x, (vh + vb * k / q + k * k) / a0, 2 * (k * k - vh) / a0, (vh - vb * k / q + k * k) / a0, 2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0);
            k = Math.Tan(Math.PI * 38.13547087602444 / Rate);
            q = 0.5003270373238773;
            a0 = 1 + k / q + k * k;
            Filter(x, 1, -2, 1, 2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0);

            double most = 0;
            for (int from = 0; from + window <= x.Length; from += hop)
            {
                double power = 0;
                for (int i = from; i < from + window; i++) power += x[i] * x[i];
                most = Math.Max(most, power / window);
            }
            return -0.691 + 10 * Math.Log10(most + 1e-15);
        }

        private static void Filter(double[] x, double b0, double b1, double b2, double a1, double a2)
        {
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < x.Length; i++)
            {
                double y = b0 * x[i] + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                (x2, x1, y2, y1) = (x1, x[i], y1, y);
                x[i] = y;
            }
        }
    }
}
