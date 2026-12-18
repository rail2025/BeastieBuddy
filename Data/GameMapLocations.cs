using Dalamud.Game;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace BeastieBuddy.Data;

internal static class GameMapLocations
{
    public static MapLocationIndex Build(IDataManager dataManager, string configDirectory, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var maps = dataManager.GetExcelSheet<Map>().Where(m => m.RowId != 0 && m.SizeFactor > 0)
            .Select(m => new MapRow(m.RowId, m.TerritoryType.RowId, m.PlaceName.RowId, m.PlaceNameSub.RowId, m.Id.ToString())).ToArray();
        var territories = dataManager.GetExcelSheet<TerritoryType>().Where(t => t.RowId != 0)
            .Select(t => new TerritoryRow(t.RowId, t.Map.RowId, t.PlaceName.RowId, t.PlaceNameZone.RowId, t.IsInUse)).ToArray();

        token.ThrowIfCancellationRequested();
        // Resolve localized strings by row ID, not through RowRef.Value on a
        // sheet that may use the client's default language.
        MapLanguage ReadLanguage(ClientLanguage language)
        {
            token.ThrowIfCancellationRequested();
            var places = new Dictionary<uint, string[]>();
            var duties = new List<DutyRow>();
            try
            {
                places = dataManager.GetExcelSheet<PlaceName>(language)
                    .ToDictionary(p => p.RowId, p => new[] { p.Name.ExtractText(), p.NameNoArticle.ExtractText() });
                duties = dataManager.GetExcelSheet<ContentFinderCondition>(language)
                    .Where(d => d.TerritoryType.RowId != 0)
                    .Select(d => new DutyRow(d.TerritoryType.RowId, d.Name.ExtractText(), d.NameShort.ExtractText(),
                        d.ContentType.RowId, d.RowId))
                    .ToList();
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, $"[Map] Could not load all {language} place and duty names.");
            }
            return new MapLanguage(places, duties);
        }

        var index = MapLocationCatalog.Build(maps, territories,
            ReadLanguage(ClientLanguage.English), ReadLanguage(ClientLanguage.German));
        token.ThrowIfCancellationRequested();
        LoadOverrides(index, configDirectory);
        return index;
    }

    private static void LoadOverrides(MapLocationIndex index, string configDirectory)
    {
        var path = Path.Combine(configDirectory, "map-aliases.json");
        try
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "{}" + Environment.NewLine);
                return;
            }

            var aliases = JsonSerializer.Deserialize<Dictionary<string, MapTarget>>(File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (aliases == null) return;
            foreach (var (name, target) in aliases)
                if (index.TryAddOverride(name, target))
                    Plugin.Log.Info($"[Map] Loaded custom alias '{name}': territory={target.TerritoryId}, map={target.MapId}.");
                else
                    Plugin.Log.Warning($"[Map] Ignored invalid or conflicting alias '{name}' from map-aliases.json.");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[Map] Could not load map-aliases.json. Official map aliases remain available.");
        }
    }
}
