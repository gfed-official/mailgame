using System.Collections.Generic;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim.Inventory
{
    public enum StackKind : byte { Mail = 0, Item = 1 }

    /// <summary>
    /// The contents of one grid entry: either a stack of mail sharing kind + address (doc 03 §1.2),
    /// or a counted stack of one non-mail item type.
    /// </summary>
    public sealed class ItemStack
    {
        public StackKind Kind;
        /// <summary>MailKindDef.Index for mail, ItemDef.Index for items.</summary>
        public ushort DefIndex;
        /// <summary>Mail only: the shared address of every item in the stack.</summary>
        public AddressId Address;
        /// <summary>Mail only.</summary>
        public List<MailItem> Mail = EmptyMail;
        /// <summary>Items only.</summary>
        public int ItemCount;

        private static readonly List<MailItem> EmptyMail = new List<MailItem>(0);

        public int Count => Kind == StackKind.Mail ? Mail.Count : ItemCount;

        public static ItemStack OfMail(MailItem item) => new ItemStack
        {
            Kind = StackKind.Mail,
            DefIndex = item.Kind,
            Address = item.Address,
            Mail = new List<MailItem> { item },
        };

        public static ItemStack OfItem(ItemDef def, int count) => new ItemStack
        {
            Kind = StackKind.Item,
            DefIndex = def.Index,
            ItemCount = count,
        };

        /// <summary>Mail stacks only with the same kind and address, cursed with cursed (doc 05 §6); other stackables merge by item type.</summary>
        public bool CanStackWith(ItemStack other) =>
            Kind == other.Kind && DefIndex == other.DefIndex && (Kind != StackKind.Mail || (Address == other.Address && Cursed == other.Cursed && Lost == other.Lost && Priority == other.Priority));

        /// <summary>Doc 05 §6: a stack of cursed mail (they never stack with mail that is not).</summary>
        public bool Cursed => Kind == StackKind.Mail && Mail.Count > 0 && (Mail[0].Flags & Sim.Mail.MailFlags.Cursed) != 0;
        /// <summary>Doc 05 §2.1: a Lost Parcel, from a felled Mega.</summary>
        public bool Lost => Kind == StackKind.Mail && Mail.Count > 0 && (Mail[0].Flags & Sim.Mail.MailFlags.Lost) != 0;
        /// <summary>Doc 10 §4.3: a stack of Priority mail (never with mail that is not).</summary>
        public bool Priority => Kind == StackKind.Mail && Mail.Count > 0 && (Mail[0].Flags & Sim.Mail.MailFlags.Priority) != 0;

        /// <summary>The soonest tick a piece of this Priority stack stops paying its priority value; 0 if none is Priority.</summary>
        public uint PriorityDue
        {
            get
            {
                uint due = 0;
                if (!Priority) return 0;
                foreach (var m in Mail) if (m.IsPriority && (due == 0 || m.DueTick < due)) due = m.DueTick;
                return due;
            }
        }

        /// <summary>The soonest <see cref="MailItem.DeadlineShift"/> in this mail stack (stacks may mix deadlines); -1 for non-mail or empty stacks.</summary>
        public int SoonestDeadline
        {
            get
            {
                if (Kind != StackKind.Mail || Mail.Count == 0) return -1;
                int soonest = Mail[0].DeadlineShift;
                for (int i = 1; i < Mail.Count; i++)
                    if (Mail[i].DeadlineShift < soonest) soonest = Mail[i].DeadlineShift;
                return soonest;
            }
        }

        /// <summary>How many pieces in this stack are already past their <see cref="MailItem.DeadlineShift"/> on <paramref name="currentShift"/>.</summary>
        public int LateCount(int currentShift)
        {
            if (Kind != StackKind.Mail || Mail.Count == 0) return 0;
            int late = 0;
            for (int i = 0; i < Mail.Count; i++)
                if (currentShift > Mail[i].DeadlineShift) late++;
            return late;
        }

        public ItemStack Clone() => new ItemStack
        {
            Kind = Kind,
            DefIndex = DefIndex,
            Address = Address,
            Mail = Kind == StackKind.Mail ? new List<MailItem>(Mail) : EmptyMail,
            ItemCount = ItemCount,
        };

        /// <summary>Removes <paramref name="count"/> units from the top of this stack into a new stack.</summary>
        public ItemStack Take(int count)
        {
            var taken = new ItemStack { Kind = Kind, DefIndex = DefIndex, Address = Address };
            if (Kind == StackKind.Mail)
            {
                int start = Mail.Count - count;
                taken.Mail = Mail.GetRange(start, count);
                Mail.RemoveRange(start, count);
            }
            else
            {
                taken.ItemCount = count;
                ItemCount -= count;
            }
            return taken;
        }

        /// <summary>Moves up to <paramref name="count"/> units from <paramref name="source"/> onto this stack.</summary>
        public void Absorb(ItemStack source, int count)
        {
            if (Kind == StackKind.Mail)
            {
                int start = source.Mail.Count - count;
                Mail.AddRange(source.Mail.GetRange(start, count));
                source.Mail.RemoveRange(start, count);
            }
            else
            {
                ItemCount += count;
                source.ItemCount -= count;
            }
        }
    }

    /// <summary>Grid footprint and stacking limits of a stack, resolved from content defs.</summary>
    public readonly struct StackShape
    {
        public readonly int W, H, MaxStack;
        public readonly string Category;
        public readonly WeightClass Weight;
        public readonly bool CarryByHand;

        public StackShape(int w, int h, int maxStack, string category, WeightClass weight, bool carryByHand)
        {
            W = w; H = h; MaxStack = maxStack; Category = category; Weight = weight; CarryByHand = carryByHand;
        }

        public static StackShape Of(ContentDb content, ItemStack stack) => Of(content, stack.Kind, stack.DefIndex);

        public static StackShape Of(ContentDb content, StackKind kind, ushort defIndex)
        {
            if (kind == StackKind.Mail)
            {
                var k = content.MailKinds[defIndex];
                return new StackShape(k.GridW, k.GridH, k.MaxStack, "mail", k.WeightClass, k.CarryByHand);
            }
            var d = content.Items[defIndex];
            return new StackShape(d.GridW, d.GridH, d.MaxStack, d.Category, d.WeightClass, true);
        }
    }
}
