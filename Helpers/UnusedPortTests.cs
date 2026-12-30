using System;
using System.Net;
using System.Net.Sockets;
using FiftyOne.Pipeline.Cloud.Tests.Common.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FiftyOne.Pipeline.Cloud.SeleniumTests.Tests;

/// <summary>
/// Checks the rules <see cref="TestHelpers.GetRandomUnusedPort()"/> chooses a
/// port by. No browser is started, so these run anywhere.
/// </summary>
[TestClass]
public class UnusedPortTests
{
    /// <summary>
    /// A port held on ::1 alone is not free. That is the port an HttpListener
    /// given localhost holds where localhost resolves to ::1 first, and a
    /// check of 127.0.0.1 alone, which is all Selenium makes, does not see
    /// it.
    /// </summary>
    [TestMethod]
    public void PortHeldOnIPv6LoopbackOnly_IsNotFree()
    {
        using var held = Listen(IPAddress.IPv6Loopback);
        Assert.IsFalse(TestHelpers.IsPortFree(Port(held)));
    }

    /// <summary>A port held on 127.0.0.1 alone is not free.</summary>
    [TestMethod]
    public void PortHeldOnIPv4LoopbackOnly_IsNotFree()
    {
        using var held = Listen(IPAddress.Loopback);
        Assert.IsFalse(TestHelpers.IsPortFree(Port(held)));
    }

    /// <summary>
    /// A port offered while something holds it on ::1 is turned down, and the
    /// port given is another.
    /// </summary>
    [TestMethod]
    public void GetRandomUnusedPort_PortHeldOnIPv6Loopback_IsNotGiven()
    {
        using var held = Listen(IPAddress.IPv6Loopback);
        var heldPort = Port(held);
        var offers = 0;
        var port = TestHelpers.GetRandomUnusedPort(() =>
            offers++ == 0 ? heldPort : TestHelpers.OfferedPort());
        Assert.AreNotEqual(heldPort, port);
        Assert.IsTrue(offers > 1, "the held port must have been offered");
    }

    /// <summary>
    /// A port given once is not given again, even when nothing listens on it
    /// yet, because the server it was given to may not have started.
    /// </summary>
    [TestMethod]
    public void GetRandomUnusedPort_PortGivenBefore_IsNotGivenAgain()
    {
        var given = TestHelpers.GetRandomUnusedPort();
        var offers = 0;
        var port = TestHelpers.GetRandomUnusedPort(() =>
            offers++ == 0 ? given : TestHelpers.OfferedPort());
        Assert.AreNotEqual(given, port);
        Assert.IsTrue(offers > 1, "the given port must have been offered");
    }

    /// <summary>
    /// When every port offered is held, the search stops after
    /// <see cref="TestHelpers.PortOfferLimit"/> offers and says why.
    /// </summary>
    [TestMethod]
    public void GetRandomUnusedPort_EveryPortHeld_StopsAtTheLimit()
    {
        using var held = Listen(IPAddress.Loopback);
        var heldPort = Port(held);
        var offers = 0;
        Assert.Throws<InvalidOperationException>(
            () => TestHelpers.GetRandomUnusedPort(() =>
            {
                offers++;
                return heldPort;
            }));
        Assert.AreEqual(TestHelpers.PortOfferLimit, offers);
    }

    /// <summary>
    /// A socket listening on <paramref name="address"/> at a port the
    /// operating system chose. The test is inconclusive on a machine with no
    /// IPv6 loopback address when one is asked for.
    /// </summary>
    private static Socket Listen(IPAddress address)
    {
        var socket = new Socket(
            address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            socket.Bind(new IPEndPoint(address, 0));
            socket.Listen(1);
            return socket;
        }
        catch (SocketException e) when (
            address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            socket.Dispose();
            Assert.Inconclusive(
                "This machine has no IPv6 loopback address to listen on. "
                + e.Message);
            return null;
        }
    }

    private static int Port(Socket socket) =>
        ((IPEndPoint)socket.LocalEndPoint).Port;
}
