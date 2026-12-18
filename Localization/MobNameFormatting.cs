using System;

namespace BeastieBuddy.Localization;

/// <summary>Recognizes grammatical markers in the German BNpcName sheet.</summary>
internal static class MobNameFormatting
{
    internal static bool RequiresEvaluation(string name) =>
        name.Contains("[a]", StringComparison.Ordinal) ||
        name.Contains("[p]", StringComparison.Ordinal) ||
        name.Contains("[t]", StringComparison.Ordinal);

    // The evaluator supplies the game's own inflected name, including the
    // adjective ending, without guessing gender or manually translating mobs.
    internal static string Resolve(string raw, Func<string> evaluate)
    {
        if (!RequiresEvaluation(raw)) return raw;
        var name = evaluate();
        return string.IsNullOrWhiteSpace(name) || RequiresEvaluation(name) ? raw : name;
    }
}
