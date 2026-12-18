using System;
using System.Net;
using System.Net.Sockets;

namespace UDP_Relay_Core
{
    /// <summary>
    /// A single IP address or a CIDR range ("192.168.1.0/24", "2001:db8::/32") used to decide
    /// which senders a relay direction accepts. IPv4-mapped IPv6 addresses ("::ffff:10.0.0.1")
    /// are treated as their IPv4 form on both sides.
    /// </summary>
    public sealed class IPAddressRange
    {
        private readonly byte[] _networkBytes;

        /// <summary>The network address (host bits cleared).</summary>
        public IPAddress Network { get; }

        /// <summary>Number of leading bits that must match; 32 (IPv4) or 128 (IPv6) for a single address.</summary>
        public int PrefixLength { get; }

        /// <summary>
        /// Creates a range from a network address and prefix length.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The prefix length does not fit the address family.</exception>
        public IPAddressRange(IPAddress address, int prefixLength)
        {
            if (address == null) throw new ArgumentNullException(nameof(address));
            IPAddress normalized = Normalize(address);
            int maxBits = normalized.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            if (prefixLength < 0 || prefixLength > maxBits)
            {
                throw new ArgumentOutOfRangeException(nameof(prefixLength), $"Prefix length must be between 0 and {maxBits}.");
            }

            _networkBytes = normalized.GetAddressBytes();
            ClearHostBits(_networkBytes, prefixLength);
            Network = new IPAddress(_networkBytes);
            PrefixLength = prefixLength;
        }

        /// <summary>
        /// Parses "a.b.c.d", "a.b.c.d/nn" or the IPv6 equivalents.
        /// </summary>
        /// <exception cref="FormatException">The text is not an address or CIDR range.</exception>
        public static IPAddressRange Parse(string text)
        {
            if (!TryParse(text, out IPAddressRange? range))
            {
                throw new FormatException($"Not an IP address or CIDR range: '{text}'.");
            }
            return range!;
        }

        /// <summary>
        /// Tries to parse "a.b.c.d", "a.b.c.d/nn" or the IPv6 equivalents.
        /// </summary>
        public static bool TryParse(string? text, out IPAddressRange? range)
        {
            range = null;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string trimmed = text!.Trim();
            int slash = trimmed.IndexOf('/');
            string addressPart = slash < 0 ? trimmed : trimmed.Substring(0, slash);
            if (!IPAddress.TryParse(addressPart, out IPAddress? address)) return false;

            IPAddress normalized = Normalize(address);
            int maxBits = normalized.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            int prefixLength = maxBits;
            if (slash >= 0)
            {
                if (!int.TryParse(trimmed.Substring(slash + 1), out prefixLength)) return false;
                // A prefix written for an IPv4-mapped IPv6 address counts IPv6 bits.
                if (address.AddressFamily == AddressFamily.InterNetworkV6 && address.IsIPv4MappedToIPv6)
                {
                    prefixLength -= 96;
                }
                if (prefixLength < 0 || prefixLength > maxBits) return false;
            }

            range = new IPAddressRange(normalized, prefixLength);
            return true;
        }

        /// <summary>
        /// True when <paramref name="address"/> lies inside this range.
        /// </summary>
        public bool Contains(IPAddress address)
        {
            if (address == null) return false;
            byte[] candidate = Normalize(address).GetAddressBytes();
            if (candidate.Length != _networkBytes.Length) return false;

            ClearHostBits(candidate, PrefixLength);
            for (int i = 0; i < candidate.Length; i++)
            {
                if (candidate[i] != _networkBytes[i]) return false;
            }
            return true;
        }

        /// <inheritdoc />
        public override string ToString()
        {
            int maxBits = _networkBytes.Length * 8;
            return PrefixLength == maxBits ? Network.ToString() : Network + "/" + PrefixLength;
        }

        /// <summary>
        /// Maps an IPv4-mapped IPv6 address to plain IPv4, so dual-stack sockets match IPv4 rules.
        /// </summary>
        internal static IPAddress Normalize(IPAddress address)
        {
            return address.AddressFamily == AddressFamily.InterNetworkV6 && address.IsIPv4MappedToIPv6
                ? address.MapToIPv4()
                : address;
        }

        private static void ClearHostBits(byte[] bytes, int prefixLength)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                int bitsInThisByte = Math.Max(0, Math.Min(8, prefixLength - i * 8));
                bytes[i] &= (byte)(0xFF << (8 - bitsInThisByte));
            }
        }
    }
}
