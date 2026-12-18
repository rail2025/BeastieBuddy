using BeastieBuddy.Localization;
using Dalamud.Game;
using System;
using System.Numerics;
using Dalamud.Interface.Windowing;
using Dalamud.Bindings.ImGui;

namespace BeastieBuddy.Windows;

public class ConfigWindow : Window, IDisposable
{
    private readonly Configuration configuration;
    private readonly Plugin plugin;

    public ConfigWindow(BeastieBuddy.Plugin plugin) : base("BeastieBuddy Configuration##ConfigWindow")
    {
        Flags = ImGuiWindowFlags.NoCollapse;

        Size = new Vector2(510, 365);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(480, 340),
            MaximumSize = new Vector2(900, 750)
        };

        this.configuration = plugin.Configuration;
        this.plugin = plugin;
    }

    public void Dispose() { }

    public override void Draw()
    {
        bool save = false;

        ImGui.Text(Loc.T("Language"));
        var preferences = new[] { LanguagePreference.Automatic, LanguagePreference.English, LanguagePreference.German };
        string LanguageLabel(LanguagePreference value) => value switch
        {
            LanguagePreference.German => "Deutsch",
            LanguagePreference.English => "English",
            _ => Loc.T("Automatic (game language)")
        };
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##language", LanguageLabel(configuration.Language)))
        {
            foreach (var preference in preferences)
            {
                if (ImGui.Selectable(LanguageLabel(preference), configuration.Language == preference))
                {
                    configuration.Language = preference;
                    plugin.UpdateLanguage();
                    save = true;
                }
            }
            ImGui.EndCombo();
        }
        if (configuration.Language == LanguagePreference.Automatic)
            ImGui.TextDisabled(Loc.F("Active language: {0}", Loc.Language == ClientLanguage.German ? "Deutsch" : "English"));
        ImGui.Separator();

        var huntingLog = configuration.EnableNativeHuntingLog;
        if (ImGui.Checkbox(Loc.Label("Enable hunting log clicks"), ref huntingLog))
        {
            configuration.EnableNativeHuntingLog = huntingLog;
            save = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("Click a monster name in the game's hunting log to mark its spawn or hunting area, or show its dungeon in chat."));

        ImGui.Indent();
        ImGui.BeginDisabled(!huntingLog);
        var openSearch = configuration.OpenSearchOnHuntingLogClick;
        if (ImGui.Checkbox(Loc.Label("Open monster search on hunting log click"), ref openSearch))
        {
            configuration.OpenSearchOnHuntingLogClick = openSearch;
            save = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("Also show the known spawn locations in BeastieBuddy after an outdoor hunting log click. Dungeon targets still only produce a chat message."));
        ImGui.EndDisabled();
        ImGui.Unindent();
        ImGui.Separator();

        ImGui.Text(Loc.T("VFX Beacon Settings"));

        // Master Toggle
        var vfxEnabled = this.configuration.IsVfxEnabled;
        if (ImGui.Checkbox(Loc.Label("Enable VFX markers", "Enable Map Beacons"), ref vfxEnabled))
        {
            this.configuration.IsVfxEnabled = vfxEnabled;
            if (!vfxEnabled) plugin.BeaconController.Clear();
            save = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("The map flag is independent of the VFX marker."));
        if (ImGui.Button(Loc.Label("Remove VFX marker")))
            plugin.BeaconController.Clear();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("Removes the current VFX marker without disabling VFX markers."));

        // Distance Sliders
        var pillarDist = this.configuration.PillarOfLightMinDistance;
        if (ImGui.SliderFloat(Loc.Label("Pillar Min Distance"), ref pillarDist, 10.0f, 100.0f))
        {
            this.configuration.PillarOfLightMinDistance = pillarDist;
            save = true;
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(Loc.T("The minimum distance you must be from the target to see the large Pillar.\nIf you are closer than this, the small Star will be shown instead.\n(Lower value = Pillar stays visible longer as you approach)"));

        var starDist = this.configuration.StarMinDistance;
        if (ImGui.SliderFloat(Loc.Label("Star Draw Distance"), ref starDist, 1.0f, 20.0f))
        {
            this.configuration.StarMinDistance = starDist;
            save = true;
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(Loc.T("Distance at which the pillar turns into a small star."));

        var starHeight = this.configuration.StarHeightOffset;
        if (ImGui.SliderFloat(Loc.Label("Star Height Offset"), ref starHeight, 0.0f, 5.0f))
        {
            this.configuration.StarHeightOffset = starHeight;
            save = true;
        }

        var movable = this.configuration.IsConfigWindowMovable;
        if (ImGui.Checkbox(Loc.Label("Movable Config Window"), ref movable))
        {
            this.configuration.IsConfigWindowMovable = movable;
            this.configuration.Save();
        }
        ImGui.Spacing();
        ImGui.Text(Loc.T("Teleport Settings (Teleporter plugin required)"));
        ImGui.Separator();

        var autoTeleport = this.configuration.AutoTeleport;
        if (ImGui.Checkbox(Loc.Label("Auto Teleport on Click"), ref autoTeleport))
        {
            this.configuration.AutoTeleport = autoTeleport;
            save = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("When enabled, clicking a search result will automatically teleport you to the nearest aetheryte in that zone. Requires the Teleporter plugin."));

        if (save)
        {
            this.configuration.Save();
        }
    }
}
