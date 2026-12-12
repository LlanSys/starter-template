using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ST.Application.Contracts.Interfaces.Common;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Contracts.Implementations.Common.Scanning;

namespace ST.Tests.Unit.Infrastructure;

public sealed class FileScannerProtocolTests
{
    private const long MaxBytes = 10_485_760;

    [Theory]
    [InlineData("stream: OK", FileScanVerdict.Clean)]
    [InlineData("stream: Win.Test.EICAR_HDB-1 FOUND", FileScanVerdict.Unsafe)]
    [InlineData("stream: Heuristics.Encrypted.PDF FOUND", FileScanVerdict.Blocked)]
    [InlineData("stream: Heuristics.Limits.Exceeded FOUND", FileScanVerdict.Blocked)]
    [InlineData("stream: UNKNOWN ERROR", FileScanVerdict.Unavailable)]
    public async Task ProtocolOnlyClearsAnExplicitCleanResult(string response, FileScanVerdict expected)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var version = $"ClamAV 1.5.4/12345/{TimeProvider.System.GetUtcNow().ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture)}";
        var bytes = Encoding.UTF8.GetBytes("synthetic evidence");
        var server = ServeAsync(listener, version, response, version, bytes);
        var scanner = Scanner(((IPEndPoint)listener.LocalEndpoint).Port);
        using var content = new MemoryStream(bytes);
        Assert.Equal(expected, (await scanner.ScanAsync(content, MaxBytes, default)).Verdict);
        await server;
    }

    [Theory]
    [InlineData("malformed", false)]
    [InlineData("ClamAV 1.5.4/1/Sat Jan 1 00:00:00 2000", false)]
    [InlineData("", true)]
    public async Task MissingStaleOrTruncatedDefinitionsNeverClearEvidence(string version, bool truncate)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            await ReadCommandAsync(stream);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(version + (truncate ? "" : "\0")));
        });

        using var content = new MemoryStream([1, 2, 3]);
        Assert.Equal(FileScanVerdict.Unavailable, (await Scanner(((IPEndPoint)listener.LocalEndpoint).Port).ScanAsync(content, MaxBytes, default)).Verdict);
        await server;
    }

    [Fact]
    public async Task ChangedDefinitionsInvalidateAnOtherwiseCleanResult()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var date = TimeProvider.System.GetUtcNow().ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture);
        byte[] bytes = [1, 2, 3];
        var server = ServeAsync(listener, $"ClamAV 1.5.4/123/{date}", "stream: OK", $"ClamAV 1.5.4/124/{date}", bytes);
        using var content = new MemoryStream(bytes);
        var result = await Scanner(((IPEndPoint)listener.LocalEndpoint).Port).ScanAsync(content, MaxBytes, default);
        Assert.Equal(FileScanVerdict.Unavailable, result.Verdict);
        Assert.Equal("definitions-changed", result.ReasonCode);
        await server;
    }

    [Fact]
    public async Task StreamsOverTheCallersBoundAreNeverCleared()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var version = $"ClamAV 1.5.4/12345/{TimeProvider.System.GetUtcNow().ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture)}";
        var server = Task.Run(async () =>
        {
            using (var first = await listener.AcceptTcpClientAsync())
            {
                await using var stream = first.GetStream();
                await ReadCommandAsync(stream);
                await stream.WriteAsync(Encoding.ASCII.GetBytes(version + "\0"));
            }

            using var second = await listener.AcceptTcpClientAsync();
            await using var instream = second.GetStream();
            var drain = new byte[4096];

            try
            {
                while (await instream.ReadAsync(drain) > 0)
                {
                }
            }
            catch (IOException)
            {
                // The scanner aborts the upload once it passes the bound.
            }
        });

        using var content = new MemoryStream(new byte[100]);
        var result = await Scanner(((IPEndPoint)listener.LocalEndpoint).Port).ScanAsync(content, 10, default);
        Assert.Equal(FileScanVerdict.Unavailable, result.Verdict);
        Assert.Equal("scanner-unavailable", result.ReasonCode);
        await server;
    }

    [Fact]
    public async Task UnreachableScannerIsUnavailable()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var content = new MemoryStream([1, 2, 3]);
        var result = await Scanner(port).ScanAsync(content, MaxBytes, default);
        Assert.Equal(FileScanVerdict.Unavailable, result.Verdict);
        Assert.Equal("scanner-unavailable", result.ReasonCode);
    }

    [Fact]
    public async Task ANonPositiveBoundIsRejected()
    {
        using var content = new MemoryStream([1]);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Scanner(1).ScanAsync(content, 0, default));
    }

    private static ClamAvFileScanner Scanner(int port)
    {
        return new(Options.Create(new FileScanningSettings { Host = "127.0.0.1", Port = port }),
            TimeProvider.System, NullLogger<ClamAvFileScanner>.Instance);
    }

    private static async Task ServeAsync(TcpListener listener, string version, string response, string after, byte[] expected)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        foreach (var reply in new[] { version, response, after })
        {
            using var client = await listener.AcceptTcpClientAsync(deadline.Token);
            await using var stream = client.GetStream();
            var command = await ReadCommandAsync(stream);

            if (command == "zINSTREAM")
            {
                using var received = new MemoryStream();
                var header = new byte[4];

                while (true)
                {
                    await stream.ReadExactlyAsync(header, deadline.Token);
                    var length = BinaryPrimitives.ReadInt32BigEndian(header);

                    if (length == 0)
                    {
                        break;
                    }

                    Assert.InRange(length, 1, 65536);
                    var buffer = new byte[length];
                    await stream.ReadExactlyAsync(buffer, deadline.Token);
                    await received.WriteAsync(buffer, deadline.Token);
                }
                Assert.Equal(expected, received.ToArray());
            }
            else
            {
                Assert.Equal("zVERSION", command);
            }

            await stream.WriteAsync(Encoding.ASCII.GetBytes(reply + "\0"), deadline.Token);
        }
    }

    private static async Task<string> ReadCommandAsync(Stream stream)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var bytes = new List<byte>();
        var one = new byte[1];

        while (true)
        {
            await stream.ReadExactlyAsync(one, deadline.Token);

            if (one[0] == 0)
            {
                return Encoding.ASCII.GetString(bytes.ToArray());
            }

            bytes.Add(one[0]);
        }
    }
}
