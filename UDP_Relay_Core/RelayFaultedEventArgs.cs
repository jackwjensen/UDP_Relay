using System;
using System.Net;

namespace UDP_Relay_Core
{
    /// <summary>
    /// Describes a relay direction that stopped because of an unexpected error
    /// (see <see cref="UDP_Relay.RelayFaulted"/>).
    /// </summary>
    public sealed class RelayFaultedEventArgs : EventArgs
    {
        /// <summary>The end point the stopped direction listened on.</summary>
        public IPEndPoint LocalEndPoint { get; }

        /// <summary>The end point the stopped direction forwarded to.</summary>
        public IPEndPoint RelayEndPoint { get; }

        /// <summary>The error that stopped it.</summary>
        public Exception Exception { get; }

        /// <summary>Creates the event data.</summary>
        public RelayFaultedEventArgs(IPEndPoint localEndPoint, IPEndPoint relayEndPoint, Exception exception)
        {
            LocalEndPoint = localEndPoint;
            RelayEndPoint = relayEndPoint;
            Exception = exception;
        }
    }
}
