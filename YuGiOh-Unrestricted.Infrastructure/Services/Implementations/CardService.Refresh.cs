using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Security;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh_Unrestricted.Infrastructure.Services.Implementations;

public partial class CardService
{
    private static readonly SemaphoreSlim RefreshGate = new(1);

    public async Task<CatalogRefreshResult?> RefreshCatalogAsync(HttpClient api, SessionIdentity actor, bool full, CancellationToken cancellationToken)
    {
        if (!await RefreshGate.WaitAsync(0, cancellationToken)) return null;
        try
        {
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            await RequireAdminAsync(db, actor, cancellationToken);
            var cards = await db.Cards.AsNoTracking().Select(c => new
            {
                c.CardId, c.Name, c.Description, c.NamePt, c.DescriptionPt
            }).OrderBy(c => c.CardId).ToListAsync(cancellationToken);
            var notFound = cards.Count(c => c.CardId <= 0);
            var updated = 0;
            var unchanged = 0;
            var errors = 0;
            var available = true;

            foreach (var batch in cards.Where(c => c.CardId > 0).Chunk(100))
            {
                var enIds = batch.Where(c => full || Missing(c.Name) || Missing(c.Description)).Select(c => c.CardId).ToHashSet();
                var ptIds = batch.Where(c => full || Missing(c.NamePt) || Missing(c.DescriptionPt)).Select(c => c.CardId).ToHashSet();
                if (enIds.Count == 0 && ptIds.Count == 0) { unchanged += batch.Length; continue; }

                // No write transaction is held while waiting on the remote service.
                await RequireAdminAsync(db, actor, cancellationToken);
                var en = available ? await FetchAsync(api, enIds, false, !full, cancellationToken) : null;
                var pt = available && en is not null ? await FetchAsync(api, ptIds, true, true, cancellationToken) : null;
                available = en is not null && pt is not null;

                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                await RequireAdminAsync(db, actor, cancellationToken);
                var ids = batch.Select(c => c.CardId).ToArray();
                var current = await db.Cards.Where(c => ids.Contains(c.CardId)).ToDictionaryAsync(c => c.CardId, cancellationToken);
                foreach (var id in ids)
                {
                    if (!current.TryGetValue(id, out var card)) { notFound++; continue; }
                    if (Failed(en, enIds, id) || Failed(pt, ptIds, id)) { errors++; continue; }
                    var english = en?.Rows.GetValueOrDefault(id);
                    var portuguese = pt?.Rows.GetValueOrDefault(id);
                    if (english is null && portuguese is null && (enIds.Contains(id) || ptIds.Contains(id)))
                    { notFound++; continue; }

                    var next = full && english is not null ? english.Merge(card, remote: true) : (Card)db.Entry(card).CurrentValues.ToObject();
                    if (!full && english is not null)
                    {
                        if (Missing(next.Name) && english.Name is not null) next.Name = english.Name;
                        if (Missing(next.Description) && english.Description is not null) next.Description = english.Description;
                    }
                    portuguese?.ApplyPortuguese(next, onlyMissing: !full);
                    if (SameCard(card, next)) { unchanged++; continue; }
                    db.Entry(card).CurrentValues.SetValues(next);
                    updated++;
                }
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                db.ChangeTracker.Clear();
            }
            return new(cards.Count, updated, unchanged, notFound, errors);
        }
        finally { RefreshGate.Release(); }
    }

    private static bool Missing(string? text) => string.IsNullOrWhiteSpace(text);

    private static bool Failed(RemoteBatch? response, HashSet<int> requested, int id) =>
        requested.Contains(id) && (response is null || response.Invalid.Contains(id));

    private sealed record RemoteBatch(Dictionary<int, CatalogJson.Row> Rows, HashSet<int> Invalid)
    {
        public static RemoteBatch Empty { get; } = new([], []);
    }

    private static async Task<RemoteBatch?> FetchAsync(HttpClient api, HashSet<int> ids, bool portuguese, bool textsOnly, CancellationToken stop)
    {
        if (ids.Count == 0) return RemoteBatch.Empty;
        // At most ten sequential requests per second, below the documented limit of twenty.
        await Task.Delay(100, stop);
        var url = "https://db.ygoprodeck.com/api/v7/cardinfo.php?id=" + string.Join(',', ids);
        if (portuguese) url += "&language=pt";
        try
        {
            using var response = await api.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stop);
            if (response.StatusCode == HttpStatusCode.NotFound) return RemoteBatch.Empty;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
            deadline.CancelAfter(TimeSpan.FromSeconds(20));
            if (response.StatusCode == HttpStatusCode.BadRequest && response.Content.Headers.ContentLength is null or <= 4096)
            {
                await using var body = await response.Content.ReadAsStreamAsync(deadline.Token);
                var bytes = new byte[4097];
                var length = await body.ReadAtLeastAsync(bytes, bytes.Length, false, deadline.Token);
                if (length == bytes.Length) return null;
                using var error = JsonDocument.Parse(bytes.AsMemory(0, length));
                if (error.RootElement.ValueKind == JsonValueKind.Object &&
                    error.RootElement.TryGetProperty("error", out var message) && message.ValueKind == JsonValueKind.String &&
                    message.GetString()?.Contains("No card matching your query was found", StringComparison.OrdinalIgnoreCase) == true)
                    return RemoteBatch.Empty;
            }
            if (!response.IsSuccessStatusCode) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
            var batch = await CatalogJson.ReadAsync(stream, deadline.Token, portuguese, remote: true, textsOnly: textsOnly);
            if (batch.Invalid > batch.Issues.Count || batch.Issues.Any(issue => !issue.CardId.HasValue)) return null;
            var rows = batch.Cards.Where(row => ids.Contains(row.CardId)).ToDictionary(row => row.CardId);
            return new(rows, batch.Issues.Select(issue => issue.CardId!.Value).Where(id => !rows.ContainsKey(id)).ToHashSet());
        }
        catch (Exception error) when (error is HttpRequestException or IOException or CatalogInputException or JsonException ||
            (error is OperationCanceledException && !stop.IsCancellationRequested))
        {
            return null;
        }
    }
}
