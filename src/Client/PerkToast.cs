using PerformativeMail.Sim;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Client
{
    /// <summary>
    /// Godot-free HUD toast state for perk pickups and ineligible-pickup notices (doc 09 §2.10).
    /// </summary>
    public sealed class PerkToast
    {
        public const double PickupSeconds = 4.5;
        public const double RefusalSeconds = 3.0;

        public string Headline { get; private set; } = "";
        public string Detail { get; private set; } = "";
        public PerkRarity Rarity { get; private set; }
        public bool Team { get; private set; }
        public bool Refused { get; private set; }
        public double Age { get; private set; }
        public double Duration { get; private set; }
        public bool Visible => Headline.Length > 0 && Age < Duration;
        public int Revision { get; private set; }

        public void OnEvent(ClientWorld world, SimEvent ev)
        {
            switch (ev)
            {
                case PerkPickedEvent e when e.Perk < world.Content.Perks.Count:
                {
                    var perk = world.Content.Perks[e.Perk];
                    Headline = HudText.PerkToastHeadline(world, e.Player, perk);
                    Detail = perk.Description;
                    Rarity = perk.Rarity;
                    Team = perk.Team;
                    Refused = false;
                    Age = 0;
                    Duration = PickupSeconds;
                    Revision++;
                    break;
                }
                case PerkPickupRefusedEvent e:
                {
                    PerkDef? perk = e.Perk < world.Content.Perks.Count ? world.Content.Perks[e.Perk] : null;
                    if (perk == null && e.Perk != PerkDroppedEvent.NoPerk) break;
                    Headline = HudText.PerkRefused(world, perk, e.Reason);
                    Detail = "";
                    Rarity = perk?.Rarity ?? (world.PerkDrops.TryGetValue(e.DropId, out var drop) ? drop.Rarity : PerkRarity.Common);
                    Team = false;
                    Refused = true;
                    Age = 0;
                    Duration = RefusalSeconds;
                    Revision++;
                    break;
                }
                case PhaseChangedEvent e when e.Phase == RunPhase.Lobby:
                    Clear();
                    break;
            }
        }

        public void Update(double dt)
        {
            if (!Visible) return;
            Age += dt;
            if (Age >= Duration) Clear();
        }

        public void Clear()
        {
            if (Headline.Length == 0 && Detail.Length == 0) return;
            Headline = "";
            Detail = "";
            Refused = false;
            Team = false;
            Age = 0;
            Duration = 0;
            Revision++;
        }
    }
}
