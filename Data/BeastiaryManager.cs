using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BeastieBuddy.Windows;

namespace BeastieBuddy.Data
{
    public class BestiaryManager
    {
        private readonly ServerClient serverClient;
        private readonly string cachePath;
        private readonly string etagPath;

        private BestiaryResponse data = new();
        private int isLoaded;
        public BestiaryResponse Data => Volatile.Read(ref data);
        public bool IsLoaded => Volatile.Read(ref isLoaded) != 0;

        public BestiaryManager(ServerClient serverClient)
        {
            this.serverClient = serverClient;
            var configDir = Plugin.PluginInterface.GetPluginConfigDirectory();
            cachePath = Path.Combine(configDir, "bestiary_cache.json");
            etagPath = Path.Combine(configDir, "bestiary_etag.txt");
        }

        public Task InitializeAsync(Task prerequisite, CancellationToken token) => Task.Run(async () =>
        {
            try
            {
                await prerequisite.WaitAsync(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var timer = Stopwatch.StartNew();
                await LoadCacheAsync(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                Plugin.Log.Info($"[Startup] Beastmaster journal cache loaded in {timer.ElapsedMilliseconds} ms (background).");
                await RefreshFromServer(token).ConfigureAwait(false);
                if (!token.IsCancellationRequested) Volatile.Write(ref isLoaded, 1);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                {
                    Plugin.Log.Error(ex, "Failed to initialize Beastmaster journal.");
                    Volatile.Write(ref isLoaded, 1);
                }
            }
        });

        private async Task LoadCacheAsync(CancellationToken token)
        {
            if (File.Exists(cachePath))
            {
                try
                {
                    var json = await File.ReadAllTextAsync(cachePath, token).ConfigureAwait(false);
                    var parsed = JsonConvert.DeserializeObject<BestiaryResponse>(json);
                    token.ThrowIfCancellationRequested();
                    if (parsed != null) Volatile.Write(ref data, parsed);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    if (!token.IsCancellationRequested) Plugin.Log.Error(ex, "Failed to load bestiary cache.");
                }
            }
        }

        private async Task RefreshFromServer(CancellationToken token)
        {
            string currentETag = File.Exists(etagPath) ? await File.ReadAllTextAsync(etagPath, token).ConfigureAwait(false) : string.Empty;

            token.ThrowIfCancellationRequested();
            var result = await serverClient.GetBestiaryAsync(currentETag, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (result.HasValue)
            {
                try
                {
                    var parsed = JsonConvert.DeserializeObject<BestiaryResponse>(result.Value.json);
                    if (parsed != null)
                    {
                        token.ThrowIfCancellationRequested();
                        Volatile.Write(ref data, parsed);
                        await File.WriteAllTextAsync(cachePath, result.Value.json, token).ConfigureAwait(false);
                        if (!string.IsNullOrEmpty(result.Value.etag))
                        {
                            await File.WriteAllTextAsync(etagPath, result.Value.etag, token).ConfigureAwait(false);
                        }
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    if (!token.IsCancellationRequested) Plugin.Log.Error(ex, "Failed to parse or save new bestiary data.");
                }
            }
        }
    }
}
