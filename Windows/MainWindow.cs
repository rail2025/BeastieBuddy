using BeastieBuddy.Data;
using BeastieBuddy.Localization;
using BeastieBuddy.VfxSystem;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using static Dalamud.Interface.Utility.Raii.ImRaii;
using MapLinkPayload = Dalamud.Game.Text.SeStringHandling.Payloads.MapLinkPayload;

namespace BeastieBuddy.Windows
{
    public class MainWindow : Window, IDisposable
    {
        // Beastie Search
        private string searchText = string.Empty;
        private List<MobData> searchResults = new();
        private List<ClusteredMob> clusteredResults = new();
        private bool isSearching = false;
        private bool searchLimited;
        private bool searchFailed;
        private record ClusteredMob(string Name, string Zone, float X, float Y, int Count, MobData OriginalMob, DungeonLocation? Dungeon);
        private CancellationTokenSource? searchCancellationTokenSource;
        private readonly ServerClient serverClient;
        private readonly Task<MapLocationIndex?> mapLocationsTask;
        private MapLocationIndex? MapLocations => IndexStartup<MapLocationIndex, HuntingLogIndex>.Ready(mapLocationsTask);
        private readonly ConcurrentDictionary<(string Zone, uint Territory, uint Map), byte> unresolvedMaps = new();
        private string? mapStatus;
        private volatile bool disposed;

        // A Bestiary teleport must use its own response (never a previous UI search).
        internal async Task<IReadOnlyList<MobData>> SearchAsync(string query)
        {
            var mapLocations = await mapLocationsTask.ConfigureAwait(false);
            if (mapLocations == null || disposed) return Array.Empty<MobData>();
            var results = await serverClient.SearchAsync(query, CancellationToken.None);
            if (results == null || disposed) return Array.Empty<MobData>();
            ResolveMapIds(results, mapLocations);
            return results.Where(mob => !mapLocations.IsDiademLocation(mob.Zone) && MapLocationIndex.HasCoordinates(mob.X, mob.Y) &&
                mapLocations.TryResolve(mob.Zone, mob.TerritoryTypeID, mob.MapID, out _)).ToList();
        }

        // Blue Mage UI
        private readonly BlueMageUI blueMageUI;
        private readonly BestiaryUIV2 bestiaryUIV2;
        private readonly BestiaryCombatLab bestiaryCombatLab;
        private readonly CrucibleManager crucibleManager;
        private readonly BestiaryManager bestiaryManager;
        private readonly Plugin plugin;
        private readonly IGameGui gameGui;
        private readonly ITextureProvider textureProvider;
        private readonly BeaconController beaconController;
        private readonly byte[]? iconBytes;
        private readonly byte[]? appIconBytes;
        private IDalamudTextureWrap? backgroundTexture;
        private IDalamudTextureWrap? appIconTexture;
        private Task<IDalamudTextureWrap>? backgroundTextureTask;
        private Task<IDalamudTextureWrap>? appIconTextureTask;

        private DateTime _nextShakeTime = DateTime.Now.AddSeconds(new Random().Next(30, 60));
        private bool _isShaking = false;
        private DateTime _shakeEndTime;
        private readonly Random _random = new();

        private string? _tabToFocus;

        internal MainWindow(Plugin plugin, IGameGui gameGui, ITextureProvider textureProvider, BeaconController beaconController,
            Task<MapLocationIndex?> mapLocationsTask, Task dataReady, CancellationToken lifetime) : base("BeastieBuddy##MainWindow")
        {
            this.plugin = plugin;
            this.gameGui = gameGui;
            this.textureProvider = textureProvider;
            this.serverClient = new ServerClient();
            this.beaconController = beaconController;

            this.mapLocationsTask = mapLocationsTask;
            this.blueMageUI = new BlueMageUI(this.SwitchToSearchTab,
                (zone, x, y) => OpenLocation(new MobData { Name = zone, Zone = zone, X = x, Y = y }, false),
                Plugin.DataManager, dataReady, lifetime);
            this.bestiaryManager = new BestiaryManager(this.serverClient);
            // Do not synchronously read/deserialize the cached journal during construction.
            _ = this.bestiaryManager.InitializeAsync(blueMageUI.Initialization, lifetime);
            this.bestiaryUIV2 = new BestiaryUIV2(this.SwitchToSearchTab, this.bestiaryManager, plugin.Configuration, this.textureProvider);
            this.crucibleManager = new CrucibleManager(this.serverClient);
            this.bestiaryCombatLab = new BestiaryCombatLab(this.crucibleManager, this.bestiaryManager, plugin.Configuration, this.textureProvider);

            var assembly = Assembly.GetExecutingAssembly();
            var resourceName = "BeastieBuddy.icon.png";
            try
            {
                using var stream = assembly.GetManifestResourceStream(resourceName);
                if (stream != null)
                {
                    using var memoryStream = new MemoryStream();
                    stream.CopyTo(memoryStream);
                    this.iconBytes = memoryStream.ToArray();
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "Failed to load background image resource.");
            }
            try
            {
                using var stream = assembly.GetManifestResourceStream("BeastieBuddy.bbapp.webp");
                if (stream != null)
                {
                    using var memoryStream = new MemoryStream();
                    stream.CopyTo(memoryStream);
                    this.appIconBytes = memoryStream.ToArray();
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "Failed to load app icon image resource.");
            }

            var globalScale = ImGui.GetIO().FontGlobalScale;
            Size = new Vector2(375, 330) * globalScale;
            SizeCondition = ImGuiCond.FirstUseEver;

            SizeConstraints = new WindowSizeConstraints
            {
                MinimumSize = new Vector2(375, 330) * globalScale,
                MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
            };
        }

        private void ReportDungeon(string monster, string dungeon)
        {
            mapStatus = Loc.F("{0} is in the dungeon {1}. Enter via the Duty Finder.", monster, dungeon);
            Plugin.ChatGui.Print($"[BeastieBuddy] {mapStatus}");
        }

        private static string DungeonName(DungeonLocation dungeon) => Loc.Language == Dalamud.Game.ClientLanguage.German
            ? dungeon.GermanName : dungeon.EnglishName;

        private void OpenMonsterSearchLocation(ClusteredMob mob)
        {
            // A known dungeon is informative even without coordinates. Do
            // not place a flag, spawn a VFX marker or invoke auto-teleport.
            if (mob.Dungeon is { } dungeon)
            {
                ReportDungeon(Plugin.GameNames.Mob(mob.Name), DungeonName(dungeon));
                Plugin.Log.Info($"[Map] DungeonMessage: '{mob.Name}' in '{dungeon.EnglishName}'.");
                return;
            }
            OpenLocation(mob.OriginalMob, true);
        }

        private bool OpenLocation(MobData mob, bool autoTeleport)
        {
            mapStatus = null;
            Plugin.Log.Info($"[Map] Selected '{mob.Name}' in '{mob.Zone}' ({mob.X:F1}, {mob.Y:F1}), incoming IDs: territory={mob.TerritoryTypeID}, map={mob.MapID}.");
            var mapLocations = MapLocations;
            MapTarget? diademTarget = null;
            if (mapLocations?.IsDiademLocation(mob.Zone) == true)
            {
                var currentTerritory = Plugin.ClientState.TerritoryType;
                if (!mapLocations.TryResolveDiadem(currentTerritory, out var target))
                {
                    mapStatus = Loc.F("{0} is in the Diadem. Speak with Aurvael in the Firmament (X: 10.8, Y: 14.0). Gatherer level 10 required.",
                        Plugin.GameNames.Mob(mob.Name));
                    Plugin.ChatGui.Print($"[BeastieBuddy] {mapStatus}");
                    Plugin.Log.Info($"[Map] Diadem entrance message: '{mob.Name}', current territory={currentTerritory}.");
                    return false;
                }
                diademTarget = target;
                autoTeleport = false;
            }
            if (!MapLocationIndex.HasCoordinates(mob.X, mob.Y))
            {
                mapStatus = Loc.T("This result has no map coordinates.");
                Plugin.Log.Warning("[Map] The result contains no valid coordinates.");
                Plugin.ChatGui.Print($"[BeastieBuddy] {mapStatus}");
                return false;
            }
            if (mapLocations == null)
            {
                mapStatus = Loc.T(mapLocationsTask.IsCompleted
                    ? "Map data is unavailable." : "Map data is still loading. Please try again in a moment.");
                Plugin.ChatGui.Print($"[BeastieBuddy] {mapStatus}");
                return false;
            }
            MapTarget ids;
            if (diademTarget is { } currentDiadem)
                ids = currentDiadem;
            else if (!mapLocations.TryResolve(mob.Zone, mob.TerritoryTypeID, mob.MapID, out ids))
            {
                mapStatus = Loc.F("Could not resolve a map for {0}.", Plugin.GameNames.Location(mob.Zone));
                LogUnresolvedMap(mob, mapLocations);
                Plugin.ChatGui.Print($"[BeastieBuddy] {mapStatus}");
                return false;
            }

            try
            {
                // MapLinkPayload accepts the human-readable map coordinates.
                // Dalamud opens the map AND sets the flag using its supported API.
                var mapLink = new MapLinkPayload(ids.TerritoryId, ids.MapId, mob.X, mob.Y);
                var opened = gameGui.OpenMapWithMapLink(mapLink);
                Plugin.Log.Info($"[Map] OpenMapWithMapLink: territory={ids.TerritoryId}, map={ids.MapId}, result={opened}.");
                if (!opened)
                {
                    mapStatus = Loc.T("The map could not be opened.");
                    Plugin.ChatGui.Print($"[BeastieBuddy] {mapStatus}");
                    return false;
                }
                try { beaconController.Spawn(mapLink); }
                catch (Exception ex) { Plugin.Log.Error(ex, "[Map] The map was opened, but the optional VFX beacon failed."); }
                if (autoTeleport && plugin.Configuration.AutoTeleport)
                    plugin.TeleportToMob(ids.TerritoryId, ids.MapId, mob.X, mob.Y);
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "[Map] Failed to open the map or place the flag.");
                mapStatus = Loc.T("The map could not be opened.");
                Plugin.ChatGui.Print($"[BeastieBuddy] {mapStatus}");
                return false;
            }
        }

        public void Dispose()
        {
            disposed = true;
            searchCancellationTokenSource?.Cancel();
            searchCancellationTokenSource?.Dispose();
            serverClient.Dispose();
            ReleaseTextures();
            bestiaryUIV2.Dispose();
            bestiaryCombatLab.Dispose();
        }

        public override void OnOpen()
        {
            if (backgroundTexture == null && backgroundTextureTask == null && iconBytes != null)
                backgroundTextureTask = textureProvider.CreateFromImageAsync(iconBytes);
            if (appIconTexture == null && appIconTextureTask == null && appIconBytes != null)
                appIconTextureTask = textureProvider.CreateFromImageAsync(appIconBytes);
        }

        public override void OnClose() => ReleaseTextures();

        private static void PollTexture(ref Task<IDalamudTextureWrap>? task, ref IDalamudTextureWrap? texture)
        {
            if (task == null || !task.IsCompleted) return;
            if (task.IsCompletedSuccessfully)
                texture = task.Result; // already complete; never waits on the render thread
            else if (task.IsFaulted)
                Plugin.Log.Error(task.Exception!, "Failed to create a BeastieBuddy window texture.");
            task = null;
        }

        private void ReleaseTextures()
        {
            backgroundTexture?.Dispose();
            backgroundTexture = null;
            appIconTexture?.Dispose();
            appIconTexture = null;
            if (backgroundTextureTask != null) _ = ReleasePendingTextureAsync(backgroundTextureTask);
            if (appIconTextureTask != null) _ = ReleasePendingTextureAsync(appIconTextureTask);
            backgroundTextureTask = null;
            appIconTextureTask = null;
        }

        private static async Task ReleasePendingTextureAsync(Task<IDalamudTextureWrap> task)
        {
            try { (await task.ConfigureAwait(false)).Dispose(); }
            catch (Exception ex) { Plugin.Log.Debug($"Window texture was not available at close: {ex.Message}"); }
        }

        private string GetFooterMessage()
        {
            if (isSearching) return Loc.T("Searching...");
            if (mapStatus != null) return mapStatus;
            if (searchFailed) return searchResults.Count > 0
                ? Loc.T("Some search requests failed. Results may be incomplete.")
                : Loc.T("The search request failed. Please try again.");
            if (searchLimited) return Loc.T("Too many localized names match. Enter a more specific monster name.");
            if (string.IsNullOrEmpty(serverClient.LastMessage)) return Loc.T("Search for a beastie to get tips!");

            return serverClient.LastMessage;
        }
        public override void Draw()
        {
            PollTexture(ref backgroundTextureTask, ref backgroundTexture);
            PollTexture(ref appIconTextureTask, ref appIconTexture);
            var startCursorPos = ImGui.GetCursorPos();
            if (ImGui.BeginTabBar("##MainTabs"))
            {
                ImGuiTabItemFlags beastieFlags = ImGuiTabItemFlags.None;
                if (_tabToFocus == "Beastie Search")
                {
                    beastieFlags = ImGuiTabItemFlags.SetSelected;
                    _tabToFocus = null; // Clear the focus request after one frame
                }
                if (ImGui.BeginTabItem(Loc.Label("Beastie Search"), beastieFlags))
                {
                    DrawSearchTab();
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem(Loc.Label("Blue Mage Spellbook")))
                {
                    blueMageUI.Draw();
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem(Loc.Label("Bestiary")))
                {
                    bestiaryUIV2.Draw();
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem(Loc.Label("Combat Lab")))
                {
                    bestiaryCombatLab.Draw();
                    ImGui.EndTabItem();
                }
                ImGui.EndTabBar();
            }
            if (appIconTexture != null)
            {
                var prevCursor = ImGui.GetCursorPos();
                var buttonSize = new Vector2(24, 24) * ImGui.GetIO().FontGlobalScale;
                var windowWidth = ImGui.GetWindowWidth();

                ImGui.SetCursorPos(new Vector2(windowWidth - buttonSize.X - (ImGui.GetStyle().WindowPadding.X * 2.0f), startCursorPos.Y));

                var imageCursor = ImGui.GetCursorPos();
                if (!plugin.Configuration.HasClickedAppIcon && !_isShaking && DateTime.Now > _nextShakeTime)
                {
                    _isShaking = true;
                    _shakeEndTime = DateTime.Now.AddSeconds(0.4);
                    _nextShakeTime = DateTime.Now.AddSeconds(_random.Next(2, 5));
                }
                else if (_isShaking && DateTime.Now > _shakeEndTime)
                {
                    _isShaking = false;
                }

                var renderPos = imageCursor;
                if (!plugin.Configuration.HasClickedAppIcon && _isShaking)
                {
                    renderPos.X += (float)(_random.NextDouble() * 4 - 2);
                    renderPos.Y += (float)(_random.NextDouble() * 4 - 2);
                }

                ImGui.SetCursorPos(renderPos);
                float alpha = plugin.Configuration.HasClickedAppIcon ? 1.0f : 0.75f + 0.25f * (float)Math.Sin(ImGui.GetTime() * 3.0);
                ImGui.Image(appIconTexture.Handle, buttonSize, Vector2.Zero, Vector2.One, new Vector4(1.0f, 1.0f, 1.0f, alpha));
                ImGui.SetCursorPos(imageCursor);

                if (ImGui.InvisibleButton("##StandaloneAppBtn", buttonSize))
                {
                    plugin.Configuration.HasClickedAppIcon = true;
                    plugin.Configuration.Save();
                    Dalamud.Utility.Util.OpenLink("https://github.com/rail2025/BeastieBuddy-App/");
                }
                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip(Loc.T("Try the standalone, ToS-abiding, never-breaking-on-patch-days, overlay app instead!"));
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                }

                ImGui.SetCursorPos(prevCursor);
            }
        }

        public void SwitchToSearchTab(string mobName)
        {
            _tabToFocus = "Beastie Search";
            searchText = mobName;
            isSearching = true;
            DebouncedSearch();
        }

        internal void SelectHuntingLogMonster(HuntingLogTarget target)
        {
            if (disposed || !plugin.Configuration.EnableNativeHuntingLog) return;
            // Use one search for the map destination and the optional list.
            // Dungeon-only targets remain chat-only and do not switch tabs.
            if (!HuntingLogNavigation.IsDungeonOnly(target))
                _tabToFocus = "Beastie Search";
            searchText = target.DisplayName;
            isSearching = true;
            DebouncedSearch(target);
        }

        private bool MatchesHuntingLogArea(string expected, string actual) =>
            HuntingLogIndex.SameName(expected, actual) ||
            (MapLocations is { } mapLocations && mapLocations.TryResolve(expected, 0, 0, out var a) &&
             mapLocations.TryResolve(actual, 0, 0, out var b) && a == b);

        private void CompleteHuntingLogSelection(HuntingLogTarget target, bool incomplete)
        {
            var territory = Plugin.ClientState.TerritoryType;
            float? x = null, y = null;
            var player = Plugin.ObjectTable.LocalPlayer;
            var currentArea = target.Areas.FirstOrDefault(a => a.Map.TerritoryId == territory);
            if (player != null && currentArea != null &&
                Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>().GetRowOrDefault(currentArea.Map.MapId) is { } map)
            {
                var coords = Dalamud.Utility.MapUtil.WorldToMap(new Vector2(player.Position.X, player.Position.Z), map);
                if (float.IsFinite(coords.X) && float.IsFinite(coords.Y)) { x = coords.X; y = coords.Y; }
            }

            var destination = HuntingLogNavigation.Choose(target, searchResults, territory, x, y);
            if (destination == null)
            {
                // Older sheet layouts or unresolved name collisions still offer
                // the existing search list instead of teleporting to a guess.
                var selected = incomplete ? null : target.ChooseLocation(clusteredResults.Select(c => c.OriginalMob).ToList(),
                    MatchesHuntingLogArea);
                if (selected != null)
                    OpenLocation(selected, true);
                else
                    mapStatus = Loc.T("Select the correct hunting log location from the results.");
                MaybeOpenHuntingLogSearch(null, selected != null);
                return;
            }

            var area = destination.Area;
            var german = Loc.Language == Dalamud.Game.ClientLanguage.German;
            var monster = german ? Plugin.GameNames.Mob(target.EnglishNames[0]) : target.EnglishNames[0];
            if (german && string.Equals(monster, target.EnglishNames[0], StringComparison.OrdinalIgnoreCase))
                monster = target.DisplayName;
            var zone = german && !string.IsNullOrWhiteSpace(area.GermanZone) ? area.GermanZone : area.Zone;
            var location = german && !string.IsNullOrWhiteSpace(area.GermanLocation) ? area.GermanLocation : area.Location;
            // Dungeon log targets are informational, even if the game has
            // an entrance marker. Never invoke map, VFX or teleport actions.
            if (area.IsDungeon || destination.Kind == HuntingLogDestinationKind.DungeonMessage)
            {
                ReportDungeon(monster, location);
                Plugin.Log.Info($"[HuntingLog] DungeonMessage: '{target.DisplayName}' in '{area.Location}'.");
                return;
            }

            bool marked = destination.Mob != null && OpenLocation(destination.Mob,
                destination.Kind != HuntingLogDestinationKind.ApproximateArea);

            MaybeOpenHuntingLogSearch(destination.Kind);
            if (destination.Kind == HuntingLogDestinationKind.ExactSpawn && marked) return;
            mapStatus = marked
                ? Loc.F("{0}: exact spawn unavailable. Hunting log area {1} in {2} marked (approximate).", monster, location, zone)
                : Loc.F("{0}: the hunting log lists {1} in {2}. No reliable map flag is available.", monster, location, zone);

            Plugin.ChatGui.Print($"[BeastieBuddy] {mapStatus}");
            Plugin.Log.Info($"[HuntingLog] {destination.Kind}: '{target.DisplayName}' in '{area.Zone}: {area.Location}', marked={marked}.");
        }

        private void MaybeOpenHuntingLogSearch(HuntingLogDestinationKind? destinationKind, bool resolvedFallback = false)
        {
            var enabled = plugin.Configuration.OpenSearchOnHuntingLogClick;
            if (!HuntingLogNavigation.ShouldOpenSearch(enabled, destinationKind, resolvedFallback)) return;

            _tabToFocus = "Beastie Search";
            IsOpen = true;
            if (enabled) BringToFront();
        }

        private void DrawSearchTab()
        {
            // Leave room for both translated buttons.
            var style = ImGui.GetStyle();
            var buttonsWidth = ImGui.CalcTextSize(Loc.T("Settings")).X + ImGui.CalcTextSize(Loc.T("About")).X
                + 4 * style.FramePadding.X + 2 * style.ItemSpacing.X;
            ImGui.SetNextItemWidth(Math.Max(80, ImGui.GetContentRegionAvail().X - buttonsWidth));
            if (ImGui.InputTextWithHint("##searchBar", Loc.T("Search for a monster..."), ref searchText, 256))
            {
                isSearching = true;
                DebouncedSearch();
            }

            ImGui.SameLine();
            if (ImGui.Button(Loc.Label("Settings")))
            {
                plugin.ToggleConfigUI();
            }

            ImGui.SameLine();
            if (ImGui.Button(Loc.Label("About")))
            {
                plugin.ToggleAboutUI();
            }

            if (ImGui.Button(Loc.Label("Remove VFX marker")))
                beaconController.Clear();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Loc.T("Removes the current VFX marker without disabling VFX markers."));

            if (backgroundTexture != null)
            {
                var globalScale = ImGui.GetIO().FontGlobalScale;
                var imageSize = new Vector2(250, 250) * globalScale;

                var contentStartPos = ImGui.GetCursorScreenPos();
                var contentSize = ImGui.GetContentRegionAvail();

                var imagePos = contentStartPos + (contentSize - imageSize) * 0.5f;

                ImGui.GetWindowDrawList().AddImage(backgroundTexture.Handle, imagePos, imagePos + imageSize, Vector2.Zero, Vector2.One, 0x80FFFFFF);
            }

            ImGui.Separator();

            var footerHeight = ImGui.GetTextLineHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y + 10;

            if (ImGui.BeginChild("##scrolling_region", new Vector2(0, -footerHeight)))
            {
                if (isSearching)
                {
                    ImGui.Text(Loc.T("Searching..."));
                }
                else if (!string.IsNullOrWhiteSpace(searchText))
                {
                    if (!searchResults.Any())
                    {
                        if (mapStatus != null) ImGui.TextWrapped(mapStatus);
                        else ImGui.Text(Loc.T(searchFailed ? "The search request failed. Please try again." : "No monsters found."));
                    }
                    else
                    {
                        DrawMonsterResults();

                    }
                }
            }
            ImGui.EndChild();
            ImGui.Separator();
            var footerText = GetFooterMessage();
            var wrapPosX = ImGui.GetWindowContentRegionMax().X;
            var words = footerText.Split(' ');
            var rareColor = new Vector4(1.0f, 0.84f, 0.0f, 1.0f);
            var kofiColor = new Vector4(0.5f, 1.0f, 0.5f, 1.0f);

            ImGui.SetCursorPosX(ImGui.GetStyle().WindowPadding.X);

            for (int i = 0; i < words.Length; i++)
            {
                string word = words[i];
                float wordWidth = ImGui.CalcTextSize(word).X;

                if (i > 0)
                {
                    ImGui.SameLine();
                    if (ImGui.GetCursorPosX() + wordWidth >= wrapPosX)
                    {
                        ImGui.NewLine();
                    }
                }

                if (word.Contains("[Ko-fi]"))
                {
                    ImGui.TextColored(kofiColor, word);
                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                        if (ImGui.IsItemClicked())
                            Dalamud.Utility.Util.OpenLink("https://ko-fi.com/rail2025");
                    }
                }
                else
                {
                    if (serverClient.IsLastMessageRare)
                        ImGui.TextColored(rareColor, word);
                    else
                        ImGui.TextDisabled(word);
                }
            }
        }
        private void DrawMonsterResults()
        {
            if (!ImGui.BeginTable("##monsterResults", 2, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.RowBg))
                return;
            try
            {
                ImGui.TableSetupColumn("##monster", ImGuiTableColumnFlags.WidthStretch, 0.45f);
                ImGui.TableSetupColumn("##coordinates", ImGuiTableColumnFlags.WidthStretch, 0.55f);
                foreach (var mob in clusteredResults)
                {
                    ImGui.TableNextRow();
                    ImGui.TableSetColumnIndex(0);
                    var name = Plugin.GameNames.Mob(mob.Name);
                    var zone = mob.Dungeon is { } dungeon ? DungeonName(dungeon) : Plugin.GameNames.Location(mob.Zone);
                    var location = mob.Dungeon != null || !MapLocationIndex.HasCoordinates(mob.X, mob.Y)
                        ? zone
                        : (mob.Count > 1 ? Loc.F("{0} (~{1:F1}, {2:F1}) [{3} locations]", zone, mob.X, mob.Y, mob.Count)
                            : $"{zone} ({mob.X:F1}, {mob.Y:F1})");
                    var label = $"{name}###{mob.Name}_{mob.Zone}_{mob.OriginalMob.TerritoryTypeID}_{mob.OriginalMob.MapID}_{mob.X}_{mob.Y}";
                    if (ImGui.Selectable(label, false, ImGuiSelectableFlags.SpanAllColumns))
                        OpenMonsterSearchLocation(mob);
                    if (ImGui.IsItemHovered())
                    {
                        var mapLocations = MapLocations;
                        bool outsideDiadem = mapLocations?.IsDiademLocation(mob.Zone) == true &&
                            !mapLocations.TryResolveDiadem(Plugin.ClientState.TerritoryType, out _);
                        string hint = mob.Dungeon != null ? Loc.T("Click to show the dungeon in chat.")
                            : outsideDiadem ? Loc.T("Click to show the Diadem entrance in chat.")
                            : MapLocationIndex.HasCoordinates(mob.X, mob.Y) ? Loc.T("Click to open the map and set a flag.")
                            : Loc.T("This result has no map coordinates.");
                        ImGui.SetTooltip($"{name} ({mob.Name})\n{location}\n{hint}");
                    }
                    ImGui.TableSetColumnIndex(1);
                    ImGui.TextColored(new Vector4(0.7f, 0.7f, 0.7f, 1.0f), location);
                }
            }
            finally
            {
                ImGui.EndTable();
            }
        }

        private void ResolveMapIds(List<MobData> results, MapLocationIndex mapLocations)
        {
            // Resolve the original source name against bilingual game data, not UI labels.
            foreach (var mob in results)
            {
                // Diadem map navigation requires the current instance at
                // click time. Do not cache a guessed territory or log it as an error.
                if (mapLocations.IsDiademLocation(mob.Zone)) continue;
                if (mapLocations.TryResolve(mob.Zone, mob.TerritoryTypeID, mob.MapID, out var ids))
                {
                    mob.MapID = ids.MapId;
                    mob.TerritoryTypeID = ids.TerritoryId;
                }
                else if (MapLocationIndex.HasCoordinates(mob.X, mob.Y))
                    LogUnresolvedMap(mob, mapLocations);
            }
        }

        private void LogUnresolvedMap(MobData mob, MapLocationIndex mapLocations)
        {
            if (!unresolvedMaps.TryAdd((mob.Zone, mob.TerritoryTypeID, mob.MapID), 0)) return;
            var candidates = mapLocations.GetCandidates(mob.Zone, mob.TerritoryTypeID, mob.MapID);
            var details = candidates.Count == 0 ? "none" : string.Join(", ",
                candidates.Select(id => $"(territory={id.TerritoryId}, map={id.MapId})"));
            Plugin.Log.Warning($"[Map] Unresolved zone '{mob.Zone}' (incoming territory={mob.TerritoryTypeID}, map={mob.MapID}); candidates: {details}. A verified alias can be added to map-aliases.json.");
        }

        private void SetResults(List<MobData> results)
        {
            if (MapLocations is { } mapLocations) ResolveMapIds(results, mapLocations);
            searchResults = results;
            ClusterResults(results);
        }

        private void ClusterResults(List<MobData> results)
        {
            var clustered = new List<ClusteredMob>();
            var threshold = plugin.Configuration.ClusterDistanceThreshold;

            foreach (var group in results.GroupBy(m => new { m.Name, m.Zone, m.MapID, m.TerritoryTypeID }))
            {
                var clusters = new List<ClusteredMob>();
                foreach (var mob in group)
                {
                    var existing = clusters.FirstOrDefault(c =>
                        Math.Abs(c.X - mob.X) <= threshold && Math.Abs(c.Y - mob.Y) <= threshold);

                    if (existing != null)
                    {
                        clusters[clusters.IndexOf(existing)] = existing with { Count = existing.Count + 1 };
                    }
                    else
                    {
                        var dungeon = MapLocations?.FindDungeon(mob.Zone, mob.TerritoryTypeID, mob.MapID);
                        clusters.Add(new ClusteredMob(mob.Name, mob.Zone, mob.X, mob.Y, 1, mob, dungeon));
                    }
                }
                clustered.AddRange(clusters);
            }
            clusteredResults = clustered;
        }

        private void DebouncedSearch(HuntingLogTarget? huntingLogTarget = null)
        {
            mapStatus = null;
            searchCancellationTokenSource?.Cancel();
            searchCancellationTokenSource?.Dispose();
            searchCancellationTokenSource = new CancellationTokenSource();

            var token = searchCancellationTokenSource.Token;

            _ = RunDebouncedSearchAsync(searchText, token, huntingLogTarget);
        }

        private async Task RunDebouncedSearchAsync(string currentSearchText, CancellationToken token,
            HuntingLogTarget? huntingLogTarget)
        {
            var results = new List<MobData>();
            var failed = false;
            var limited = false;
            var nativeResultLimit = false;
            try
            {
                if (huntingLogTarget == null) await Task.Delay(650, token).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(currentSearchText) &&
                    (huntingLogTarget == null || !HuntingLogNavigation.IsDungeonOnly(huntingLogTarget)))
                {
                    string[] queries;
                    string? fallback;
                    if (huntingLogTarget != null)
                    {
                        // This click comes from an exact, localized BNpcName row.
                        // Never send partial or unrelated native UI text to the API.
                        queries = huntingLogTarget.EnglishNames.Take(4).ToArray();
                        limited = huntingLogTarget.EnglishNames.Length > queries.Length;
                        fallback = null;
                    }
                    else
                    {
                        (queries, fallback, limited) = await Plugin.GameNames.SearchQueriesAsync(currentSearchText, token)
                            .ConfigureAwait(false);
                    }

                    foreach (var query in queries)
                    {
                        token.ThrowIfCancellationRequested();
                        var found = await serverClient.SearchAsync(query, token).ConfigureAwait(false);
                        token.ThrowIfCancellationRequested();
                        if (found == null)
                        {
                            failed = true;
                            break;
                        }
                        if (huntingLogTarget != null && found.Count >= 25) nativeResultLimit = true;
                        results.AddRange(huntingLogTarget == null ? found : found.Where(huntingLogTarget.Matches));
                    }
                    if (!failed && results.Count == 0 && fallback != null)
                    {
                        token.ThrowIfCancellationRequested();
                        var found = await serverClient.SearchAsync(fallback, token).ConfigureAwait(false);
                        token.ThrowIfCancellationRequested();
                        if (found == null) failed = true;
                        else results.AddRange(found);
                    }
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                failed = true;
                Plugin.Log.Error(ex, "[BeastieBuddy] Search failed");
            }

            // Join the data-only initialization asynchronously before
            // publishing results, so an early search never guesses map IDs.
            try { await mapLocationsTask.WaitAsync(token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }

            // Map UI, VFX and teleport IPC must run on the game/framework thread.
            // Revalidate the request there so a stale search never sets a flag.
            if (token.IsCancellationRequested || disposed) return;
            try
            {
                await Plugin.Framework.RunOnTick(() =>
                {
                    if (token.IsCancellationRequested || disposed) return;
                    searchLimited = limited;
                    searchFailed = failed;
                    SetResults(results.DistinctBy(m => (m.Name, m.Zone, m.X, m.Y, m.MapID, m.TerritoryTypeID)).Take(25).ToList());
                    isSearching = false;

                    if (huntingLogTarget != null && plugin.Configuration.EnableNativeHuntingLog)
                        CompleteHuntingLogSelection(huntingLogTarget, failed || limited || nativeResultLimit);
                }, delayTicks: 1, cancellationToken: token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (!disposed && !token.IsCancellationRequested)
                    Plugin.Log.Error(ex, "[BeastieBuddy] Could not apply search results.");
            }
        }
    }
}
