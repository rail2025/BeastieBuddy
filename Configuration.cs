using BeastieBuddy.Localization;
using Dalamud.Configuration;
using Dalamud.Plugin;
using System;
using System.Collections.Generic;

namespace BeastieBuddy;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 0;
    public LanguagePreference Language { get; set; } = LanguagePreference.Automatic;
    public string BestiaryETag { get; set; } = string.Empty;

    public bool IsVfxEnabled { get; set; } = true;
    // Distance settings for the BeaconController
    public float PillarOfLightMinDistance { get; set; } = 20.0f;
    public float StarMinDistance { get; set; } = 2.0f;
    public float StarHeightOffset { get; set; } = 2.5f;
    public float RefreshInterval { get; set; } = 2.0f;
    public int LifetimeSearchCount { get; set; } = 0;
    public bool IsConfigWindowMovable { get; set; } = true;
    public float ClusterDistanceThreshold { get; set; } = 3.0f;
    //public bool SomePropertyToBeSavedAndWithADefault { get; set; } = true;

    public bool AutoTeleport { get; set; } = false;
    public bool EnableNativeHuntingLog { get; set; } = true;
    public bool OpenSearchOnHuntingLogClick { get; set; } = false;
    public bool UseCardLayout { get; set; } = false;
    public HashSet<int> TamedBeasts { get; set; } = new();

    public bool HasClickedAppIcon { get; set; } = false;
    public bool HasSeenAppAnnouncement { get; set; } = false;

    [NonSerialized]
    private IDalamudPluginInterface? pluginInterface;

    public void Initialize(IDalamudPluginInterface pluginInterface)
    {
        this.pluginInterface = pluginInterface;
    }
    public void Save()
    {
        Plugin.PluginInterface.SavePluginConfig(this);
    }
}
