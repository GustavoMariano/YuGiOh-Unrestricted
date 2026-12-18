using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using YuGiOh_Unrestricted.Core.Models;

namespace YuGiOh_Unrestricted.Hubs.Runtime;

internal sealed class DuelDelivery(HubCallerContext connection, CancellationToken stopping)
{
    private readonly object _sync = new();
    private readonly CancellationTokenSource _closed = CancellationTokenSource.CreateLinkedTokenSource(connection.ConnectionAborted, stopping);
    private readonly Channel<DuelView> _updates = Channel.CreateBounded<DuelView>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = false
    });
    private readonly TaskCompletionSource _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource? _sending;
    private Task? _cancelSending;
    private Task? _closing;
    private long _latestRevision = -1;
    private long _queuedRevision = -1;
    private bool _stopped;

    public Task Completion => _completed.Task;

    public void Invalidate(long revision)
    {
        lock (_sync)
        {
            if (_stopped || revision <= _latestRevision) return;
            _latestRevision = revision;
            _cancelSending ??= _sending?.CancelAsync();
        }
    }

    public void Publish(DuelView snapshot)
    {
        lock (_sync)
        {
            if (_stopped || snapshot.Revision != _latestRevision || snapshot.Revision <= _queuedRevision) return;
            _queuedRevision = snapshot.Revision;
            _updates.Writer.TryWrite(snapshot);
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            if (_stopped) return;
            _stopped = true;
            _updates.Writer.TryComplete();
            _closing = _closed.CancelAsync();
        }
    }

    public async Task RunAsync(GameConnections delivery, TimeSpan timeout, Func<Task> failed)
    {
        try
        {
            while (await _updates.Reader.WaitToReadAsync(_closed.Token))
            {
                if (!_updates.Reader.TryRead(out var view)) continue;
                CancellationTokenSource sending;
                lock (_sync)
                {
                    if (_stopped || view.Revision != _latestRevision) continue;
                    _sending = sending = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
                }
                bool success;
                try { success = await delivery.SendAsync(connection, view, timeout, sending.Token); }
                finally
                {
                    Task? cancellation;
                    lock (_sync)
                    {
                        _sending = null;
                        cancellation = _cancelSending;
                        _cancelSending = null;
                    }
                    try { if (cancellation is not null) await cancellation; }
                    finally { sending.Dispose(); }
                }
                lock (_sync)
                {
                    if (_stopped || _closed.IsCancellationRequested || view.Revision != _latestRevision) continue;
                }
                if (!success)
                {
                    await failed();
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested) { }
        finally
        {
            Stop();
            try { if (_closing is not null) await _closing; }
            finally
            {
                _closed.Dispose();
                _completed.TrySetResult();
            }
        }
    }
}
