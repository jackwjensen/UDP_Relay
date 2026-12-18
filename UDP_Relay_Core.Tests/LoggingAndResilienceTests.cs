using System.Net.Sockets;
using System.Text;
using UDP_Relay_Core;
using Xunit;

namespace UDP_Relay_Core.Tests;

/// <summary>
/// Tests for payload escaping (log-injection safety) and the transient socket errors the relay survives.
/// </summary>
public class LoggingAndResilienceTests
{
    [Fact]
    public void EscapePayload_keeps_printable_text_and_escapes_line_breaks()
    {
        byte[] payload = Encoding.UTF8.GetBytes("A1\r\nFAKE LINE\\");
        Assert.Equal("A1\\x0D\\x0AFAKE LINE\\x5C", UDP_Relay.EscapePayload(payload));
    }

    [Fact]
    public void EscapePayload_escapes_non_ascii_bytes()
    {
        Assert.Equal("\\x00\\xFF", UDP_Relay.EscapePayload(new byte[] { 0x00, 0xFF }));
    }

    [Theory]
    [InlineData(SocketError.ConnectionReset, true)]
    [InlineData(SocketError.ConnectionRefused, true)]
    [InlineData(SocketError.NetworkReset, true)]      // Windows: ICMP "TTL expired"
    [InlineData(SocketError.HostUnreachable, true)]
    [InlineData(SocketError.NetworkUnreachable, true)]
    [InlineData(SocketError.AddressAlreadyInUse, false)]
    public void IsDestinationUnreachable_classifies_socket_errors(SocketError error, bool expected)
    {
        Assert.Equal(expected, UDP_Relay.IsDestinationUnreachable(new SocketException((int)error)));
    }

    [Fact]
    public void IsDestinationUnreachable_rejects_non_socket_errors()
    {
        Assert.False(UDP_Relay.IsDestinationUnreachable(new InvalidOperationException()));
    }
}
