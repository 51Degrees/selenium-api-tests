using System;
using System.IO;
using FiftyOne.Pipeline.Cloud.SeleniumTests.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;

namespace FiftyOne.Pipeline.Cloud.SeleniumTests.Tests;

/// <summary>
/// Checks how a driver service that does not answer is reported. Stand-in
/// drivers that never listen are used, so no browser is started.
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
        var e = StartStandIn("sleep 30");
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
        var e = StartStandIn("exit 3");
        StringAssert.StartsWith(
            e.Message,
            "Chrome's driver exited without answering. It was waited on for ");
        StringAssert.Contains(e.Message, "against a start limit of 2 s.");
    }

    /// <summary>
    /// Starts a stand-in chromedriver whose script is
    /// <paramref name="body"/> with a 2-second limit, and returns what
    /// stopped it.
    /// </summary>
    private static WebDriverException StartStandIn(string body)
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The stand-in driver is a shell script.");
            return null;
        }
        var directory = Directory.CreateTempSubdirectory("stand-in-driver");
        try
        {
            var driver = Path.Combine(directory.FullName, "chromedriver");
            File.WriteAllText(driver, $"#!/bin/sh\n{body}\n");
            File.SetUnixFileMode(driver, UnixFileMode.UserRead
                | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var service = ChromeDriverService.CreateDefaultService(driver);
            var e = Assert.Throws<WebDriverException>(() =>
                BrowserDrivers.Started(
                    "Chrome", service, TimeSpan.FromSeconds(2)));
            Console.WriteLine(e.Message);
            return e;
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
