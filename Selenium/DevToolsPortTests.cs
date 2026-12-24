using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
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
