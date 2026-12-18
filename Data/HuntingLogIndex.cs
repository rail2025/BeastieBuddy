using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace BeastieBuddy.Data;

internal sealed record HuntingLogRow(string DisplayName, string EnglishName, string[] Zones, string[] Locations,
    uint EntryId = 0, HuntingLogArea[]? OfficialAreas = null);

internal sealed record HuntingLogTarget(string DisplayName, string[] EnglishNames, string[] Zones, string[] Locations,
    HuntingLogArea[]? OfficialAreas = null)
{
    internal IReadOnlyList<HuntingLogArea> Areas => OfficialAreas ?? Array.Empty<HuntingLogArea>();

    internal bool Matches(MobData mob) => EnglishNames.Any(name => HuntingLogIndex.SameName(name, mob.Name) ||
        (mob.Name.EndsWith(" (Enemy)", StringComparison.OrdinalIgnoreCase) &&
         HuntingLogIndex.SameName(name, mob.Name[..^" (Enemy)".Length])));

    // Used if official area metadata is unavailable (e.g. after a game update).
    internal MobData? ChooseLocation(IReadOnlyList<MobData> clustered, Func<string, string, bool> matchesArea)
    {
        if (EnglishNames.Length != 1) return null;
        var exact = clustered.Where(Matches).ToArray();
        if (exact.Length == 0) return null;
        var locations = exact.Where(m => Locations.Any(location => matchesArea(location, m.Zone))).ToArray();
        if (locations.Length != 0) return locations.Length == 1 ? locations[0] : null;
        var zones = exact.Where(m => Zones.Any(zone => matchesArea(zone, m.Zone))).ToArray();
        if (zones.Length != 0) return zones.Length == 1 ? zones[0] : null;
        return Locations.Length == 0 && Zones.Length == 0 && exact.Length == 1 ? exact[0] : null;
    }
}

/// <summary>Exact native hunting-log names joined to English BNpcName rows and actual log entries.</summary>
internal sealed class HuntingLogIndex
{
    private readonly Dictionary<string, HuntingLogRow[]> names;

    internal HuntingLogIndex(IEnumerable<HuntingLogRow> rows)
    {
        names = rows.Where(r => !string.IsNullOrWhiteSpace(r.DisplayName) && !string.IsNullOrWhiteSpace(r.EnglishName))
            .GroupBy(r => Normalize(r.DisplayName), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
    }

    private static string[] Distinct(IEnumerable<string> names) => names.Where(n => !string.IsNullOrWhiteSpace(n))
        .Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    internal bool TryGet(string text, out HuntingLogTarget target, IReadOnlySet<uint>? activeEntries = null)
    {
        var normalized = Normalize(text);
        if (!names.TryGetValue(normalized, out var rows))
        {
            // Certain list layouts include the kill counter in the text node.
            var withoutCounter = Regex.Replace(normalized, @"\s+\d+\s*/\s*\d+$", string.Empty);
            if (withoutCounter == normalized || !names.TryGetValue(withoutCounter, out rows))
            {
                target = null!;
                return false;
            }
        }

        // Restrict identical display names to the currently selected class/GC
        // and rank. If the game changes its UI layout, fall back to the full
        // index without guessing which of several English names was selected.
        if (activeEntries != null)
        {
            var scoped = rows.Where(r => activeEntries.Contains(r.EntryId)).ToArray();
            if (scoped.Length != 0) rows = scoped;
        }

        target = new HuntingLogTarget(rows[0].DisplayName, Distinct(rows.Select(r => r.EnglishName)),
            Distinct(rows.SelectMany(r => r.Zones)), Distinct(rows.SelectMany(r => r.Locations)),
            rows.SelectMany(r => r.OfficialAreas ?? Array.Empty<HuntingLogArea>())
                .GroupBy(a => (a.ZoneId, a.LocationId)).Select(g => g.First()).ToArray());
        return true;
    }

    internal int Count => names.Count;
    internal static bool SameName(string a, string b) => string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);
    private static string Normalize(string text) => Regex.Replace(text.Normalize(NormalizationForm.FormC).Trim()
        .Replace('’', '\'').Replace('‘', '\'').Replace('–', '-').Replace('‑', '-'), @"\s+", " ");
}
