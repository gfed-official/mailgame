using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client
{
    /// <summary>
    /// Godot-free two-level street → house filter picker for constructs that filter addresses
    /// (Address Sorter and Pipe Outlet, doc 04 §2.4, doc 09 §2.7). Lists only streets and
    /// destinations unlocked by the current shift, automatically skipping the street list when
    /// only one street is unlocked, and pages cleanly into cards that fit the filter panel.
    /// </summary>
    public sealed class FilterHousePicker
    {
        /// <summary>Entries shown per page so keys [1]–[6] select directly and the panel fits 720p.</summary>
        public const int PageSize = 6;

        public readonly struct PickerStreet
        {
            public readonly string Name;
            public readonly int AddressCount;
            public readonly bool HasApartment;
            public readonly bool HasCurrent;

            public PickerStreet(string name, int addressCount, bool hasApartment, bool hasCurrent)
            {
                Name = name;
                AddressCount = addressCount;
                HasApartment = hasApartment;
                HasCurrent = hasCurrent;
            }
        }

        public readonly struct PickerEntry
        {
            public readonly bool IsStreet;
            public readonly string StreetName;
            public readonly int AddressCount;
            public readonly bool HasApartment;
            public readonly DestinationDef? Destination;
            public readonly bool IsCurrent;

            public PickerEntry(in PickerStreet street)
            {
                IsStreet = true;
                StreetName = street.Name;
                AddressCount = street.AddressCount;
                HasApartment = street.HasApartment;
                Destination = null;
                IsCurrent = street.HasCurrent;
            }

            public PickerEntry(DestinationDef destination, bool isCurrent)
            {
                IsStreet = false;
                StreetName = destination.Street.Name;
                AddressCount = 1;
                HasApartment = destination.IsApartment;
                Destination = destination;
                IsCurrent = isCurrent;
            }
        }

        public bool Active { get; private set; }
        public int Output { get; private set; }
        public int Slot { get; private set; }
        /// <summary>Selected street name when viewing houses; null when viewing the street list.</summary>
        public string? SelectedStreet { get; private set; }
        public int Page { get; private set; }
        /// <summary>True if only one street was unlocked when opened so Back closes straight to overview.</summary>
        public bool SkippedStreetList { get; private set; }

        public bool ShowingHouses => Active && SelectedStreet != null;

        public void Reset()
        {
            Active = false;
            Output = 0;
            Slot = 0;
            SelectedStreet = null;
            Page = 0;
            SkippedStreetList = false;
        }

        /// <summary>Opens the picker for an output and label slot of <see cref="ClientWorld.FilterTarget"/>.</summary>
        public bool Open(ClientWorld world, int output, int slot = 0)
        {
            var built = world.FilterTarget;
            if (built == null || !built.Def.FiltersAddresses) return false;
            if (output < 0 || output >= built.Def.FilterOutputs) return false;
            int openSlots = world.FilterSlotsOpen(built.Def);
            if (slot < 0 || slot >= openSlots) return false;

            var streets = Streets(world, built, output, slot);
            if (streets.Count == 0) return false;

            Active = true;
            Output = output;
            Slot = slot;
            Page = 0;
            if (streets.Count == 1)
            {
                SelectedStreet = streets[0].Name;
                SkippedStreetList = true;
            }
            else
            {
                SelectedStreet = null;
                SkippedStreetList = false;
            }
            return true;
        }

        /// <summary>Steps back from houses to streets, or closes back to the filter overview.</summary>
        public bool Back()
        {
            if (!Active) return false;
            if (SelectedStreet != null && !SkippedStreetList)
            {
                SelectedStreet = null;
                Page = 0;
                return true;
            }
            Reset();
            return true;
        }

        /// <summary>Unlocked streets with at least one unlocked destination, grouped by street name in map order.</summary>
        public static List<PickerStreet> Streets(ClientWorld world, Construct? built = null, int output = 0, int slot = 0)
        {
            var unlocked = world.UnlockedAddresses();
            var current = built != null && output < built.Def.FilterOutputs && slot < built.Def.FilterSlots
                ? world.ShownFilter(built, output, slot) : MailFilter.Empty;
            var currentDest = current.Kind == FilterKind.Address ? world.Map.GetDestination(current.Value) : null;

            var order = new List<string>();
            var counts = new Dictionary<string, (int Count, bool HasApartment)>(StringComparer.Ordinal);
            foreach (var d in unlocked)
            {
                string name = d.Street.Name;
                if (!counts.TryGetValue(name, out var info))
                {
                    order.Add(name);
                    info = (0, false);
                }
                counts[name] = (info.Count + 1, info.HasApartment || d.IsApartment);
            }

            var result = new List<PickerStreet>(order.Count);
            foreach (string name in order)
            {
                var info = counts[name];
                result.Add(new PickerStreet(name, info.Count, info.HasApartment, currentDest != null && string.Equals(currentDest.Street.Name, name, StringComparison.Ordinal)));
            }
            return result;
        }

        /// <summary>Unlocked destinations on <paramref name="streetName"/>, ordered by house number then destination id.</summary>
        public static List<DestinationDef> HousesOnStreet(ClientWorld world, string streetName)
        {
            var result = new List<DestinationDef>();
            foreach (var d in world.UnlockedAddresses())
                if (string.Equals(d.Street.Name, streetName, StringComparison.Ordinal)) result.Add(d);
            return result;
        }

        public int TotalItems(ClientWorld world)
        {
            if (!Active) return 0;
            if (SelectedStreet != null)
            {
                int houses = HousesOnStreet(world, SelectedStreet).Count;
                if (houses > 0) return houses;
                SelectedStreet = null;
                Page = 0;
            }
            return Streets(world, world.FilterTarget, Output, Slot).Count;
        }

        public int PageCount(ClientWorld world)
        {
            int total = TotalItems(world);
            return total == 0 ? 1 : (total + PageSize - 1) / PageSize;
        }

        public bool StepPage(ClientWorld world, int delta)
        {
            if (!Active) return false;
            int pages = PageCount(world);
            if (pages <= 1) return false;
            Page = ((Page + delta) % pages + pages) % pages;
            return true;
        }

        public List<PickerEntry> VisibleEntries(ClientWorld world)
        {
            var entries = new List<PickerEntry>();
            if (!Active) return entries;
            var built = world.FilterTarget;
            if (built == null) return entries;

            if (SelectedStreet != null)
            {
                var houses = HousesOnStreet(world, SelectedStreet);
                if (houses.Count > 0)
                {
                    int pages = (houses.Count + PageSize - 1) / PageSize;
                    if (Page >= pages) Page = pages - 1;
                    if (Page < 0) Page = 0;
                    var current = world.ShownFilter(built, Output, Slot);
                    int start = Page * PageSize;
                    int end = Math.Min(houses.Count, start + PageSize);
                    for (int i = start; i < end; i++)
                    {
                        var d = houses[i];
                        entries.Add(new PickerEntry(d, current.Kind == FilterKind.Address && current.Value == d.Id));
                    }
                    return entries;
                }
                SelectedStreet = null;
                Page = 0;
            }

            var streets = Streets(world, built, Output, Slot);
            if (streets.Count == 0) return entries;
            int streetPages = (streets.Count + PageSize - 1) / PageSize;
            if (Page >= streetPages) Page = streetPages - 1;
            if (Page < 0) Page = 0;
            int sStart = Page * PageSize;
            int sEnd = Math.Min(streets.Count, sStart + PageSize);
            for (int i = sStart; i < sEnd; i++) entries.Add(new PickerEntry(streets[i]));
            return entries;
        }

        /// <summary>
        /// Chooses entry <paramref name="indexInPage"/> on the current page: opens that street's houses
        /// (requestId 0), or sets the output/slot filter to that destination and closes the picker.
        /// </summary>
        public bool Select(ClientRuntime client, int indexInPage, out uint requestId)
        {
            requestId = 0;
            var world = client.World;
            if (!Active || world == null) return false;
            var entries = VisibleEntries(world);
            if (indexInPage < 0 || indexInPage >= entries.Count) return false;
            var chosen = entries[indexInPage];
            if (chosen.IsStreet)
            {
                SelectedStreet = chosen.StreetName;
                Page = 0;
                return true;
            }
            if (chosen.Destination == null) return false;
            int output = Output, slot = Slot;
            requestId = client.SetFilter(output, slot, new MailFilter(FilterKind.Address, chosen.Destination.Id));
            Reset();
            return true;
        }
    }
}
