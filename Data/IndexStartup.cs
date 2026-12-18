using System;
using System.Threading;
using System.Threading.Tasks;

namespace BeastieBuddy.Data;

/// <summary>Loads dependent immutable indexes off the framework thread.</summary>
internal sealed class IndexStartup<TMap, TLog> : IDisposable where TMap : class where TLog : class
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly TaskCompletionSource startSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int disposed;
    internal CancellationToken Token { get; }
    internal Task<TMap?> Maps { get; }
    internal Task<TLog?> HuntingLog { get; }

    internal IndexStartup(Func<CancellationToken, TMap> loadMaps,
        Func<TMap, CancellationToken, TLog> loadLog, Action<string, Exception> onError, bool deferStart = false)
    {
        Token = lifetime.Token;
        Maps = Task.Run(async () =>
        {
            // The plugin can hold this gate until its synchronous constructor
            // has finished, avoiding CPU/disk contention while enabling it.
            try { await startSignal.Task.WaitAsync(Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (Token.IsCancellationRequested) { return null; }
            return Load("Map", loadMaps);
        });
        HuntingLog = Task.Run(async () =>
        {
            var maps = await Maps.ConfigureAwait(false);
            if (maps == null || Token.IsCancellationRequested) return null;
            return Load("HuntingLog", token => loadLog(maps, token));
        });

        if (!deferStart) Start();

        T? Load<T>(string name, Func<CancellationToken, T> load) where T : class
        {
            try
            {
                Token.ThrowIfCancellationRequested();
                var result = load(Token);
                Token.ThrowIfCancellationRequested();
                return result;
            }
            catch (OperationCanceledException) when (Token.IsCancellationRequested) { return null; }
            catch (Exception ex)
            {
                if (!Token.IsCancellationRequested) onError(name, ex);
                return null;
            }
        }
    }

    internal void Start() => startSignal.TrySetResult();

    // Consumers on the framework or render thread never block on a task.
    internal static T? Ready<T>(Task<T?> task) where T : class =>
        task.IsCompletedSuccessfully ? task.Result : null;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
