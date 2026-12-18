using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Net;
using System.Text;
using System.Threading;
using System.IO.IsolatedStorage;
using System.Threading.Tasks;
using System.Diagnostics;

namespace UDP_Relay_Core
{
    public class UDP_Relay: IDisposable
    {
        private bool _isRunning = false;
        public bool IsRunning { get => _isRunning; }
        private bool _isStopping = false;
        public bool IsStopping { get => _isStopping; }

        /// <summary>
        /// Raised when a relay direction stops because of an unexpected error. It does not restart
        /// by itself; a host should treat this as fatal (log it, and exit so it can be restarted).
        /// </summary>
        public event EventHandler<RelayFaultedEventArgs>? RelayFaulted;

        private List<Task>? _relayTasks;
        private readonly List<(IPEndPoint Local, IPEndPoint Relay)> _routes = new List<(IPEndPoint Local, IPEndPoint Relay)>();
        private CancellationTokenSource? _cancellationTokenSource;
        private bool disposedValue;

        /// <summary>
        /// Constructor
        /// </summary>
        public UDP_Relay()
        {
            _relayTasks = new List<Task>();
        }

        /// <summary>
        /// Sends data to a remote end point.
        /// </summary>
        /// <param name="remoteEndPoint">Target to receive data.</param>
        /// <param name="data">The data to send.</param>
        /// <exception cref="Exception">Error happened.</exception>
        public void Send(IPEndPoint remoteEndPoint, Byte[] data)
        {
            try
            {
                using (UdpClient udpClient = new UdpClient(remoteEndPoint.AddressFamily)
                {
                    EnableBroadcast = true,
                })
                {
                    int sentBytes = udpClient.Send(data, data.Length, remoteEndPoint);
                    if (sentBytes != data.Length)
                    {
                        throw new Exception("Number of sent bytes does not match data length!");
                    }
                }
            }
            catch (SocketException ex)
            {
                if (ex.ErrorCode != 10060)
                {
                    Logger.Log("Socket exception: " + remoteEndPoint, ex);
                    throw;
                }
                else
                {
                    Logger.LogTrace("Timeout when trying to send: " + remoteEndPoint);
                }
            }
        }

        /// <summary>
        /// Receives data from a local end point.
        /// </summary>
        /// <param name="localEndPoint">The local interface and port to listen on.</param>
        /// <param name="timeOut">0 = no timeout, positive value for timeout in milliseconds.</param>
        /// <param name="receiveEndPoint">Optional remote end point to receive data from - will limit to only receive from that end point.</param>
        /// <returns>Data received or empty byte[] if timeout.</returns>
        public byte[] Receive(IPEndPoint localEndPoint, int timeOut = 0, IPEndPoint? receiveEndPoint = null)
        {
            Byte[] data = new byte[0];
            try
            {
                using (UdpClient udpClient = new UdpClient(localEndPoint))
                {
                    if (timeOut > 0)
                    {
                        udpClient.Client.SendTimeout = timeOut;
                        udpClient.Client.ReceiveTimeout = timeOut;
                    }
                    if (receiveEndPoint == null)
                    { // If no receive endpoint given set to any address depending on address family
                        if (localEndPoint.AddressFamily == AddressFamily.InterNetworkV6)
                        { // Set to IPv6 any address
                            receiveEndPoint = new IPEndPoint(IPAddress.IPv6Any, 0);
                        }
                        else
                        { // Set to IPv4 any address
                            receiveEndPoint = new IPEndPoint(IPAddress.Any, 0);
                        }
                    }
                    data = udpClient.Receive(ref receiveEndPoint);
                }
            }
            catch (SocketException ex)
            {
                if (ex.ErrorCode != 10060)
                {
                    Logger.Log("Socket exception: " + localEndPoint, ex);
                    throw;
                }
                else
                {
                    Logger.LogTrace("Timeout when trying to receive: " + localEndPoint);
                }
            }
            return data;
        }

        /// <summary>
        /// Starts relaying data between a local end point and a remote end point, accepting
        /// datagrams from any sender.
        /// </summary>
        /// <param name="localEndPoint">End point to listen on.</param>
        /// <param name="relayEndPoint">End point to send received data to.</param>
        /// <exception cref="InvalidOperationException">The route would forward datagrams back into one of this relay's listeners.</exception>
        public void StartRelaying(IPEndPoint localEndPoint, IPEndPoint relayEndPoint)
        {
            StartRelaying(localEndPoint, relayEndPoint, new RelayOptions());
        }

        /// <summary>
        /// Starts relaying data between a local end point and a remote end point.
        /// </summary>
        /// <param name="localEndPoint">End point to listen on.</param>
        /// <param name="relayEndPoint">End point to send received data to.</param>
        /// <param name="options">Who may send to this direction, and related limits.</param>
        /// <exception cref="InvalidOperationException">The route would forward datagrams back into one of this relay's listeners.</exception>
        public void StartRelaying(IPEndPoint localEndPoint, IPEndPoint relayEndPoint, RelayOptions options)
        {
            if (localEndPoint == null) throw new ArgumentNullException(nameof(localEndPoint));
            if (relayEndPoint == null) throw new ArgumentNullException(nameof(relayEndPoint));
            if (options == null) throw new ArgumentNullException(nameof(options));

            // Check the new route against every route already running, in both directions: the new
            // destination must not feed an existing listener, and no existing destination may feed
            // the new listener.
            var listeners = _routes.Select(r => r.Local).Concat(new[] { localEndPoint }).ToList();
            var destinations = _routes.Select(r => r.Relay).Concat(new[] { relayEndPoint }).ToList();
            string? loop = RelayLoopGuard.FindLoop(listeners, destinations);
            if (loop != null)
            {
                throw new InvalidOperationException(loop);
            }
            _routes.Add((localEndPoint, relayEndPoint));

            _isRunning = true;
            if (_relayTasks == null)
            {
                _relayTasks = new List<Task>();
            }
            if (_cancellationTokenSource == null)
            {
                _cancellationTokenSource = new CancellationTokenSource();
            }
            CancellationToken token = _cancellationTokenSource.Token;
            // The token goes to RelayAsync only, not to Task.Run: given to Task.Run, a StopRelaying that
            // cancels before the task is scheduled leaves it Canceled without ever running, and the
            // Wait() in StopRelaying then throws. RelayAsync handles cancellation itself.
            Task t = Task.Run(() => RelayAsync(localEndPoint, relayEndPoint, options, token));
            _relayTasks.Add(t);
        }

        /// <summary>
        /// The actual task that relays data between a local end point and a remote end point.
        /// </summary>
        /// <param name="localEndPoint">End point to listen on.</param>
        /// <param name="relayEndPoint">End point to send received data to.</param>
        /// <param name="options">Allowed senders and related limits for this direction.</param>
        /// <param name="cancellationToken">Token for canceling the task.</param>
        /// <returns>Task for relaying data.</returns>
        private async Task RelayAsync(IPEndPoint localEndPoint, IPEndPoint relayEndPoint, RelayOptions options, CancellationToken cancellationToken)
        {
            try
            {
                string tName = localEndPoint + " - " + relayEndPoint;

                using (UdpClient udpClient = new UdpClient(localEndPoint))
                {
                    Logger.LogDebug("Relay task listening: " + tName);
                    while (!IsStopping && !cancellationToken.IsCancellationRequested)
                    {
                        try
                        {
                            // Receive data
                            UdpReceiveResult result = await udpClient.ReceiveAsync()
                                .WithCancellation(cancellationToken)
                                .ConfigureAwait(false)
                                ;
                            byte[] data = result.Buffer;

                            if (!options.IsAllowedSource(result.RemoteEndPoint.Address))
                            {
                                Logger.LogDebug("Dropped datagram from " + result.RemoteEndPoint + " (not an allowed source): " + tName);
                                continue;
                            }

                            // Send data
                            int sentBytes = await udpClient.SendAsync(data, data.Length, relayEndPoint)
                                .WithCancellation(cancellationToken)
                                .ConfigureAwait(false)
                                ;
                            if (sentBytes != data.Length)
                            {
                                throw new Exception("Received and sent data does not have same length! " + tName);
                            }

                            // Payload contents stay out of the logs unless the operator opts in: they can
                            // carry device codes or credentials, and anyone who can reach the port chooses them.
                            Logger.LogDebug("Relayed " + data.Length + " bytes from " + result.RemoteEndPoint + ": " + tName);
                            if (options.LogPayloads)
                            {
                                Logger.LogTrace("Payload from " + result.RemoteEndPoint + ": " + EscapePayload(data));
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            Logger.LogTrace("Task was canceled: " + tName);
                            udpClient.Close();
                        }
                        catch (Exception ex) when (IsDestinationUnreachable(ex))
                        {
                            // An ICMP error caused by a prior forward surfaces on the next receive:
                            // WSAECONNRESET (10054) on Windows / ECONNREFUSED on Linux for "port
                            // unreachable", WSAENETRESET (10052) on Windows for "TTL expired", or a
                            // host/network-unreachable error. The destination was momentarily
                            // unreachable — ignore it and keep relaying so this direction self-heals.
                            Logger.LogDebug("Destination unreachable, continuing relay: " + tName);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when StopRelaying cancels the task during shutdown — not an error.
                Logger.LogTrace("Relay task canceled: " + localEndPoint + " - " + relayEndPoint);
            }
            catch (Exception ex) when (cancellationToken.IsCancellationRequested)
            {
                // A socket operation can fault as the task is torn down on shutdown (e.g. the
                // client was closed mid-receive). Expected too — log at trace, not as an error.
                Logger.LogTrace("Relay task stopped during shutdown: " + ex.Message);
            }
            catch (Exception ex)
            {
                // This direction has stopped for good. Say so loudly and tell the host, which can
                // restart the process (the Service exits with a non-zero code for SCM recovery).
                Logger.Log("Relay direction stopped: " + localEndPoint + " - " + relayEndPoint, ex);
                RelayFaulted?.Invoke(this, new RelayFaultedEventArgs(localEndPoint, relayEndPoint, ex));
            }
        }

        /// <summary>
        /// Writes a payload as printable text: printable ASCII as is, everything else (including
        /// CR/LF, so a payload cannot forge log lines) as \xNN.
        /// </summary>
        internal static string EscapePayload(byte[] data)
        {
            var builder = new StringBuilder(data.Length);
            foreach (byte b in data)
            {
                if (b >= 0x20 && b < 0x7F && b != (byte)'\\')
                {
                    builder.Append((char)b);
                }
                else
                {
                    builder.Append("\\x").Append(b.ToString("X2"));
                }
            }
            return builder.ToString();
        }

        /// <summary>
        /// Returns true when an exception indicates the datagram's destination was unreachable.
        /// Windows raises "port unreachable" as WSAECONNRESET (ConnectionReset) and Linux as ECONNREFUSED
        /// (ConnectionRefused) on a receive that follows a send to a port with no listener; Windows
        /// raises an ICMP "TTL expired" as WSAENETRESET (NetworkReset). Host/network-unreachable
        /// errors are transient too. Anything else stops the direction (see <see cref="RelayFaulted"/>).
        /// </summary>
        internal static bool IsDestinationUnreachable(Exception ex)
        {
            SocketException? socketException = ex as SocketException;
            if (socketException == null && ex is AggregateException aggregate)
            {
                socketException = aggregate.Flatten().InnerException as SocketException;
            }
            return socketException != null
                && (socketException.SocketErrorCode == SocketError.ConnectionReset
                    || socketException.SocketErrorCode == SocketError.ConnectionRefused
                    || socketException.SocketErrorCode == SocketError.NetworkReset
                    || socketException.SocketErrorCode == SocketError.HostUnreachable
                    || socketException.SocketErrorCode == SocketError.NetworkUnreachable);
        }

        /// <summary>
        /// Stops relaying data.
        /// </summary>
        public void StopRelaying()
        {
            _isStopping = true;
            if (_cancellationTokenSource != null)
            {
                _cancellationTokenSource.Cancel();
            }

            if (_relayTasks != null)
            {
                foreach (Task t in _relayTasks)
                {
                    t.Wait();
                }
                _relayTasks.Clear();
            }
            _routes.Clear();

            _isRunning = false;
            _isStopping = false;
        }
        
        /// <inheritdoc />
        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    // TODO: dispose managed state (managed objects)
                    Logger.LogTrace("Disposing relay...");
                    StopRelaying();
                }

                // TODO: free unmanaged resources (unmanaged objects) and override finalizer
                // TODO: set large fields to null
                _relayTasks = null;
                _isRunning = false;
                _isStopping = false;
                Logger.LogTrace("Relay disposed");
                disposedValue = true;
            }
        }

        // // TODO: override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
        // ~UDP_Relay()
        // {
        //     // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        //     Dispose(disposing: false);
        // }

        /// <inheritdoc />
        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }
    }
}