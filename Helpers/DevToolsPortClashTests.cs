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
}
