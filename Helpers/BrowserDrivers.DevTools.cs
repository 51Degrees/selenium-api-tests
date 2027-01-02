using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using FiftyOne.Pipeline.Cloud.SeleniumTests.Examples;
using FiftyOne.Pipeline.Cloud.Tests.Common.Helpers;
using OpenQA.Selenium;
using OpenQA.Selenium.Chromium;

namespace FiftyOne.Pipeline.Cloud.SeleniumTests.Helpers
{
    /// <summary>
    /// The port a local Chrome or Edge listens on for DevTools, checked
    /// against the ports of the servers this suite runs.
    /// </summary>
    /// <remarks>
    /// ChromeDriver asks the browser for its DevTools endpoints at
    /// http://localhost:{port}/json/version. The browser listens on
    /// 127.0.0.1. Where localhost resolves to ::1 first, a server of the
    /// suite holding the same port on ::1 answers in its place, and the
    /// session is not created ("chrome not reachable"). Every local session
    /// writes its DevTools port, its driver's port, the example's port and
    /// the ports given to servers since the previous session, and a DevTools
    /// port that is one of those stops the session with both named.
    /// </remarks>
    public static partial class BrowserDrivers
    {
        /// <summary>
        /// The Chrome and Edge argument that sets the DevTools port.
        /// </summary>
        public const string DevToolsPortArgument = "--remote-debugging-port=";

        private static readonly object _sessionPortsLock = new object();

        private static int _portsWritten;

        /// <summary>
        /// The last port each set of options was given here, rather than by
        /// the caller, and whether a start failed on it.
        /// </summary>
        private static readonly ConditionalWeakTable<ChromiumOptions, GivenPort>
            _givenPorts = new ConditionalWeakTable<ChromiumOptions, GivenPort>();

        private sealed class GivenPort
        {
            public int Port { get; set; }

            public bool StartFailed { get; set; }
        }

        /// <summary>
        /// Gives the options a DevTools port from
        /// <see cref="TestHelpers.GetPortFor"/> when they carry none, and
        /// another after a start failed on the one given. Left to itself,
        /// ChromeDriver passes port 0 and the browser takes the port the
        /// operating system offers on 127.0.0.1, which can be a port a server
        /// of the suite holds on ::1. A port from
        /// <see cref="TestHelpers.GetPortFor"/> is free on IPv4 and IPv6 when
        /// chosen and is given to no server in the run. Options used for one
        /// session after another keep the port, as each session ends before
        /// the next starts. A browser that did not start can still hold its
        /// port, so the next start gets another. The earlier port stays in the
        /// options, where the last one wins. A port the caller set is kept,
        /// and <see cref="StartChromium"/> checks it.
        /// </summary>
        /// <param name="browser">Name of the browser.</param>
        /// <param name="options">Options for the browser.</param>
        internal static void GiveDevToolsPort(
            string browser, ChromiumOptions options)
        {
            var requested = RequestedDevToolsPort(options);
            var given = _givenPorts.GetOrCreateValue(options);
            if (requested.HasValue == false
                || (requested.Value == given.Port && given.StartFailed))
            {
                given.Port = TestHelpers.GetPortFor(DevToolsUse(browser));
                given.StartFailed = false;
                options.AddArgument(DevToolsPortArgument
                    + given.Port.ToString(CultureInfo.InvariantCulture));
            }
        }

        /// <summary>
        /// The DevTools port the options ask for, or null when they leave
        /// the choice to the driver. The last such argument wins, as it does
        /// in Chrome.
        /// </summary>
        /// <param name="options">Options for Chrome or Edge.</param>
        /// <returns>The port, or null.</returns>
        public static int? RequestedDevToolsPort(ChromiumOptions options)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }
            var argument = options.Arguments.LastOrDefault(a => a.StartsWith(
                DevToolsPortArgument, StringComparison.Ordinal));
            if (argument != null && int.TryParse(
                argument.Substring(DevToolsPortArgument.Length),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var port) && port > 0)
            {
                return port;
            }
            return null;
        }

        /// <summary>
        /// The port the session's browser listens on for DevTools, from the
        /// debuggerAddress ChromeDriver and EdgeDriver return, or null when
        /// the session gives none.
        /// </summary>
        /// <param name="driver">A Chrome or Edge session.</param>
        /// <returns>The port, or null.</returns>
        public static int? DevToolsPort(WebDriver driver)
        {
            if (driver == null)
            {
                throw new ArgumentNullException(nameof(driver));
            }
            foreach (var name in new[] { "goog:chromeOptions", "ms:edgeOptions" })
            {
                if (driver.Capabilities.GetCapability(name)
                    is IDictionary<string, object> vendor
                    && vendor.TryGetValue("debuggerAddress", out var address)
                    && address is string text)
                {
                    var colon = text.LastIndexOf(':');
                    if (colon >= 0 && int.TryParse(
                        text.Substring(colon + 1),
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var port))
                    {
                        return port;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// What <paramref name="port"/> belongs to other than the browser's
        /// own DevTools, or null when it belongs to nothing else this suite
        /// knows: a server the suite gave the port to, the browser's driver,
        /// or an example or demo started outside the suite.
        /// </summary>
        /// <param name="browser">Name of the browser.</param>
        /// <param name="port">The DevTools port.</param>
        /// <param name="driverPort">The driver's port.</param>
        /// <returns>What holds the port, or null.</returns>
        internal static string DevToolsPortClash(
            string browser, int port, int driverPort)
        {
            if (port == driverPort)
            {
                return $"{browser}'s driver";
            }
            var outside = OutsidePorts().FirstOrDefault(p => p.Key == port);
            if (outside.Value != null)
            {
                return outside.Value;
            }
            var use = TestHelpers.PortUse(port);
            if (use != null && use != DevToolsUse(browser))
            {
                return use;
            }
            return null;
        }

        /// <summary>
        /// What a DevTools port is given for in
        /// <see cref="TestHelpers.GetPortFor"/>.
        /// </summary>
        /// <param name="browser">Name of the browser.</param>
        /// <returns>The use.</returns>
        internal static string DevToolsUse(string browser) =>
            $"{browser} DevTools";

        /// <summary>
        /// Starts a local Chrome or Edge session through
        /// <paramref name="create"/>, writing the ports it uses, and stops
        /// it with a <see cref="DevToolsPortClashException"/> when its
        /// DevTools port is the port of something else the suite runs or is
        /// held when the browser is about to start.
        /// </summary>
        /// <param name="browser">Name of the browser.</param>
        /// <param name="options">Options for the browser.</param>
        /// <param name="service">The driver service, not yet started.</param>
        /// <param name="create">Creates the session.</param>
        /// <returns>The session.</returns>
        internal static WebDriver StartChromium(
            string browser,
            ChromiumOptions options,
            DriverService service,
            Func<WebDriver> create)
        {
            var created = false;
            var given = _givenPorts.GetOrCreateValue(options);
            try
            {
                return StartChromium(
                    browser,
                    RequestedDevToolsPort(options),
                    service.Port,
                    () =>
                    {
                        created = true;
                        return create();
                    },
                    DevToolsPort,
                    driver => driver.Quit(),
                    DevToolsPortHolders,
                    RequestedDevToolsPort(options)
                        == given.Port);
            }
            catch (Exception)
            {
                given.StartFailed = created;
                if (created == false)
                {
                    // The port check stopped the start before the session was
                    // asked for, so nothing else ends the driver started for
                    // it.
                    service.Dispose();
                }
                throw;
            }
        }

        /// <summary>
        /// As <see cref="StartChromium(string, ChromiumOptions, DriverService, Func{WebDriver})"/>,
        /// with the session's DevTools port, its ending and the check of who
        /// holds a port given as functions, so every branch can be tested
        /// without a browser.
        /// </summary>
        /// <typeparam name="T">The session.</typeparam>
        /// <param name="browser">Name of the browser.</param>
        /// <param name="requested">The DevTools port the options set.</param>
        /// <param name="driverPort">The driver's port.</param>
        /// <param name="create">Creates the session.</param>
        /// <param name="devToolsPortOf">The session's DevTools port.</param>
        /// <param name="quit">Ends the session.</param>
        /// <param name="holders">
        /// The loopback addresses something holds a port on, as the browser
        /// would find them when it listens.
        /// </param>
        /// <param name="nextStartHasAnotherPort">
        /// True when <see cref="GiveDevToolsPort"/> gave the port, and false
        /// when the caller set it.
        /// </param>
        /// <returns>The session.</returns>
        internal static T StartChromium<T>(
            string browser,
            int? requested,
            int driverPort,
            Func<T> create,
            Func<T, int?> devToolsPortOf,
            Action<T> quit,
            Func<int, IReadOnlyList<string>> holders,
            bool nextStartHasAnotherPort = false)
        {
            var servers = ServersSinceLastSession();
            if (requested.HasValue)
            {
                ThrowOnClash(browser, requested.Value, driverPort, servers);
                var held = holders(requested.Value);
                if (held.Count > 0)
                {
                    throw new DevToolsPortClashException(
                        $"{browser}'s DevTools port {requested.Value} is "
                        + $"held on {string.Join(" and ", held)} before "
                        + $"{browser} starts, so {browser} cannot listen on "
                        + "it or the driver's requests can reach another "
                        + $"server. Driver port {driverPort}. {servers}");
                }
            }
            T driver;
            try
            {
                driver = create();
            }
            catch (Exception e)
            {
                Console.WriteLine(PortsLine(
                    browser, "did not start",
                    requested, driverPort, servers)
                    + " " + FirstLine(e.Message));
                var held = requested.HasValue
                    ? holders(requested.Value)
                    : Array.Empty<string>();
                if (held.Count > 0)
                {
                    throw new DevToolsPortClashException(
                        $"{browser} did not start, and its DevTools port "
                        + $"{requested.Value} is held on "
                        + $"{string.Join(" and ", held)}. A server other than "
                        + $"{browser}'s DevTools, or a {browser} that did not "
                        + "end, holds it. Driver port "
                        + $"{driverPort}. {servers} The driver said: "
                        + FirstLine(e.Message),
                        e,
                        nextStartHasAnotherPort);
                }
                throw;
            }
            var port = devToolsPortOf(driver) ?? requested;
            Console.WriteLine(PortsLine(
                browser, "session created", port, driverPort, servers));
            if (port.HasValue)
            {
                try
                {
                    ThrowOnClash(browser, port.Value, driverPort, servers);
                }
                catch
                {
                    quit(driver);
                    throw;
                }
            }
            return driver;
        }

        /// <summary>
        /// The addresses on which a listening socket holds
        /// <paramref name="port"/>, of 127.0.0.1, ::1 and the IPv4 and IPv6
        /// wildcards. A listener on 127.0.0.1 or a wildcard stops the browser
        /// listening on the port, and one on ::1 or the IPv6 wildcard can take
        /// a request for localhost. The operating system's list of listeners
        /// is read, so connections left in TIME_WAIT by the previous session
        /// on the same options are not counted, on Linux, macOS and Windows
        /// alike. The list names no owner, so a browser that did not end
        /// counts as a holder like any other process.
        /// </summary>
        /// <remarks>
        /// The suite cannot hold the port for the browser until it listens.
        /// The browser binds the port itself from its command line, a
        /// listening socket held by the suite would stop that bind, and
        /// Chromium takes no socket from its parent. This check, made just
        /// before each start, narrows the time in which something else can
        /// take the port, and the check after a failed start names a port
        /// taken in that time.
        /// </remarks>
        /// <param name="port">The DevTools port.</param>
        /// <returns>The addresses, or none.</returns>
        internal static IReadOnlyList<string> DevToolsPortHolders(int port)
        {
            IPEndPoint[] listeners;
            try
            {
                listeners = IPGlobalProperties.GetIPGlobalProperties()
                    .GetActiveTcpListeners();
            }
            catch (Exception e) when (
                e is NetworkInformationException
                || e is PlatformNotSupportedException
                || e is UnauthorizedAccessException)
            {
                WriteListenerFallback(e);
                return BoundHolders(port);
            }
            return listeners
                .Where(l => l.Port == port && _watchedAddresses.Contains(l.Address))
                .Select(l => l.Address.ToString())
                .Distinct()
                .ToList();
        }

        private static readonly IPAddress[] _watchedAddresses =
        {
            IPAddress.Loopback, IPAddress.IPv6Loopback,
            IPAddress.Any, IPAddress.IPv6Any,
        };

        private static bool _listenerFallbackWritten;

        private static void WriteListenerFallback(Exception e)
        {
            if (_listenerFallbackWritten == false)
            {
                _listenerFallbackWritten = true;
                Console.WriteLine(
                    "The list of TCP listeners could not be read, so DevTools "
                    + "ports are checked by binding them, which can count a "
                    + "port in TIME_WAIT as held. " + FirstLine(e.Message));
            }
        }

        /// <summary>
        /// The loopback addresses <paramref name="port"/> cannot be bound on,
        /// for a machine whose list of listeners cannot be read.
        /// </summary>
        private static IReadOnlyList<string> BoundHolders(int port)
        {
            var held = new List<string>();
            if (CanBind(IPAddress.Loopback, port) == false)
            {
                held.Add(IPAddress.Loopback.ToString());
            }
            if (Socket.OSSupportsIPv6 && CanBind(IPAddress.IPv6Loopback, port) == false)
            {
                held.Add(IPAddress.IPv6Loopback.ToString());
            }
            return held;
        }

        private static bool CanBind(IPAddress address, int port)
        {
            try
            {
                using var socket = new Socket(
                    address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                if (address.AddressFamily == AddressFamily.InterNetworkV6)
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
            catch (SocketException) when (
                address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                // No IPv6 loopback on this machine, so nothing holds it.
                return true;
            }
        }

        private static void ThrowOnClash(
            string browser,
            int port,
            int driverPort,
            string servers)
        {
            var holder = DevToolsPortClash(browser, port, driverPort);
            if (holder != null)
            {
                throw new DevToolsPortClashException(
                    $"{browser}'s DevTools port is {port}, and the port of "
                    + $"{holder} is {port}. The driver reaches DevTools as "
                    + "localhost, so its requests can reach that server in "
                    + $"place of {browser}. Driver port {driverPort}. "
                    + servers);
            }
        }

        /// <summary>
        /// A line naming the ports of a session: DevTools, the driver, the
        /// example and the servers given ports since the previous session.
        /// </summary>
        private static string PortsLine(
            string browser,
            string outcome,
            int? devToolsPort,
            int driverPort,
            string servers)
        {
            var devTools = devToolsPort.HasValue
                ? devToolsPort.Value.ToString(CultureInfo.InvariantCulture)
                : "chosen by the browser, not known";
            return $"{browser} {outcome}: DevTools port {devTools}, driver "
                + $"port {driverPort}. {servers}";
        }

        /// <summary>
        /// The examples and demos started outside the suite, and the ports
        /// given to servers since the previous session, written once each.
        /// </summary>
        private static string ServersSinceLastSession()
        {
            IReadOnlyList<KeyValuePair<int, string>> given;
            lock (_sessionPortsLock)
            {
                given = TestHelpers.PortsGivenAfter(_portsWritten);
                _portsWritten += given.Count;
            }
            var outside = OutsidePorts()
                .Select(p => $"{p.Value} port {p.Key}")
                .ToList();
            var since = given.Count == 0
                ? "none"
                : string.Join(", ", given.Select(p => $"{p.Key} ({p.Value})"));
            return (outside.Count == 0
                    ? "No example started outside the suite. "
                    : string.Join(", ", outside) + ". ")
                + $"Ports given since the previous session: {since}.";
        }

        /// <summary>
        /// The ports of the example and demo that
        /// <see cref="ExampleApps.ExampleUrlVar"/> and
        /// <see cref="ExampleApps.DemoUrlVar"/> name, which were started
        /// outside the suite.
        /// </summary>
        private static IEnumerable<KeyValuePair<int, string>> OutsidePorts()
        {
            foreach (var variable in new[]
                { ExampleApps.ExampleUrlVar, ExampleApps.DemoUrlVar })
            {
                var value = Environment.GetEnvironmentVariable(variable);
                if (Uri.TryCreate(value, UriKind.Absolute, out var url))
                {
                    yield return new KeyValuePair<int, string>(
                        url.Port,
                        variable == ExampleApps.DemoUrlVar
                            ? $"the demo at {variable}"
                            : $"the example at {variable}");
                }
            }
        }
    }

    /// <summary>
    /// A browser's DevTools port is the port of something else the suite
    /// runs, or is still held after a start failed on it. Only the second is
    /// tried again, as what the driver said would be without the clash, and
    /// not when the caller set the port.
    /// </summary>
    public class DevToolsPortClashException : Exception
    {
        /// <summary>Creates the exception.</summary>
        /// <param name="message">Names both ports.</param>
        public DevToolsPortClashException(string message)
            : base(message)
        {
        }

        /// <summary>Creates the exception.</summary>
        /// <param name="message">Names the port.</param>
        /// <param name="inner">What the driver said.</param>
        /// <param name="nextStartHasAnotherPort">
        /// True when another start would not use the port.
        /// </param>
        public DevToolsPortClashException(
            string message, Exception inner, bool nextStartHasAnotherPort)
            : base(message, inner)
        {
            NextStartHasAnotherPort = nextStartHasAnotherPort;
        }

        /// <summary>
        /// True when a start failed on the port and another would not use it.
        /// </summary>
        public bool NextStartHasAnotherPort { get; }
    }
}
