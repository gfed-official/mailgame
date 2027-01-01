using System.Collections.Generic;

namespace PerformativeMail.Client.Audio
{
    /// <summary>Doc 13 §3: how much a sound matters. The files are levelled by group; the group also says how far the music dips.</summary>
    public enum SoundGroup : byte
    {
        /// <summary>Look up now.</summary>
        Danger,
        /// <summary>How the shift is going.</summary>
        Reward,
        /// <summary>What was just done, with the hands.</summary>
        Action,
        /// <summary>Blows and shots. They never dip the music, or a raid would have none.</summary>
        Fight,
        /// <summary>Felt more than heard.</summary>
        Detail,
    }

    public sealed record SoundDef(SoundGroup Group, int Variants = 1, double Gap = 0.05, float Vary = 0f, int Rank = 0)
    {
        /// <summary>What the music is multiplied by while one of these plays.</summary>
        public float MusicDip => Group switch { SoundGroup.Danger => 0.35f, SoundGroup.Reward => 0.45f, SoundGroup.Action => 0.6f, _ => 1f };
    }

    /// <summary>
    /// Every sound effect: file(s) <c>assets/audio/sfx/&lt;name&gt;.wav</c> or <c>&lt;name&gt;_1.wav</c> … with several takes.
    /// <see cref="SoundDef.Gap"/>: seconds before it may sound again. <see cref="SoundDef.Vary"/>: random pitch, only for
    /// sounds without a note in them. <see cref="SoundDef.Rank"/>: of the alarms only one sounds at a time, the highest.
    /// </summary>
    public static class SoundTable
    {
        public static readonly IReadOnlyDictionary<string, SoundDef> All = new Dictionary<string, SoundDef>
        {
            ["po_damaged"] = new(SoundGroup.Danger, Gap: 3, Rank: 5),
            ["raid_horn"] = new(SoundGroup.Danger, Gap: 3, Rank: 4),
            ["raid_bell"] = new(SoundGroup.Fight, Gap: 3),
            ["warn"] = new(SoundGroup.Danger, Gap: 3, Rank: 3),
            ["slam"] = new(SoundGroup.Danger, Gap: 0.2, Rank: 2),
            ["windup"] = new(SoundGroup.Danger, Gap: 0.3, Rank: 1),
            ["down"] = new(SoundGroup.Danger, Gap: 0.5),

            ["deliver"] = new(SoundGroup.Reward, Variants: 4, Gap: 0.12),
            ["misdeliver"] = new(SoundGroup.Reward, Gap: 0.3),
            ["perk"] = new(SoundGroup.Reward, Gap: 0.3),
            ["clock"] = new(SoundGroup.Reward, Gap: 1.5),
            ["quota_met"] = new(SoundGroup.Reward, Gap: 3),
            ["run_over"] = new(SoundGroup.Reward, Gap: 5),
            ["up"] = new(SoundGroup.Reward),
            ["heal"] = new(SoundGroup.Reward, Gap: 0.3, Vary: 0.04f),
            ["till"] = new(SoundGroup.Reward, Gap: 0.15),

            ["parcel"] = new(SoundGroup.Action, Variants: 3, Vary: 0.05f),
            ["build"] = new(SoundGroup.Action, Gap: 0.15, Vary: 0.04f),
            ["remove"] = new(SoundGroup.Action, Gap: 0.15, Vary: 0.04f),
            ["repair"] = new(SoundGroup.Action, Gap: 0.35, Vary: 0.06f),
            ["mail_in"] = new(SoundGroup.Action, Gap: 2, Vary: 0.03f),
            ["refused"] = new(SoundGroup.Action, Gap: 0.3),
            ["mount"] = new(SoundGroup.Action, Gap: 0.3),
            ["ping"] = new(SoundGroup.Action, Gap: 0.2),

            ["hurt"] = new(SoundGroup.Fight, Variants: 3, Gap: 0.15, Vary: 0.05f),
            ["heart"] = new(SoundGroup.Fight, Gap: 0.5),
            ["blast"] = new(SoundGroup.Fight, Gap: 0.08, Vary: 0.06f),
            ["break"] = new(SoundGroup.Fight, Gap: 0.1, Vary: 0.06f),
            ["hammer"] = new(SoundGroup.Fight, Vary: 0.06f),
            ["hit"] = new(SoundGroup.Fight, Variants: 3, Vary: 0.05f),
            ["shot"] = new(SoundGroup.Fight, Vary: 0.05f),
            ["cannon"] = new(SoundGroup.Fight, Vary: 0.05f),
            ["throw"] = new(SoundGroup.Fight, Vary: 0.05f),
            ["turret"] = new(SoundGroup.Fight, Gap: 0.09, Vary: 0.06f),
            ["fall"] = new(SoundGroup.Fight, Variants: 3, Vary: 0.05f),
            ["crack"] = new(SoundGroup.Fight, Gap: 0.12, Vary: 0.08f),
            ["swing"] = new(SoundGroup.Fight, Gap: 0.12, Vary: 0.08f),
            ["arrow"] = new(SoundGroup.Fight, Gap: 0.08, Vary: 0.06f),

            ["chop"] = new(SoundGroup.Action, Vary: 0.07f),
            ["mine"] = new(SoundGroup.Action, Vary: 0.07f),
            ["dig"] = new(SoundGroup.Action, Vary: 0.07f),
            ["pick"] = new(SoundGroup.Action, Vary: 0.07f),

            ["letter"] = new(SoundGroup.Detail, Variants: 3, Vary: 0.05f),
            ["ui"] = new(SoundGroup.Detail, Vary: 0.03f),
            ["page"] = new(SoundGroup.Detail, Gap: 0.15, Vary: 0.04f),
            ["coin"] = new(SoundGroup.Detail, Gap: 0.1),
            ["pocket"] = new(SoundGroup.Detail, Gap: 0.1, Vary: 0.05f),
            ["glow"] = new(SoundGroup.Detail, Gap: 0.3),
            ["step"] = new(SoundGroup.Detail, Variants: 3, Gap: 0.15, Vary: 0.08f),
        };

        /// <summary>Sounds that go on for as long as something does.</summary>
        public static readonly IReadOnlyList<string> Loops = new[] { "bike_loop", "engine_loop", "row_loop", "belt_loop" };

        /// <summary>The file names (without folder and ending) of a sound's takes.</summary>
        public static IEnumerable<string> Files(string name)
        {
            int n = All[name].Variants;
            if (n == 1) yield return name;
            else for (int i = 1; i <= n; i++) yield return $"{name}_{i}";
        }
    }
}
