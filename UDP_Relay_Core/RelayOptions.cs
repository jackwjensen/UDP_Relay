using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace UDP_Relay_Core
{
    /// <summary>
    /// Per-direction settings for one relay task started with
    /// <see cref="UDP_Relay.StartRelaying(IPEndPoint, IPEndPoint, RelayOptions)"/>.
    /// The defaults reproduce the original behaviour: any sender is accepted.
    /// </summary>
    public sealed class RelayOptions
    {
        /// <summary>
        /// Senders this direction accepts datagrams from. Empty = any sender (the default).
        /// A datagram from any other address is dropped, not forwarded.
        /// </summary>
        /// <remarks>
        /// UDP source addresses can be spoofed, so this list narrows who can use the relay but is no
        /// substitute for a firewall in front of a port reachable from an untrusted network.
        /// </remarks>
        public IList<IPAddressRange> AllowedSources { get; } = new List<IPAddressRange>();

        /// <summary>
        /// True when <paramref name="sender"/> may use this direction.
        /// </summary>
        public bool IsAllowedSource(IPAddress sender)
        {
            return AllowedSources.Count == 0 || AllowedSources.Any(range => range.Contains(sender));
        }
    }
}
