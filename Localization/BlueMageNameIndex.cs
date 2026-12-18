using System;
using System.Collections.Generic;
using System.Linq;

namespace BeastieBuddy.Localization;

/// <summary>A verified Blue Mage spellbook number, action row ID and localized names.</summary>
internal sealed record BlueMageNameRow(int Number, uint ActionId, string English, string German);

internal sealed class BlueMageNameIndex
{
    private readonly Dictionary<int, BlueMageNameRow> spells;

    internal BlueMageNameIndex(IEnumerable<BlueMageNameRow> rows)
    {
        // A spell number must identify exactly one action; never guess in a
        // malformed or changed sheet. Identical duplicate rows are harmless.
        spells = rows.Where(r => r.Number > 0 && r.ActionId != 0 && !string.IsNullOrWhiteSpace(r.English))
            .Distinct().GroupBy(r => r.Number).Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single());
    }

    internal bool TryGet(int number, string expectedEnglish, out BlueMageNameRow row)
    {
        // The YAML contains source/encounter information keyed by the spell
        // number. If it disagrees with the current game, avoid labeling an
        // unrelated encounter with another spell's localized name.
        if (spells.TryGetValue(number, out var match) &&
            string.Equals(expectedEnglish.Trim(), match.English.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            row = match;
            return true;
        }

        row = null!;
        return false;
    }

    internal string Display(int number, string english, bool german) =>
        german && TryGet(number, english, out var row) && !string.IsNullOrWhiteSpace(row.German)
            ? row.German.Trim() : english;

    internal bool Matches(int number, string english, string query) =>
        english.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        (TryGet(number, english, out var row) && row.German.Contains(query, StringComparison.OrdinalIgnoreCase));
}
