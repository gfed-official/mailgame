using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;

namespace PerformativeMail.Sim.Net
{
    /// <summary>Thrown when a received message is truncated or malformed. The receiver drops the message.</summary>
    public sealed class NetFormatException : Exception
    {
        public NetFormatException(string message) : base(message) { }
    }

    /// <summary>Little-endian binary writer for network messages.</summary>
    public sealed class NetWriter
    {
        private byte[] _buf;
        private int _len;

        public NetWriter(int capacity = 256) { _buf = new byte[capacity]; }

        public int Length => _len;
        public void Reset() => _len = 0;

        public byte[] ToArray()
        {
            var copy = new byte[_len];
            Buffer.BlockCopy(_buf, 0, copy, 0, _len);
            return copy;
        }

        private void Ensure(int extra)
        {
            if (_len + extra <= _buf.Length) return;
            Array.Resize(ref _buf, Math.Max(_buf.Length * 2, _len + extra));
        }

        public void U8(byte v) { Ensure(1); _buf[_len++] = v; }
        public void I8(sbyte v) => U8((byte)v);
        public void Bool(bool v) => U8(v ? (byte)1 : (byte)0);

        public void U16(ushort v)
        {
            Ensure(2);
            _buf[_len++] = (byte)v;
            _buf[_len++] = (byte)(v >> 8);
        }

        public void I16(short v) => U16((ushort)v);

        public void U32(uint v)
        {
            Ensure(4);
            _buf[_len++] = (byte)v;
            _buf[_len++] = (byte)(v >> 8);
            _buf[_len++] = (byte)(v >> 16);
            _buf[_len++] = (byte)(v >> 24);
        }

        public void I32(int v) => U32((uint)v);

        public void U64(ulong v)
        {
            U32((uint)v);
            U32((uint)(v >> 32));
        }

        public void F32(float v) => I32(BitConverter.SingleToInt32Bits(v));

        /// <summary>UTF-8 with a u16 byte-length prefix.</summary>
        public void Str(string s)
        {
            int n = Encoding.UTF8.GetByteCount(s);
            if (n > ushort.MaxValue) throw new ArgumentException("string too long for the wire");
            U16((ushort)n);
            Ensure(n);
            Encoding.UTF8.GetBytes(s, 0, s.Length, _buf, _len);
            _len += n;
        }
    }

    /// <summary>Little-endian binary reader. Every read is bounds-checked and throws <see cref="NetFormatException"/>.</summary>
    public sealed class NetReader
    {
        private readonly byte[] _buf;
        private int _pos;

        public NetReader(byte[] data) { _buf = data; }

        public int Remaining => _buf.Length - _pos;
        public bool AtEnd => _pos >= _buf.Length;

        private void Need(int n)
        {
            if (_pos + n > _buf.Length) throw new NetFormatException("message truncated");
        }

        public byte U8() { Need(1); return _buf[_pos++]; }
        public sbyte I8() => (sbyte)U8();
        public bool Bool() => U8() != 0;

        public ushort U16()
        {
            Need(2);
            ushort v = (ushort)(_buf[_pos] | (_buf[_pos + 1] << 8));
            _pos += 2;
            return v;
        }

        public short I16() => (short)U16();

        public uint U32()
        {
            Need(4);
            uint v = (uint)(_buf[_pos] | (_buf[_pos + 1] << 8) | (_buf[_pos + 2] << 16) | (_buf[_pos + 3] << 24));
            _pos += 4;
            return v;
        }

        public int I32() => (int)U32();

        public ulong U64()
        {
            ulong lo = U32();
            ulong hi = U32();
            return lo | (hi << 32);
        }

        public float F32() => BitConverter.Int32BitsToSingle(I32());

        public string Str()
        {
            int n = U16();
            Need(n);
            string s = Encoding.UTF8.GetString(_buf, _pos, n);
            _pos += n;
            return s;
        }

        /// <summary>Reads a list count and rejects counts that cannot fit in the rest of the message.</summary>
        public int Count16(int minBytesPerElement)
        {
            int n = U16();
            if ((long)n * minBytesPerElement > Remaining) throw new NetFormatException("list count exceeds message size");
            return n;
        }
    }
}

namespace PerformativeMail.Sim.Net
{
    /// <summary>
    /// One pass over a message's fields that writes them, or reads them into the same fields: each layout is
    /// stated once, for both ends (design choice 205). A struct over the writer or the reader; it allocates nothing.
    /// </summary>
    public readonly struct NetIo
    {
        private readonly NetWriter? _w;
        private readonly NetReader? _r;

        public NetIo(NetWriter w) => _w = w;
        public NetIo(NetReader r) => _r = r;

        public bool Reading => _r != null;
        /// <summary>The reader, when reading (for a count checked against what is left).</summary>
        public NetReader? Reader => _r;

        public delegate void Item<T>(NetIo io, ref T value);

        public NetIo U8(ref byte v)
        {
            if (_w != null) _w.U8(v);
            else v = _r!.U8();
            return this;
        }

        public NetIo I8(ref sbyte v)
        {
            if (_w != null) _w.I8(v);
            else v = _r!.I8();
            return this;
        }

        public NetIo Bool(ref bool v)
        {
            if (_w != null) _w.Bool(v);
            else v = _r!.Bool();
            return this;
        }

        public NetIo U16(ref ushort v)
        {
            if (_w != null) _w.U16(v);
            else v = _r!.U16();
            return this;
        }

        public NetIo I16(ref short v)
        {
            if (_w != null) _w.I16(v);
            else v = _r!.I16();
            return this;
        }

        public NetIo U32(ref uint v)
        {
            if (_w != null) _w.U32(v);
            else v = _r!.U32();
            return this;
        }

        public NetIo I32(ref int v)
        {
            if (_w != null) _w.I32(v);
            else v = _r!.I32();
            return this;
        }

        public NetIo U64(ref ulong v)
        {
            if (_w != null) _w.U64(v);
            else v = _r!.U64();
            return this;
        }

        public NetIo F32(ref float v)
        {
            if (_w != null) _w.F32(v);
            else v = _r!.F32();
            return this;
        }

        public NetIo Str(ref string v)
        {
            if (_w != null) _w.Str(v);
            else v = _r!.Str();
            return this;
        }

        public NetIo Id(ref Core.EntityId v)
        {
            uint x = v.Value;
            U32(ref x);
            v = new Core.EntityId(x);
            return this;
        }

        /// <summary>An enum in one byte (its low byte written; read back as 0..255, as a cast of the byte would).</summary>
        public NetIo E8<T>(ref T v) where T : unmanaged, Enum
        {
            int size = Unsafe.SizeOf<T>();
            byte b = size == 1 ? Unsafe.As<T, byte>(ref v) : size == 2 ? (byte)Unsafe.As<T, ushort>(ref v) : (byte)Unsafe.As<T, uint>(ref v);
            U8(ref b);
            if (!Reading) return this;
            if (size == 1) Unsafe.As<T, byte>(ref v) = b;
            else if (size == 2) Unsafe.As<T, ushort>(ref v) = b;
            else Unsafe.As<T, uint>(ref v) = b;
            return this;
        }

        /// <summary>A small int in one byte.</summary>
        public NetIo Small(ref int v)
        {
            byte b = (byte)v;
            U8(ref b);
            if (Reading) v = b;
            return this;
        }

        public NetIo Address(ref World.AddressId a)
        {
            uint key = a.Key;
            byte unit = a.Unit;
            U32(ref key).U8(ref unit);
            a = new World.AddressId(key, unit);
            return this;
        }

        /// <summary>An array with a one-byte count.</summary>
        public NetIo Array8<T>(ref T[] a, Item<T> item)
        {
            byte n = (byte)a.Length;
            U8(ref n);
            if (Reading) a = new T[n];
            for (int i = 0; i < n; i++) item(this, ref a[i]);
            return this;
        }

        /// <summary>A list with a one-byte count (at most 255 written).</summary>
        public NetIo List8<T>(List<T> list, Item<T> item)
        {
            byte n = (byte)Math.Min(list.Count, byte.MaxValue);
            U8(ref n);
            return Items(list, n, item);
        }

        /// <summary>A list with a two-byte count; read, a count longer than what is left of the message is refused.</summary>
        public NetIo List16<T>(List<T> list, Item<T> item, int minBytes = 1)
        {
            ushort n = (ushort)list.Count;
            if (_r != null) n = (ushort)_r.Count16(minBytes);
            else _w!.U16(n);
            return Items(list, n, item);
        }

        private NetIo Items<T>(List<T> list, int n, Item<T> item)
        {
            if (_r != null)
            {
                list.Clear();
                for (int i = 0; i < n; i++)
                {
                    T v = default!;
                    item(this, ref v);
                    list.Add(v);
                }
                return this;
            }
            for (int i = 0; i < n; i++)
            {
                T v = list[i];
                item(this, ref v);
            }
            return this;
        }

        public static readonly Item<byte> Byte = (NetIo io, ref byte v) => io.U8(ref v);
        public static readonly Item<ushort> UShort = (NetIo io, ref ushort v) => io.U16(ref v);
        public static readonly Item<uint> UInt = (NetIo io, ref uint v) => io.U32(ref v);
    }
}
