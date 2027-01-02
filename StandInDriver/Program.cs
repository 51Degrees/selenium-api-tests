using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

// A stand-in browser driver for DriverStartTests, built as a native
// executable next to the tests on every operating system.
// _51DEGREES_STAND_IN_DRIVER chooses how it fails: "exit" ends the process at
// once with exit code 3, "unreachable" answers as Chrome's driver does when it
// gives up on a Chrome that hung, without the wait, and anything else waits
// without listening, until the service ends it. Both end by themselves after 30
// seconds, in case nothing else ends them.
var mode = Environment.GetEnvironmentVariable("_51DEGREES_STAND_IN_DRIVER");
if (string.Equals(mode, "exit", StringComparison.Ordinal))
{
    return 3;
}
if (string.Equals(mode, "unreachable", StringComparison.Ordinal))
{
    using var limit = new Timer(
        _ => Environment.Exit(0), null, TimeSpan.FromSeconds(30),
        Timeout.InfiniteTimeSpan);
    const string portArgument = "--port=";
    var listener = new TcpListener(IPAddress.Loopback, int.Parse(
        args.First(a => a.StartsWith(portArgument, StringComparison.Ordinal))
            .Substring(portArgument.Length)));
    listener.Start();
    for (var stop = false; stop == false;)
    {
        using var client = listener.AcceptTcpClient();
        using var stream = client.GetStream();
        // The whole request is read first. Closing with part of it unread
        // resets the connection on Windows, and Selenium then sees no answer.
        var reader = new StreamReader(stream, Encoding.Latin1);
        var request = reader.ReadLine() ?? string.Empty;
        var length = 0;
        for (var line = reader.ReadLine(); string.IsNullOrEmpty(line) == false;
            line = reader.ReadLine())
        {
            const string lengthHeader = "Content-Length:";
            if (line.StartsWith(lengthHeader, StringComparison.OrdinalIgnoreCase))
            {
                length = int.Parse(line.Substring(lengthHeader.Length));
            }
        }
        for (; length > 0 && reader.Read() >= 0; length--)
        {
        }
        var create = request.StartsWith("POST /session", StringComparison.Ordinal);
        stop = request.Contains("/shutdown", StringComparison.Ordinal);
        var body = create
            ? "{\"value\":{\"error\":\"session not created\",\"message\":"
                + "\"session not created\\nfrom chrome not reachable\","
                + "\"stacktrace\":\"\"}}"
            : "{\"value\":{\"ready\":true,\"message\":\"\"}}";
        stream.Write(Encoding.ASCII.GetBytes(
            (create ? "HTTP/1.1 500 Internal Server Error" : "HTTP/1.1 200 OK")
            + "\r\nContent-Type: application/json\r\nConnection: close"
            + $"\r\nContent-Length: {body.Length}\r\n\r\n{body}"));
    }
    return 0;
}
Thread.Sleep(TimeSpan.FromSeconds(30));
return 0;
