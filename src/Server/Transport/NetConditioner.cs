using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Net;

namespace PerformativeMail.Server.Transport
{
    /// <summary>
    /// The network conditioner on a real path (doc 06 §9, doc 12 M5 "100 ms / 2 % loss"): latency,
    /// jitter and loss added on one end of the wire, by a wrapper of the transport (ADR-0011: the
    /// server and the client see only <see cref="IServerTransport"/> / <see cref="IClientTransport"/>).
    /// Latency and jitter apply to every channel; loss only to the unreliable one, as the loopback
    /// hub's does — a dropped reliable packet above ENet's reliability would be lost for good.
    /// Packets are never reordered: a jittered packet that would overtake the one before it waits
    /// for it, so a reliable channel stays ordered and the unreliable one stays as ENet sequences it.
    /// Both ends conditioned give the round trip twice the one-way delay, as a real link would.
    /// </summary>
    public sealed class NetConditioner
    {
        public double LatencyMs { get; }
        public double JitterMs { get; }
        /// <summary>0..1, the unreliable channel only.</summary>
        public double Loss { get; }
        public bool Active => LatencyMs > 0 || JitterMs > 0 || Loss > 0;

        /// <summary>Unreliable packets dropped, each way.</summary>
        public long DroppedOut { get; private set; }
        public long DroppedIn { get; private set; }

        private readonly Func<double> _nowMs;
        private readonly Random _rng;

        /// <param name="nowMs">A monotonic clock in milliseconds (a Stopwatch in the game, a counter in tests).</param>
        public NetConditioner(double latencyMs, double jitterMs, double lossPercent, Func<double> nowMs, int seed = 1)
        {
            LatencyMs = Math.Max(0, latencyMs);
            JitterMs = Math.Max(0, jitterMs);
            Loss = Math.Clamp(lossPercent / 100.0, 0, 1);
            _nowMs = nowMs;
            _rng = new Random(seed);
        }

        public double Now => _nowMs();

        /// <summary>When a packet offered now may go on, never before <paramref name="notBefore"/> (the one ahead of it).</summary>
        internal double DueAt(double notBefore)
        {
            double delay = LatencyMs;
            if (JitterMs > 0) delay += (_rng.NextDouble() * 2 - 1) * JitterMs;
            return Math.Max(notBefore, Now + Math.Max(0, delay));
        }

        internal bool Drop(NetChannel channel, bool outbound)
        {
            if (channel != NetChannel.Unreliable || Loss <= 0 || _rng.NextDouble() >= Loss) return false;
            if (outbound) DroppedOut++;
            else DroppedIn++;
            return true;
        }

        public override string ToString() =>
            FormattableString.Invariant($"{LatencyMs:0} ms ± {JitterMs:0} ms one way, {Loss * 100:0.#} % unreliable loss");
    }

    /// <summary>A server transport with a <see cref="NetConditioner"/> on it: what it sends and what it hears arrive late, and some unreliable packets not at all.</summary>
    public sealed class ConditionedServerTransport : IServerTransport, IServerTransportHandler
    {
        private enum Kind : byte { Connect, Disconnect, Data, DropPeer }

        private struct Packet
        {
            public Kind Kind;
            public int Connection;
            public NetChannel Channel;
            public byte[] Data;
            public double Due;
        }

        private readonly IServerTransport _inner;
        public NetConditioner Conditioner { get; }
        private readonly Queue<Packet> _out = new Queue<Packet>();
        private readonly Queue<Packet> _in = new Queue<Packet>();
        private double _lastOut, _lastIn;

        public ConditionedServerTransport(IServerTransport inner, NetConditioner conditioner)
        {
            _inner = inner;
            Conditioner = conditioner;
        }

        public void Poll(IServerTransportHandler handler)
        {
            Pump();
            _inner.Poll(this);
            double now = Conditioner.Now;
            while (_in.Count > 0 && _in.Peek().Due <= now)
            {
                var p = _in.Dequeue();
                switch (p.Kind)
                {
                    case Kind.Connect: handler.OnClientConnected(p.Connection); break;
                    case Kind.Disconnect: handler.OnClientDisconnected(p.Connection); break;
                    default: handler.OnClientData(p.Connection, p.Channel, p.Data); break;
                }
            }
        }

        /// <summary>Puts on the wire what is due: called at each poll and once a frame before the socket's flush.</summary>
        public void Pump()
        {
            double now = Conditioner.Now;
            while (_out.Count > 0 && _out.Peek().Due <= now)
            {
                var p = _out.Dequeue();
                if (p.Kind == Kind.DropPeer) _inner.Disconnect(p.Connection);
                else _inner.Send(p.Connection, p.Channel, p.Data);
            }
        }

        public void Send(int connectionId, NetChannel channel, byte[] data)
        {
            if (Conditioner.Drop(channel, outbound: true)) return;
            _lastOut = Conditioner.DueAt(_lastOut);
            _out.Enqueue(new Packet { Kind = Kind.Data, Connection = connectionId, Channel = channel, Data = data, Due = _lastOut });
        }

        /// <summary>After what was sent before it (a refusal's reason goes out first).</summary>
        public void Disconnect(int connectionId)
        {
            _lastOut = Conditioner.DueAt(_lastOut);
            _out.Enqueue(new Packet { Kind = Kind.DropPeer, Connection = connectionId, Data = Array.Empty<byte>(), Due = _lastOut });
        }

        // What the socket hears, held back.
        void IServerTransportHandler.OnClientConnected(int connectionId) => In(Kind.Connect, connectionId, default, Array.Empty<byte>());
        void IServerTransportHandler.OnClientDisconnected(int connectionId) => In(Kind.Disconnect, connectionId, default, Array.Empty<byte>());
        void IServerTransportHandler.OnClientData(int connectionId, NetChannel channel, byte[] data)
        {
            if (Conditioner.Drop(channel, outbound: false)) return;
            In(Kind.Data, connectionId, channel, data);
        }

        private void In(Kind kind, int connection, NetChannel channel, byte[] data)
        {
            _lastIn = Conditioner.DueAt(_lastIn);
            _in.Enqueue(new Packet { Kind = kind, Connection = connection, Channel = channel, Data = data, Due = _lastIn });
        }
    }

    /// <summary>A client transport with a <see cref="NetConditioner"/> on it.</summary>
    public sealed class ConditionedClientTransport : IClientTransport, IClientTransportHandler
    {
        private enum Kind : byte { Connected, Disconnected, Data }

        private struct Packet
        {
            public Kind Kind;
            public NetChannel Channel;
            public byte[] Data;
            public double Due;
        }

        private readonly IClientTransport _inner;
        public NetConditioner Conditioner { get; }
        private readonly Queue<Packet> _out = new Queue<Packet>();
        private readonly Queue<Packet> _in = new Queue<Packet>();
        private double _lastOut, _lastIn;

        public ConditionedClientTransport(IClientTransport inner, NetConditioner conditioner)
        {
            _inner = inner;
            Conditioner = conditioner;
        }

        public void Poll(IClientTransportHandler handler)
        {
            Pump();
            _inner.Poll(this);
            double now = Conditioner.Now;
            while (_in.Count > 0 && _in.Peek().Due <= now)
            {
                var p = _in.Dequeue();
                switch (p.Kind)
                {
                    case Kind.Connected: handler.OnConnected(); break;
                    case Kind.Disconnected: handler.OnDisconnected(); break;
                    default: handler.OnData(p.Channel, p.Data); break;
                }
            }
        }

        /// <summary>Puts on the wire what is due: called at each poll and once a frame before the socket's flush.</summary>
        public void Pump()
        {
            double now = Conditioner.Now;
            while (_out.Count > 0 && _out.Peek().Due <= now)
            {
                var p = _out.Dequeue();
                _inner.Send(p.Channel, p.Data);
            }
        }

        public void Send(NetChannel channel, byte[] data)
        {
            if (Conditioner.Drop(channel, outbound: true)) return;
            _lastOut = Conditioner.DueAt(_lastOut);
            _out.Enqueue(new Packet { Kind = Kind.Data, Channel = channel, Data = data, Due = _lastOut });
        }

        /// <summary>At once: who closes is leaving, and what it had still to send is of no use to anybody.</summary>
        public void Close() => _inner.Close();

        void IClientTransportHandler.OnConnected() => In(Kind.Connected, default, Array.Empty<byte>());
        void IClientTransportHandler.OnDisconnected() => In(Kind.Disconnected, default, Array.Empty<byte>());
        void IClientTransportHandler.OnData(NetChannel channel, byte[] data)
        {
            if (Conditioner.Drop(channel, outbound: false)) return;
            In(Kind.Data, channel, data);
        }

        private void In(Kind kind, NetChannel channel, byte[] data)
        {
            _lastIn = Conditioner.DueAt(_lastIn);
            _in.Enqueue(new Packet { Kind = kind, Channel = channel, Data = data, Due = _lastIn });
        }
    }
}
