using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace YuGiOh.Benchmarks;

internal sealed class SlowLink : IAsyncDisposable
{
    private const int ChunkBytes = 1024;
    private const int DelayMs = 250;
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _forwarding;
    private long _started, _read, _forwarded, _ended;
    public Uri Url { get; }

    public SlowLink(int serverPort)
    {
        _listener.Start();
        Url = new($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}");
        _forwarding = Relay(serverPort);
    }

    public void Throttle() => Interlocked.Exchange(ref _started, Stopwatch.GetTimestamp());

    public object Snapshot()
    {
        var start = Interlocked.Read(ref _started);
        var end = Interlocked.Read(ref _ended);
        return new { limitBytesPerSecond = ChunkBytes * 1000 / DelayMs, throttledMs = start > 0 && end > 0 ? Stopwatch.GetElapsedTime(start, end).TotalMilliseconds : 0,
            readBytes = Interlocked.Read(ref _read), forwardedBytes = Interlocked.Read(ref _forwarded) };
    }

    public async Task CutAsync()
    {
        Interlocked.CompareExchange(ref _ended, Stopwatch.GetTimestamp(), 0);
        await _stop.CancelAsync();
        _listener.Stop();
        await _forwarding;
    }

    private async Task Relay(int port)
    {
        try
        {
            using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
            using var origin = new TcpClient { ReceiveBufferSize = 4096 };
            await origin.ConnectAsync(IPAddress.Loopback, port, _stop.Token);
            using var inbound = client.GetStream();
            using var outbound = origin.GetStream();
            var upstream = inbound.CopyToAsync(outbound, _stop.Token);
            var downstream = LimitedCopy(outbound, inbound);
            await Task.WhenAny(upstream, downstream);
            await _stop.CancelAsync();
            await Task.WhenAll(upstream, downstream);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (IOException) when (_stop.IsCancellationRequested) { }
        catch (SocketException) when (_stop.IsCancellationRequested) { }
    }

    private async Task LimitedCopy(Stream source, Stream target)
    {
        var buffer = new byte[ChunkBytes];
        while (true)
        {
            var count = await source.ReadAsync(buffer, _stop.Token);
            if (count == 0) return;
            var limited = Interlocked.Read(ref _started) > 0;
            if (limited)
            {
                Interlocked.Add(ref _read, count);
                await Task.Delay(DelayMs, _stop.Token);
            }
            await target.WriteAsync(buffer.AsMemory(0, count), _stop.Token);
            if (limited) Interlocked.Add(ref _forwarded, count);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { await CutAsync(); }
        finally { _stop.Dispose(); }
    }
}
