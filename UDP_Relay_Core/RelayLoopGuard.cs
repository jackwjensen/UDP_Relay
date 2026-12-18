using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace UDP_Relay_Core
{
    /// <summary>
    /// Detects relay routes that would forward a datagram back into one of the relay's own
    /// listeners — a forwarding loop that turns one packet into an endless broadcast storm.
    /// </summary>
    internal static class RelayLoopGuard
    {
        /// <summary>
        /// Returns a description of the first loop found, or null when no destination feeds a listener.
        /// </summary>
        internal static string? FindLoop(IReadOnlyCollection<IPEndPoint> listeners, IReadOnlyCollection<IPEndPoint> destinations)
        {
            HostAddresses? host = null; // enumerated only when a port actually collides
            foreach (IPEndPoint destination in destinations)
            {
                foreach (IPEndPoint listener in listeners)
                {
                    if (destination.Port != listener.Port) continue;

                    host ??= HostAddresses.Read();
                    if (Reaches(destination.Address, listener.Address, host))
                    {
                        return $"Forwarding to {destination} would feed the relay's own listener on {listener}, " +
                               "so every datagram would loop forever. Change the port or address of one of them.";
                    }
                }
            }
            return null;
        }

        private static bool Reaches(IPAddress target, IPAddress listenAddress, HostAddresses host)
        {
            target = IPAddressRange.Normalize(target);
            listenAddress = IPAddressRange.Normalize(listenAddress);

            if (target.Equals(listenAddress)) return true;

            // A broadcast reaches sockets bound to the wildcard address and, on Windows, sockets bound
            // to an address in the broadcast's subnet: treat every broadcast on a listening port as a loop.
            if (target.Equals(IPAddress.Broadcast) || host.DirectedBroadcasts.Contains(target)) return true;

            bool listenerIsWildcard = listenAddress.Equals(IPAddress.Any) || listenAddress.Equals(IPAddress.IPv6Any);
            bool targetIsThisHost = IPAddress.IsLoopback(target) || host.Unicast.Contains(target);
            return listenerIsWildcard && targetIsThisHost;
        }

        /// <summary>
        /// This host's unicast addresses and the directed broadcast address of each IPv4 subnet it is on.
        /// </summary>
        private sealed class HostAddresses
        {
            internal HashSet<IPAddress> Unicast { get; } = new HashSet<IPAddress>();
            internal HashSet<IPAddress> DirectedBroadcasts { get; } = new HashSet<IPAddress>();

            internal static HostAddresses Read()
            {
                var result = new HostAddresses();
                try
                {
                    foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        foreach (UnicastIPAddressInformation info in nic.GetIPProperties().UnicastAddresses)
                        {
                            IPAddress address = IPAddressRange.Normalize(info.Address);
                            result.Unicast.Add(address);
                            AddDirectedBroadcast(result, address, info);
                        }
                    }
                }
                catch (Exception ex) when (ex is NetworkInformationException || ex is PlatformNotSupportedException)
                {
                    // Without the interface list only loopback and exact matches are detected.
                    Logger.LogDebug("Could not read network interfaces for the loop check: " + ex.Message);
                }
                return result;
            }

            private static void AddDirectedBroadcast(HostAddresses result, IPAddress address, UnicastIPAddressInformation info)
            {
                if (address.AddressFamily != AddressFamily.InterNetwork) return;

                IPAddress? mask;
                try
                {
                    mask = info.IPv4Mask;
                }
                catch (PlatformNotSupportedException)
                {
                    return;
                }
                if (mask == null || mask.Equals(IPAddress.Any)) return;

                byte[] addressBytes = address.GetAddressBytes();
                byte[] maskBytes = mask.GetAddressBytes();
                if (maskBytes.Length != addressBytes.Length) return;

                byte[] broadcast = addressBytes.Select((b, i) => (byte)(b | ~maskBytes[i])).ToArray();
                result.DirectedBroadcasts.Add(new IPAddress(broadcast));
            }
        }
    }
}
