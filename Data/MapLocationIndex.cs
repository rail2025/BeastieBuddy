using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace BeastieBuddy.Data;

internal readonly record struct MapTarget(uint TerritoryId, uint MapId);
internal readonly record struct MapAlias(string Name, MapTarget Target, int Priority);

/// <summary>Resolves API zone names to verified game IDs, without relying on the display language.</summary>
internal sealed class MapLocationIndex
{
    private readonly HashSet<MapTarget> valid;
    private readonly Dictionary<uint, MapTarget> byTerritory;
    private readonly Dictionary<uint, MapTarget> byMap;
    private readonly Dictionary<string, MapAlias[]> byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<uint, DungeonLocation> dungeons;
    private readonly HashSet<string> diademNames;
    private readonly Dictionary<uint, MapTarget> diademMaps;
    private readonly Dictionary<string, MapTarget> overrides = new(StringComparer.OrdinalIgnoreCase);

    public MapLocationIndex(IEnumerable<MapTarget> validTargets, IEnumerable<MapTarget> territoryDefaults,
        IEnumerable<MapTarget> mapDefaults, IEnumerable<MapAlias> aliases, IEnumerable<DungeonLocation>? dungeonLocations = null, DiademMapData? diadem = null)
    {
        valid = validTargets.Where(t => t.TerritoryId != 0 && t.MapId != 0).ToHashSet();
        byTerritory = UniqueBy(territoryDefaults, t => t.TerritoryId);
        byMap = UniqueBy(mapDefaults, t => t.MapId);
        dungeons = (dungeonLocations ?? Array.Empty<DungeonLocation>()).ToDictionary(d => d.TerritoryId);
        diademNames = (diadem?.Names ?? Array.Empty<string>()).Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        diademMaps = UniqueBy(diadem?.Maps ?? Array.Empty<MapTarget>(), t => t.TerritoryId);

        foreach (var group in aliases.Where(a => !string.IsNullOrWhiteSpace(a.Name) && valid.Contains(a.Target))
                     .GroupBy(a => Normalize(a.Name), StringComparer.OrdinalIgnoreCase))
            byName.Add(group.Key, group.Distinct().ToArray());
    }

    private Dictionary<uint, MapTarget> UniqueBy(IEnumerable<MapTarget> targets, Func<MapTarget, uint> key) =>
        targets.Where(valid.Contains).GroupBy(key)
            .Select(g => (g.Key, Targets: g.Distinct().ToArray()))
            .Where(g => g.Targets.Length == 1)
            .ToDictionary(g => g.Key, g => g.Targets[0]);

    private string FindKey(string? zone)
    {
        var key = Normalize(zone);
        if (diademNames.Contains(key) || byName.ContainsKey(key) || overrides.ContainsKey(key)) return key;

        // Only remove explicit wiki disambiguators, never difficulty or floor names.
        foreach (var suffix in new[] { " (Zone)", " (Area)", " (Location)" })
            if (key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return key[..^suffix.Length];
        return key;
    }

    // With a supplied territory, consider all matching aliases in that territory,
    // including shared-map variants, before evaluating alias priorities.
    public IReadOnlyList<MapTarget> GetCandidates(string? zone, uint territoryId = 0, uint mapId = 0)
    {
        var key = FindKey(zone);
        if (diademNames.Contains(key))
            return diademMaps.Values.Where(t => (territoryId == 0 || t.TerritoryId == territoryId) &&
                (mapId == 0 || t.MapId == mapId)).OrderBy(t => t.TerritoryId).ToArray();
        if (overrides.TryGetValue(key, out var manual))
        {
            var candidate = territoryId == 0 ? manual : new MapTarget(territoryId, manual.MapId);
            if (valid.Contains(candidate) && (mapId == 0 || candidate.MapId == mapId)) return new[] { candidate };
        }
        if (!byName.TryGetValue(key, out var aliases)) return Array.Empty<MapTarget>();

        var matches = aliases.Select(a => a with
            { Target = territoryId == 0 ? a.Target : new MapTarget(territoryId, a.Target.MapId) })
            .Where(a => valid.Contains(a.Target) && (mapId == 0 || a.Target.MapId == mapId)).ToArray();
        if (matches.Length == 0) return Array.Empty<MapTarget>();
        var priority = matches.Max(a => a.Priority);
        return matches.Where(a => a.Priority == priority).Select(a => a.Target)
            .Distinct().OrderBy(t => t.TerritoryId).ThenBy(t => t.MapId).ToArray();
    }

    public bool TryAddOverride(string name, MapTarget target)
    {
        if (string.IsNullOrWhiteSpace(name) || !valid.Contains(target) || IsDiademLocation(name)) return false;
        var candidates = GetCandidates(name);
        // Correct unknown aliases or select an existing ambiguous candidate;
        // never replace a verified unique official name with a different map.
        if (candidates.Count != 0 && !candidates.Contains(target)) return false;
        overrides[Normalize(name)] = target;
        return true;
    }

    public bool TryResolve(string? zone, uint territoryId, uint mapId, out MapTarget target)
    {
        if (IsDiademLocation(zone))
        {
            // Without a verified current-version territory, never pick one
            // of the interchangeable instances or a legacy map by name alone.
            if (TryResolveDiadem(territoryId, out target) && (mapId == 0 || target.MapId == mapId)) return true;
            target = default;
            return false;
        }
        if (territoryId != 0 && mapId != 0)
        {
            target = new MapTarget(territoryId, mapId);
            return valid.Contains(target);
        }
        var candidates = GetCandidates(zone, territoryId, mapId);
        if (candidates.Count == 1)
        {
            target = candidates[0];
            return true;
        }

        // A territory ID alone is not sufficient for a multi-map duty. Where a
        // recognized name conflicts with the supplied territory, do not guess.
        var key = FindKey(zone);
        if (candidates.Count == 0 && !byName.ContainsKey(key) && !overrides.ContainsKey(key))
        {
            if (territoryId != 0) return byTerritory.TryGetValue(territoryId, out target);
            if (mapId != 0) return byMap.TryGetValue(mapId, out target);
        }
        target = default;
        return false;
    }

    public bool IsDiademLocation(string? zone) => diademNames.Contains(FindKey(zone));

    // Callers pass the player's live territory at click time, not an API
    // guess or a cached territory from a previous Diadem visit.
    public bool TryResolveDiadem(uint currentTerritory, out MapTarget target) =>
        diademMaps.TryGetValue(currentTerritory, out target);

    // Identifying a dungeon does not require resolving an exact floor. A
    // multi-map alias is safe for chat when all candidates share one territory.
    public DungeonLocation? FindDungeon(string? zone, uint territoryId = 0, uint mapId = 0)
    {
        if (TryResolve(zone, territoryId, mapId, out var map))
            return dungeons.GetValueOrDefault(map.TerritoryId);
        // If explicit IDs are inconsistent, never silently override them.
        if (territoryId != 0 && mapId != 0) return null;
        var candidates = GetCandidates(zone, territoryId, mapId).Select(c => c.TerritoryId).Distinct().Take(2).ToArray();
        return candidates.Length == 1 ? dungeons.GetValueOrDefault(candidates[0]) : null;
    }

    private static string Normalize(string? name) =>
        Regex.Replace((name ?? string.Empty).Normalize(NormalizationForm.FormC).Trim()
            .Replace('’', '\'').Replace('‘', '\'')
            .Replace('–', '-').Replace('—', '-').Replace('‑', '-'), @"\s+", " ");

    public static bool HasCoordinates(float x, float y) =>
        float.IsFinite(x) && float.IsFinite(y) && (x != 0 || y != 0);

    public int UniqueNameCount => byName.Keys.Concat(overrides.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
        .Count(k => GetCandidates(k).Count == 1);
    public int AmbiguousNameCount => byName.Keys.Count(k => GetCandidates(k).Count > 1);
    public int ValidTargetCount => valid.Count;
}
