using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;

namespace PerformativeMail.Sim.Net
{
    /// <summary>Wire format of container states and deltas (doc 08 §3.4), for writing and reading alike (design choice 205).</summary>
    public static class ContainerCodec
    {
        private const int MinEntryBytes = 16;

        public static ContainerState State(NetIo io, ContainerState? s)
        {
            s ??= new ContainerState();
            io.U32(ref s.ContainerId).U16(ref s.DefIndex).U8(ref s.ExtraRows).U32(ref s.Version).U32(ref s.Hash).List16(s.Entries, Entry, MinEntryBytes);
            return s;
        }

        public static ContainerDelta Delta(NetIo io, ContainerDelta? d)
        {
            d ??= new ContainerDelta();
            io.U32(ref d.ContainerId).U32(ref d.Version).U32(ref d.Hash).List16(d.Removed, NetIo.UInt, 4).List16(d.Upserts, Entry, MinEntryBytes);
            return d;
        }

        public static void WriteState(NetWriter w, ContainerState s) => State(new NetIo(w), s);
        public static ContainerState ReadState(NetReader r) => State(new NetIo(r), null);
        public static void WriteDelta(NetWriter w, ContainerDelta d) => Delta(new NetIo(w), d);
        public static ContainerDelta ReadDelta(NetReader r) => Delta(new NetIo(r), null);

        private static readonly NetIo.Item<MailItem> Mail = (NetIo io, ref MailItem m) =>
        {
            io.U32(ref m.Id).U16(ref m.Value).U8(ref m.SpawnShift).U8(ref m.DeadlineShift).U8(ref m.Flags);
            if ((m.Flags & MailFlags.Priority) != 0) io.U32(ref m.DueTick);
        };

        private static readonly NetIo.Item<GridEntry> Entry = (NetIo io, ref GridEntry e) =>
        {
            e ??= new GridEntry();
            io.U32(ref e.EntryId).Small(ref e.X).Small(ref e.Y).Small(ref e.W).Small(ref e.H).Bool(ref e.Rotated);
            var stack = e.Stack ?? new ItemStack();
            byte kind = (byte)stack.Kind;
            io.U8(ref kind);
            if (kind > (byte)StackKind.Item) throw new NetFormatException("unknown stack kind");
            stack.Kind = (StackKind)kind;
            io.U16(ref stack.DefIndex);
            if (stack.Kind == StackKind.Mail)
            {
                io.Address(ref stack.Address);
                if (io.Reading) stack.Mail = new System.Collections.Generic.List<MailItem>();
                io.List16(stack.Mail, Mail, 9);
                for (int i = 0; io.Reading && i < stack.Mail.Count; i++)
                {
                    var m = stack.Mail[i];
                    m.Kind = stack.DefIndex;
                    m.Address = stack.Address;
                    stack.Mail[i] = m;
                }
            }
            else io.I32(ref stack.ItemCount);
            e.Stack = stack;
        };
    }
}
