using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using FiftyOne.Pipeline.Cloud.SeleniumTests.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;

namespace FiftyOne.Pipeline.Cloud.SeleniumTests.Tests;

/// <summary>
/// Checks that a browser session which fails to start quickly is started
/// again, and that one which hangs is made once more only when the driver says
/// so itself. Nothing here starts a browser or waits for a hang. Two tests
/// start the stand-in driver built next to them, on a port of this machine.
/// </summary>
[TestClass]
public class SessionRetryTests
{
    /// <summary>
    /// The message Chrome's driver gives when the browser process starts but
    /// its renderer never answers, which is the failure these tests exist
    /// for. Selenium reports it as an InvalidOperationException.
    /// </summary>
    private const string RendererMessage =
        "session not created from disconnected: unable to connect to "
        + "renderer (SessionNotCreated)";

    /// <summary>
    /// The message Selenium gives when a start hangs until the session's
    /// time limit, reported as a WebDriverException.
    /// </summary>
    private const string HungMessage =
        "The HTTP request to the remote WebDriver server for URL "
        + "http://localhost:9515/session timed out after 300 seconds.";

    /// <summary>
    /// The message Chrome's driver gives when it gives up on a Chrome that
    /// hung as it started, as in run 53068102863 of 51degrees-java.
    /// </summary>
    private const string UnreachableMessage =
        "session not created\nfrom chrome not reachable (SessionNotCreated)";

    /// <summary>
    /// The message Selenium gives when a driver service ends before it
    /// answers.
    /// </summary>
    private const string ServiceMessage =
        "Driver service process exited unexpectedly before initialization "
        + "completed";

    /// <summary>
    /// Seconds the renderer failure takes to answer, as measured on the
    /// Windows runners.
    /// </summary>
    private const int RendererFailureSeconds = 1;

    /// <summary>
    /// The most seconds the attempts add to the longest one start can take,
    /// as the comment on BrowserDrivers.SessionHangRetryWithinSeconds and the
    /// README state it, so a change to the limits that changes this fails a
    /// test until both are corrected.
    /// </summary>
    private const int StatedMostSecondsTheAttemptsAdd = 154;

    /// <summary>
    /// The message Selenium gives when Selenium Manager could not fetch a
    /// driver, reported as a plain WebDriverException.
    /// </summary>
    private const string SeleniumManagerMessage =
        "Selenium Manager process exited abnormally with 65 code";

    private static readonly TimeSpan _rendererFailure =
        TimeSpan.FromSeconds(RendererFailureSeconds);

    private static readonly TimeSpan _sessionTimeout =
        TimeSpan.FromSeconds(BrowserDrivers.SessionTimeoutSeconds);

    private static readonly TimeSpan _retryWithin =
        TimeSpan.FromSeconds(BrowserDrivers.SessionRetryWithinSeconds);

    private static readonly TimeSpan _hangRetryWithin =
        TimeSpan.FromSeconds(BrowserDrivers.SessionHangRetryWithinSeconds);

    private static readonly TimeSpan _driverGivesUp =
        TimeSpan.FromSeconds(BrowserDrivers.DriverGivesUpSeconds);

    /// <summary>
    /// A clock that moves only when an attempt or a wait moves it, and
    /// records each wait.
    /// </summary>
    private sealed class FakeClock
    {
        public TimeSpan Now { get; private set; }

        public List<TimeSpan> Waits { get; } = new List<TimeSpan>();

        public void Pass(TimeSpan time) => Now += time;

        public void Wait(TimeSpan time)
        {
            Waits.Add(time);
            Now += time;
        }

        public T Retried<T>(Func<T> create) =>
            BrowserDrivers.Retried("Chrome", create, () => Now, Wait);
    }

    /// <summary>
    /// A session that starts is handed back and started once.
    /// </summary>
    [TestMethod]
    public void Retried_ReturnsWhatTheFirstAttemptGives()
    {
        var clock = new FakeClock();
        var attempts = 0;
        var session = clock.Retried(() =>
        {
            attempts++;
            return "a session";
        });
        Assert.AreEqual("a session", session);
        Assert.AreEqual(1, attempts);
        Assert.AreEqual(0, clock.Waits.Count);
    }

    /// <summary>
    /// A session the driver could not create is started again after the
    /// wait, which is the renderer failure seen on the Windows runners.
    /// </summary>
    [TestMethod]
    public void Retried_StartsAgainWhenTheSessionWasNotCreated()
    {
        var clock = new FakeClock();
        var attempts = 0;
        var session = clock.Retried(() =>
        {
            attempts++;
            if (attempts == 1)
            {
                clock.Pass(_rendererFailure);
                throw new InvalidOperationException(RendererMessage);
            }
            return "a session";
        });
        Assert.AreEqual("a session", session);
        Assert.AreEqual(2, attempts);
        CollectionAssert.AreEqual(
            new[] { TimeSpan.FromSeconds(
                BrowserDrivers.SessionRetryDelaySeconds) },
            clock.Waits);
    }

    /// <summary>
    /// A driver service that would not run is started again. Selenium
    /// reports that one as a WebDriverException rather than an
    /// InvalidOperationException.
    /// </summary>
    [TestMethod]
    public void Retried_StartsAgainWhenTheDriverServiceWouldNotRun()
    {
        var clock = new FakeClock();
        var attempts = 0;
        var session = clock.Retried(() =>
        {
            attempts++;
            if (attempts == 1)
            {
                clock.Pass(_rendererFailure);
                throw new WebDriverException(
                    "Driver service process exited unexpectedly before "
                    + "initialization completed");
            }
            return "a session";
        });
        Assert.AreEqual("a session", session);
        Assert.AreEqual(2, attempts);
    }

    /// <summary>
    /// Every attempt is made, and the failure of the last one is thrown as
    /// it stands, so a test reports the same error it reports without this.
    /// </summary>
    [TestMethod]
    public void Retried_ThrowsTheLastFailureWhenNoAttemptStarts()
    {
        var clock = new FakeClock();
        var attempts = 0;
        var failure = Assert.ThrowsExactly<InvalidOperationException>(
            () => clock.Retried<string>(() =>
            {
                attempts++;
                clock.Pass(_rendererFailure);
                throw new InvalidOperationException(
                    RendererMessage + " on attempt " + attempts);
            }));
        Assert.AreEqual(BrowserDrivers.SessionStartAttempts, attempts);
        Assert.AreEqual(
            BrowserDrivers.SessionStartAttempts - 1, clock.Waits.Count);
        Assert.AreEqual(
            RendererMessage + " on attempt "
            + BrowserDrivers.SessionStartAttempts,
            failure.Message);
    }

    /// <summary>
    /// A start that hangs until the session's time limit is not made again,
    /// so a browser that hangs holds a test no longer than it did with one
    /// attempt.
    /// </summary>
    [TestMethod]
    public void Retried_DoesNotStartAgainWhenAStartHangs()
    {
        var clock = new FakeClock();
        var attempts = 0;
        var failure = Assert.ThrowsExactly<WebDriverException>(
            () => clock.Retried<string>(() =>
            {
                attempts++;
                clock.Pass(_sessionTimeout);
                throw new WebDriverException(HungMessage);
            }));
        Assert.AreEqual(1, attempts);
        Assert.AreEqual(0, clock.Waits.Count);
        Assert.AreEqual(_sessionTimeout, clock.Now);
        Assert.AreEqual(HungMessage, failure.Message);
    }

    /// <summary>
    /// A browser that hung as it started is started once more when the driver
    /// gives up on it. The stand-in driver answers as Chrome's driver does, so
    /// what Selenium makes of that answer is tested too, and the clock passes
    /// the time Chrome's driver waits.
    /// </summary>
    [TestMethod]
    public void Retried_StartsAgainWhenTheDriverGivesUpOnAHungBrowser()
    {
        var clock = new FakeClock();
        var attempts = 0;
        var session = clock.Retried(() =>
        {
            attempts++;
            if (attempts == 1)
            {
                clock.Pass(_driverGivesUp);
                DriverStartTests.OnUnreachableChrome(driver =>
                {
                    using var service =
                        ChromeDriverService.CreateDefaultService(driver);
                    new ChromeDriver(service, new ChromeOptions()).Quit();
                });
            }
            return "a session";
        });
        Assert.AreEqual("a session", session);
        Assert.AreEqual(2, attempts);
    }

    /// <summary>
    /// A browser that hung and still listens on its DevTools port does not stop
    /// the next start, which gets another port.
    /// </summary>
    [TestMethod]
    public void Retried_StartsAgainWhenAHungBrowserKeepsItsPort()
    {
        var clock = new FakeClock();
        var options = new ChromeOptions();
        var ports = new List<int>();
        TcpListener hung = null;
        try
        {
            // The second start ends with an error that is never tried again,
            // which shows it was asked for.
            Assert.ThrowsExactly<WebDriverArgumentException>(() => clock.Retried(() =>
            {
                BrowserDrivers.GiveDevToolsPort("Chrome", options);
                using var service = ChromeDriverService.CreateDefaultService(
                    DriverStartTests.StandInPath());
                return BrowserDrivers.StartChromium("Chrome", options, service, () =>
                {
                    ports.Add(BrowserDrivers.RequestedDevToolsPort(options).Value);
                    if (ports.Count > 1)
                    {
                        throw new WebDriverArgumentException("the second start");
                    }
                    hung = new TcpListener(IPAddress.Loopback, ports[0]);
                    hung.Start();
                    clock.Pass(_driverGivesUp);
                    throw new InvalidOperationException(UnreachableMessage);
                });
            }));
        }
        finally
        {
            hung?.Stop();
        }
        Assert.AreEqual(2, ports.Count);
        Assert.AreNotEqual(ports[0], ports[1]);
    }

    /// <summary>
    /// A browser that did not start and still holds its DevTools port stops
    /// the next start when the caller set the port, as that start would use it
    /// too, and the failure says what the driver said. With a port given to
    /// it, a quick failure has as many attempts as any other.
    /// </summary>
    /// <param name="anotherPort">True when the next start has another.</param>
    /// <param name="expected">The attempts made.</param>
    [TestMethod]
    [DataRow(false, 1)]
    [DataRow(true, BrowserDrivers.SessionStartAttempts)]
    public void Retried_StartsAgainWithItsPortHeldOnlyOnAnotherPort(
        bool anotherPort, int expected)
    {
        var clock = new FakeClock();
        var attempts = 0;
        var failure = Assert.ThrowsExactly<DevToolsPortClashException>(
            () => clock.Retried(() =>
            {
                attempts++;
                var asked = false;
                return BrowserDrivers.StartChromium<string>(
                    "Chrome",
                    1,
                    2,
                    () =>
                    {
                        asked = true;
                        clock.Pass(_rendererFailure);
                        throw new InvalidOperationException(UnreachableMessage);
                    },
                    _ => null,
                    _ => { },
                    _ => asked ? new[] { "127.0.0.1" } : Array.Empty<string>(),
                    anotherPort);
            }));
        Assert.AreEqual(expected, attempts);
        StringAssert.Contains(
            failure.Message, "The driver said: session not created");
    }

    /// <summary>
    /// A failure just inside the quick limit is a quick one, however long the
    /// clock takes to read, so a hang after it is still made again.
    /// </summary>
    [TestMethod]
    public void Retried_StartsAgainAfterAHangThatFollowsAQuickFailure()
    {
        var clock = new FakeClock();
        var attempts = 0;
        Assert.ThrowsExactly<InvalidOperationException>(
            () => BrowserDrivers.Retried<string>(
                "Chrome",
                () =>
                {
                    attempts++;
                    // Each reading of the clock below takes a tick.
                    clock.Pass(attempts == 1
                        ? _retryWithin - TimeSpan.FromTicks(2)
                        : _driverGivesUp);
                    throw new InvalidOperationException(UnreachableMessage);
                },
                () =>
                {
                    clock.Pass(TimeSpan.FromTicks(1));
                    return clock.Now;
                },
                clock.Wait));
        Assert.AreEqual(3, attempts);
    }

    /// <summary>
    /// Only Chrome and Edge are started again after a hang.
    /// </summary>
    /// <param name="browser">Name of the browser.</param>
    /// <param name="expected">The attempts made.</param>
    [TestMethod]
    [DataRow("Chrome", 2)]
    [DataRow("Edge", 2)]
    [DataRow("Firefox", 1)]
    public void Retried_StartsAgainAfterAHangOnlyForChromeAndEdge(
        string browser, int expected)
    {
        var clock = new FakeClock();
        var attempts = 0;
        Assert.ThrowsExactly<InvalidOperationException>(
            () => BrowserDrivers.Retried<string>(
                browser,
                () =>
                {
                    attempts++;
                    clock.Pass(_driverGivesUp);
                    throw new InvalidOperationException(UnreachableMessage);
                },
                () => clock.Now,
                clock.Wait));
        Assert.AreEqual(expected, attempts);
    }

    /// <summary>
    /// Each attempt <see cref="BrowserDrivers.CreateLocalChrome"/> makes has a
    /// DevTools port of its own.
    /// </summary>
    [TestMethod]
    public void CreateLocalChrome_GivesEachAttemptItsOwnPort()
    {
        var options = new ChromeOptions();
        DriverStartTests.OnUnreachableChrome(driver =>
            Assert.ThrowsExactly<InvalidOperationException>(
                () => BrowserDrivers.CreateLocalChrome(
                    driver, options, _sessionTimeout)));
        var ports = options.Arguments.Where(a => a.StartsWith(
            BrowserDrivers.DevToolsPortArgument, StringComparison.Ordinal));
        Assert.AreEqual(
            BrowserDrivers.SessionStartAttempts, ports.Distinct().Count());
    }

    /// <summary>
    /// A session the driver took the whole of
    /// <see cref="BrowserDrivers.SessionHangRetryWithinSeconds"/> to give up on
    /// is not tried again, and one just inside it is.
    /// </summary>
    [TestMethod]
    public void Retried_StartsAgainOnlyWithinTheLimitForAHang()
    {
        foreach (var (took, expected) in new[]
        {
            (_hangRetryWithin, 1),
            (_hangRetryWithin - TimeSpan.FromTicks(1), 2),
        })
        {
            var clock = new FakeClock();
            var attempts = 0;
            Assert.ThrowsExactly<InvalidOperationException>(
                () => clock.Retried<string>(() =>
                {
                    attempts++;
                    clock.Pass(took);
                    throw new InvalidOperationException(UnreachableMessage);
                }));
            Assert.AreEqual(expected, attempts);
        }
    }

    /// <summary>
    /// A browser that hangs again is not started a third time.
    /// </summary>
    [TestMethod]
    public void Retried_StartsAgainAfterOneHangOnly()
    {
        var clock = new FakeClock();
        var attempts = 0;
        Assert.ThrowsExactly<InvalidOperationException>(
            () => clock.Retried<string>(() =>
            {
                attempts++;
                clock.Pass(_driverGivesUp);
                throw new InvalidOperationException(UnreachableMessage);
            }));
        Assert.AreEqual(2, attempts);
    }

    /// <summary>
    /// A driver that did not answer within its own start limit, which is as
    /// long as a hang, is not started again.
    /// </summary>
    [TestMethod]
    public void Retried_DoesNotStartAgainWhenTheDriverDidNotAnswer()
    {
        var clock = new FakeClock();
        var attempts = 0;
        Assert.ThrowsExactly<WebDriverException>(
            () => clock.Retried<string>(() =>
            {
                attempts++;
                clock.Pass(TimeSpan.FromSeconds(
                    BrowserDrivers.DriverStartTimeoutSeconds));
                throw new WebDriverException(
                    "Chrome's driver did not answer within its start limit "
                    + "of 60 s.");
            }));
        Assert.AreEqual(1, attempts);
    }

    /// <summary>
    /// An attempt that took the whole of
    /// <see cref="BrowserDrivers.SessionRetryWithinSeconds"/> to fail is not
    /// made again, unless the driver gave up on the browser, and one that
    /// failed just inside it is.
    /// </summary>
    [TestMethod]
    public void Retried_StartsAgainOnlyWhenTheFailureWasQuick()
    {
        var slow = new FakeClock();
        var slowAttempts = 0;
        Assert.ThrowsExactly<WebDriverException>(
            () => slow.Retried<string>(() =>
            {
                slowAttempts++;
                slow.Pass(_retryWithin);
                throw new WebDriverException(ServiceMessage);
            }));
        Assert.AreEqual(1, slowAttempts);

        var quick = new FakeClock();
        var quickAttempts = 0;
        quick.Retried(() =>
        {
            quickAttempts++;
            if (quickAttempts == 1)
            {
                quick.Pass(_retryWithin - TimeSpan.FromTicks(1));
                throw new WebDriverException(ServiceMessage);
            }
            return "a session";
        });
        Assert.AreEqual(2, quickAttempts);
    }

    /// <summary>
    /// When every attempt hangs until the session's time limit, the attempts
    /// add nothing to the longest one start can take.
    /// </summary>
    [TestMethod]
    public void Retried_AddsNothingWhenEveryAttemptHangs()
    {
        var clock = new FakeClock();
        var attempts = 0;
        Assert.ThrowsExactly<WebDriverException>(
            () => clock.Retried<string>(() =>
            {
                attempts++;
                clock.Pass(_sessionTimeout);
                throw new WebDriverException(HungMessage);
            }));
        var added = clock.Now - _sessionTimeout;
        Assert.AreEqual(
            TimeSpan.Zero,
            added,
            $"The attempts added {added.TotalSeconds} s to a start that "
            + "hung, where none is allowed.");
    }

    /// <summary>
    /// In the worst case, where the driver gives up on the first attempt just
    /// inside the limit for a hang, the next fails just inside the quick limit
    /// and the last hangs until the session's time limit, the attempts add
    /// <see cref="StatedMostSecondsTheAttemptsAdd"/> to the longest one start
    /// can take, and no more.
    /// </summary>
    [TestMethod]
    public void Retried_AddsAtMostTheStatedSecondsToTheLongestStart()
    {
        var clock = new FakeClock();
        var attempts = 0;
        Assert.ThrowsExactly<WebDriverException>(
            () => clock.Retried<string>(() =>
            {
                attempts++;
                if (attempts < BrowserDrivers.SessionStartAttempts)
                {
                    clock.Pass((attempts == 1 ? _hangRetryWithin : _retryWithin)
                        - TimeSpan.FromTicks(1));
                    throw new InvalidOperationException(RendererMessage);
                }
                clock.Pass(_sessionTimeout);
                throw new WebDriverException(HungMessage);
            }));
        Assert.AreEqual(BrowserDrivers.SessionStartAttempts, attempts);
        var added = clock.Now - _sessionTimeout;
        var stated = TimeSpan.FromSeconds(StatedMostSecondsTheAttemptsAdd);
        Assert.IsTrue(
            added <= stated && stated - added < TimeSpan.FromSeconds(1),
            $"The attempts added {added.TotalSeconds} s in the worst case, "
            + $"where {StatedMostSecondsTheAttemptsAdd} s is stated. Correct "
            + "the comment on SessionHangRetryWithinSeconds and the README.");
    }

    /// <summary>
    /// A driver Selenium Manager could not fetch is tried again, because
    /// Selenium reports it as a plain WebDriverException, and each attempt
    /// costs only the time Selenium Manager takes to answer.
    /// </summary>
    [TestMethod]
    public void Retried_StartsAgainWhenSeleniumManagerCouldNotFetchADriver()
    {
        var clock = new FakeClock();
        var attempts = 0;
        var failure = Assert.ThrowsExactly<WebDriverException>(
            () => clock.Retried<string>(() =>
            {
                attempts++;
                clock.Pass(_rendererFailure);
                throw new WebDriverException(SeleniumManagerMessage);
            }));
        Assert.AreEqual(BrowserDrivers.SessionStartAttempts, attempts);
        Assert.AreEqual(SeleniumManagerMessage, failure.Message);
    }

    /// <summary>
    /// A fault in the test itself, rather than in starting the browser, is
    /// reported at once and not started again.
    /// </summary>
    [TestMethod]
    public void Retried_DoesNotStartAgainAfterAFaultInTheCaller()
    {
        var clock = new FakeClock();
        var attempts = 0;
        Assert.ThrowsExactly<ArgumentException>(
            () => clock.Retried<string>(() =>
            {
                attempts++;
                throw new ArgumentException("the options are wrong");
            }));
        Assert.AreEqual(1, attempts);
    }

    /// <summary>
    /// Options the driver rejects, and a driver that cannot be found, are
    /// reported at once, though Selenium raises each as a
    /// WebDriverException, because another attempt cannot change them.
    /// </summary>
    /// <param name="type">The exception Selenium raises.</param>
    [TestMethod]
    [DataRow(typeof(WebDriverArgumentException))]
    [DataRow(typeof(NoSuchDriverException))]
    [DataRow(typeof(DriverServiceNotFoundException))]
    public void Retried_DoesNotStartAgainWhenAnotherAttemptCannotHelp(
        Type type)
    {
        var clock = new FakeClock();
        var attempts = 0;
        var failure = Assert.Throws<WebDriverException>(
            () => clock.Retried<string>(() =>
            {
                attempts++;
                clock.Pass(_rendererFailure);
                throw (Exception)Activator.CreateInstance(type, "rejected");
            }));
        Assert.AreEqual(1, attempts);
        Assert.AreEqual(0, clock.Waits.Count);
        Assert.AreEqual(type, failure.GetType());
    }
}
