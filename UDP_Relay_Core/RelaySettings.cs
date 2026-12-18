using System;
using System.Collections.Generic;
using System.Net;

namespace UDP_Relay_Core
{
    /// <summary>
    /// The relay hosts' settings file: four endpoints plus the optional per-direction options.
    /// Shared by the Console and the Service so both read the same shape in the same way.
    /// </summary>
    /// <remarks>
    /// Optional elements (absent or empty = the default shown):
    /// <list type="bullet">
    /// <item><c>AllowedClientSources</c> — senders accepted on <c>ListeningClient</c> (any).</item>
    /// <item><c>AllowedServerSources</c> — senders accepted on <c>ListeningServer</c> (any).</item>
    /// <item><c>LogPayloads</c> — <c>true</c> also logs each payload, escaped, at Trace level (false).</item>
    /// </list>
    /// Lists are IP addresses or CIDR ranges separated by commas, semicolons or whitespace.
    /// </remarks>
    public sealed class RelaySettings
    {
        /// <summary>Where the relay listens for the device's packets.</summary>
        public IPEndPoint ListeningClient { get; }

        /// <summary>Where the relay forwards the device's packets (the remote server).</summary>
        public IPEndPoint SendingServer { get; }

        /// <summary>Where the relay listens for the server's replies.</summary>
        public IPEndPoint ListeningServer { get; }

        /// <summary>Where the relay forwards the replies (the device side).</summary>
        public IPEndPoint SendingClient { get; }

        /// <summary>Options for the device → server direction (listening on <see cref="ListeningClient"/>).</summary>
        public RelayOptions ClientToServer { get; } = new RelayOptions();

        /// <summary>Options for the server → device direction (listening on <see cref="ListeningServer"/>).</summary>
        public RelayOptions ServerToClient { get; } = new RelayOptions();

        /// <summary>Security warnings a host should log at startup (for example, a direction open to any sender).</summary>
        public IReadOnlyList<string> Warnings => _warnings;

        private readonly List<string> _warnings = new List<string>();

        private RelaySettings(XML_Wrapper xml, string root)
        {
            ListeningClient = xml.GetIPEndPoint($"/{root}/ListeningClientIP", $"/{root}/ListeningClientPort");
            SendingServer = xml.GetIPEndPoint($"/{root}/SendingServerIP", $"/{root}/SendingServerPort");
            ListeningServer = xml.GetIPEndPoint($"/{root}/ListeningServerIP", $"/{root}/ListeningServerPort");
            SendingClient = xml.GetIPEndPoint($"/{root}/SendingClientIP", $"/{root}/SendingClientPort");

            ReadAllowedSources(xml, $"/{root}/AllowedClientSources", ClientToServer, "ListeningClient", ListeningClient);
            ReadAllowedSources(xml, $"/{root}/AllowedServerSources", ServerToClient, "ListeningServer", ListeningServer);

            string? logPayloads = xml.GetOptionalNodeValue($"/{root}/LogPayloads");
            if (!string.IsNullOrWhiteSpace(logPayloads))
            {
                bool enabled = bool.Parse(logPayloads!.Trim());
                ClientToServer.LogPayloads = enabled;
                ServerToClient.LogPayloads = enabled;
            }
        }

        /// <summary>
        /// Reads the settings file.
        /// </summary>
        /// <param name="path">Path of the XML settings file.</param>
        /// <param name="rootElement">The file's root element, e.g. <c>UDP_Relay_Service</c>.</param>
        /// <exception cref="FormatException">A value cannot be parsed.</exception>
        /// <exception cref="InvalidOperationException">A required element is missing.</exception>
        public static RelaySettings Load(string path, string rootElement)
        {
            return new RelaySettings(new XML_Wrapper(path), rootElement);
        }

        /// <summary>
        /// Reads already-loaded settings.
        /// </summary>
        /// <param name="xml">The loaded settings file.</param>
        /// <param name="rootElement">The file's root element, e.g. <c>UDP_Relay_Service</c>.</param>
        public static RelaySettings Load(XML_Wrapper xml, string rootElement)
        {
            return new RelaySettings(xml, rootElement);
        }

        /// <summary>
        /// Starts both relay directions on <paramref name="relay"/>.
        /// </summary>
        public void StartRelaying(UDP_Relay relay)
        {
            relay.StartRelaying(ListeningClient, SendingServer, ClientToServer); // device -> remote server
            relay.StartRelaying(ListeningServer, SendingClient, ServerToClient); // server reply -> device
        }

        private void ReadAllowedSources(XML_Wrapper xml, string xPath, RelayOptions options, string listenerName, IPEndPoint listener)
        {
            string? value = xml.GetOptionalNodeValue(xPath);
            if (!string.IsNullOrWhiteSpace(value))
            {
                foreach (string entry in value!.Split(new[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    options.AllowedSources.Add(IPAddressRange.Parse(entry));
                }
            }

            if (options.AllowedSources.Count == 0)
            {
                string element = xPath.Substring(xPath.LastIndexOf('/') + 1);
                _warnings.Add($"{listenerName} ({listener}) accepts datagrams from any sender. " +
                              $"Set {element} to the addresses allowed to use it.");
            }
        }
    }
}
