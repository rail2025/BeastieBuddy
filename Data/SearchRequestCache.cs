using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BeastieBuddy.Data;

/// <summary>
/// Shares in-flight requests and briefly caches successful responses. A canceled
/// search waiter does not cancel a request that another waiter may still need.
/// </summary>
internal sealed class SearchRequestCache<T> where T : class
{
    private sealed class Entry
    {
        public readonly TaskCompletionSource<T?> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public DateTimeOffset? CompletedAt;
    }

    private readonly object gate = new();
    private readonly Dictionary<string, Entry> entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan ttl;
    private readonly int maxCachedEntries;
    private readonly Func<DateTimeOffset> now;

    public SearchRequestCache(TimeSpan ttl, int maxCachedEntries = 64, Func<DateTimeOffset>? now = null)
    {
        this.ttl = ttl;
        this.maxCachedEntries = maxCachedEntries;
        this.now = now ?? (() => DateTimeOffset.UtcNow);
    }

    public async Task<T?> GetAsync(string query, Func<Task<T?>> fetch, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        query = query.Trim();
        Entry entry;
        bool start = false;
        lock (gate)
        {
            var cutoff = now() - ttl;
            foreach (var key in entries.Where(p => p.Value.CompletedAt <= cutoff).Select(p => p.Key).ToArray())
                entries.Remove(key);
            if (!entries.TryGetValue(query, out var existing))
            {
                entry = new Entry();
                entries[query] = entry;
                start = true;
            }
            else entry = existing;
        }
        if (start) _ = CompleteAsync(query, entry, fetch);
        return await entry.Completion.Task.WaitAsync(token).ConfigureAwait(false);
    }

    private async Task CompleteAsync(string query, Entry entry, Func<Task<T?>> fetch)
    {
        try
        {
            var result = await fetch().ConfigureAwait(false);
            lock (gate)
            {
                if (result == null)
                    entries.Remove(query);
                else
                {
                    entry.CompletedAt = now();
                    var completed = entries.Where(p => p.Value.CompletedAt.HasValue)
                        .OrderBy(p => p.Value.CompletedAt).ToArray();
                    foreach (var old in completed.Take(Math.Max(0, completed.Length - maxCachedEntries)))
                        entries.Remove(old.Key);
                }
            }
            entry.Completion.TrySetResult(result);
        }
        catch (Exception ex)
        {
            lock (gate) entries.Remove(query);
            entry.Completion.TrySetException(ex);
        }
    }
}
