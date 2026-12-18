using Dalamud.Game;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using System.Collections.Generic;
using System.Threading;
using GameAction = Lumina.Excel.Sheets.Action;

namespace BeastieBuddy.Localization;

internal static class GameBlueMageNames
{
    internal static BlueMageNameIndex Build(IDataManager data, CancellationToken token)
    {
        var numbers = data.GetExcelSheet<AozActionTransient>(ClientLanguage.English);
        var aoz = data.GetExcelSheet<AozAction>();
        var english = data.GetExcelSheet<GameAction>(ClientLanguage.English);
        var german = data.GetExcelSheet<GameAction>(ClientLanguage.German);
        var rows = new List<BlueMageNameRow>();

        // AozActionTransient.Number is the number shown in the spellbook.
        // Its row key joins AozAction and that row references the actual
        // player Action. Enemy actions sharing an English name are irrelevant.
        foreach (var number in numbers)
        {
            token.ThrowIfCancellationRequested();
            if (number.Number == 0 || aoz.GetRowOrDefault(number.RowId) is not { } entry) continue;
            var id = entry.Action.RowId;
            if (id == 0 || english.GetRowOrDefault(id) is not { } en) continue;
            var de = german.GetRowOrDefault(id)?.Name.ExtractText() ?? string.Empty;
            rows.Add(new BlueMageNameRow(number.Number, id, en.Name.ExtractText(), de));
        }

        return new BlueMageNameIndex(rows);
    }
}
