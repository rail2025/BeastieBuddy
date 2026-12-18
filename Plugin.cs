using BeastieBuddy.Data;
using BeastieBuddy.Localization;
using BeastieBuddy.VfxSystem;
using BeastieBuddy.Windows;
using Dalamud.Game.ClientState;
using Dalamud.Game.Command;
using Dalamud.Game.Gui;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Dalamud.Plugin.Ipc;
using Lumina.Excel.Sheets;

namespace BeastieBuddy
{
    public sealed class Plugin : IDalamudPlugin
    {
        public static Plugin Instance { get; private set; } = null!;
        public string Name => "BeastieBuddy";
        private const string CommandName = "/bbuddy";
        private const string ConfigCommandName = "/bbuddycfg";
        private const string ClearCommandName = "/bbuddyclear";

        [PluginService] public static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
        [PluginService] public static ICommandManager CommandManager { get; private set; } = null!;
        [PluginService] public static IGameGui GameGui { get; private set; } = null!;
        [PluginService] public static ITextureProvider TextureProvider { get; private set; } = null!;
        [PluginService] public static IPluginLog Log { get; private set; } = null!;
        [PluginService] public static IChatGui ChatGui { get; private set; } = null!;
        [PluginService] public static IDataManager DataManager { get; private set; } = null!;
        [PluginService] public static ISeStringEvaluator SeStringEvaluator { get; private set; } = null!;
        [PluginService] public static IClientState ClientState { get; private set; } = null!;
        [PluginService] public static IGameInteropProvider GameInteropProvider { get; private set; } = null!;
        [PluginService] public static IFramework Framework { get; private set; } = null!;
        [PluginService] public static IObjectTable ObjectTable { get; private set; } = null!;
        [PluginService] public static INotificationManager NotificationManager { get; private set; } = null!;

        public Configuration Configuration { get; init; }
        internal static GameDataLocalization GameNames { get; private set; } = null!;
        private CommandInfo commandInfo = null!;
        private CommandInfo configCommandInfo = null!;
        private CommandInfo clearCommandInfo = null!;
        private bool commandRegistered;
        private bool configCommandRegistered;
        private bool clearCommandRegistered;
        public WindowSystem WindowSystem = new("BeastieBuddy");

        public string AvfxFilePath { get; private set; }
        internal VfxSystem.VfxReplacer VfxReplacer { get; private set; }

        public BeaconController BeaconController { get; init; }

        private ICallGateSubscriber<uint, byte, bool>? _teleport;

        private ConfigWindow ConfigWindow { get; init; }
        internal MainWindow MainWindow { get; init; }
        private AboutWindow AboutWindow { get; init; }
        private NativeHuntingLog? nativeHuntingLog;
        private readonly IndexStartup<MapLocationIndex, HuntingLogIndex> startup;

        public Plugin()
        {
            var startupTimer = Stopwatch.StartNew();
            var phases = new List<string>();
            long previousPhase = 0;
            void RecordPhase(string name)
            {
                var elapsed = startupTimer.ElapsedMilliseconds;
                phases.Add($"{name}={elapsed - previousPhase} ms");
                previousPhase = elapsed;
            }
            Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
            Configuration.Initialize(PluginInterface);
            Instance = this;
            Loc.Initialize(Configuration, DataManager.Language);
            // Capture the scoped services and config path before starting any
            // worker. The data-only indexes are built sequentially in the
            // background; no UI or native pointers are accessed there.
            var data = DataManager;
            var evaluator = SeStringEvaluator;
            var log = Log;
            var configDirectory = PluginInterface.GetPluginConfigDirectory();
            RecordPhase("configuration");
            startup = new IndexStartup<MapLocationIndex, HuntingLogIndex>(
                token =>
                {
                    var timer = Stopwatch.StartNew();
                    var maps = GameMapLocations.Build(data, configDirectory, token);
                    var unique = maps.UniqueNameCount;
                    var ambiguous = maps.AmbiguousNameCount;
                    token.ThrowIfCancellationRequested();
                    log.Info($"[Map] Loaded {maps.ValidTargetCount} territory/map pairs, {unique} unambiguous English/German aliases and {ambiguous} ambiguous aliases in {timer.ElapsedMilliseconds} ms (background).");
                    return maps;
                },
                (maps, token) =>
                {
                    var timer = Stopwatch.StartNew();
                    var index = GameHuntingLog.Build(data, evaluator, maps, token);
                    token.ThrowIfCancellationRequested();
                    log.Info($"[HuntingLog] Loaded {index.Count} hunting-log names in {timer.ElapsedMilliseconds} ms (background).");
                    return index;
                },
                (name, ex) => log.Error(ex, $"[{name}] Could not initialize data."), deferStart: true);
            try
            {
                GameNames = new GameDataLocalization(data, evaluator, startup.HuntingLog, startup.Token);
                RecordPhase("data scheduling");
                AvfxFilePath = CopyAvfxFiles();
                RecordPhase("VFX files");
                VfxReplacer = new VfxSystem.VfxReplacer(AvfxFilePath);
                BeaconController = new BeaconController(this);
                RecordPhase("VFX/native hooks");

                ConfigWindow = new ConfigWindow(this);
                MainWindow = new MainWindow(this, GameGui, TextureProvider, BeaconController, startup.Maps, startup.HuntingLog, startup.Token);
                AboutWindow = new AboutWindow(this);
                RecordPhase("window construction");
                try
                {
                    nativeHuntingLog = new NativeHuntingLog(Framework, GameGui, Configuration, startup.HuntingLog, MainWindow.SelectHuntingLogMonster);
                }
                catch (Exception ex) { Log.Error(ex, "[HuntingLog] Native hunting-log integration is unavailable."); }

                WindowSystem.AddWindow(ConfigWindow);
                WindowSystem.AddWindow(MainWindow);
                WindowSystem.AddWindow(AboutWindow);

                commandInfo = new CommandInfo(OnCommand);
                configCommandInfo = new CommandInfo(OnConfigCommand) { ShowInHelp = true };
                clearCommandInfo = new CommandInfo(OnClearCommand) { ShowInHelp = true };
                UpdateLanguage();
                commandRegistered = CommandManager.AddHandler(CommandName, commandInfo);
                configCommandRegistered = CommandManager.AddHandler(ConfigCommandName, configCommandInfo);
                clearCommandRegistered = CommandManager.AddHandler(ClearCommandName, clearCommandInfo);
                if (!commandRegistered) Log.Warning($"Could not register {CommandName}.");
                if (!configCommandRegistered) Log.Warning($"Could not register {ConfigCommandName}.");
                if (!clearCommandRegistered) Log.Warning($"Could not register {ClearCommandName}.");

                PluginInterface.UiBuilder.Draw += DrawUI;
                PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUI;
                PluginInterface.UiBuilder.OpenMainUi += ToggleMainUI;

                _teleport = PluginInterface.GetIpcSubscriber<uint, byte, bool>("Teleport");
                RecordPhase("registration");

                if (!Configuration.HasSeenAppAnnouncement)
                {
                    AnnounceStandaloneApp();
                    Configuration.HasSeenAppAnnouncement = true;
                    Configuration.Save();
                }
                RecordPhase("announcement");
            }
            catch
            {
                UnregisterCommands();
                startup.Dispose();
                throw;
            }
            Log.Info($"[Startup] Synchronous initialization completed in {startupTimer.ElapsedMilliseconds} ms; {string.Join("; ", phases)}. Game data indexes load in the background.");
            startup.Start();
        }
        private void AnnounceStandaloneApp()
        {
            var msg = Loc.T("BeastieBuddy standalone is here!") + "\n" +
                      Loc.T("FFXIV ToS-compliant. No Dalamud or game interaction. Works on patch days!") + "\n" +
                      Loc.T("Code + SHA-256:") + " https://github.com/rail2025/BeastieBuddy-App/\n" +
                      Loc.T("SmartScreen may warn. Free. Click the icon or this link!");

            ChatGui.Print(msg);

            NotificationManager.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
            {
                Title = Loc.T("BeastieBuddy Standalone App"),
                Content = Loc.T("A ToS-safe version is here! Check chat for details."),
                Type = Dalamud.Interface.ImGuiNotification.NotificationType.Info
            });
        }

        public void TeleportToMob(uint territoryTypeId, uint mapId, float mobX, float mobY)
        {
            if (_teleport == null) return;
            try
            {
                var mapRow = DataManager.GetExcelSheet<Map>()?.GetRowOrDefault(mapId);
                var aetheryteSheet = DataManager.GetExcelSheet<Aetheryte>();
                var markerSheet = DataManager.GetSubrowExcelSheet<MapMarker>();

                if (mapRow == null || aetheryteSheet == null || markerSheet == null) return;

                var territoryAetherytes = aetheryteSheet
                    .Where(a => a.Territory.RowId == territoryTypeId && a.IsAetheryte)
                    .ToDictionary(a => a.RowId);

                if (!territoryAetherytes.Any()) return;

                var sizeFactor = mapRow.Value.SizeFactor;
                var offsetX = mapRow.Value.OffsetX;
                var offsetY = mapRow.Value.OffsetY;

                static float ToMapCoord(int raw, int scale, short offset)
                    => ((raw + offset) * 41.0f / 2048.0f / (scale / 100.0f)) + 1.0f;

                var best = markerSheet[mapRow.Value.MapMarkerRange]
                    .Where(m => m.DataType == 3 && territoryAetherytes.ContainsKey(m.DataKey.RowId))
                    .Select(m =>
                    {
                        var dx = ToMapCoord(m.X, sizeFactor, offsetX) - mobX;
                        var dy = ToMapCoord(m.Y, sizeFactor, offsetY) - mobY;
                        return new { Id = m.DataKey.RowId, DistSq = dx * dx + dy * dy };
                    })
                    .OrderBy(m => m.DistSq)
                    .FirstOrDefault();

                var aetheryteId = best != null ? best.Id : territoryAetherytes.Keys.First();
                _teleport.InvokeFunc(aetheryteId, 0);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "[BeastieBuddy] Auto-teleport IPC call failed");
            }
        }

        public void Dispose()
        {
            PluginInterface.UiBuilder.Draw -= DrawUI;
            PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUI;
            PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUI;
            nativeHuntingLog?.Dispose();
            startup.Dispose();
            WindowSystem.RemoveAllWindows();

            ConfigWindow.Dispose();
            MainWindow.Dispose();
            AboutWindow.Dispose();
            BeaconController.Dispose();
            VfxReplacer.Dispose();

            UnregisterCommands();
        }

        private void UnregisterCommands()
        {
            if (clearCommandRegistered)
            {
                CommandManager.RemoveHandler(ClearCommandName);
                clearCommandRegistered = false;
            }
            if (configCommandRegistered)
            {
                CommandManager.RemoveHandler(ConfigCommandName);
                configCommandRegistered = false;
            }
            if (commandRegistered)
            {
                CommandManager.RemoveHandler(CommandName);
                commandRegistered = false;
            }
        }

        private string CopyAvfxFiles()
        {
            var configDir = PluginInterface.GetPluginConfigDirectory();
            var vfxDir = Path.Combine(configDir, "vfx");
            Directory.CreateDirectory(vfxDir);

            // Extract all known replacements
            foreach (var replacement in VfxSystem.BeaconController.Replacements.Values)
            {
                try
                {
                    var path = Path.Combine(vfxDir, replacement);
                    var assembly = Assembly.GetExecutingAssembly();
                    var resourceName = $"BeastieBuddy.vfx.{replacement}";

                    using var stream = assembly.GetManifestResourceStream(resourceName);
                    if (stream != null)
                    {
                        using var fileStream = File.Create(path);
                        stream.CopyTo(fileStream);
                    }
                }
                catch (System.Exception ex) { Log.Error(ex, "Failed to extract VFX"); }
            }
            return vfxDir;
        }
        private void OnCommand(string command, string args)
        {
            if (string.IsNullOrWhiteSpace(args))
            {
                MainWindow.IsOpen = !MainWindow.IsOpen;
            }
            else
            {
                MainWindow.IsOpen = true;
                MainWindow.SwitchToSearchTab(args.Trim());
            }
        }

        private void OnConfigCommand(string command, string args)
        {
            ConfigWindow.IsOpen = true;
            ConfigWindow.BringToFront();
        }

        private void OnClearCommand(string command, string args)
        {
            BeaconController.Clear();
            ChatGui.Print($"[BeastieBuddy] {Loc.T("VFX marker cleared.")}");
        }

        internal void UpdateLanguage()
        {
            ConfigWindow.WindowName = Loc.Label("BeastieBuddy Configuration", "ConfigWindow");
            AboutWindow.WindowName = Loc.Label("About BeastieBuddy", "AboutWindow");
            commandInfo.HelpMessage = Loc.T("Opens the BeastieBuddy monster search window.");
            configCommandInfo.HelpMessage = Loc.T("Opens the BeastieBuddy configuration window.");
            clearCommandInfo.HelpMessage = Loc.T("Removes the current VFX marker without disabling VFX markers.");
        }

        private void DrawUI()
        {
            WindowSystem.Draw();
        }

        public void ToggleConfigUI()
        {
            ConfigWindow.Toggle();
        }

        public void ToggleMainUI()
        {
            MainWindow.Toggle();
        }

        public void ToggleAboutUI()
        {
            AboutWindow.Toggle();
        }
    }
}
