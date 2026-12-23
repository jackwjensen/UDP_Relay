using System.Net;
using System.Net.Sockets;
using System.Text;
using UDP_Relay_Core;
using Xunit;

namespace UDP_Relay_Core.Tests;

/// <summary>
/// Tests for the per-direction sender allow-list and the forwarding-loop guard.
/// </summary>
public class SourceFilterAndLoopTests
{
    private static int GetFreeUdpPort()
    {
        using var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
    }

    [Theory]
    [InlineData("192.168.1.0/24", "192.168.1.77", true)]
    [InlineData("192.168.1.0/24", "192.168.2.1", false)]
    [InlineData("10.0.0.5", "10.0.0.5", true)]
    [InlineData("10.0.0.5", "::ffff:10.0.0.5", true)]
    [InlineData("2001:db8::/32", "2001:db8::1", true)]
    [InlineData("2001:db8::/32", "10.0.0.5", false)]
    public void IPAddressRange_contains(string range, string address, bool expected)
    {
        Assert.Equal(expected, IPAddressRange.Parse(range).Contains(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("not-an-ip")]
    [InlineData("10.0.0.0/33")]
    [InlineData("")]
    public void IPAddressRange_rejects_invalid_text(string text)
    {
        Assert.False(IPAddressRange.TryParse(text, out _));
    }

    [Fact]
    public void StartRelaying_refuses_a_route_back_into_its_own_listener()
    {
        int port = GetFreeUdpPort();
        using var relay = new UDP_Relay();
        Assert.Throws<InvalidOperationException>(() =>
            relay.StartRelaying(new IPEndPoint(IPAddress.Loopback, port), new IPEndPoint(IPAddress.Loopback, port)));
    }

    [Fact]
    public void StartRelaying_refuses_a_broadcast_onto_an_existing_listening_port()
    {
        // Three distinct ports, so the only loop is the second route broadcasting onto the first listener.
        int listenPort = GetFreeUdpPort();
        int firstDestinationPort = GetFreeUdpPort();
        int secondListenPort = GetFreeUdpPort();
        using var relay = new UDP_Relay();
        relay.StartRelaying(new IPEndPoint(IPAddress.Any, listenPort), new IPEndPoint(IPAddress.Loopback, firstDestinationPort));
        Assert.Throws<InvalidOperationException>(() =>
            relay.StartRelaying(new IPEndPoint(IPAddress.Loopback, secondListenPort), new IPEndPoint(IPAddress.Broadcast, listenPort)));
        relay.StopRelaying();
    }

    [Fact]
    public async Task Datagram_from_a_sender_not_on_the_allow_list_is_dropped()
    {
        using var destination = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        int destinationPort = ((IPEndPoint)destination.Client.LocalEndPoint!).Port;
        int relayListenPort = GetFreeUdpPort();

        var options = new RelayOptions();
        options.AllowedSources.Add(IPAddressRange.Parse("203.0.113.10")); // loopback is not allowed

        using var relay = new UDP_Relay();
        relay.StartRelaying(new IPEndPoint(IPAddress.Loopback, relayListenPort),
            new IPEndPoint(IPAddress.Loopback, destinationPort), options);

        byte[] payload = Encoding.UTF8.GetBytes("must-not-arrive");
        CancellationToken testToken = TestContext.Current.CancellationToken;
        var receiveTask = destination.ReceiveAsync(testToken).AsTask();
        using (var sender = new UdpClient())
        {
            for (int i = 0; i < 5; i++)
            {
                await sender.SendAsync(payload, payload.Length, new IPEndPoint(IPAddress.Loopback, relayListenPort));
                await Task.Delay(100, testToken);
            }
        }

        bool arrived = await Task.WhenAny(receiveTask, Task.Delay(1000, testToken)) == receiveTask;
        relay.StopRelaying();
        Assert.False(arrived, "A datagram from a sender outside the allow-list was forwarded.");
    }
}
