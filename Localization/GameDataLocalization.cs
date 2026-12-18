using Dalamud.Game;
using Dalamud.Plugin.Services;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameAction = Lumina.Excel.Sheets.Action;

namespace BeastieBuddy.Localization;

/// <summary>Uses the installed client data. API and YAML names stay canonical and unchanged.</summary>
internal sealed class GameDataLocalization
{
    private readonly IDataManager dataManager;
    private readonly Task startup;
    private readonly CancellationToken lifetime;
    private readonly Lazy<Task<NameIndex>> mobs;
    private readonly Lazy<Task<NameIndex>> places;
    private readonly Lazy<Task<NameIndex>> duties;
    private readonly Lazy<Task<NameIndex>> actions;

    public GameDataLocalization(IDataManager dataManager, ISeStringEvaluator evaluator, Task startup, CancellationToken lifetime)
    {
        this.dataManager = dataManager;
        this.startup = startup;
        this.lifetime = lifetime;
        mobs = new(() => BuildAsync<BNpcName>(row => row.Singular.ExtractText(), row => GameMobName.Display(row, ClientLanguage.German, evaluator)));
        places = new(() => BuildAsync<PlaceName>(row => row.Name.ToString()));
        duties = new(() => BuildAsync<ContentFinderCondition>(row => row.Name.ToString()));
        actions = new(() => BuildAsync<GameAction>(row => row.Name.ToString()));
        // Avoid competing with the map/hunting-log builders at activation.
        _ = PrewarmAsync();
    }

    private async Task PrewarmAsync()
    {
        await startup.ConfigureAwait(false);
        if (lifetime.IsCancellationRequested) return;
        await mobs.Value.ConfigureAwait(false);
        if (!lifetime.IsCancellationRequested) await places.Value.ConfigureAwait(false);
    }

    private Task<NameIndex> BuildAsync<T>(Func<T, string> getName, Func<T, string>? getGermanName = null)
        where T : struct, IExcelRow<T> => Task.Run(async () =>
        {
            await startup.ConfigureAwait(false);
            return lifetime.IsCancellationRequested
                ? new NameIndex(Array.Empty<(string, string)>())
                : BuildIndex(getName, getGermanName);
        });

    private static NameIndex? Ready(Lazy<Task<NameIndex>> index)
    {
        var task = index.Value;
        return task.IsCompletedSuccessfully ? task.Result : null;
    }

    public string Mob(string english) => Loc.Language == ClientLanguage.German ? Ready(mobs)?.TranslateMob(english) ?? english : english;
    public string Place(string english) => Loc.Language == ClientLanguage.German ? Ready(places)?.Translate(english) ?? english : english;
    public string Location(string english)
    {
        var place = Place(english);
        return place == english ? Duty(english) : place;
    }
    public string Duty(string english) => Loc.Language == ClientLanguage.German ? Ready(duties)?.Translate(english) ?? english : english;
    public string Action(string english) => Loc.Language == ClientLanguage.German ? Ready(actions)?.Translate(english) ?? english : english;
    public bool MobMatches(string english, string query) => english.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        (Ready(mobs)?.Matches(english, query) ?? false);
    public bool ActionMatches(string english, string query) => english.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        (Ready(actions)?.Translate(english).Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

    public async Task<(string[] Queries, string? Fallback, bool Limited)> SearchQueriesAsync(string query, CancellationToken token)
    {
        var index = await mobs.Value.WaitAsync(token).ConfigureAwait(false);
        return index.SearchQueries(query);
    }

    private NameIndex BuildIndex<T>(Func<T, string> getName, Func<T, string>? getGermanName = null) where T : struct, IExcelRow<T>
    {
        try
        {
            var english = dataManager.GetExcelSheet<T>(ClientLanguage.English);
            var german = dataManager.GetExcelSheet<T>(ClientLanguage.German);
            var germanById = new Dictionary<uint, string>();
            foreach (var row in german)
            {
                lifetime.ThrowIfCancellationRequested();
                germanById[row.RowId] = (getGermanName ?? getName)(row);
            }
            // Include missing German rows as empty values: an ambiguous or incomplete join
            // must not accidentally pick another row's translation.
            return new NameIndex(english.Select(row =>
            {
                lifetime.ThrowIfCancellationRequested();
                return (getName(row), germanById.GetValueOrDefault(row.RowId, string.Empty));
            }));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            return new NameIndex(Array.Empty<(string, string)>());
        }
        catch (Exception ex)
        {
            if (!lifetime.IsCancellationRequested) Plugin.Log.Error(ex, $"Unable to localize {typeof(T).Name}; using English names.");
            return new NameIndex(Array.Empty<(string, string)>());
        }
    }
}
