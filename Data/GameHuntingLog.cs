using BeastieBuddy.Localization;
using Dalamud.Game;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace BeastieBuddy.Data;

internal static class GameHuntingLog
{
    internal static HuntingLogIndex Build(IDataManager dataManager, ISeStringEvaluator evaluator, MapLocationIndex mapLocations, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Read actual MonsterNote entries (all jobs and Grand Companies), not
        // merely the target table, which also includes unused rows.
        var english = dataManager.GetExcelSheet<BNpcName>(ClientLanguage.English);
        var client = dataManager.GetExcelSheet<BNpcName>(dataManager.Language);
        var places = dataManager.GetExcelSheet<PlaceName>(ClientLanguage.English);
        var german = dataManager.GetExcelSheet<PlaceName>(ClientLanguage.German);
        var maps = dataManager.GetExcelSheet<Map>();
        var markers = dataManager.GetSubrowExcelSheet<MapMarker>();
        var targets = dataManager.GetExcelSheet<MonsterNoteTarget>();
        var notes = dataManager.GetExcelSheet<MonsterNote>();
        var dungeonNames = dataManager.GetExcelSheet<ContentFinderCondition>(ClientLanguage.English)
            .Where(d => d.ContentType.RowId == MapLocationCatalog.DungeonContentType).Select(d => d.Name.ExtractText())
            .Where(n => !string.IsNullOrWhiteSpace(n)).ToArray();
        var cache = new Dictionary<(uint Zone, uint Location), HuntingLogArea>();
        var rows = new List<HuntingLogRow>();
        var targetIds = new HashSet<uint>();
        var categories = new HashSet<uint>();

        string Place(uint id) => places.GetRowOrDefault(id)?.Name.ExtractText() ?? string.Empty;
        string GermanPlace(uint id) => german.GetRowOrDefault(id)?.Name.ExtractText() ?? Place(id);

        HuntingLogArea ReadArea(uint zoneId, uint locationId)
        {
            if (cache.TryGetValue((zoneId, locationId), out var cached)) return cached;
            var zone = Place(zoneId);
            var location = Place(locationId);
            var mapMarkers = Array.Empty<HuntingLogMarker>();
            uint sizeFactor = 0;
            mapLocations.TryResolve(zone, 0, 0, out var mapTarget);
            if (mapTarget.MapId != 0 && maps.GetRowOrDefault(mapTarget.MapId) is { } map && map.SizeFactor > 0 &&
                map.MapMarkerRange != 0)
            {
                sizeFactor = map.SizeFactor;
                try
                {
                    mapMarkers = markers[map.MapMarkerRange].Select(m => new HuntingLogMarker(m.PlaceNameSubtext.RowId,
                        Place(m.PlaceNameSubtext.RowId), m.Icon, m.DataType, m.X, m.Y)).ToArray();
                }
                catch (Exception ex) { Plugin.Log.Warning(ex, $"[HuntingLog] Could not read marker for '{zone}: {location}'."); }
            }

            return cache[(zoneId, locationId)] = HuntingLogNavigation.BuildArea(zoneId, locationId, zone, location,
                GermanPlace(zoneId), GermanPlace(locationId), mapTarget, sizeFactor, mapMarkers, dungeonNames);
        }

        foreach (var note in notes)
        {
            token.ThrowIfCancellationRequested();
            foreach (var reference in note.MonsterNoteTarget)
            {
                if (reference.RowId == 0 || targets.GetRowOrDefault(reference.RowId) is not { } target) continue;
                var id = target.BNpcName.RowId;
                if (id == 0) continue;
                var en = english.GetRowOrDefault(id)?.Singular.ExtractText();
                var local = client.GetRowOrDefault(id) is { } localRow
                    ? GameMobName.Display(localRow, dataManager.Language, evaluator) : null;
                if (string.IsNullOrWhiteSpace(en) || string.IsNullOrWhiteSpace(local)) continue;

                var areas = target.PlaceNameZone.Zip(target.PlaceNameLocation, (z, l) => (Zone: z.RowId, Location: l.RowId))
                    .Where(a => a.Zone != 0 || a.Location != 0).Select(a => ReadArea(a.Zone, a.Location)).ToArray();
                rows.Add(new HuntingLogRow(local, en, areas.Select(a => a.Zone).ToArray(),
                    areas.Select(a => a.Location).ToArray(), note.RowId, areas));
                targetIds.Add(reference.RowId);
                categories.Add(note.RowId / 10000);
            }
        }

        Plugin.Log.Info($"[HuntingLog] {categories.Count} classes/Grand Companies, {targetIds.Count} distinct target rows, " +
            $"{rows.Count} log entries, {cache.Count} official areas, {cache.Values.Count(a => a.Points.Length != 0)} with map markers, " +
            $"{cache.Values.Count(a => a.IsDungeon)} dungeon locations.");
        return new HuntingLogIndex(rows);
    }
}
