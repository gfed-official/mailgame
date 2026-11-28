using System.Collections.Generic;

namespace PerformativeMail.Server.Dedicated
{
    /// <summary>The last lines of the server's log, kept for a crash dump (doc 07 §7.2).</summary>
    public sealed class LogRing
    {
        private readonly string[] _lines;
        private int _next, _count;

        public LogRing(int capacity = 50) { _lines = new string[capacity]; }

        public void Add(string line)
        {
            _lines[_next] = line;
            _next = (_next + 1) % _lines.Length;
            if (_count < _lines.Length) _count++;
        }

        /// <summary>Oldest first.</summary>
        public List<string> Lines()
        {
            var list = new List<string>(_count);
            int start = (_next - _count + _lines.Length) % _lines.Length;
            for (int i = 0; i < _count; i++) list.Add(_lines[(start + i) % _lines.Length]);
            return list;
        }
    }
}
