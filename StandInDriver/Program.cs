using System;
using System.Threading;

// A stand-in browser driver for DriverStartTests, built as a native
// executable next to the tests on every operating system. It never answers
// a driver service's requests. _51DEGREES_STAND_IN_DRIVER chooses how:
// "exit" ends the process at once with exit code 3, and anything else waits
// 30 seconds without listening, until the service ends it.
var mode = Environment.GetEnvironmentVariable("_51DEGREES_STAND_IN_DRIVER");
if (string.Equals(mode, "exit", StringComparison.Ordinal))
{
    return 3;
}
Thread.Sleep(TimeSpan.FromSeconds(30));
return 0;
