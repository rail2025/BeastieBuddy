using System;
using System.Collections.Generic;
using System.Linq;

namespace BeastieBuddy.Data;

internal sealed record MapRow(uint Id, uint TerritoryId, uint PlaceName, uint SubName, string Path = "");
internal sealed record TerritoryRow(uint Id, uint MapId, uint PlaceName, uint ZoneName, bool Active);
internal sealed record DutyRow(uint TerritoryId, string Name, string ShortName, uint ContentType = 0, uint RowId = 0);
internal sealed record DungeonLocation(uint TerritoryId, string EnglishName, string GermanName);
internal sealed record DiademMapData(string[] Names, MapTarget[] Maps);
internal sealed record MapLanguage(Dictionary<uint, string[]> Places, List<DutyRow> Duties);

/// <summary>Builds aliases from game-sheet relationships, independent of the client and UI.</summary>
internal static class MapLocationCatalog
{
    internal const uint DungeonContentType = 2;
    private const uint GatheringContentType = 16;
    private const uint DiademPlaceNameId = 1647;

    public static MapLocationIndex Build(IEnumerable<MapRow> mapRows, IEnumerable<TerritoryRow> territoryRows,
        params MapLanguage[] languages)
    {
        var maps = mapRows.ToDictionary(m => m.Id);
        var territories = territoryRows.ToDictionary(t => t.Id);
        var mapsByTerritory = maps.Values.Where(m => territories.ContainsKey(m.TerritoryId))
            .ToLookup(m => m.TerritoryId);
        var dutyTerritories = languages.SelectMany(l => l.Duties).Select(d => d.TerritoryId).ToHashSet();
        var activeTerritories = territories.Values.Where(t => t.Active).ToArray();
        var valid = new HashSet<MapTarget>();
        var territoryDefaults = new List<MapTarget>();
        var mapDefaults = new List<MapTarget>();
        var aliases = new List<MapAlias>();
        var associated = activeTerritories.ToDictionary(t => t.Id, t => mapsByTerritory[t.Id].ToHashSet());

        foreach (var territory in activeTerritories)
            if (maps.TryGetValue(territory.MapId, out var map))
                associated[territory.Id].Add(map);

        // A reworked dungeon can still reference a map owned by an obsolete
        // territory. Recover sibling floors only when one active territory
        // claims that exact old map family (same owner, path and place name).
        var legacyClaims = activeTerritories.Where(t => maps.TryGetValue(t.MapId, out var m) &&
                territories.TryGetValue(m.TerritoryId, out var old) && !old.Active && Family(m).Length != 0)
            .GroupBy(t => (maps[t.MapId].TerritoryId, Family(maps[t.MapId]), maps[t.MapId].PlaceName));
        foreach (var claim in legacyClaims.Where(g => g.Count() == 1))
        {
            var territory = claim.Single();
            foreach (var map in mapsByTerritory[claim.Key.TerritoryId])
                if (Family(map) == claim.Key.Item2 && map.PlaceName == claim.Key.PlaceName)
                    associated[territory.Id].Add(map);
        }

        foreach (var territory in activeTerritories)
        {
            foreach (var map in associated[territory.Id])
                valid.Add(new MapTarget(territory.Id, map.Id));
            if (maps.ContainsKey(territory.MapId) &&
                (!dutyTerritories.Contains(territory.Id) || associated[territory.Id].Count == 1))
                territoryDefaults.Add(new MapTarget(territory.Id, territory.MapId));
        }

        foreach (var map in maps.Values)
        {
            var direct = new MapTarget(map.TerritoryId, map.Id);
            var targets = valid.Where(t => t.MapId == map.Id).ToArray();
            if (valid.Contains(direct) && !targets.Any(t => dutyTerritories.Contains(t.TerritoryId)))
                mapDefaults.Add(direct);
            else mapDefaults.AddRange(targets); // shared duty maps need a territory or a specific name
        }

        MapTarget Canonical(TerritoryRow territory, MapRow map) =>
            !dutyTerritories.Contains(territory.Id) &&
            territories.TryGetValue(map.TerritoryId, out var canonical) && canonical.Active &&
            !dutyTerritories.Contains(canonical.Id)
                ? new MapTarget(canonical.Id, map.Id)
                : new MapTarget(territory.Id, map.Id);

        foreach (var language in languages)
        {
            string[] Names(uint id) => language.Places.GetValueOrDefault(id) ?? Array.Empty<string>();
            void Add(IEnumerable<string> names, MapTarget target, int priority)
            {
                foreach (var name in names.Where(n => !string.IsNullOrWhiteSpace(n)))
                    aliases.Add(new MapAlias(name, target, priority));
            }
            void Qualify(IEnumerable<string> parents, IEnumerable<string> subNames, MapTarget target, int priority)
            {
                foreach (var parent in parents.Where(n => !string.IsNullOrWhiteSpace(n)))
                    foreach (var sub in subNames.Where(n => !string.IsNullOrWhiteSpace(n)))
                    {
                        if (parent.Equals(sub, StringComparison.OrdinalIgnoreCase)) continue;
                        Add(new[] { $"{parent}: {sub}", $"{parent} ({sub})", $"{parent} - {sub}", $"{parent}, {sub}" },
                            target, priority);
                    }
            }

            var duties = language.Duties.ToLookup(d => d.TerritoryId);
            foreach (var territory in activeTerritories)
            {
                var isDuty = dutyTerritories.Contains(territory.Id);
                var ownMaps = associated[territory.Id];
                if (ownMaps.Count == 0) continue;

                var territoryNames = Names(territory.PlaceName);
                var regionNames = Names(territory.ZoneName);
                foreach (var map in ownMaps)
                {
                    var target = Canonical(territory, map);
                    if (!valid.Contains(target)) continue;
                    bool isPrimary = territory.MapId == map.Id;
                    var mapNames = Names(map.PlaceName);
                    var subNames = Names(map.SubName);

                    // A duty's generic map name must not select its first floor.
                    // Ordinary world maps can use the territory's primary map.
                    Add(mapNames, target, isDuty ? 20 : isPrimary ? 24 : 12);
                    if (!isDuty && isPrimary) Add(territoryNames, target, 25);
                    Add(subNames, target, 10);
                    Qualify(mapNames, subNames, target, 40);
                    // A territory's zone name can be a large region (e.g. Thanalan).
                    // Never treat it alone as a specific map.
                    Qualify(regionNames, mapNames, target, isDuty ? 20 : isPrimary ? 24 : 12);

                    foreach (var duty in duties[territory.Id])
                    {
                        string[] dutyNames = DutyNames(duty.Name).ToArray();
                        // Full duty names are more authoritative than short names
                        // or a place shared by normal/hard versions of the duty.
                        Add(dutyNames, target, 32);
                        Add(DutyNames(duty.ShortName), target, 18);
                        Qualify(dutyNames, subNames, target, 42);
                        Qualify(dutyNames, mapNames, target, 41);
                    }
                }
            }
        }

        var diadem = BuildDiadem(activeTerritories, maps, languages);
        return new MapLocationIndex(valid, territoryDefaults, mapDefaults, aliases, BuildDungeons(languages), diadem);
    }

    private static DiademMapData BuildDiadem(TerritoryRow[] territories, Dictionary<uint, MapRow> maps, MapLanguage[] languages)
    {
        // The current gathering foray uses ContentType 16. Old battle and
        // exploration versions are still present in the game sheets, so
        // IsInUse alone cannot identify the current Diadem.
        var gatheringTerritories = languages.SelectMany(l => l.Duties).Where(d => d.ContentType == GatheringContentType)
            .Select(d => d.TerritoryId).ToHashSet();
        var targets = territories.Where(t => t.PlaceName == DiademPlaceNameId && gatheringTerritories.Contains(t.Id) &&
            maps.TryGetValue(t.MapId, out var m) && m.PlaceName == DiademPlaceNameId)
            .Select(t => new MapTarget(t.Id, t.MapId)).ToArray();
        var targetTerritories = targets.Select(t => t.TerritoryId).ToHashSet();
        var names = languages.SelectMany(l => (l.Places.GetValueOrDefault(DiademPlaceNameId) ?? Array.Empty<string>())
                .Concat(l.Duties.Where(d => targetTerritories.Contains(d.TerritoryId) && d.ContentType == GatheringContentType)
                    .SelectMany(d => DutyNames(d.Name).Concat(DutyNames(d.ShortName)))))
            .Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return new DiademMapData(names, targets);
    }

    // GameMapLocations supplies English first and German second. Localize by
    // the official ContentFinderCondition row rather than translating a wiki name.
    private static IEnumerable<DungeonLocation> BuildDungeons(MapLanguage[] languages)
    {
        if (languages.Length == 0) yield break;
        var germanById = (languages.Length > 1 ? languages[1].Duties : new List<DutyRow>())
            .Where(d => d.ContentType == DungeonContentType && d.RowId != 0 && !string.IsNullOrWhiteSpace(d.Name))
            .ToLookup(d => d.RowId);
        foreach (var group in languages[0].Duties.GroupBy(d => d.TerritoryId))
        {
            // Do not infer a dungeon from an ambiguous territory shared with a
            // non-dungeon content type or a different official duty title.
            if (group.Key == 0 || group.Any(d => d.ContentType != DungeonContentType)) continue;
            var names = group.Select(d => d.Name).Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (names.Length != 1) continue;
            var german = group.SelectMany(d => germanById[d.RowId]).Where(d => d.TerritoryId == group.Key)
                .Select(d => d.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            yield return new DungeonLocation(group.Key, names[0], german.Length == 1 ? german[0] : names[0]);
        }
    }

    private static string Family(MapRow map)
    {
        var separator = map.Path.LastIndexOf('/');
        return separator > 0 && !map.Path.StartsWith("default/", StringComparison.OrdinalIgnoreCase)
            ? map.Path[..separator] : string.Empty;
    }

    private static IEnumerable<string> DutyNames(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) yield break;
        yield return name;
        // English duty names sometimes include a grammatical leading article.
        if (name.StartsWith("the ", StringComparison.OrdinalIgnoreCase)) yield return name[4..];
    }
}
