using System;
using System.Collections.Generic;
using System.Linq;

namespace BeastieBuddy.Localization;

/// <summary>Joins already paired game-sheet names without guessing ambiguous translations.</summary>
internal sealed class NameIndex
{
    private readonly Dictionary<string, string> translations;
    private readonly (string English, string German)[] pairs;
    private readonly HashSet<string> englishNames;

    public NameIndex(IEnumerable<(string English, string German)> rows)
    {
        var all = rows.Where(p => !string.IsNullOrWhiteSpace(p.English)).ToArray();
        englishNames = new HashSet<string>(all.Select(p => p.English), StringComparer.OrdinalIgnoreCase);
        pairs = all.Where(p => !string.IsNullOrWhiteSpace(p.German)).Distinct().ToArray();
        translations = new(StringComparer.OrdinalIgnoreCase);
        foreach (var group in all.GroupBy(p => p.English, StringComparer.OrdinalIgnoreCase))
        {
            var names = group.Select(p => p.German).Distinct(StringComparer.Ordinal).ToArray();
            if (names.Length == 1 && !string.IsNullOrWhiteSpace(names[0]))
                translations[group.Key] = names[0];
        }
    }

    public string Translate(string english) => translations.TryGetValue(english, out var name) ? name : english;

    // The wiki sometimes appends this disambiguation suffix (e.g. "Cactuar (Enemy)").
    // It is not part of the in-game name; do not strip arbitrary parentheses.
    public string TranslateMob(string english)
    {
        if (englishNames.Contains(english)) return Translate(english);
        const string suffix = " (Enemy)";
        if (english.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            var name = english[..^suffix.Length];
            if (translations.TryGetValue(name, out var translated)) return translated;
        }
        return english;
    }

    public bool Matches(string english, string query) =>
        english.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        TranslateMob(english).Contains(query, StringComparison.OrdinalIgnoreCase);

    /// <summary>Plan English API queries; use untranslated input only when needed.</summary>
    public (string[] Queries, string? Fallback, bool Limited) SearchQueries(string query, int maxAdditional = 4)
    {
        query = query.Trim();
        if (query.Length == 0) return (Array.Empty<string>(), null, false);
        var exactEnglish = englishNames.Contains(query);
        var exactGerman = pairs.Where(p => string.Equals(p.German, query, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.English).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        // Prefer exact names. For an exact German-only name, an English partial
        // match should not force an unnecessary request with the German text.
        if (exactGerman.Length > 0)
        {
            var extras = exactGerman.Where(name => !string.Equals(name, query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
            if (extras.Length > maxAdditional) return (new[] { query }, null, true);
            if (exactEnglish || extras.Length == 0)
                return (extras.Prepend(query).ToArray(), null, false);
            return (extras, query, false);
        }
        if (exactEnglish) return (new[] { query }, null, false);

        // A literal English search already includes names containing the input,
        // so avoid expanding those into redundant full-name API requests.
        var rawEnglishMatch = englishNames.Any(name => name.Contains(query, StringComparison.OrdinalIgnoreCase));
        var translated = pairs.Where(p => p.German.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.English)
            .Where(name => !name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(maxAdditional + 1).ToArray();
        if (translated.Length > maxAdditional) return (new[] { query }, null, true);
        if (translated.Length == 0) return (new[] { query }, null, false);
        var ordered = translated.OrderBy(name => name, StringComparer.OrdinalIgnoreCase);
        return rawEnglishMatch ? (ordered.Prepend(query).ToArray(), null, false) : (ordered.ToArray(), query, false);
    }
}
