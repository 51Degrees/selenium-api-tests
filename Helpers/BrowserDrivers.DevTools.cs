using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
        /// Gives the options a DevTools port from
        /// <see cref="TestHelpers.GetPortFor"/> when they carry none. Left
        /// to itself, ChromeDriver passes port 0 and the browser takes the
        /// port the operating system offers on 127.0.0.1, which can be a
        /// port a server of the suite holds on ::1. A port from
        /// <see cref="TestHelpers.GetPortFor"/> is free on IPv4 and IPv6 when
        /// chosen and is given to no server in the run. Options used for one
        /// session after another keep the port, as each session ends before
        /// the next starts. A port the caller set is kept, and
        /// <see cref="StartChromium"/> checks it.
        /// </summary>
        /// <param name="browser">Name of the browser.</param>
        /// <param name="options">Options for the browser.</param>
        internal static void GiveDevToolsPort(
            string browser, ChromiumOptions options)
        {
            if (RequestedDevToolsPort(options).HasValue == false)
            {
                options.AddArgument(DevToolsPortArgument
                    + TestHelpers.GetPortFor(DevToolsUse(browser))
                        .ToString(CultureInfo.InvariantCulture));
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
        /// DevTools port is the port of something else the suite runs.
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
            var requested = RequestedDevToolsPort(options);
            var servers = ServersSinceLastSession();
            if (requested.HasValue)
            {
                ThrowOnClash(browser, requested.Value, service.Port, servers);
            }
            WebDriver driver;
            try
            {
                driver = create();
            }
            catch (Exception e)
            {
                Console.WriteLine(PortsLine(
                    browser, "did not start",
                    requested, service.Port, servers)
                    + " " + FirstLine(e.Message));
                throw;
            }
            var port = DevToolsPort(driver) ?? requested;
            Console.WriteLine(PortsLine(
                browser, "session created", port, service.Port, servers));
            if (port.HasValue)
            {
                try
                {
                    ThrowOnClash(browser, port.Value, service.Port, servers);
                }
                catch
                {
                    driver.Quit();
                    throw;
                }
            }
            return driver;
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
                        url.Port, $"the example at {variable}");
                }
            }
        }
    }

    /// <summary>
    /// A browser's DevTools port is the port of something else the suite
    /// runs. Starting the session again would not help, so it is not tried
    /// again.
    /// </summary>
    public class DevToolsPortClashException : Exception
    {
        /// <summary>Creates the exception.</summary>
        /// <param name="message">Names both ports.</param>
        public DevToolsPortClashException(string message)
            : base(message)
        {
        }
    }
}
