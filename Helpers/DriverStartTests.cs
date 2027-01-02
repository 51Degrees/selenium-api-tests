using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using FiftyOne.Pipeline.Cloud.SeleniumTests.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;

namespace FiftyOne.Pipeline.Cloud.SeleniumTests.Tests;

/// <summary>
/// Checks how a driver service that does not answer is reported. A stand-in
/// driver is used, on every operating system, so no browser is started. It
/// never listens, other than in the "unreachable" mode SessionRetryTests use.
/// </summary>
[TestClass]
public class DriverStartTests
{
    /// <summary>
    /// A service is given <see cref="BrowserDrivers.DriverStartTimeoutSeconds"/>,
    /// longer than Selenium's 20 seconds.
    /// </summary>
    [TestMethod]
    public void Started_GivesTheServiceTheDriverStartLimit()
    {
        var service = BrowserDrivers.Started(
            "Chrome", ChromeDriverService.CreateDefaultService());
        Assert.AreEqual(
            TimeSpan.FromSeconds(BrowserDrivers.DriverStartTimeoutSeconds),
            service.InitializationTimeout);
        Assert.IsTrue(service.InitializationTimeout > TimeSpan.FromSeconds(20));
    }

    /// <summary>
    /// A driver that runs but never answers fails naming the browser, the
    /// limit and how long it was waited for.
    /// </summary>
    [TestMethod]
    public void Started_DriverThatNeverAnswers_FailsNamingBrowserLimitAndWait()
    {
        var e = StartStandIn("silent");
        StringAssert.StartsWith(
            e.Message,
            "Chrome's driver did not answer within its start limit of 2 s. "
            + "It was waited on for ");
    }

    /// <summary>
    /// A driver that exits at once is reported as having exited, not as
    /// slow.
    /// </summary>
    [TestMethod]
    public void Started_DriverThatExitsAtOnce_SaysItExited()
    {
        var e = StartStandIn("exit");
        StringAssert.StartsWith(
            e.Message,
            "Chrome's driver exited without answering. It was waited on for ");
        StringAssert.Contains(e.Message, "against a start limit of 2 s.");
    }

    /// <summary>
    /// A driver that exits while Selenium's status request to it is still
    /// waiting is reported as having exited. A listener that takes the
    /// connection and never answers holds the request until the limit, as a
    /// slow refusal of a closed port does on Windows, so Selenium's own check
    /// that the process is running is not made again before the limit.
    /// </summary>
    [TestMethod]
    public void Started_DriverExitsWhileTheStatusRequestWaits_SaysItExited()
    {
        var service = ChromeDriverService.CreateDefaultService(StandInPath());
        var holders = new List<TcpListener>();
        try
        {
            foreach (var address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
            {
                var holder = new TcpListener(address, service.Port);
                try
                {
                    holder.Start();
                    holders.Add(holder);
                }
                catch (SocketException)
                {
                    // No IPv6 loopback here; the IPv4 holder is enough.
                }
            }
            var e = StartStandIn("exit", service);
            StringAssert.StartsWith(
                e.Message,
                "Chrome's driver exited without answering. It was waited on for ");
            StringAssert.Contains(e.Message, "Timed out waiting for driver service");
        }
        finally
        {
            holders.ForEach(h => h.Stop());
        }
    }

    /// <summary>
    /// Names the variable the stand-in driver reads to choose how it fails.
    /// </summary>
    public const string StandInDriverVariable = "_51DEGREES_STAND_IN_DRIVER";

    /// <summary>
    /// Starts the stand-in driver built next to the tests, in the
    /// <paramref name="mode"/> it reads from
    /// <see cref="StandInDriverVariable"/>, with a 2-second limit, and
    /// returns what stopped it.
    /// </summary>
    /// <param name="mode">
    /// "exit" to end at once, or "silent" to wait. "unreachable" answers, so it
    /// is for <see cref="OnUnreachableChrome"/> alone.
    /// </param>
    private static WebDriverException StartStandIn(string mode) =>
        StartStandIn(mode, ChromeDriverService.CreateDefaultService(StandInPath()));

    /// <summary>
    /// Runs <paramref name="start"/> with the stand-in driver in its
    /// "unreachable" mode, in which it answers through Selenium as Chrome's
    /// driver does when it gives up on a Chrome that hung.
    /// </summary>
    /// <param name="start">Starts a session on the driver given.</param>
    internal static void OnUnreachableChrome(Action<string> start)
    {
        var before = Environment.GetEnvironmentVariable(StandInDriverVariable);
        Environment.SetEnvironmentVariable(StandInDriverVariable, "unreachable");
        try
        {
            start(StandInPath());
        }
        finally
        {
            Environment.SetEnvironmentVariable(StandInDriverVariable, before);
        }
    }

    /// <summary>The stand-in driver built next to the tests.</summary>
    internal static string StandInPath()
    {
        var driver = Path.Combine(
            AppContext.BaseDirectory,
            "FiftyOne.SeleniumTests.StandInDriver"
                + (OperatingSystem.IsWindows() ? ".exe" : string.Empty));
        Assert.IsTrue(File.Exists(driver), $"No stand-in driver at {driver}.");
        return driver;
    }

    /// <summary>
    /// As <see cref="StartStandIn(string)"/>, on a service the caller made.
    /// </summary>
    private static WebDriverException StartStandIn(
        string mode, ChromeDriverService service)
    {
        var before = Environment.GetEnvironmentVariable(StandInDriverVariable);
        Environment.SetEnvironmentVariable(StandInDriverVariable, mode);
        try
        {
            var e = Assert.Throws<WebDriverException>(() =>
                BrowserDrivers.Started(
                    "Chrome", service, TimeSpan.FromSeconds(2)));
            Console.WriteLine(e.Message);
            return e;
        }
        finally
        {
            Environment.SetEnvironmentVariable(StandInDriverVariable, before);
        }
    }
}
