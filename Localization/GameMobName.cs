using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using System;
using System.Threading;

namespace BeastieBuddy.Localization;

/// <summary>Formats the installed game's names using its localized ObjStr rules.</summary>
internal static class GameMobName
{
    private static int reportedFailure;

    internal static string Display(BNpcName row, ClientLanguage language, ISeStringEvaluator evaluator)
    {
        var raw = row.Singular.ExtractText();
        if (language != ClientLanguage.German || !MobNameFormatting.RequiresEvaluation(raw)) return raw;

        try
        {
            // ObjStr resolves a BNpcName ID to the singular name as shown by
            // the game. It uses the official grammatical data, not a glossary.
            var result = MobNameFormatting.Resolve(raw, () =>
                evaluator.EvaluateObjStr(ObjectKind.BattleNpc, row.RowId, language));
            if (!MobNameFormatting.RequiresEvaluation(result)) return result;
            if (Interlocked.Exchange(ref reportedFailure, 1) == 0)
                Plugin.Log.Warning($"[Localization] Unresolved grammatical monster name for BNpcName {row.RowId}: '{raw}'.");
        }
        catch (Exception ex)
        {
            if (Interlocked.Exchange(ref reportedFailure, 1) == 0)
                Plugin.Log.Warning(ex, $"[Localization] Unable to evaluate grammatical monster name for BNpcName {row.RowId}.");
        }
        // Keep the original data when the formatter cannot resolve it.
        return raw;
    }
}
