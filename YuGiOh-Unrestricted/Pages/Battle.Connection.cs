using System.Threading.Channels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Hubs.Runtime;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Pages;

public partial class Battle
{
    private static readonly int[] RetrySeconds = [0, 1, 2, 5, 10];
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(8);
    [Inject] private ILogger<Battle> Logger { get; set; } = default!;
    private PageLink? link;
    private string? runningCode;
    private bool disposed;
    private long nextSequence = 1;
    private bool CanSend => CircuitPresence.IsConnected && link is { Ready: true, Hub.State: HubConnectionState.Connected };
    private bool busy => !CanSend || link?.Pending is not null;

    private sealed class PageLink(string code)
    {
        public string Code { get; } = code;
        public DuelProjectionCursor Projection { get; } = new(code);
        public DuelLogBuffer History { get; } = new();
        public Task? HistoryWorker { get; set; }
        public CancellationTokenSource Stop { get; } = new();
        public Channel<byte> Wake { get; } = Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
        {
            SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite
        });
        public Task? Worker { get; set; }
        public HubConnection? Hub { get; set; }
        public IDisposable? Subscription { get; set; }
        public Guid RoomId { get; set; }
        public Guid UserId { get; set; }
        public long? Generation { get; set; }
        public string? ConnectionId { get; set; }
        public DuelView? Buffered { get; set; }
        public long? Pending { get; set; }
        public volatile bool Ready;
        public bool TriedJoin { get; set; }
        public bool Terminal { get; set; }

        public void Signal() => Wake.Writer.TryWrite(0);

        public CancellationTokenSource StartOperation()
        {
            var timeout = CancellationTokenSource.CreateLinkedTokenSource(Stop.Token);
            timeout.CancelAfter(OperationTimeout);
            return timeout;
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender) CircuitPresence.Changed += CircuitChangedAsync;
        var code = MatchSeats.Normalize(Code ?? QueryCode);
        if (disposed) return;
        await BindGesturesAsync(firstRender);
        if (runningCode == code)
        {
            await FocusBattleControlAsync();
            return;
        }
        runningCode = code;
        var prior = link;
        link = null;
        nextSequence = 1;
        ResetBoard();
        if (prior is not null) await StopPageAsync(prior);
        if (disposed || runningCode != code) return;
        if (code.Length > 0)
        {
            var page = new PageLink(code);
            link = page;
            page.Worker = RunPageAsync(page);
            page.Signal();
        }
        StateHasChanged();
    }

    private Task CircuitChangedAsync(bool online) => InvokeAsync(async () =>
    {
        if (link is not { Terminal: false } page || disposed || CircuitPresence.IsConnected != online) return;
        if (!online)
        {
            ShowWaiting(page, "The browser connection was interrupted. Reconnecting…");
            // The .NET connection can still be healthy when the browser's WebSocket is gone.
            await ReleaseBindingAsync(page, reconnecting: true);
        }
        page.Signal();
    });

    private async Task RunPageAsync(PageLink page)
    {
        try
        {
            while (await page.Wake.Reader.WaitToReadAsync(page.Stop.Token))
            {
                page.Wake.Reader.TryRead(out _);
                if (page.Terminal || !IsCurrent(page)) return;
                if (page.Ready && page.Hub?.State == HubConnectionState.Connected && CircuitPresence.IsConnected) continue;

                ShowWaiting(page, page.Pending is not null ? "Waiting to confirm the last action. Synchronizing…"
                    : page.Generation is null ? "Synchronizing battle…" : "Reconnecting to the battle…");
                await CloseTransportAsync(page, reconnecting: true);
                if (CircuitPresence.IsConnected && IsCurrent(page)) await ConnectAsync(page);
            }
        }
        catch (OperationCanceledException) when (page.Stop.IsCancellationRequested) { }
        catch (Exception error)
        {
            Logger.LogError(error, "The battle connection loop stopped.");
            EndLink(page, "The battle connection ended. Reopen the battle from the lobby.");
        }
        finally
        {
            await CloseTransportAsync(page, reconnecting: false);
        }
    }

    private async Task ConnectAsync(PageLink page)
    {
        foreach (var seconds in RetrySeconds)
        {
            if (seconds > 0) await Task.Delay(TimeSpan.FromSeconds(seconds), page.Stop.Token);
            if (!IsCurrent(page) || !CircuitPresence.IsConnected || page.Terminal) return;
            if (page.TriedJoin && page.Generation is null)
            {
                // An unconfirmed first attachment must never be retried as a newer tab.
                EndLink(page, "The battle join was interrupted. Reopen the battle from the lobby.");
                return;
            }

            using var timeout = page.StartOperation();
            try
            {
                var principal = (await Authentication.GetAuthenticationStateAsync()).User;
                var session = await Sessions.ValidateAsync(principal, timeout.Token);
                if (session is null)
                {
                    EndLink(page, "Your session expired or was revoked. Sign in again.", clearBoard: true);
                    return;
                }
                var address = Credentials.HubAddress();
                var roster = await Seats.FindAsync(page.Code, session.UserId, timeout.Token);
                if (address is null || roster is null)
                {
                    EndLink(page, MatchRuntime.Unavailable, clearBoard: true);
                    return;
                }
                page.RoomId = roster.Id;
                page.UserId = session.UserId;
                if (page.Generation is null) decks = await DecksSvc.ListSummariesAsync(session.UserId, timeout.Token);
                if (!IsCurrent(page) || !CircuitPresence.IsConnected) return;
                var hub = new HubConnectionBuilder().WithUrl(address, options => options.AccessTokenProvider = async () =>
                    await Credentials.IssueAsync((await Authentication.GetAuthenticationStateAsync()).User, page.Stop.Token)).Build();
                page.Hub = hub;
                page.Subscription = hub.On<DuelView>("UpdateMatch", snapshot => InvokeAsync(() => Receive(page, hub, snapshot)));
                hub.Closed += _ =>
                {
                    if (page.Ready && ReferenceEquals(page.Hub, hub)) page.Signal();
                    return Task.CompletedTask;
                };
                await hub.StartAsync(timeout.Token);
                page.TriedJoin = true;
                var joined = page.Generation is { } generation
                    ? await hub.InvokeAsync<DuelView>("ResumeBattle", page.Code, generation, timeout.Token)
                    : await hub.InvokeAsync<DuelView>("JoinBattle", page.Code, timeout.Token);
                page.Generation = joined.Generation;
                page.ConnectionId = hub.ConnectionId;
                if (!IsCurrent(page) || !CircuitPresence.IsConnected)
                {
                    await CloseTransportAsync(page, reconnecting: true);
                    return;
                }

                CompleteSynchronization(page, hub, joined);
                return;
            }
            catch (HubException error) when (LinkMessage(error) is { } message)
            {
                EndLink(page, message, clearBoard: message != MatchRuntime.Replaced);
                return;
            }
            catch (Exception error) when (!page.Stop.IsCancellationRequested && IsConnectionFailure(error))
            {
                await CloseTransportAsync(page, reconnecting: true);
            }
        }
        EndLink(page, "The battle connection ended. Reopen the battle from the lobby.");
    }

    private void CompleteSynchronization(PageLink page, HubConnection hub, DuelView joined)
    {
        var synced = page.Buffered is { } buffered && buffered.Generation == joined.Generation && buffered.Revision > joined.Revision
            ? buffered : joined;
        if (!page.Projection.Accept(synced, joined.Generation, resync: true))
            throw new InvalidOperationException("The battle synchronization returned an older view.");

        page.History.Observe(joined.LogThrough, joined.Log);
        page.Buffered = null;
        feedback = DescribePending(page.Pending, synced);
        page.Pending = null;
        Update(synced);
        page.Ready = true;
        ObserveLog(page, hub, synced);
        StateHasChanged();
        if (hub.State != HubConnectionState.Connected) page.Signal();
    }

    private static bool IsConnectionFailure(Exception error) =>
        error is HubException or HttpRequestException or IOException or InvalidOperationException or OperationCanceledException;

    private static string? LinkMessage(HubException error) => new[]
    {
        MatchRuntime.Replaced, MatchRuntime.Expired, MatchRuntime.Interrupted, MatchRuntime.LegacyUnavailable,
        MatchRuntime.Unavailable, "Session expired or revoked."
    }.FirstOrDefault(message => error.Message.Contains(message, StringComparison.Ordinal));

    private static string? DescribePending(long? pending, DuelView snapshot)
    {
        if (pending is not { } sequence) return null;
        if (snapshot.LastCommand is { } receipt && receipt.Sequence == sequence) return receipt.Message;
        return snapshot.NextSequence <= sequence
            ? "The last action did not reach the battle. You can choose whether to try it again."
            : "The battle is synchronized. Check the current state before repeating the last action.";
    }

    private void Receive(PageLink page, HubConnection hub, DuelView snapshot)
    {
        if (!IsCurrent(page) || !ReferenceEquals(page.Hub, hub) || !CircuitPresence.IsConnected || page.Terminal ||
            hub.State != HubConnectionState.Connected) return;
        if (!page.Ready)
        {
            if (snapshot.Code == page.Code && (page.Buffered is null || page.Buffered.Revision < snapshot.Revision)) page.Buffered = snapshot;
            return;
        }
        if (page.Generation is { } generation && page.Projection.Accept(snapshot, generation))
        {
            Update(snapshot);
            ObserveLog(page, hub, snapshot);
            StateHasChanged();
        }
    }

    private void Update(DuelView update)
    {
        nextSequence = Math.Max(nextSequence, update.NextSequence);
        ApplyBoard(update);
    }

    private void ObserveLog(PageLink page, HubConnection hub, DuelView snapshot)
    {
        page.History.Observe(snapshot.LogThrough, snapshot.Log);
        if (page.History.HasGap && (page.HistoryWorker is null || page.HistoryWorker.IsCompleted))
            page.HistoryWorker = RecoverLogAsync(page, hub);
    }

    private async Task RecoverLogAsync(PageLink page, HubConnection hub)
    {
        bool Active() => IsCurrent(page) && page.Ready && ReferenceEquals(page.Hub, hub);
        try
        {
            while (Active() && page.History.HasGap)
            {
                var cursor = page.History.Cursor;
                using var timeout = page.StartOperation();
                var batch = await hub.InvokeAsync<DuelLogRange>("ReadLog", (long)cursor, timeout.Token);
                if (!Active()) return;
                if (batch.Code != page.Code || batch.Generation != page.Generation)
                    throw new InvalidOperationException("The history belongs to another binding.");
                page.History.Observe(batch.Through, batch.Entries);
                if (page.History.HasGap && page.History.Cursor == cursor)
                    throw new InvalidOperationException("The battle history did not advance.");
                StateHasChanged();
            }
        }
        catch (HubException error) when (LinkMessage(error) is { } message)
        {
            if (Active()) EndLink(page, message, clearBoard: message != MatchRuntime.Replaced);
        }
        catch (Exception error) when (IsConnectionFailure(error))
        {
            if (Active())
            {
                ShowWaiting(page, "Synchronizing battle history…");
                page.Signal();
            }
        }
    }

    private async Task Send(DuelCommand command)
    {
        if (busy || view is null || link is not { Hub: { } hub } page) return;
        var sequence = nextSequence;
        page.Pending = sequence;
        using var timeout = page.StartOperation();
        try
        {
            var result = await hub.InvokeAsync<DuelResult>("Execute", command with { Sequence = sequence }, timeout.Token);
            if (!IsCurrent(page) || !ReferenceEquals(page.Hub, hub) || !page.Ready) return;
            nextSequence = Math.Max(nextSequence, result.NextSequence);
            page.Pending = null;
            feedback = result.Message;
        }
        catch (HubException error) when (LinkMessage(error) is { } message)
        {
            if (IsCurrent(page) && ReferenceEquals(page.Hub, hub)) EndLink(page, message, clearBoard: message != MatchRuntime.Replaced);
        }
        catch (Exception error) when (IsConnectionFailure(error))
        {
            if (IsCurrent(page) && ReferenceEquals(page.Hub, hub))
            {
                ShowWaiting(page, "Waiting to confirm the last action. Synchronizing…");
                page.Signal();
            }
        }
    }

    private async Task<bool> SendChat(string message)
    {
        if (!CanSend || link is not { Hub: { } hub } page) return false;
        using var timeout = page.StartOperation();
        try { return await hub.InvokeAsync<bool>("SendChat", message, timeout.Token); }
        catch (HubException error) when (LinkMessage(error) is { } reason)
        {
            if (IsCurrent(page) && ReferenceEquals(page.Hub, hub)) EndLink(page, reason, clearBoard: reason != MatchRuntime.Replaced);
            return false;
        }
        catch (Exception error) when (IsConnectionFailure(error)) { return false; }
    }

    private bool IsCurrent(PageLink page) => !disposed && ReferenceEquals(link, page);

    private void ShowWaiting(PageLink page, string message)
    {
        page.Ready = false;
        page.Buffered = null;
        if (!IsCurrent(page)) return;
        feedback = message;
        if (view is not null) view = view with { Views = [], Requests = [] };
        CloseZone();
        ResetInteractions();
        StateHasChanged();
    }

    private void EndLink(PageLink page, string message, bool clearBoard = false)
    {
        page.Terminal = true;
        if (clearBoard && IsCurrent(page)) view = null;
        ShowWaiting(page, message);
        page.Wake.Writer.TryComplete();
    }

    private async Task ReleaseBindingAsync(PageLink page, bool reconnecting)
    {
        if (page.Generation is not { } generation || page.ConnectionId is not { } id) return;
        page.ConnectionId = null;
        await Runtime.LeavePageAsync(page.RoomId, page.UserId, generation, id, reconnecting);
    }

    private async Task CloseTransportAsync(PageLink page, bool reconnecting)
    {
        page.Ready = false;
        var hub = page.Hub;
        page.Hub = null;
        page.Subscription?.Dispose();
        page.Subscription = null;
        try { await ReleaseBindingAsync(page, reconnecting); }
        finally
        {
            if (hub is not null) await hub.DisposeAsync();
            if (page.HistoryWorker is not null) await page.HistoryWorker;
            page.HistoryWorker = null;
        }
    }

    private static async Task StopPageAsync(PageLink page)
    {
        await page.Stop.CancelAsync();
        page.Wake.Writer.TryComplete();
        try { if (page.Worker is not null) await page.Worker; }
        finally { page.Stop.Dispose(); }
    }

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        CircuitPresence.Changed -= CircuitChangedAsync;
        if (link is { } page) await StopPageAsync(page);
        await DetachGesturesAsync();
    }
}
