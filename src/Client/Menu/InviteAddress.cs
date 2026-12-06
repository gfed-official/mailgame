using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace PerformativeMail.Client.Menu
{
    /// <summary>What the Pause Menu's Invite view displays and copies (doc 09 §2.12).</summary>
    public readonly struct InviteInfo
    {
        public string Display { get; }
        public string? CopyValue { get; }
        public string Hint { get; }
        public string? SeedCode { get; }

        public InviteInfo(string display, string? copyValue, string hint, string? seedCode = null)
        {
            Display = display;
            CopyValue = copyValue;
            Hint = hint;
            SeedCode = seedCode;
        }
    }

    /// <summary>Formats the direct-IP join address shown in the Pause Menu's Invite view (Steam relay deferred, choice 185).</summary>
    public static class InviteAddress
    {
        /// <summary>Picks the best LAN IPv4 address from local interface candidates, falling back to loopback.</summary>
        public static string PickLocalIp(IEnumerable<string> candidates)
        {
            string? fallback = null;
            foreach (string raw in candidates)
            {
                if (!IPAddress.TryParse(raw, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) continue;
                if (IPAddress.IsLoopback(ip)) continue;
                byte[] b = ip.GetAddressBytes();
                // Skip link-local 169.254.x.x.
                if (b[0] == 169 && b[1] == 254) continue;
                bool privateLan = b[0] == 10
                    || (b[0] == 192 && b[1] == 168)
                    || (b[0] == 172 && b[1] >= 16 && b[1] <= 31);
                if (privateLan) return ip.ToString();
                fallback ??= ip.ToString();
            }
            return fallback ?? "127.0.0.1";
        }

        public static InviteInfo ForSession(bool isHost, int listenPort, string? remoteAddress, int remotePort, string? localIp, string? seedCode = null)
        {
            if (isHost)
            {
                if (listenPort > 0)
                {
                    string ip = string.IsNullOrWhiteSpace(localIp) ? "127.0.0.1" : localIp.Trim();
                    string address = JoinAddress.Format(ip, listenPort);
                    return new InviteInfo(address, address, $"Friends can join via Play -> Join using this address (UDP port {listenPort})", seedCode);
                }
                return new InviteInfo("Solo session (not listening)", null, "Start via Play -> Host Arcade to accept remote players", seedCode);
            }
            if (!string.IsNullOrWhiteSpace(remoteAddress))
            {
                int port = remotePort > 0 ? remotePort : JoinAddress.DefaultPort;
                string address = JoinAddress.Format(remoteAddress.Trim(), port);
                return new InviteInfo(address, address, "Share this server address so friends can join the session", seedCode);
            }
            return new InviteInfo("Not connected", null, "", seedCode);
        }
    }
}
