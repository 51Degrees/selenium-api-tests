using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace FiftyOne.Pipeline.Cloud.Tests.Common.Helpers;

public static partial class TestHelpers
{
    /// <summary>
    /// Ports <see cref="GetRandomUnusedPort()"/> asks the operating system for
    /// before it gives up. A port is turned down only when something holds it
    /// or this run has given it out already, so a run never comes near this
    /// many.
    /// </summary>
    public const int PortOfferLimit = 1000;

    private static readonly object _portsLock = new object();

    private static readonly HashSet<int> _portsGiven = new HashSet<int>();

    /// <summary>
    /// A port for a server this suite starts on this machine, the test pages,
    /// proxies and examples it serves and the browser drivers alike. The port
    /// is free on IPv4 and on IPv6 when it is chosen, and no other caller in
    /// this run is given it, so no two of those servers can share a port.
    /// </summary>
    /// <remarks>
    /// The servers are reached as localhost. On Linux and macOS an
    /// HttpListener given localhost binds only the first address the name
    /// resolves to, which can be ::1 rather than 127.0.0.1. A port checked on
    /// IPv4 alone, as Selenium checks the ports it chooses for drivers, can
    /// already be held on ::1, and a client asking for localhost then reaches
    /// the listener on ::1 rather than the driver.
    /// </remarks>
    /// <returns>The port.</returns>
    public static int GetRandomUnusedPort() =>
        GetRandomUnusedPort(OfferedPort);

    /// <summary>
    /// As <see cref="GetRandomUnusedPort()"/>, taking each candidate from
    /// <paramref name="offer"/> so the rules can be tested with a port the
    /// operating system would only offer by chance.
    /// </summary>
    /// <param name="offer">Gives a candidate port.</param>
    /// <returns>The port.</returns>
    internal static int GetRandomUnusedPort(Func<int> offer)
    {
        if (offer == null)
        {
            throw new ArgumentNullException(nameof(offer));
        }
        lock (_portsLock)
        {
            for (var offered = 0; offered < PortOfferLimit; offered++)
            {
                var port = offer();
                if (IsPortFree(port) && _portsGiven.Add(port))
                {
                    return port;
                }
            }
        }
        throw new InvalidOperationException(
            $"None of the {PortOfferLimit} ports offered was free on both IPv4 "
            + "and IPv6 and not already given to a server in this run.");
    }

    /// <summary>
    /// The addresses <see cref="IsPortFree"/> binds, being each family's
    /// wildcard and loopback address. Linux turns down either bind while a
    /// socket holds the other address, but Windows allows it, so both are
    /// tried.
    /// </summary>
    private static readonly IPAddress[] _ipv4Addresses =
        { IPAddress.Any, IPAddress.Loopback };

    private static readonly IPAddress[] _ipv6Addresses =
        { IPAddress.IPv6Any, IPAddress.IPv6Loopback };

    /// <summary>
    /// True when no socket holds <paramref name="port"/> on the IPv4 or IPv6
    /// loopback address or on either wildcard address. Where IPv6 is
    /// switched off nothing can hold the port there, so only IPv4 decides.
    /// </summary>
    /// <param name="port">The port.</param>
    /// <returns>True when the port is free.</returns>
    public static bool IsPortFree(int port) =>
        _ipv4Addresses.All(address => CanBind(address, port))
        && (Socket.OSSupportsIPv6 == false
            || _ipv6Addresses.All(address => CanBind(address, port)));

    /// <summary>
    /// True when a socket can bind <paramref name="port"/> on
    /// <paramref name="address"/>. An IPv6 socket is kept to IPv6, so its
    /// answer does not depend on the machine's default for sockets that
    /// serve both families.
    /// </summary>
    private static bool CanBind(IPAddress address, int port)
    {
        var family = address.AddressFamily;
        try
        {
            using var socket = new Socket(
                family, SocketType.Stream, ProtocolType.Tcp);
            if (family == AddressFamily.InterNetworkV6)
            {
                socket.DualMode = false;
            }
            socket.Bind(new IPEndPoint(address, port));
            return true;
        }
        catch (SocketException e) when (
            e.SocketErrorCode == SocketError.AddressAlreadyInUse
            || e.SocketErrorCode == SocketError.AccessDenied)
        {
            return false;
        }
        catch (SocketException e) when (
            family == AddressFamily.InterNetworkV6
            && (e.SocketErrorCode == SocketError.AddressFamilyNotSupported
                || e.SocketErrorCode == SocketError.AddressNotAvailable))
        {
            // IPv6 is switched off on this machine, so no server can hold the
            // port on it.
            return true;
        }
    }

    /// <summary>A port the operating system finds free on IPv4.</summary>
    /// <returns>The port.</returns>
    internal static int OfferedPort()
    {
        using var socket = new Socket(
            AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Any, 0));
        return ((IPEndPoint)socket.LocalEndPoint).Port;
    }
}
