using System;
using System.IO;
using FiftyOne.Pipeline.Cloud.SeleniumTests.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;

namespace FiftyOne.Pipeline.Cloud.SeleniumTests.Tests;

/// <summary>
/// Checks how a driver service that does not answer is reported. A stand-in
/// driver that never listens is used, on every operating system, so no
/// browser is started.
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
    /// Names the variable the stand-in driver reads to choose how it fails.
    /// </summary>
    public const string StandInDriverVariable = "_51DEGREES_STAND_IN_DRIVER";

    /// <summary>
    /// Starts the stand-in driver built next to the tests, in the
    /// <paramref name="mode"/> it reads from
    /// <see cref="StandInDriverVariable"/>, with a 2-second limit, and
    /// returns what stopped it.
    /// </summary>
    /// <param name="mode">"exit" to end at once, or "silent" to wait.</param>
    private static WebDriverException StartStandIn(string mode)
    {
        var driver = Path.Combine(
            AppContext.BaseDirectory,
            "FiftyOne.SeleniumTests.StandInDriver"
                + (OperatingSystem.IsWindows() ? ".exe" : string.Empty));
        Assert.IsTrue(File.Exists(driver), $"No stand-in driver at {driver}.");
        var before = Environment.GetEnvironmentVariable(StandInDriverVariable);
        Environment.SetEnvironmentVariable(StandInDriverVariable, mode);
        try
        {
            var service = ChromeDriverService.CreateDefaultService(driver);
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
