using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace PerformativeMail.Client.Menu
{
    /// <summary>
    /// Parses and validates a direct-connect address (<c>host</c>, <c>host:port</c>, <c>[ipv6]:port</c>,
    /// or bare IPv6) for both the Main Menu Join field and <c>--join=</c>.
    /// </summary>
    public static class JoinAddress
    {
        public const int DefaultPort = 24565;

        public static bool TryParse(string? raw, int defaultPort, out string host, out int port, out string? error)
        {
            host = "";
            port = defaultPort;
            error = null;

            string text = raw?.Trim() ?? "";
            if (text.Length == 0)
            {
                error = $"Enter a host address (e.g. 127.0.0.1 or 192.168.1.20:{defaultPort})";
                return false;
            }
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsWhiteSpace(text[i]) || char.IsControl(text[i]))
                {
                    error = "Address cannot contain spaces";
                    return false;
                }
            }

            if (text[0] == '[')
            {
                int close = text.IndexOf(']');
                if (close < 0)
                {
                    error = "Invalid IPv6 address: missing closing ']'";
                    return false;
                }
                string inner = text.Substring(1, close - 1);
                if (inner.Length == 0 || !IPAddress.TryParse(inner, out var v6) || v6.AddressFamily != AddressFamily.InterNetworkV6)
                {
                    error = "Invalid IPv6 address";
                    return false;
                }
                if (close + 1 < text.Length)
                {
                    if (text[close + 1] != ':' || !TryParsePort(text.Substring(close + 2), out port))
                    {
                        error = "Port must be a number between 1 and 65535";
                        return false;
                    }
                }
                host = inner;
                return true;
            }

            int firstColon = text.IndexOf(':');
            int lastColon = text.LastIndexOf(':');
            if (firstColon >= 0 && firstColon != lastColon)
            {
                // Bare IPv6 address (no brackets, default port).
                if (!IPAddress.TryParse(text, out var v6) || v6.AddressFamily != AddressFamily.InterNetworkV6)
                {
                    error = "Invalid IPv6 address";
                    return false;
                }
                host = text;
                return true;
            }

            string candidateHost = text;
            if (firstColon >= 0)
            {
                candidateHost = text.Substring(0, firstColon);
                string portPart = text.Substring(firstColon + 1);
                if (candidateHost.Length == 0)
                {
                    error = "Enter a host address before ':'";
                    return false;
                }
                if (!TryParsePort(portPart, out port))
                {
                    error = "Port must be a number between 1 and 65535";
                    return false;
                }
            }

            if (!IsValidHost(candidateHost, out error)) return false;
            host = candidateHost;
            return true;
        }

        public static string Format(string host, int port) =>
            host.IndexOf(':') >= 0 && !host.StartsWith("[", StringComparison.Ordinal)
                ? $"[{host}]:{port}"
                : $"{host}:{port}";

        private static bool TryParsePort(string text, out int port) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port >= 1 && port <= 65535;

        private static bool IsValidHost(string host, out string? error)
        {
            error = null;
            if (host.Length == 0 || host.Length > 253)
            {
                error = "Host address is invalid";
                return false;
            }
            if (host[0] == '.' || host[host.Length - 1] == '.')
            {
                error = "Host address cannot start or end with '.'";
                return false;
            }

            bool allDigitsAndDots = true;
            int labelLen = 0;
            for (int i = 0; i < host.Length; i++)
            {
                char c = host[i];
                if (c == '.')
                {
                    if (labelLen == 0 || host[i - 1] == '-')
                    {
                        error = "Host address is invalid";
                        return false;
                    }
                    labelLen = 0;
                    continue;
                }
                bool digit = c >= '0' && c <= '9';
                bool letter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
                if (!digit) allDigitsAndDots = false;
                if (!digit && !letter && c != '-')
                {
                    error = $"Invalid character '{c}' in host address";
                    return false;
                }
                if (labelLen == 0 && c == '-')
                {
                    error = "Host address is invalid";
                    return false;
                }
                labelLen++;
                if (labelLen > 63)
                {
                    error = "Host address is invalid";
                    return false;
                }
            }
            if (labelLen == 0 || host[host.Length - 1] == '-')
            {
                error = "Host address is invalid";
                return false;
            }

            if (allDigitsAndDots)
            {
                if (!IPAddress.TryParse(host, out var v4) || v4.AddressFamily != AddressFamily.InterNetwork || CountDots(host) != 3)
                {
                    error = "Invalid IPv4 address";
                    return false;
                }
            }
            return true;
        }

        private static int CountDots(string s)
        {
            int n = 0;
            for (int i = 0; i < s.Length; i++) if (s[i] == '.') n++;
            return n;
        }
    }
}
