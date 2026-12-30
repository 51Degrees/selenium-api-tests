using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using FiftyOne.Pipeline.Cloud.SeleniumTests.Helpers;
using FiftyOne.Pipeline.Cloud.Tests.Common.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;

namespace FiftyOne.Pipeline.Cloud.SeleniumTests.Selenium;

/// <summary>
/// Checks the port Chrome's DevTools server listens on against the ports of
/// the servers the suite runs. ChromeDriver reaches DevTools as localhost.
/// Where localhost resolves to ::1 first, a proxy holding a port on ::1 alone
/// takes ChromeDriver's DevTools requests when Chrome listens on the same
/// port on 127.0.0.1, and the session is not created.
/// </summary>
[TestClass, TestCategory("Browser")]
public class DevToolsPortTests
{
    private CancellationTokenSource _tokens;
    private HttpListener _example;
    private ConcurrentQueue<string> _exampleRequests;
    private TestHelpers.ServerListener _proxy;
    private int _examplePort;
    private int _proxyPort;
    private WebDriver _driver;

    /// <summary>
    /// Starts a stand-in example that answers every request with 404, as
    /// the examples answer /json/version, and a proxy to it on localhost,
    /// as the contract tests start theirs. Where localhost resolves to ::1
    /// first, the proxy holds its port on ::1 alone.
    /// </summary>
    [TestInitialize]
    public void Init()
    {
        _tokens = new CancellationTokenSource();
        _examplePort = TestHelpers.GetRandomUnusedPort();
        _exampleRequests = new ConcurrentQueue<string>();
        _example = new HttpListener();
        _example.Prefixes.Add($"http://localhost:{_examplePort}/");
        _example.Start();
        _ = AnswerNotFound(_example, _exampleRequests);

        _proxyPort = TestHelpers.GetRandomUnusedPort();
        _proxy = TestHelpers.ReverseProxyListener(
            $"http://localhost:{_proxyPort}/",
            $"http://localhost:{_examplePort}/",
            _tokens.Token,
            new Dictionary<string, string>());
        Console.WriteLine(
            $"Stand-in example on port {_examplePort}, proxy to it on port "
            + $"{_proxyPort}, listening on "
            + string.Join(", ", HeldOn(_proxyPort)) + ".");
    }

    /// <summary>
    /// Chrome given the proxy's port for DevTools fails before it starts,
    /// with a message that names the DevTools port and the server holding
    /// it, and no DevTools request reaches the example.
    /// </summary>
    [TestMethod]
    public void CreateChrome_DevToolsPortIsTheProxyPort_FailsNamingBoth()
    {
        var options = new ChromeOptions();
        options.AddArgument($"--remote-debugging-port={_proxyPort}");
        Exception failure = null;
        try
        {
            _driver = BrowserDrivers.CreateChrome(options);
        }
        catch (Exception e)
        {
            failure = e;
        }
        var probes = _exampleRequests.Count(r => r.EndsWith(
            "/json/version", StringComparison.Ordinal));
        Console.WriteLine(
            $"DevTools requests that reached the example: {probes}.");
        Assert.IsNotNull(failure, "Chrome started on the proxy's port.");
        Console.WriteLine($"Failure: {failure.Message}");
        StringAssert.Contains(
            failure.Message, $"DevTools port is {_proxyPort}");
        StringAssert.Contains(failure.Message, nameof(DevToolsPortTests));
        Assert.AreEqual(0, probes,
            "DevTools requests reached the example through the proxy.");
    }

    /// <summary>
    /// Chrome's DevTools port is one the suite chose and gave to no server,
    /// so it is not the proxy's or the example's port.
    /// </summary>
    [TestMethod]
    public void CreateChrome_DevToolsPortIsGivenToNoServer()
    {
        _driver = BrowserDrivers.CreateChrome(new ChromeOptions());
        var found = BrowserDrivers.DevToolsPort(_driver);
        Assert.IsTrue(found.HasValue, "The session gave no DevTools port.");
        var port = found.Value;
        Console.WriteLine(
            $"DevTools port {port}, proxy port {_proxyPort}, example port "
            + $"{_examplePort}.");
        Assert.AreNotEqual(_proxyPort, port);
        Assert.AreNotEqual(_examplePort, port);
        Assert.IsTrue(
            TestHelpers.PortUse(port)?.StartsWith(
                "Chrome DevTools", StringComparison.Ordinal) == true,
            $"DevTools port {port} was not chosen by the suite.");
    }

    /// <summary>
    /// A DevTools port the suite chose but something else took before
    /// Chrome started fails naming the port and where it is held, rather
    /// than as a session that was not created.
    /// </summary>
    [TestMethod]
    public void CreateChrome_DevToolsPortTakenBeforeTheStart_FailsNamingIt()
    {
        var port = TestHelpers.GetPortFor(BrowserDrivers.DevToolsUse("Chrome"));
        using var taker = new Socket(
            AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        taker.Bind(new IPEndPoint(IPAddress.Loopback, port));
        taker.Listen(1);
        var options = new ChromeOptions();
        options.AddArgument($"{BrowserDrivers.DevToolsPortArgument}{port}");
        Exception failure = null;
        try
        {
            _driver = BrowserDrivers.CreateChrome(options);
        }
        catch (Exception e)
        {
            failure = e;
        }
        Console.WriteLine(failure == null
            ? $"Chrome started with DevTools port {port} held on 127.0.0.1."
            : $"Failure: {failure.GetType().Name}: {failure.Message}");
        Assert.IsInstanceOfType<DevToolsPortClashException>(failure);
        StringAssert.Contains(
            failure.Message, $"DevTools port {port} is held on 127.0.0.1");
    }

    /// <summary>
    /// Options used for one session after another keep their DevTools port,
    /// and the second start is not refused while connections to the first
    /// browser's port are in TIME_WAIT.
    /// </summary>
    [TestMethod]
    public void CreateChrome_SameOptionsAfterQuit_StartsAgainOnTheSamePort()
    {
        var options = new ChromeOptions();
        var first = BrowserDrivers.CreateChrome(options);
        int? firstPort;
        try
        {
            first.Navigate().GoToUrl($"http://localhost:{_proxyPort}/");
            firstPort = BrowserDrivers.DevToolsPort(first);
        }
        finally
        {
            first.Quit();
        }
        Assert.IsTrue(firstPort.HasValue, "The first session gave no port.");
        var waiting = IPGlobalProperties.GetIPGlobalProperties()
            .GetActiveTcpConnections()
            .Count(c => c.LocalEndPoint.Port == firstPort.Value
                && c.State == TcpState.TimeWait);
        Console.WriteLine(
            $"After the first session quit, {waiting} connection(s) on its "
            + $"DevTools port {firstPort.Value} are in TIME_WAIT.");
        _driver = BrowserDrivers.CreateChrome(options);
        var secondPort = BrowserDrivers.DevToolsPort(_driver);
        Console.WriteLine($"The second session's DevTools port is {secondPort}.");
        Assert.AreEqual(firstPort, secondPort);
    }

    /// <summary>
    /// A clash found before Chrome starts leaves no driver listening, as the
    /// driver service started for the session is ended.
    /// </summary>
    [TestMethod]
    public void CreateChrome_ClashBeforeTheStart_LeavesNoDriverRunning()
    {
        var options = new ChromeOptions();
        options.AddArgument($"--remote-debugging-port={_proxyPort}");
        var failure = Assert.Throws<DevToolsPortClashException>(
            () => _driver = BrowserDrivers.CreateChrome(options));
        var match = System.Text.RegularExpressions.Regex.Match(
            failure.Message, @"Driver port (\d+)\.");
        Assert.IsTrue(match.Success, "The failure names no driver port.");
        var driverPort = int.Parse(
            match.Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture);
        var listening = IPGlobalProperties.GetIPGlobalProperties()
            .GetActiveTcpListeners()
            .Where(l => l.Port == driverPort)
            .Select(l => l.Address.ToString())
            .ToList();
        Console.WriteLine(
            $"After the clash, listeners on driver port {driverPort}: "
            + (listening.Count == 0 ? "none" : string.Join(", ", listening))
            + ".");
        Assert.AreEqual(0, listening.Count,
            $"A driver is still listening on port {driverPort}.");
    }

    /// <summary>Quits Chrome and stops the proxy and the example.</summary>
    [TestCleanup]
    public void Cleanup()
    {
        _driver?.Quit();
        _tokens?.Cancel();
        _proxy?.Listener?.Close();
        _example?.Close();
        _tokens?.Dispose();
    }

    /// <summary>
    /// The loopback addresses something holds <paramref name="port"/> on.
    /// </summary>
    private static IEnumerable<string> HeldOn(int port) =>
        new[] { IPAddress.Loopback, IPAddress.IPv6Loopback }
            .Where(address => CanBind(address, port) == false)
            .Select(address => address.ToString());

    private static bool CanBind(IPAddress address, int port)
    {
        try
        {
            using var socket = new Socket(
                address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            socket.Bind(new IPEndPoint(address, port));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static async Task AnswerNotFound(
        HttpListener listener, ConcurrentQueue<string> requests)
    {
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception e) when (
                e is HttpListenerException || e is ObjectDisposedException)
            {
                return;
            }
            requests.Enqueue(
                $"{context.Request.HttpMethod} {context.Request.Url?.AbsolutePath}");
            context.Response.StatusCode = 404;
            context.Response.Close();
        }
    }
}
