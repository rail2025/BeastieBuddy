using System;
using System.Collections.Generic;
using System.Linq;

namespace BeastieBuddy.Data;

internal sealed record HuntingLogPoint(MapTarget Map, float X, float Y)
{
    internal MobData ToMob(string name, string zone) => new()
    {
        Name = name, Zone = zone, TerritoryTypeID = Map.TerritoryId, MapID = Map.MapId, X = X, Y = Y
    };
}

internal sealed record HuntingLogMarker(uint PlaceId, string PlaceName, uint Icon, uint DataType, int X, int Y);

internal sealed record HuntingLogArea(uint ZoneId, uint LocationId, string Zone, string Location,
    string GermanZone, string GermanLocation, bool IsDungeon, MapTarget Map, HuntingLogPoint[] Points);

internal enum HuntingLogDestinationKind { ExactSpawn, ApproximateArea, DungeonMessage, AreaMessage }
internal sealed record HuntingLogDestination(HuntingLogArea Area, MobData? Mob, HuntingLogDestinationKind Kind);

/// <summary>Chooses a verified spawn or an explicitly approximate official hunting-log area.</summary>
internal static class HuntingLogNavigation
{
    // MapMarker positions are already map texture coordinates (not world X/Z).
    // For the 2048px game map texture, convert pixels to displayed map units.
    internal static float PixelToMap(float pixel, uint sizeFactor) =>
        sizeFactor == 0 ? float.NaN : 1f + 2f * pixel / sizeFactor;

    private const uint DungeonEntranceIcon = 60414;

    internal static HuntingLogArea BuildArea(uint zoneId, uint locationId, string zone, string location,
        string germanZone, string germanLocation, MapTarget map, uint sizeFactor,
        IEnumerable<HuntingLogMarker> markers, IEnumerable<string> dungeonNames)
    {
        static string WithoutThe(string name) => name.StartsWith("the ", StringComparison.OrdinalIgnoreCase) ? name[4..] : name;
        var dungeon = !string.IsNullOrWhiteSpace(location) &&
            dungeonNames.Any(n => HuntingLogIndex.SameName(WithoutThe(n), WithoutThe(location)));
        var matching = markers.Where(m => m.DataType == 0 && locationId != 0 &&
            (m.PlaceId == locationId || (!string.IsNullOrWhiteSpace(location) && HuntingLogIndex.SameName(m.PlaceName, location)))).ToArray();
        dungeon |= matching.Any(m => m.Icon == DungeonEntranceIcon);

        var points = matching.Where(m => dungeon ? m.Icon == DungeonEntranceIcon : m.Icon != DungeonEntranceIcon)
            .Where(m => map.TerritoryId != 0 && map.MapId != 0 && sizeFactor != 0 &&
                m.X > 0 && m.Y > 0 && m.X <= 2048 && m.Y <= 2048)
            .Select(m => new HuntingLogPoint(map, PixelToMap(m.X, sizeFactor), PixelToMap(m.Y, sizeFactor)))
            .Distinct().ToArray();
        return new(zoneId, locationId, zone, location, germanZone, germanLocation, dungeon, map, points);
    }

    internal static bool IsDungeonOnly(HuntingLogTarget target) =>
        target.EnglishNames.Length == 1 && target.Areas.Count != 0 && target.Areas.All(a => a.IsDungeon);

    // Keep the existing unresolved-target fallback, and optionally open the
    // results for outdoor destinations. A known dungeon is always chat-only.
    internal static bool ShouldOpenSearch(bool enabled, HuntingLogDestinationKind? destinationKind,
        bool resolvedFallback = false) => destinationKind != HuntingLogDestinationKind.DungeonMessage &&
        (enabled || (destinationKind == null && !resolvedFallback));

    internal static HuntingLogDestination? Choose(HuntingLogTarget target, IReadOnlyList<MobData> results,
        uint currentTerritory, float? playerX = null, float? playerY = null)
    {
        if (target.EnglishNames.Length != 1 || target.Areas.Count == 0) return null;
        var areas = target.Areas.OrderBy(a => a.Map.TerritoryId != 0 && a.Map.TerritoryId == currentTerritory ? 0 : 1).ToArray();
        var name = target.EnglishNames[0];

        // Dungeon monsters belong to the instance. Report its official name
        // in chat without setting a flag at the entrance or inside the duty.
        if (IsDungeonOnly(target))
            return new(areas[0], null, HuntingLogDestinationKind.DungeonMessage);

        var outdoor = areas.Where(a => !a.IsDungeon).ToArray();
        var candidates = new List<(HuntingLogArea Area, MobData Mob, double Distance, double PlayerDistance, int AreaOrder)>();
        for (var i = 0; i < outdoor.Length; i++)
        {
            var area = outdoor[i];
            foreach (var mob in results.Where(target.Matches))
            {
                if (!MapLocationIndex.HasCoordinates(mob.X, mob.Y) || mob.X <= 0 || mob.Y <= 0 ||
                    area.Map.MapId == 0 || area.Map.TerritoryId == 0) continue;
                // The external API may return a different spawn with the same
                // English name. Only accept the log's official zone or subarea.
                if (!HuntingLogIndex.SameName(area.Zone, mob.Zone) &&
                    !HuntingLogIndex.SameName(area.Location, mob.Zone) &&
                    !(mob.MapID == area.Map.MapId && mob.TerritoryTypeID == area.Map.TerritoryId)) continue;
                if ((mob.MapID != 0 && mob.MapID != area.Map.MapId) ||
                    (mob.TerritoryTypeID != 0 && mob.TerritoryTypeID != area.Map.TerritoryId)) continue;
                // Keep the API's actual coordinates. The official area marker
                // only ranks multiple possible spawns in that zone.
                var distance = area.Points.Length == 0 ? double.MaxValue :
                    area.Points.Min(p => Distance(mob.X, mob.Y, p.X, p.Y));
                var playerDistance = area.Map.TerritoryId == currentTerritory && playerX.HasValue && playerY.HasValue
                    ? Distance(mob.X, mob.Y, playerX.Value, playerY.Value) : double.MaxValue;
                var verified = new HuntingLogPoint(area.Map, mob.X, mob.Y).ToMob(mob.Name, area.Zone);
                candidates.Add((area, verified, distance, playerDistance, i));
            }
        }
        if (candidates.Count != 0)
        {
            var best = candidates.OrderBy(c => c.Area.Map.TerritoryId == currentTerritory ? 0 : 1)
                .ThenBy(c => c.Distance).ThenBy(c => c.PlayerDistance).ThenBy(c => c.AreaOrder)
                .ThenBy(c => c.Mob.X).ThenBy(c => c.Mob.Y).First();
            return new(best.Area, best.Mob, HuntingLogDestinationKind.ExactSpawn);
        }

        // When the server is unavailable or knows no exact spawn, the game
        // still provides the named hunting area. Never label this as a spawn.
        var fallback = outdoor.FirstOrDefault(a => a.Points.Length != 0) ?? outdoor.FirstOrDefault();
        if (fallback == null) return null;
        var marker = ClosestPoint(fallback, currentTerritory, playerX, playerY);
        return new(fallback, marker?.ToMob(name, fallback.Zone), marker == null
            ? HuntingLogDestinationKind.AreaMessage : HuntingLogDestinationKind.ApproximateArea);
    }

    private static HuntingLogPoint? ClosestPoint(HuntingLogArea area, uint currentTerritory, float? x, float? y) =>
        area.Map.TerritoryId == currentTerritory && x.HasValue && y.HasValue
            ? area.Points.OrderBy(p => Distance(x.Value, y.Value, p.X, p.Y)).FirstOrDefault()
            : area.Points.FirstOrDefault();

    private static double Distance(float ax, float ay, float bx, float by) =>
        (ax - bx) * (ax - bx) + (ay - by) * (ay - by);
}
