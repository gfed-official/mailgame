using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Net;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>The Large Island is 260 tiles wide: no request factory may narrow a tile coordinate below 16 bits on the wire.</summary>
    public class TileCoordWireTests
    {
        private static readonly Regex TileParam = new Regex("^(t[xz]|[xz][01]|head[XZ])$");

        [Fact]
        public void EveryTileCoordinate_TravelsAsU16()
        {
            int checkedParams = 0;
            var narrowed = new List<string>();
            foreach (var factory in typeof(SimRequest).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.ReturnType == typeof(SimRequest)))
            {
                var ps = factory.GetParameters();
                foreach (var tile in ps.Where(p => p.ParameterType == typeof(int) && TileParam.IsMatch(p.Name!)))
                {
                    byte[] Encode(int value)
                    {
                        var args = ps.Select(p => p == tile ? value : Arg(p)).ToArray();
                        var w = new NetWriter();
                        RequestMsg.Write(w, (SimRequest)factory.Invoke(null, args)!);
                        return w.ToArray();
                    }
                    if (Encode(300).SequenceEqual(Encode(300 - 256)))
                        narrowed.Add($"SimRequest.{factory.Name}({tile.Name}): tile 300 and tile 44 encode the same; tile coordinates must travel as u16 (see SimRequest.X/Y)");
                    checkedParams++;
                }
            }
            Assert.True(narrowed.Count == 0, string.Join("\n", narrowed));
            Assert.True(checkedParams >= 18, $"only {checkedParams} tile coordinate parameters matched {TileParam}; were the factories' parameters renamed?");
        }

        private static object? Arg(ParameterInfo p)
        {
            var t = p.ParameterType;
            if (t == typeof(int)) return 1;
            if (t == typeof(uint)) return 1u;
            if (t == typeof(ushort)) return (ushort)1;
            if (t == typeof(float)) return 1f;
            return p.HasDefaultValue ? p.DefaultValue : System.Activator.CreateInstance(t);
        }
    }
}
