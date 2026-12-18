using BeastieBuddy.Data;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Diagnostics;
using System.Threading.Tasks;

namespace BeastieBuddy.Windows
{
    public class ServerResponseWrapper 
    {
        [JsonProperty("results")] public List<MobData>? Results { get; set; } = new();
        [JsonProperty("message")] public string Message { get; set; } = string.Empty;
        [JsonProperty("is_rare")] public bool IsRare { get; set; }
    }

    public class ServerClient : IDisposable
    {
        public string LastMessage { get; private set; } = string.Empty;
        public bool IsLastMessageRare { get; private set; }

        private readonly HttpClient httpClient;
        private bool useBackupServer = false;
        private readonly CancellationTokenSource shutdown = new();
        private readonly SearchRequestCache<ServerResponseWrapper> searchCache = new(TimeSpan.FromSeconds(30));

        private const string CloudflareUrl = "https://aetherdraw-server.onrender.com"; // Replace with cloudflare if render dies
        private const string RenderUrl = "https://aetherdraw-server.onrender.com";

        public ServerClient()
        {
            httpClient = new HttpClient();
        }

        public async Task<List<MobData>?> SearchAsync(string query, CancellationToken cancellationToken)
        {
            try
            {
                var response = await searchCache.GetAsync(query, () => FetchSearchAsync(query.Trim()), cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (response == null) return null;

                LastMessage = response.Message;
                IsLastMessageRare = response.IsRare;
                // The caller resolves map IDs on these objects, so do not mutate a shared cache entry.
                return response.Results?.Take(25).Select(mob => new MobData
                {
                    Name = mob.Name,
                    Zone = mob.Zone,
                    X = mob.X,
                    Y = mob.Y,
                    MapID = mob.MapID,
                    TerritoryTypeID = mob.TerritoryTypeID
                }).ToList() ?? new List<MobData>();
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }

        private async Task<ServerResponseWrapper?> FetchSearchAsync(string query)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var token = timeout.Token;
            var primaryUrl = useBackupServer ? RenderUrl : CloudflareUrl;
            // Do not retry the same endpoint: currently both configured URLs point to Render.
            var urls = new[] { primaryUrl, RenderUrl }.Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var url in urls)
            {
                try
                {
                    var requestUrl = $"{url}/beastiebuddy/search?query={Uri.EscapeDataString(query)}";
                    Plugin.Log.Info($"Request URL: {requestUrl}");
                    var watch = Stopwatch.StartNew();
                    using var response = await httpClient.GetAsync(requestUrl, token).ConfigureAwait(false);
                    Plugin.Log.Info($"HTTP Status: {(int)response.StatusCode} ({response.StatusCode}), {watch.ElapsedMilliseconds} ms");
                    if (!response.IsSuccessStatusCode)
                        continue;

                    if (response.Headers.TryGetValues("X-Use-Backup", out var values) && values.FirstOrDefault() == "true")
                        useBackupServer = true;
                    if (url == RenderUrl && primaryUrl != RenderUrl)
                        useBackupServer = true;

                    var json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                    return JsonConvert.DeserializeObject<ServerResponseWrapper>(json);
                }
                catch (OperationCanceledException)
                {
                    if (!shutdown.IsCancellationRequested)
                        Plugin.Log.Warning($"[BeastieBuddy] Search timed out after 10 seconds: {query}");
                    return null;
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is JsonException)
                {
                    Plugin.Log.Error(ex, $"Search request failed: {query}");
                }
            }
            return null;
        }
        public async Task<(string json, string etag)?> GetBestiaryAsync(string currentETag, System.Threading.CancellationToken cancellationToken)
        {
            var primaryUrl = useBackupServer ? RenderUrl : CloudflareUrl;
            var request = new HttpRequestMessage(HttpMethod.Get, $"{primaryUrl}/beastiebuddy/bestiary.json");
            if (!string.IsNullOrEmpty(currentETag))
            {
                request.Headers.IfNoneMatch.ParseAdd(currentETag);
            }
            try
            {
                var response = await httpClient.SendAsync(request, cancellationToken);
                if (response.StatusCode == System.Net.HttpStatusCode.NotModified)
                {
                    return null;
                }
                if (response.IsSuccessStatusCode)
                {
                    var json = await response.Content.ReadAsStringAsync(cancellationToken);
                    var etag = response.Headers.ETag?.Tag ?? string.Empty;
                    return (json, etag);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "Failed to fetch bestiary from server.");
            }
            return null;
        }

        public async Task<List<string>?> GetCrucibleRankingsAsync(string payloadJson, System.Threading.CancellationToken cancellationToken)
        {
            const string vercelUrl = "https://beastiebuddy.vercel.app";
            try
            {
                using var content = new StringContent(payloadJson, System.Text.Encoding.UTF8, "application/json");
                var response = await httpClient.PostAsync($"{vercelUrl}/beastiebuddy/crucible/rankings", content, cancellationToken);
               
                if (response.IsSuccessStatusCode)
                {
                    var json = await response.Content.ReadAsStringAsync(cancellationToken);
                    return JsonConvert.DeserializeObject<List<string>>(json);
                }
                else
                {
                    var errBody = await response.Content.ReadAsStringAsync(cancellationToken);
                    Plugin.Log.Error($"[Crucible] HTTP Error {(int)response.StatusCode}: {errBody}");
                }
            }
            catch (TaskCanceledException)
            {
                return null;
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "[Crucible] Server call failed or endpoint not available.");
            }
            return null;
        }

        public void Dispose()
        {
            shutdown.Cancel();
            httpClient.Dispose();
            shutdown.Dispose();
        }
    }
}
