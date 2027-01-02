using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using FiftyOne.Pipeline.Cloud.SeleniumTests.Helpers;
using FiftyOne.Pipeline.Cloud.Tests.Common.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenQA.Selenium.Chrome;

namespace FiftyOne.Pipeline.Cloud.SeleniumTests.Tests;

/// <summary>
/// Checks how a browser's DevTools port is read from its options and
/// checked against the ports the suite gave out. No browser is started, so
/// these run anywhere.
/// </summary>
[TestClass]
public class DevToolsPortClashTests
{
    /// <summary>The last DevTools port argument is the one read.</summary>
    [TestMethod]
    public void RequestedDevToolsPort_ReadsTheLastArgument()
    {
        var options = new ChromeOptions();
        options.AddArgument($"{BrowserDrivers.DevToolsPortArgument}1234");
        options.AddArgument($"{BrowserDrivers.DevToolsPortArgument}5678");
        Assert.AreEqual(5678, BrowserDrivers.RequestedDevToolsPort(options));
    }

    /// <summary>
    /// Options with no DevTools port, or port 0, leave the choice to the
    /// driver.
    /// </summary>
    [TestMethod]
    public void RequestedDevToolsPort_NoneOrZero_IsNull()
    {
        Assert.IsNull(BrowserDrivers.RequestedDevToolsPort(new ChromeOptions()));
        var zero = new ChromeOptions();
        zero.AddArgument($"{BrowserDrivers.DevToolsPortArgument}0");
        Assert.IsNull(BrowserDrivers.RequestedDevToolsPort(zero));
    }

    /// <summary>
    /// Options used for one start after another keep their port, as a session
    /// that started ends before the next starts.
    /// </summary>
    [TestMethod]
    public void GiveDevToolsPort_KeepsThePortWhenNoStartFailed()
    {
        var options = new ChromeOptions();
        BrowserDrivers.GiveDevToolsPort("Chrome", options);
        var first = BrowserDrivers.RequestedDevToolsPort(options);
        BrowserDrivers.GiveDevToolsPort("Chrome", options);
        Assert.IsNotNull(first);
        Assert.AreEqual(first, BrowserDrivers.RequestedDevToolsPort(options));
    }

    /// <summary>
    /// After a start that failed, options get another port, once, as a browser
    /// that hung can still hold the last one.
    /// </summary>
    [TestMethod]
    public void GiveDevToolsPort_GivesAnotherPortOnceAfterAFailedStart()
    {
        var options = new ChromeOptions();
        BrowserDrivers.GiveDevToolsPort("Chrome", options);
        var first = BrowserDrivers.RequestedDevToolsPort(options);
        using var service =
            ChromeDriverService.CreateDefaultService(DriverStartTests.StandInPath());
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            BrowserDrivers.StartChromium("Chrome", options, service, () =>
                throw new InvalidOperationException("session not created")));
        BrowserDrivers.GiveDevToolsPort("Chrome", options);
        var second = BrowserDrivers.RequestedDevToolsPort(options);
        BrowserDrivers.GiveDevToolsPort("Chrome", options);
        Assert.AreNotEqual(first, second);
        Assert.AreEqual(second, BrowserDrivers.RequestedDevToolsPort(options));
    }

    /// <summary>
    /// A port found held before the browser starts is a clash, and no start
    /// failed on it, so the options keep it.
    /// </summary>
    [TestMethod]
    public void GiveDevToolsPort_KeepsThePortAfterAClashBeforeTheStart()
    {
        var options = new ChromeOptions();
        BrowserDrivers.GiveDevToolsPort("Chrome", options);
        var port = BrowserDrivers.RequestedDevToolsPort(options);
        using var holder = new System.Net.Sockets.TcpListener(
            System.Net.IPAddress.Loopback, port.Value);
        holder.Start();
        using var service =
            ChromeDriverService.CreateDefaultService(DriverStartTests.StandInPath());
        Assert.ThrowsExactly<DevToolsPortClashException>(() =>
            BrowserDrivers.StartChromium("Chrome", options, service, () =>
                throw new InvalidOperationException("The browser was started.")));
        BrowserDrivers.GiveDevToolsPort("Chrome", options);
        Assert.AreEqual(port, BrowserDrivers.RequestedDevToolsPort(options));
    }

    /// <summary>A port the caller set is kept for every start.</summary>
    [TestMethod]
    public void GiveDevToolsPort_KeepsThePortTheCallerSet()
    {
        var options = new ChromeOptions();
        options.AddArgument("--remote-debugging-port=5678");
        BrowserDrivers.GiveDevToolsPort("Chrome", options);
        BrowserDrivers.GiveDevToolsPort("Chrome", options);
        Assert.AreEqual(5678, BrowserDrivers.RequestedDevToolsPort(options));
    }

    /// <summary>
    /// A DevTools port given to a server is a clash that names the server.
    /// </summary>
    [TestMethod]
    public void DevToolsPortClash_ServerPort_NamesTheServer()
    {
        var port = TestHelpers.GetRandomUnusedPort();
        var holder = BrowserDrivers.DevToolsPortClash("Chrome", port, 1);
        Assert.IsNotNull(holder);
        StringAssert.Contains(holder, nameof(DevToolsPortClashTests));
    }

    /// <summary>A DevTools port that is the driver's port is a clash.</summary>
    [TestMethod]
    public void DevToolsPortClash_DriverPort_IsAClash()
    {
        Assert.AreEqual(
            "Chrome's driver",
            BrowserDrivers.DevToolsPortClash("Chrome", 4444, 4444));
    }

    /// <summary>
    /// A port given for the browser's own DevTools is not a clash, so
    /// options used for one session after another can keep their port.
    /// </summary>
    [TestMethod]
    public void DevToolsPortClash_OwnDevToolsPort_IsNotAClash()
    {
        var port = TestHelpers.GetPortFor(BrowserDrivers.DevToolsUse("Chrome"));
        Assert.IsNull(BrowserDrivers.DevToolsPortClash("Chrome", port, 1));
        Assert.IsNotNull(BrowserDrivers.DevToolsPortClash("Edge", port, 1));
    }

    private static readonly IReadOnlyList<string> None = Array.Empty<string>();

    /// <summary>
    /// A session whose DevTools port turns out to be a server's port is
    /// ended, and the failure names the port.
    /// </summary>
    [TestMethod]
    public void StartChromium_SessionOnAServerPort_IsEndedAndFails()
    {
        var serverPort = TestHelpers.GetRandomUnusedPort();
        var ended = false;
        var e = Assert.Throws<DevToolsPortClashException>(() =>
            BrowserDrivers.StartChromium(
                "Chrome", null, 1, () => new object(),
                _ => serverPort, _ => ended = true, _ => None));
        Assert.IsTrue(ended, "The session must be ended.");
        StringAssert.Contains(e.Message, $"DevTools port is {serverPort}");
    }

    /// <summary>
    /// A DevTools port held when the browser is about to start fails before
    /// the browser is asked for, naming the port and where it is held.
    /// </summary>
    [TestMethod]
    public void StartChromium_RequestedPortHeld_FailsBeforeTheStart()
    {
        var port = TestHelpers.GetPortFor(BrowserDrivers.DevToolsUse("Chrome"));
        var started = false;
        var e = Assert.Throws<DevToolsPortClashException>(() =>
            BrowserDrivers.StartChromium<object>(
                "Chrome", port, 1, () => { started = true; return new object(); },
                _ => port, _ => { }, _ => new[] { "127.0.0.1" }));
        Assert.IsFalse(started, "The browser must not be started.");
        StringAssert.Contains(e.Message, $"DevTools port {port} is held on 127.0.0.1");
    }

    /// <summary>
    /// A start that fails while the DevTools port is held names the port
    /// and keeps the driver's error inside.
    /// </summary>
    [TestMethod]
    public void StartChromium_StartFailsWithThePortHeld_NamesThePort()
    {
        var port = TestHelpers.GetPortFor(BrowserDrivers.DevToolsUse("Chrome"));
        var calls = 0;
        var driverError = new InvalidOperationException(
            "session not created\nfrom chrome not reachable");
        var e = Assert.Throws<DevToolsPortClashException>(() =>
            BrowserDrivers.StartChromium<object>(
                "Chrome", port, 1, () => throw driverError,
                _ => port, _ => { },
                _ => calls++ == 0 ? None : new[] { "::1" }));
        Assert.AreSame(driverError, e.InnerException);
        StringAssert.Contains(e.Message, $"DevTools port {port} is held on ::1");
    }

    /// <summary>
    /// After a start that fails with the port held, the next has another port
    /// unless the caller set it.
    /// </summary>
    /// <param name="callerSets">True when the caller sets the port.</param>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void StartChromium_StartFailsWithThePortHeld_SaysIfTheNextHasAnother(
        bool callerSets)
    {
        var options = new ChromeOptions();
        if (callerSets)
        {
            options.AddArgument(BrowserDrivers.DevToolsPortArgument
                + TestHelpers.GetPortFor(BrowserDrivers.DevToolsUse("Chrome")));
        }
        BrowserDrivers.GiveDevToolsPort("Chrome", options);
        using var service =
            ChromeDriverService.CreateDefaultService(DriverStartTests.StandInPath());
        using var browser = new System.Net.Sockets.TcpListener(
            System.Net.IPAddress.Loopback,
            BrowserDrivers.RequestedDevToolsPort(options).Value);
        var e = Assert.ThrowsExactly<DevToolsPortClashException>(() =>
            BrowserDrivers.StartChromium("Chrome", options, service, () =>
            {
                browser.Start();
                throw new InvalidOperationException("session not created");
            }));
        Assert.AreEqual(callerSets == false, e.NextStartHasAnotherPort);
    }

    /// <summary>
    /// A start that fails with the DevTools port free throws the driver's
    /// error as it was.
    /// </summary>
    [TestMethod]
    public void StartChromium_StartFailsWithThePortFree_ThrowsTheDriversError()
    {
        var port = TestHelpers.GetPortFor(BrowserDrivers.DevToolsUse("Chrome"));
        var driverError = new InvalidOperationException("session not created");
        var e = Assert.Throws<InvalidOperationException>(() =>
            BrowserDrivers.StartChromium<object>(
                "Chrome", port, 1, () => throw driverError,
                _ => port, _ => { }, _ => None));
        Assert.AreSame(driverError, e);
    }

    /// <summary>
    /// Retried makes one attempt when the DevTools port clashes, and the
    /// clash travels on as it is.
    /// </summary>
    [TestMethod]
    public void Retried_DevToolsPortClash_IsNotTriedAgain()
    {
        var clash = new DevToolsPortClashException("clash");
        var attempts = 0;
        var e = Assert.Throws<DevToolsPortClashException>(() =>
            BrowserDrivers.Retried<object>(
                "Chrome",
                () => { attempts++; throw clash; },
                () => TimeSpan.Zero,
                _ => { }));
        Assert.AreSame(clash, e);
        Assert.AreEqual(1, attempts);
    }

    /// <summary>
    /// The wrapper for a driver Selenium Manager could not fetch leaves a
    /// DevTools port clash as it is.
    /// </summary>
    [TestMethod]
    public void Fetched_DevToolsPortClash_KeepsItsTypeAndMessage()
    {
        var clash = new DevToolsPortClashException("Chrome's DevTools port is 1");
        var e = Assert.Throws<DevToolsPortClashException>(() =>
            BrowserDrivers.Fetched(
                () => throw clash, "Chrome", "CHROMEWEBDRIVER",
                new[] { "chromedriver" }));
        Assert.AreSame(clash, e);
    }

    /// <summary>A port held on ::1 alone is named as held there.</summary>
    [TestMethod]
    public void DevToolsPortHolders_PortHeldOnIPv6Loopback_NamesIt()
    {
        using var socket = new Socket(
            AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp);
        socket.DualMode = false;
        try
        {
            socket.Bind(new IPEndPoint(IPAddress.IPv6Loopback, 0));
        }
        catch (SocketException e)
        {
            Assert.Inconclusive("No IPv6 loopback address. " + e.Message);
        }
        socket.Listen(1);
        var port = ((IPEndPoint)socket.LocalEndPoint).Port;
        CollectionAssert.AreEqual(
            new[] { "::1" }, new List<string>(BrowserDrivers.DevToolsPortHolders(port)));
    }

    /// <summary>
    /// A listener on 127.0.0.1 that allows its address to be reused is
    /// still seen as holding the port.
    /// </summary>
    [TestMethod]
    public void DevToolsPortHolders_ListenerThatAllowsReuse_IsSeen()
    {
        using var socket = new Socket(
            AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.SetSocketOption(
            SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        socket.Listen(1);
        var port = ((IPEndPoint)socket.LocalEndPoint).Port;
        CollectionAssert.Contains(
            new List<string>(BrowserDrivers.DevToolsPortHolders(port)),
            "127.0.0.1");
    }
}
