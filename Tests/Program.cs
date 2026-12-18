using BeastieBuddy.Localization;
using BeastieBuddy.Data;
using BeastieBuddy.VfxSystem;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;

static void Assert(bool condition, string description)
{
    if (!condition) throw new Exception(description);
    Console.WriteLine("PASS: " + description);
}

// Illustrative fixture names only; production names are always read from Lumina.
var names = new NameIndex(new[]
{
    ("Monster A", "Monster Alpha"),
    ("Monster A", "Monster Alpha"),
    ("Monster B", "Monster Beta"),
    ("Ambiguous", "Name Eins"),
    ("Ambiguous", "Name Zwei"),
    ("Missing", ""),
    ("Incomplete", "Vorhanden"),
    ("Incomplete", ""),
    ("Same", "Same"),
    ("Creature C", "Breiter Test Eins"),
    ("Creature D", "Breiter Test Zwei"),
    ("Creature E", "Deep Rutsch Test"),
    ("Creature F", "Rutsch Test Zwei")
});
Assert(names.TranslateMob("MONSTER A") == "Monster Alpha", "case-insensitive English lookup; duplicate rows agree");
Assert(names.TranslateMob("Monster A (Enemy)") == "Monster Alpha", "known wiki disambiguation suffix");
Assert(names.TranslateMob("Monster A (Hard)") == "Monster A (Hard)", "arbitrary parenthetical suffix is not guessed");
Assert(names.TranslateMob("Ambiguous") == "Ambiguous", "ambiguous translation falls back to original");
Assert(names.TranslateMob("Missing") == "Missing", "missing translation falls back");
Assert(names.TranslateMob("Incomplete") == "Incomplete", "incomplete row join falls back");
Assert(names.TranslateMob("Wiki only") == "Wiki only", "unknown name falls back");
Assert(names.Matches("Monster A", "alpha") && names.Matches("Monster A", "monster a"), "German and English search");
var exact = names.SearchQueries("Monster Alpha");
Assert(!exact.Limited && exact.Queries.SequenceEqual(new[]{"Monster A"}) && exact.Fallback == "Monster Alpha", "exact German query uses the English name; original is fallback only");
var partial = names.SearchQueries("Beta");
Assert(!partial.Limited && partial.Queries.SequenceEqual(new[]{"Monster B"}) && partial.Fallback == "Beta", "narrow German substring search");
var englishPartial = names.SearchQueries("Monster");
Assert(englishPartial.Queries.SequenceEqual(new[]{"Monster"}) && !englishPartial.Limited, "do not expand English substring into redundant full-name requests");
var localizedPartial = names.SearchQueries("Rutsch");
Assert(localizedPartial.Queries.SequenceEqual(new[]{"Creature E", "Creature F"}) && localizedPartial.Fallback == "Rutsch", "German substring uses canonical queries and conditional fallback");
var english = names.SearchQueries("Monster A");
Assert(!english.Limited && english.Queries.SequenceEqual(new[]{"Monster A"}), "English exact search preserved");
var same = names.SearchQueries("Same");
Assert(!same.Limited && same.Queries.Length == 1, "no duplicate API requests");
var broad = names.SearchQueries("Breiter", 1);
Assert(broad.Limited && broad.Queries.SequenceEqual(new[]{"Breiter"}), "broad localized search is bounded");
Assert(names.SearchQueries("  ").Queries.Length == 0, "empty query does not request the API");
// The German sheet includes grammatical placeholders; the actual client
// displays a resolved name. Stub the official evaluator in this offline test.
var displayedSylvan = MobNameFormatting.Resolve("silvanisch[a] Schreierin", () => "Silvanische Schreierin");
Assert(displayedSylvan == "Silvanische Schreierin", "use the evaluated in-game German name, not the raw adjective marker");
Assert(MobNameFormatting.Resolve("Eques[p] der III. Kohorte", () => "Eques der III. Kohorte") == "Eques der III. Kohorte",
    "official evaluator also formats possessive placeholders");
Assert(MobNameFormatting.Resolve("Kaktuar", () => throw new Exception("unnecessary evaluation")) == "Kaktuar",
    "plain names are not evaluated unnecessarily");
Assert(MobNameFormatting.Resolve("silvanisch[a] Schreierin", () => "") == "silvanisch[a] Schreierin",
    "failed formatting retains original data instead of inventing a translation");
var sylvanNames = new NameIndex(new[] { ("sylvan scream", displayedSylvan) });
Assert(sylvanNames.TranslateMob("sylvan scream") == "Silvanische Schreierin" &&
    sylvanNames.SearchQueries("Silvanische Schreierin").Queries.SequenceEqual(new[]{"sylvan scream"}),
    "search and display share the same evaluated German monster name");
// Water Cannon has several English action rows. Only the learnable BLU
// action (11385) is the correct source of the German spellbook display name.
var sharedActionNames = new NameIndex(new[] { ("Water Cannon", "Wasserkanone"), ("Water Cannon", "Wasserschuss") });
Assert(sharedActionNames.Translate("Water Cannon") == "Water Cannon", "general action-name lookup intentionally avoids ambiguous translations");
var blueNames = new BlueMageNameIndex(new[] {new BlueMageNameRow(1,11385,"Water Cannon","Wasserkanone")});
Assert(blueNames.TryGet(1,"Water Cannon",out var waterCannon) && waterCannon.ActionId == 11385 &&
    blueNames.Display(1,"Water Cannon",true) == "Wasserkanone", "Blue Mage spell 1 uses the official player action ID");
Assert(blueNames.Display(1,"Water Cannon",false) == "Water Cannon" &&
    blueNames.Matches(1,"Water Cannon","Wasserkanone") && blueNames.Matches(1,"Water Cannon","Water Cannon"),
    "Blue Mage name supports both language display and bilingual search");
Assert(blueNames.Display(2,"Water Cannon",true) == "Water Cannon" &&
    blueNames.Display(1,"Wrong spell",true) == "Wrong spell", "incorrect spell numbers or stale YAML names never pick another spell's translation");
var conflictingBlueNames = new BlueMageNameIndex(new[] {
    new BlueMageNameRow(1,11385,"Water Cannon","Wasserkanone"),
    new BlueMageNameRow(1,39549,"Water Cannon","Wasserschuss")
});
Assert(!conflictingBlueNames.TryGet(1,"Water Cannon",out _), "ambiguous spell-number rows are not guessed");
Assert(LanguageSelection.Resolve(LanguagePreference.Automatic, true) == LanguagePreference.German, "automatic German client");
Assert(LanguageSelection.Resolve(LanguagePreference.Automatic, false) == LanguagePreference.English, "automatic fallback for other clients");
Assert(LanguageSelection.Resolve(LanguagePreference.English, true) == LanguagePreference.English, "English manual override");
Assert(LanguageSelection.Resolve(LanguagePreference.German, false) == LanguagePreference.German, "German manual override");
Assert(LanguageSelection.Resolve((LanguagePreference)999, true) == LanguagePreference.German, "invalid saved preference falls back to automatic");
using var stream = typeof(Program).Assembly.GetManifestResourceStream("Localization.Tests.de.json")
    ?? throw new Exception("German resource missing");
var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
foreach (var entry in texts)
{
    var expected = Regex.Matches(entry.Key, @"\{\d+(?::[^}]+)?\}").Select(m => m.Value).Order().ToArray();
    var translated = Regex.Matches(entry.Value, @"\{\d+(?::[^}]+)?\}").Select(m => m.Value).Order().ToArray();
    if (!expected.SequenceEqual(translated)) throw new Exception("Format mismatch: " + entry.Key);
    if (string.IsNullOrWhiteSpace(entry.Value)) throw new Exception("Empty translation: " + entry.Key);
}
Assert(texts.TryGetValue("Opens the BeastieBuddy configuration window.", out var configHelp) &&
    configHelp == "Öffnet die Einstellungen von BeastieBuddy.", "configuration command help has a German translation");
Assert(texts.Count > 100, $"German resource has {texts.Count} nonempty entries with matching format placeholders");

Assert(texts.TryGetValue("Remove VFX marker", out var clearLabel) && clearLabel == "VFX-Marker entfernen" &&
    texts.ContainsKey("Removes the current VFX marker without disabling VFX markers.") &&
    texts.ContainsKey("VFX marker cleared."), "VFX clear button, command help and feedback are translated");

// These are data-only tests; no native VFX functions are invoked.
var vfxQueue = new VfxActionQueue();
var firstMarker = Guid.NewGuid();
var nextMarker = Guid.NewGuid();
AddQueueAction pendingMarker = new(firstMarker, "test", Vector3.Zero, Quaternion.Identity);
vfxQueue.Enqueue(pendingMarker);
vfxQueue.ReplaceWithRemovals(Array.Empty<Guid>());
Assert(!vfxQueue.TryDequeue(out _), "clearing a pending marker cancels the queued spawn");
vfxQueue.Enqueue(pendingMarker);
vfxQueue.ReplaceWithRemovals(new[] { firstMarker });
Assert(vfxQueue.TryDequeue(out var removal) && removal is RemoveQueueAction r1 && r1.Id == firstMarker &&
    !vfxQueue.TryDequeue(out _), "clearing an already spawned marker removes it and discards queued spawns");
vfxQueue.Enqueue(new RemoveRawQueueAction(123));
vfxQueue.Enqueue(new RemoveQueueAction(firstMarker));
vfxQueue.Enqueue(pendingMarker);
vfxQueue.ReplaceWithRemovals(new[] { firstMarker });
vfxQueue.ReplaceWithRemovals(new[] { firstMarker });
Assert(vfxQueue.TryDequeue(out var rawRemoval) && rawRemoval is RemoveRawQueueAction raw && raw.Pointer == 123 &&
    vfxQueue.TryDequeue(out var idRemoval) && idRemoval is RemoveQueueAction r2 && r2.Id == firstMarker &&
    !vfxQueue.TryDequeue(out _), "repeated clearing preserves detached native removals without duplicate ID removals");
vfxQueue.ReplaceWithRemovals(new[] { firstMarker });
vfxQueue.Enqueue(new AddQueueAction(nextMarker, "test", Vector3.Zero, Quaternion.Identity));
Assert(vfxQueue.TryDequeue(out var oldRemoval) && oldRemoval is RemoveQueueAction r3 && r3.Id == firstMarker &&
    vfxQueue.TryDequeue(out var nextSpawn) && nextSpawn is AddQueueAction nextVfx && nextVfx.Id == nextMarker &&
    !vfxQueue.TryDequeue(out _), "selecting a new marker after clearing is still possible");

// Startup must not block the caller and must publish the map before the
// dependent hunting-log index. Tests use controllable fake data builders.
var enteredMap = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var allowMap = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var enteredLog = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var allowLog = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
using (var startup = new IndexStartup<string, string>(token =>
{
    enteredMap.TrySetResult();
    allowMap.Task.Wait(token);
    return "maps";
}, (maps, token) =>
{
    enteredLog.TrySetResult();
    allowLog.Task.Wait(token);
    return maps + " + hunting log";
}, (_, ex) => throw new Exception("Unexpected initialization failure", ex)))
{
    await enteredMap.Task.WaitAsync(TimeSpan.FromSeconds(5));
    Assert(IndexStartup<string, string>.Ready(startup.Maps) == null &&
        !enteredLog.Task.IsCompleted, "map initialization is nonblocking and hunting log waits for verified maps");
    allowMap.SetResult();
    await enteredLog.Task.WaitAsync(TimeSpan.FromSeconds(5));
    Assert(IndexStartup<string, string>.Ready(startup.Maps) == "maps" &&
        IndexStartup<string, string>.Ready(startup.HuntingLog) == null,
        "map data is available before the dependent hunting log has finished");
    allowLog.SetResult();
    Assert(await startup.HuntingLog.WaitAsync(TimeSpan.FromSeconds(5)) == "maps + hunting log",
        "completed hunting log uses the same published map index");
}
var deferredEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
using (var deferred = new IndexStartup<string, string>(_ =>
{
    deferredEntered.TrySetResult();
    return "maps";
}, (maps, _) => maps + " + log", (_, ex) => throw new Exception("Unexpected initialization failure", ex),
    deferStart:true))
{
    var premature = await Task.WhenAny(deferredEntered.Task, Task.Delay(50));
    Assert(premature != deferredEntered.Task && IndexStartup<string, string>.Ready(deferred.Maps) == null,
        "deferred startup cannot begin heavy data work during synchronous plugin construction");
    deferred.Start();
    await deferredEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
    Assert(await deferred.HuntingLog.WaitAsync(TimeSpan.FromSeconds(5)) == "maps + log",
        "starting deferred initialization releases the ordered background loaders");
}
var neverStarted = new IndexStartup<string, string>(_ => throw new Exception("Disposed deferred startup must not run"),
    (_, _) => throw new Exception("Disposed deferred startup must not load log"),
    (_, ex) => throw new Exception("Cancellation is not a failure", ex), deferStart:true);
neverStarted.Dispose();
neverStarted.Start();
Assert(await neverStarted.Maps.WaitAsync(TimeSpan.FromSeconds(5)) == null &&
    await neverStarted.HuntingLog.WaitAsync(TimeSpan.FromSeconds(5)) == null,
    "unloading before deferred initialization starts cancels both loaders");
var cancelEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var neverFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var canceledStartup = new IndexStartup<string, string>(token =>
{
    cancelEntered.TrySetResult();
    neverFinish.Task.Wait(token);
    return "should not publish";
}, (_, _) => throw new Exception("Canceled maps must not initialize the hunting log"),
    (_, ex) => throw new Exception("Cancellation is not a failure", ex));
await cancelEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
canceledStartup.Dispose();
Assert(await canceledStartup.Maps.WaitAsync(TimeSpan.FromSeconds(5)) == null &&
    await canceledStartup.HuntingLog.WaitAsync(TimeSpan.FromSeconds(5)) == null,
    "unloading during map initialization cancels work and does not publish partial data");
var logEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var canceledLogStartup = new IndexStartup<string, string>(_ => "maps", (maps, token) =>
{
    logEntered.TrySetResult();
    neverFinish.Task.Wait(token);
    return "should not publish";
}, (_, ex) => throw new Exception("Cancellation is not a failure", ex));
await logEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
canceledLogStartup.Dispose();
Assert(await canceledLogStartup.HuntingLog.WaitAsync(TimeSpan.FromSeconds(5)) == null,
    "unloading during hunting log initialization prevents publishing a late index");
var startupErrors = new List<string>();
using (var failedStartup = new IndexStartup<string, string>(_ => throw new InvalidOperationException("test failure"),
    (_, _) => throw new Exception("Failed maps must not initialize hunting log"), (name, _) => startupErrors.Add(name)))
{
    Assert(await failedStartup.Maps.WaitAsync(TimeSpan.FromSeconds(5)) == null &&
        await failedStartup.HuntingLog.WaitAsync(TimeSpan.FromSeconds(5)) == null &&
        startupErrors.SequenceEqual(new[]{"Map"}), "map initialization errors are reported without blocking or guessing a map");
}

// The two searches share an in-flight call even if the first UI waiter cancels.
var now = DateTimeOffset.UtcNow;
var cache = new SearchRequestCache<string>(TimeSpan.FromSeconds(30), 2, () => now);
var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
int calls = 0;
Task<string?> Fetch()
{
    calls++;
    return pending.Task;
}
using var canceled = new CancellationTokenSource();
var first = cache.GetAsync("Bomb", Fetch, canceled.Token);
var second = cache.GetAsync("bomb ", Fetch, CancellationToken.None);
canceled.Cancel();
try { await first; throw new Exception("Canceled waiter unexpectedly succeeded"); }
catch (OperationCanceledException) { }
Assert(calls == 1, "identical in-flight requests share one HTTP call despite cancellation");
pending.SetResult("result");
Assert(await second == "result", "remaining waiter receives the shared response");
Assert(await cache.GetAsync("BOMB", Fetch, CancellationToken.None) == "result" && calls == 1, "successful response reused from short-lived cache");
now += TimeSpan.FromSeconds(31);
Assert(await cache.GetAsync("bomb", Fetch, CancellationToken.None) == "result" && calls == 2, "expired result triggers fresh request");
int failures = 0;
Task<string?> Fail() { failures++; return Task.FromResult<string?>(null); }
await cache.GetAsync("missing", Fail, CancellationToken.None);
await cache.GetAsync("missing", Fail, CancellationToken.None);
Assert(failures == 2, "failed requests are not cached");
await cache.GetAsync("new1", () => Task.FromResult<string?>("1"), CancellationToken.None);
now += TimeSpan.FromSeconds(1);
await cache.GetAsync("new2", () => Task.FromResult<string?>("2"), CancellationToken.None);
await cache.GetAsync("bomb", Fetch, CancellationToken.None);
Assert(calls == 3, "completed cache has a bounded entry count");

// Western Thanalan uses the actual public game-sheet IDs; other IDs are
// synthetic fixtures to check the alias/ambiguity rules independently of FFXIV.
var westernThanalan = new MapTarget(140, 20);
var alternate = new MapTarget(9001, 9002);
var secondary = new MapTarget(140, 9003);
var mapIndex = new MapLocationIndex(
    new[]{westernThanalan, alternate, secondary},
    new[]{westernThanalan, alternate},
    new[]{westernThanalan, alternate, secondary},
    new[]{
        new MapAlias("Western Thanalan", westernThanalan, 4),
        new MapAlias("Westliches Thanalan", westernThanalan, 4),
        new MapAlias("Western Thanalan", secondary, 1),
        new MapAlias("Explorer’s Camp", alternate, 4),
        new MapAlias("Ambiguous", westernThanalan, 4),
        new MapAlias("Ambiguous", alternate, 4)
    });
Assert(mapIndex.TryResolve("Western Thanalan", 0, 0, out var mapTarget) && mapTarget == westernThanalan, "English API zone resolves to verified territory and map IDs");
Assert(mapIndex.TryResolve("Westliches Thanalan", 0, 0, out mapTarget) && mapTarget == westernThanalan, "German place alias resolves to the same map IDs");
Assert(mapIndex.TryResolve("  WESTERN THANALAN  ", 0, 0, out mapTarget) && mapTarget == westernThanalan, "zone lookup ignores surrounding whitespace and case");
Assert(mapIndex.TryResolve("Explorer's Camp", 0, 0, out mapTarget) && mapTarget == alternate, "smart versus ASCII apostrophes normalize");
Assert(!mapIndex.TryResolve("Ambiguous", 0, 0, out _), "ambiguous aliases do not place a flag on the wrong map");
Assert(!mapIndex.TryResolve("Unknown Zone", 0, 0, out _), "unknown zone does not guess an ID");
Assert(mapIndex.TryResolve("Different display name", 140, 20, out mapTarget) && mapTarget == westernThanalan, "verified API ID pair takes precedence over display name");
Assert(mapIndex.TryResolve("Unknown", 140, 0, out mapTarget) && mapTarget == westernThanalan, "territory-only ID resolves its primary map");
Assert(mapIndex.TryResolve("Unknown", 0, 9003, out mapTarget) && mapTarget == secondary, "map-only ID resolves its associated territory");
Assert(!mapIndex.TryResolve("Western Thanalan", 140, 9002, out _), "inconsistent API IDs are rejected rather than overwritten");
Assert(MapLocationIndex.HasCoordinates(23.4f, 20.1f), "valid spawn coordinates allow a flag");
Assert(!MapLocationIndex.HasCoordinates(0, 0) && !MapLocationIndex.HasCoordinates(float.NaN, 20), "absent or invalid coordinates do not place a flag");

// Fixture relationships represent open-world maps, shared territory variants,
// a multi-floor duty and its hard version. No game installation is required.
var catalog = MapLocationCatalog.Build(
    new[] {
        new MapRow(20, 140, 42, 0), new MapRow(21, 140, 42, 43),
        new MapRow(48, 1040, 59, 599), new MapRow(54, 1040, 59, 600),
        new MapRow(137, 350, 484, 599), new MapRow(138, 350, 484, 600),
        new MapRow(500, 999, 59, 599)
    },
    new[] {
        new TerritoryRow(140, 20, 42, 24, true), new TerritoryRow(141, 20, 42, 24, true),
        new TerritoryRow(1040, 48, 59, 24, true), new TerritoryRow(350, 137, 59, 24, true),
        new TerritoryRow(999, 500, 59, 24, false)
    },
    new MapLanguage(new() {
        [42] = new[]{"Western Thanalan", "western Thanalan"}, [43] = new[]{"Camp"},
        [24] = new[]{"Thanalan"}, [59] = new[]{"Haukke Manor"},
        [484] = new[]{"Haukke Manor (Hard)"}, [599] = new[]{"Ground Floor"}, [600] = new[]{"Second Floor"}
    }, new() { new DutyRow(1040, "Haukke Manor", "", 2, 6), new DutyRow(350, "Haukke Manor (Hard)", "", 2, 18) }),
    new MapLanguage(new() {
        [42] = new[]{"Westliches Thanalan"}, [43] = new[]{"Lager"},
        [24] = new[]{"Thanalan"}, [59] = new[]{"Haukke-Herrenhaus"},
        [484] = new[]{"Haukke-Herrenhaus (schwer)"}, [599] = new[]{"Erdgeschoss"}, [600] = new[]{"Obergeschoss"}
    }, new() { new DutyRow(1040, "Haukke-Herrenhaus", "", 2, 6), new DutyRow(350, "Haukke-Herrenhaus (schwer)", "", 2, 18) }));

Assert(catalog.TryResolve("Western Thanalan", 0, 0, out mapTarget) && mapTarget == westernThanalan, "world map selects canonical territory and primary map");
Assert(catalog.TryResolve("Western Thanalan (Zone)", 0, 0, out mapTarget) && mapTarget == westernThanalan, "known wiki zone suffix resolves");
Assert(catalog.TryResolve("Western   Thanalan", 0, 0, out mapTarget) && mapTarget == westernThanalan, "repeated whitespace normalizes");
Assert(catalog.TryResolve("Westliches Thanalan", 141, 0, out mapTarget) && mapTarget == new MapTarget(141, 20), "explicit shared territory ID remains authoritative");
Assert(catalog.TryResolve("Western Thanalan - Camp", 140, 0, out mapTarget) && mapTarget == new MapTarget(140, 21), "territory-only ID combines with named submap");
Assert(!catalog.TryResolve("Thanalan", 0, 0, out _), "a region alone does not identify a map");
Assert(!catalog.TryResolve("Haukke Manor", 0, 0, out _) && catalog.GetCandidates("Haukke Manor").Count == 2, "unspecified multi-floor duty remains ambiguous");
Assert(catalog.FindDungeon("Haukke Manor") is { TerritoryId:1040, GermanName:"Haukke-Herrenhaus" },
    "an official multi-floor dungeon is recognized for chat even when a map floor cannot be selected");
Assert(catalog.FindDungeon("Haukke-Herrenhaus (schwer): Obergeschoss") is { TerritoryId:350, GermanName:"Haukke-Herrenhaus (schwer)" },
    "German qualified hard-mode floor reports the exact official dungeon title");
Assert(catalog.FindDungeon("Western Thanalan") == null && catalog.FindDungeon("Unknown Zone") == null,
    "world and unknown locations are not classified as dungeons just because coordinates are absent");
Assert(catalog.FindDungeon("Haukke Manor", 140, 48) == null && catalog.FindDungeon("Ground Floor") == null,
    "conflicting IDs and a floor shared between distinct dungeons do not guess a dungeon");
Assert(!catalog.TryResolve("Haukke Manor", 1040, 0, out _), "territory ID does not resolve an unspecified multi-floor duty");
Assert(!catalog.TryResolve("Unknown Floor", 1040, 0, out _), "unknown name plus multi-floor duty ID does not guess primary floor");
Assert(catalog.TryResolve("Haukke Manor – Second Floor", 0, 0, out mapTarget) && mapTarget == new MapTarget(1040, 54), "qualified dungeon floor and Unicode dash resolve");
Assert(catalog.TryResolve("Haukke-Herrenhaus (schwer): Obergeschoss", 0, 0, out mapTarget) && mapTarget == new MapTarget(350, 138), "German hard-mode floor has its own IDs");
Assert(catalog.TryResolve("Haukke Manor (Hard) (Ground Floor)", 0, 0, out mapTarget) && mapTarget == new MapTarget(350, 137), "hard mode suffix is preserved");
Assert(!catalog.TryResolve("Western Thanalan (Hard)", 0, 0, out _), "arbitrary difficulty suffix is never removed");
Assert(!catalog.TryResolve("Ground Floor", 0, 0, out _), "unqualified floor shared between duties is ambiguous");
Assert(!catalog.TryResolve("Haukke Manor - Second Floor", 350, 0, out _), "conflicting territory and named map are rejected");
Assert(!catalog.TryAddOverride("Western Thanalan", new MapTarget(350, 137)), "custom alias cannot overwrite an unambiguous official map");
Assert(!catalog.TryAddOverride("Unknown Wiki Name", new MapTarget(9999, 9999)), "manual entry must use a valid game ID pair");
Assert(!catalog.TryAddOverride("Haukke Manor", westernThanalan), "ambiguous alias must select one of its existing candidates");
Assert(catalog.TryAddOverride("Haukke Manor: Wiki second floor", new MapTarget(1040, 54)) &&
       catalog.TryResolve("Haukke Manor: Wiki second floor", 0, 0, out mapTarget) && mapTarget == new MapTarget(1040, 54),
    "validated missing wiki alias can be added");
Assert(catalog.TryAddOverride("Haukke Manor", new MapTarget(1040, 48)) &&
       catalog.TryResolve("Haukke Manor", 0, 0, out mapTarget) && mapTarget == new MapTarget(1040, 48),
    "explicit local override can select an ambiguous candidate");
Assert(catalog.TryResolve("Haukke Manor", 1040, 54, out mapTarget) && mapTarget == new MapTarget(1040, 54),
    "explicit valid source IDs take precedence over local override");
var aliasJson = JsonSerializer.Serialize(new Dictionary<string, MapTarget>{{"Wiki alias", westernThanalan}});
Assert(JsonSerializer.Deserialize<Dictionary<string, MapTarget>>(aliasJson)!["Wiki alias"] == westernThanalan,
    "manual alias JSON round-trips the territory and map IDs");

var shared = MapLocationCatalog.Build(
    new[] {
        new MapRow(10, 1, 100, 0, "trial/00"),
        new MapRow(20, 9, 200, 201, "dungeon/01"),
        new MapRow(21, 9, 200, 202, "dungeon/02"),
        new MapRow(22, 9, 200, 203, "other/01")
    },
    new[] {
        new TerritoryRow(1, 10, 100, 0, true), new TerritoryRow(2, 10, 100, 0, true),
        new TerritoryRow(3, 20, 200, 0, true), new TerritoryRow(9, 0, 0, 0, false)
    },
    new MapLanguage(new() {
        [100] = new[]{"Shared Arena"}, [200] = new[]{"Legacy Dungeon"},
        [201] = new[]{"Floor One"}, [202] = new[]{"Floor Two"}, [203] = new[]{"Other Map"}
    }, new() { new DutyRow(1, "Arena (Hard)", "", 4, 101), new DutyRow(2, "Arena (Extreme)", "", 4, 102), new DutyRow(3, "Legacy Dungeon", "", 2, 103) }));
Assert(shared.TryResolve("Arena (Hard)", 0, 0, out mapTarget) && mapTarget == new MapTarget(1, 10),
    "shared duty map keeps hard territory ID");
Assert(shared.TryResolve("Arena (Extreme)", 0, 10, out mapTarget) && mapTarget == new MapTarget(2, 10),
    "map-only ID plus a specific duty name selects its territory");
Assert(!shared.TryResolve("Unknown", 0, 10, out _), "map-only ID shared by multiple duties is ambiguous");
Assert(!shared.TryResolve("Shared Arena", 0, 0, out _), "shared arena name does not select a difficulty");
Assert(shared.FindDungeon("Arena (Hard)") == null && shared.FindDungeon("Arena (Extreme)") == null,
    "a trial is not classified as a dungeon even with a verified territory");
Assert(texts.TryGetValue("Click to show the dungeon in chat.", out var dungeonHint) &&
    dungeonHint == "Klicken, um den Dungeon im Chat anzuzeigen.", "monster search dungeon tooltip is localized");
Assert(shared.TryResolve("Legacy Dungeon: Floor Two", 0, 0, out mapTarget) && mapTarget == new MapTarget(3, 21),
    "obsolete map owner is re-associated with the unique active dungeon");
Assert(!shared.TryResolve("Legacy Dungeon", 0, 0, out _) &&
       !shared.TryResolve("Legacy Dungeon: Other Map", 0, 0, out _),
    "recovered dungeon floors remain ambiguous unless specified, unrelated map excluded");

// Old Diadem battle variants are still active in the sheets. Only the
// gathering instances can be used to navigate modern Diadem spawn points.
var diadem = MapLocationCatalog.Build(
    new[] { new MapRow(275, 514, 1647, 0), new MapRow(584, 901, 1647, 0) },
    new[] {
        new TerritoryRow(514, 275, 1647, 0, true),
        new TerritoryRow(901, 584, 1647, 0, true),
        new TerritoryRow(929, 584, 1647, 0, true),
        new TerritoryRow(939, 584, 1647, 0, true),
        new TerritoryRow(999, 584, 1647, 0, false)
    },
    new MapLanguage(new() { [1647] = new[]{"The Diadem", "Diadem"} }, new() {
        new DutyRow(514, "the Diadem", "", 23, 132),
        new DutyRow(901, "the Diadem", "", 16, 722),
        new DutyRow(929, "the Diadem", "", 16, 742),
        new DutyRow(939, "the Diadem", "", 16, 753),
        new DutyRow(999, "the Diadem", "", 16, 999)
    }),
    new MapLanguage(new() { [1647] = new[]{"Das Diadem"} }, new() {
        new DutyRow(514, "Das Diadem", "", 23, 132),
        new DutyRow(901, "Das Diadem - Erschließung", "", 16, 722)
    }));
Assert(new[]{"The Diadem", "Diadem", "Das Diadem", "Das Diadem - Erschließung", "The Diadem (Zone)"}
    .All(diadem.IsDiademLocation) && !diadem.IsDiademLocation("Western Thanalan"),
    "English and German Diadem aliases including wiki zone suffix identify the gathering location");
Assert(diadem.GetCandidates("The Diadem").SequenceEqual(new[]{
    new MapTarget(901,584),new MapTarget(929,584),new MapTarget(939,584)}),
    "only active current gathering territories are candidates for the Diadem");
Assert(new uint[]{901,929,939}.All(t => diadem.TryResolveDiadem(t,out var target) && target == new MapTarget(t,584)),
    "every current Diadem instance uses the player's live territory and shared verified map");
Assert(new uint[]{0,140,514,999}.All(t => !diadem.TryResolveDiadem(t,out _)),
    "outside, legacy and inactive territories never yield a Diadem marker");
Assert(!diadem.TryResolve("The Diadem",0,0,out _) && !diadem.TryResolve("Das Diadem",0,584,out _),
    "ambiguous Diadem results without a territory never guess an instance");
Assert(!diadem.TryResolve("The Diadem",514,275,out _) && !diadem.TryResolve("The Diadem",901,275,out _) &&
    diadem.TryResolve("The Diadem",929,0,out mapTarget) && mapTarget == new MapTarget(929,584),
    "Diadem resolution rejects outdated IDs and mismatched maps");
Assert(!diadem.TryAddOverride("The Diadem",new MapTarget(514,275)) &&
    !diadem.TryAddOverride("Das Diadem (Zone)",new MapTarget(901,584)),
    "even custom aliases cannot pin the Diadem to a single territory");
Assert(diadem.FindDungeon("The Diadem") == null, "Diadem gathering instances never use ordinary dungeon chat handling");
Assert(texts.TryGetValue("{0} is in the Diadem. Speak with Aurvael in the Firmament (X: 10.8, Y: 14.0). Gatherer level 10 required.", out var diademMessage) &&
    diademMessage.Contains("Aurvael") && diademMessage.Contains("Himmelsstadt") && diademMessage.Contains("Stufe 10") &&
    texts.ContainsKey("Click to show the Diadem entrance in chat."), "localized Diadem entrance chat and hint");

// Native hunting-log selections use exact localized BNpcName joins. These
// four small fixtures reproduce the public game-sheet relationships in the
// German Grand Company log, including a dungeon whose API has no coordinates.
var huntingLog = new HuntingLogIndex(new[] {
    new HuntingLogRow("Amalj'aa-Speerwerfer", "Amalj'aa javelinier", new[]{"Eastern Thanalan"}, new[]{"Sandgate"}),
    new HuntingLogRow("Krakeeler-Imp", "heckler imp", new[]{"Eastern Thanalan"}, new[]{"Halatali"}),
    new HuntingLogRow("Granit-Mantis", "scythe mantis", new[]{"Eastern Thanalan"}, new[]{"Halatali"}),
    new HuntingLogRow("Kolosseum-Python", "Coliseum python", new[]{"Eastern Thanalan"}, new[]{"Halatali"}),
    new HuntingLogRow("Amalj'aa-Speerwerfer", "Amalj'aa javelinier", new[]{"Eastern Thanalan"}, new[]{"Sandgate"}),
    new HuntingLogRow("Mehrdeutig", "Enemy A", new[]{"Western Thanalan"}, Array.Empty<string>()),
    new HuntingLogRow("Mehrdeutig", "Enemy B", new[]{"Western Thanalan"}, Array.Empty<string>())
});
Assert(huntingLog.Count == 5 && huntingLog.TryGet("Amalj’aa-Speerwerfer", out var hunt) &&
    hunt.EnglishNames.SequenceEqual(new[]{"Amalj'aa javelinier"}), "German native name identifies exact English BNpcName, deduplicated");
Assert(!huntingLog.TryGet("Amalj'aa", out _) && !huntingLog.TryGet("Rang 1", out _) &&
    !huntingLog.TryGet("Alle anzeigen", out _), "partial names and native non-monster controls are not clickable");
Assert(huntingLog.TryGet("Amalj'aa-Speerwerfer 0/3", out _) &&
    !huntingLog.TryGet("Rang 1 0/3", out _), "a trailing kill counter can be removed only from a known enemy label");
Assert(huntingLog.TryGet("Krakeeler-Imp", out var imp) && imp.EnglishNames.Single() == "heckler imp", "native German dungeon enemy maps to English");
Assert(huntingLog.TryGet("Granit-Mantis", out var mantis) && mantis.EnglishNames.Single() == "scythe mantis", "native German mantis name uses the game row");
Assert(huntingLog.TryGet("Kolosseum-Python", out var python) && python.EnglishNames.Single() == "Coliseum python", "native German python name uses the game row");
huntingLog.TryGet("Amalj'aa-Speerwerfer", out hunt);
var logArea = new MobData{Name="Amalj'aa Javelinier",Zone="Eastern Thanalan",X=19,Y=27};
var unrelated = new MobData{Name="Amalj'aa Javelinier Elite",Zone="Eastern Thanalan",X=12,Y=15};
var otherZone = new MobData{Name="Amalj'aa Javelinier",Zone="Western Thanalan",X=5,Y=5};
Assert(hunt.Matches(logArea) && !hunt.Matches(unrelated) && hunt.Matches(new MobData{Name="Amalj'aa Javelinier (Enemy)"}), "only exact monster names accepted, including explicit wiki suffix");
Assert(ReferenceEquals(hunt.ChooseLocation(new[]{logArea, unrelated, otherZone}, HuntingLogIndex.SameName), logArea),
    "automatic selection prioritizes the official hunting-log area");
Assert(hunt.ChooseLocation(new[]{otherZone}, HuntingLogIndex.SameName) == null, "wrong region does not trigger a map action");
Assert(hunt.ChooseLocation(new[]{logArea,new MobData{Name=logArea.Name,Zone=logArea.Zone,X=22,Y=24}}, HuntingLogIndex.SameName) == null,
    "multiple clusters in the required area prompt for a selection");
var missingCoordinates = new MobData{Name="Heckler Imp",Zone="Halatali"};
Assert(ReferenceEquals(imp.ChooseLocation(new[]{missingCoordinates},HuntingLogIndex.SameName),missingCoordinates) &&
    !MapLocationIndex.HasCoordinates(missingCoordinates.X,missingCoordinates.Y), "dungeon without coordinates uses the existing no-coordinate handling");
Assert(huntingLog.TryGet("Mehrdeutig",out var ambiguousHunt) && ambiguousHunt.EnglishNames.Length == 2 &&
    ambiguousHunt.ChooseLocation(new[]{new MobData{Name="Enemy A",Zone="Western Thanalan",X=5,Y=5}},HuntingLogIndex.SameName) == null,
    "ambiguous translated native name never auto-selects an enemy");
Assert(ReferenceEquals(imp.ChooseLocation(new[]{missingCoordinates,new MobData{Name="Heckler Imp",Zone="Eastern Thanalan",X=7,Y=8}},
    HuntingLogIndex.SameName),missingCoordinates), "specific dungeon location has priority over the broad territory");

var click = new HuntingLogClickGesture();
var clickKey = new HuntingLogClickKey(123, "Krakeeler-Imp", 10001);
click.Begin(clickKey, 100, 100);
Assert(click.End(clickKey, 101, 100), "left press and release on the same native monster select it");
Assert(!click.End(clickKey, 101, 100), "a repeated release cannot select a monster");
click.Begin(null, 100, 100);
Assert(!click.End(clickKey, 100, 100), "click begun outside a monster cannot select on release");
click.Begin(clickKey, 100, 100);
Assert(!click.End(clickKey with { Page = 20001 }, 100, 100), "a page change prevents recycled rows from being selected");
click.Begin(clickKey, 100, 100);
Assert(!click.End(clickKey with { Name = "Another monster" }, 100, 100), "a changed monster name does not select on release");
click.Begin(clickKey, 100, 100);
Assert(!click.End(clickKey with { Node = 456 }, 100, 100), "a changed live node cannot select a different row");
click.Begin(clickKey, 100, 100);
click.Move(120, 100);
Assert(!click.End(clickKey, 100, 100), "dragging away and back is not a native monster click");
click.Begin(clickKey, 100, 100);
click.Cancel();
Assert(!click.End(clickKey, 100, 100), "closing or disabling the log cancels a pending click");

// Navigation covers all classes/companies, and uses the game-provided paired
// zone/location rows to mark an approximate area or identify a dungeon in chat.
var easternThanalan = new MapTarget(145, 22);
var sandgate = HuntingLogNavigation.BuildArea(44, 251, "Eastern Thanalan", "Sandgate",
    "Östliches Thanalan", "Sandtor", easternThanalan, 100,
    new[]{new HuntingLogMarker(251,"Sandgate",0,0,740,1403)}, new[]{"Halatali"});
var halatali = HuntingLogNavigation.BuildArea(44, 49, "Eastern Thanalan", "Halatali",
    "Östliches Thanalan", "Halatali", easternThanalan, 100,
    new[]{new HuntingLogMarker(999,"Halatali",60414,0,685,1453),
        new HuntingLogMarker(49,"Halatali",0,0,100,100)}, new[]{"Halatali"});
Assert(sandgate.Points.Length == 1 && !sandgate.IsDungeon &&
    Math.Abs(sandgate.Points[0].X-15.8f)<0.001f, "official area marker pixels convert to human-readable coordinates");
Assert(halatali.IsDungeon && halatali.Points.Length == 1 && Math.Abs(halatali.Points[0].X-14.7f)<0.001f &&
    Math.Abs(halatali.Points[0].Y-30.06f)<0.001f, "match portal by official name even when PlaceName row IDs differ");
var outdoorTarget = hunt with { OfficialAreas = new[]{sandgate} };
var dungeonTarget = imp with { OfficialAreas = new[]{halatali} };
Assert(HuntingLogNavigation.IsDungeonOnly(dungeonTarget) &&
    HuntingLogNavigation.Choose(dungeonTarget,Array.Empty<MobData>(),0) is { Kind:HuntingLogDestinationKind.DungeonMessage, Mob:null },
    "dungeon entry produces chat only even when the overworld entrance is available");
Assert(HuntingLogNavigation.Choose(dungeonTarget,new[]{new MobData{Name="Heckler Imp",Zone="Halatali",X=14.7f,Y=30.06f,MapID=22,TerritoryTypeID=145}},145,14.7f,30.06f)
    is { Kind:HuntingLogDestinationKind.DungeonMessage, Mob:null }, "dungeon coordinates never override chat-only behavior");
Assert(!HuntingLogNavigation.ShouldOpenSearch(false, HuntingLogDestinationKind.ExactSpawn) &&
    !HuntingLogNavigation.ShouldOpenSearch(false, HuntingLogDestinationKind.ApproximateArea) &&
    !HuntingLogNavigation.ShouldOpenSearch(false, HuntingLogDestinationKind.AreaMessage),
    "disabled open-search preference preserves ordinary outdoor behavior");
Assert(HuntingLogNavigation.ShouldOpenSearch(true, HuntingLogDestinationKind.ExactSpawn) &&
    HuntingLogNavigation.ShouldOpenSearch(true, HuntingLogDestinationKind.ApproximateArea) &&
    HuntingLogNavigation.ShouldOpenSearch(true, HuntingLogDestinationKind.AreaMessage),
    "enabled open-search preference opens the results for any outdoor destination");
Assert(!HuntingLogNavigation.ShouldOpenSearch(true, HuntingLogDestinationKind.DungeonMessage) &&
    !HuntingLogNavigation.ShouldOpenSearch(false, HuntingLogDestinationKind.DungeonMessage),
    "dungeon destinations never open the search window regardless of the preference");
Assert(HuntingLogNavigation.ShouldOpenSearch(false, null) &&
    HuntingLogNavigation.ShouldOpenSearch(true, null) &&
    !HuntingLogNavigation.ShouldOpenSearch(false, null, resolvedFallback: true) &&
    HuntingLogNavigation.ShouldOpenSearch(true, null, resolvedFallback: true),
    "unresolved fallback still opens for manual selection and resolved fallback respects the preference");
Assert(texts.TryGetValue("Open monster search on hunting log click", out var openSearchLabel) &&
    openSearchLabel == "Monstersuche beim Bestiarium-Klick öffnen" &&
    texts.ContainsKey("Also show the known spawn locations in BeastieBuddy after an outdoor hunting log click. Dungeon targets still only produce a chat message."),
    "new hunting log search preference and tooltip have German translations");
var noPortal = halatali with { Points = Array.Empty<HuntingLogPoint>() };
Assert(HuntingLogNavigation.Choose(dungeonTarget with { OfficialAreas = new[]{noPortal} },new[]{missingCoordinates},0)
    is { Kind:HuntingLogDestinationKind.DungeonMessage, Mob:null }, "dungeon with missing entrance produces chat destination only");
Assert(HuntingLogNavigation.Choose(outdoorTarget,new[]{logArea,unrelated,otherZone},0) is
    { Kind:HuntingLogDestinationKind.ExactSpawn, Mob.X:19, Mob.Y:27 }, "outdoor click prefers real exact spawn coordinates from API");
Assert(HuntingLogNavigation.Choose(outdoorTarget,new[]{otherZone},0) is
    { Kind:HuntingLogDestinationKind.ApproximateArea, Mob.MapID:22 }, "wrong-zone result uses official approximate area rather than wrong spawn");
Assert(HuntingLogNavigation.Choose(outdoorTarget,Array.Empty<MobData>(),0) is
    { Kind:HuntingLogDestinationKind.ApproximateArea }, "outdoor click still marks official area when server is unavailable");
Assert(HuntingLogNavigation.Choose(outdoorTarget with { OfficialAreas = new[]{sandgate with {Points=Array.Empty<HuntingLogPoint>()}} },
    Array.Empty<MobData>(),0) is { Kind:HuntingLogDestinationKind.AreaMessage, Mob:null }, "missing marker gives official area chat only, never (0,0)");
Assert(HuntingLogNavigation.Choose(outdoorTarget,new[]{logArea,new MobData{Name=logArea.Name,Zone=logArea.Zone,X=15.8f,Y=29.1f}},0)
    is { Kind:HuntingLogDestinationKind.ExactSpawn, Mob.X:15.8f }, "multiple exact spawns favor the official area marker");
var scope = new HuntingLogIndex(new[]{
    new HuntingLogRow("Schneewolf","snow wolf pup",new[]{"Coerthas Central Highlands"},new[]{"Dragonhead"},10037),
    new HuntingLogRow("Schneewolf","snow wolf",new[]{"Coerthas Central Highlands"},new[]{"Whitebrim"},20046)
});
Assert(scope.TryGet("Schneewolf",out var scoped,new HashSet<uint>{10037}) && scoped.EnglishNames.Single()=="snow wolf pup",
    "class/rank scope disambiguates same German name");
Assert(scope.TryGet("Schneewolf",out scoped,new HashSet<uint>{20046}) && scoped.EnglishNames.Single()=="snow wolf",
    "different class/rank finds second official monster");
Assert(scope.TryGet("Schneewolf",out scoped) && scoped.EnglishNames.Length==2 &&
    HuntingLogNavigation.Choose(scoped,Array.Empty<MobData>(),0)==null, "unknown class/rank never guesses two different monsters");

// Optional validation with a local export of game sheet relationships. The
// game data itself is not part of this repository or the shipped plugin.
if (args.Length > 0)
{
    var exported = JsonSerializer.Deserialize<MapFixture>(File.ReadAllText(args[0]))!;
    var actual = MapLocationCatalog.Build(exported.Maps, exported.Territories, exported.Languages);
    Console.WriteLine($"Game-sheet validation: {actual.ValidTargetCount} valid ID pairs; {actual.UniqueNameCount} unique and {actual.AmbiguousNameCount} ambiguous aliases.");
    Assert(actual.TryResolve("Western Thanalan", 0, 0, out mapTarget) && mapTarget == westernThanalan,
        "public game-sheet Western Thanalan ID pair");
    Assert(actual.TryResolve("Haukke Manor: Second Floor", 0, 0, out mapTarget) && mapTarget == new MapTarget(1040, 54),
        "public game-sheet Haukke Manor second floor ID pair");
    Assert(actual.TryResolve("Haukke-Herrenhaus (schwer): Obergeschoss", 0, 0, out mapTarget) && mapTarget == new MapTarget(350, 138),
        "public game-sheet hard-mode German floor ID pair");
    Assert(!actual.TryResolve("Haukke Manor", 0, 0, out _) && actual.GetCandidates("Haukke Manor").Count >= 2,
        "public game-sheet multi-floor duty remains ambiguous");
    Assert(actual.TryResolve("The Whorleater (Hard)", 0, 0, out mapTarget) && mapTarget == new MapTarget(281, 147),
        "public game-sheet trial hard territory");
    Assert(actual.TryResolve("The Whorleater (Extreme)", 0, 0, out mapTarget) && mapTarget == new MapTarget(359, 147),
        "public game-sheet trial extreme territory sharing map ID");
    Assert(actual.TryResolve("The Sunken Temple of Qarn: Inner Sanctum", 0, 0, out mapTarget) && mapTarget == new MapTarget(1267, 43),
        "public game-sheet active dungeon with legacy map owner");
    if (exported.Languages[0].Duties.Any(d => d.ContentType == MapLocationCatalog.DungeonContentType))
    {
        var iceBomb = new MobData { Name = "Ice Bomb (Enemy)", Zone = "Snowcloak", X = 0, Y = 0 };
        Assert(!MapLocationIndex.HasCoordinates(iceBomb.X, iceBomb.Y) &&
            actual.FindDungeon(iceBomb.Zone) is { TerritoryId:1062, EnglishName:"Snowcloak", GermanName:"Das Schneekleid" },
            "actual Eisbomber API row with no coordinates identifies Snowcloak / Das Schneekleid by official content type and row ID");
        Assert(actual.FindDungeon("Schneekleid") is { TerritoryId:1062 } &&
            actual.FindDungeon("Haukke Manor") is { TerritoryId:1040 }, "actual game aliases identify localized and multi-floor dungeons");
        Assert(actual.FindDungeon("The Whorleater (Hard)") == null && actual.FindDungeon("Western Thanalan") == null,
            "actual game data excludes trials and open-world areas from dungeon chat handling");
        var activeDungeonRows = exported.Languages[0].Duties.Where(d => d.ContentType == MapLocationCatalog.DungeonContentType &&
            exported.Territories.Any(t => t.Id == d.TerritoryId && t.Active)).ToArray();
        var missingDungeonRows = activeDungeonRows.Where(d => actual.FindDungeon(d.Name)?.TerritoryId != d.TerritoryId).ToArray();
        Assert(missingDungeonRows.Length == 0, $"all {activeDungeonRows.Length} active official English dungeon names resolve for chat (unresolved: {string.Join(", ", missingDungeonRows.Select(d => d.Name))})");
    }
    if (exported.Languages[0].Duties.Any(d => d.ContentType == 16 && d.Name.Equals("the Diadem", StringComparison.OrdinalIgnoreCase)))
    {
        Assert(actual.IsDiademLocation("The Diadem") && actual.IsDiademLocation("Das Diadem") &&
            actual.IsDiademLocation("Das Diadem - Erschließung"), "actual game Diadem aliases");
        Assert(actual.GetCandidates("The Diadem").SequenceEqual(new[]{
            new MapTarget(901,584),new MapTarget(929,584),new MapTarget(939,584)}),
            "actual game-sheet Diadem gathering instances and their verified primary map");
        Assert(new uint[]{901,929,939}.All(t => actual.TryResolveDiadem(t,out var target) && target == new MapTarget(t,584)),
            "actual Diadem map navigation supports each of the three active instance territories");
        Assert(new uint[]{0,140,512,514,515,624,625,630,656}.All(t => !actual.TryResolveDiadem(t,out _)) &&
            !actual.TryResolve("The Diadem",0,0,out _) && actual.FindDungeon("The Diadem") == null,
            "actual game data excludes every old Diadem territory from modern navigation");
    }
    if (args.Length > 2 && args[1] == "--hunting-log")
    {
        var logFixture = JsonSerializer.Deserialize<HuntingFixture>(File.ReadAllText(args[2]))!;
        var actualAreas = new Dictionary<(uint,uint),HuntingLogArea>();
        var actualRows = new List<HuntingLogRow>();
        foreach (var row in logFixture.Rows)
        {
            var areas = new List<HuntingLogArea>();
            foreach (var pair in row.Areas)
            {
                if (!actualAreas.TryGetValue((pair.ZoneId,pair.LocationId), out var area))
                {
                    actual.TryResolve(pair.Zone,0,0,out var id);
                    var details = logFixture.Maps.GetValueOrDefault(id.MapId);
                    area = HuntingLogNavigation.BuildArea(pair.ZoneId,pair.LocationId,pair.Zone,pair.Location,
                        pair.GermanZone,pair.GermanLocation,id,details?.SizeFactor??0,
                        details == null ? Array.Empty<HuntingLogMarker>() : logFixture.Markers.GetValueOrDefault(details.MarkerRange)??Array.Empty<HuntingLogMarker>(),
                        logFixture.DungeonNames);
                    actualAreas.Add((pair.ZoneId,pair.LocationId),area);
                }
                areas.Add(area);
            }
            actualRows.Add(new HuntingLogRow(row.DisplayName,row.EnglishName,areas.Select(a=>a.Zone).ToArray(),
                areas.Select(a=>a.Location).ToArray(),row.EntryId,areas.ToArray()));
        }
        var actualLog = new HuntingLogIndex(actualRows);
        var categories = logFixture.Rows.Select(r=>r.EntryId/10000).Distinct().Count();
        var targetCount = logFixture.Rows.Select(r=>r.TargetId).Distinct().Count();
        Console.WriteLine($"Actual hunting log: {categories} categories, {logFixture.Rows.Length} target slots, {targetCount} different targets, {actualLog.Count} German labels, {actualAreas.Count} area pairs, {actualAreas.Values.Count(a=>a.Points.Length>0)} with markers.");
        Assert(categories==12 && targetCount==362 && logFixture.Rows.Length==666, "actual full native log includes 9 classes and 3 Grand Companies");
        Assert(actualAreas.Values.All(a=>a.Points.Length>0), "all official hunting-log area pairs resolve to map markers");
        Assert(actualAreas.Values.Count(a=>a.IsDungeon)==4 && actualAreas.Values.Where(a=>a.IsDungeon).All(a=>a.Points.Length==1),
            "all four dungeons have a unique verified overworld entrance marker");
        Assert(actualLog.Count==360, "all German target names indexed, including two ambiguous labels");
        // Actual game-sheet row and the name observed in the native client.
        var sylvanRow = actualRows.Single(r => r.EntryId == 2000005 && r.EnglishName == "sylvan scream");
        Assert(sylvanRow.DisplayName == "silvanisch[a] Schreierin", "actual Twin Adder entry contains a grammatical marker");
        var evaluatedLog = new HuntingLogIndex(actualRows.Select(r => r == sylvanRow
            ? r with { DisplayName = displayedSylvan } : r));
        Assert(evaluatedLog.TryGet("Silvanische Schreierin", out var sylvanTarget, new HashSet<uint>{2000005}) &&
            sylvanTarget.EnglishNames.SequenceEqual(new[]{"sylvan scream"}) &&
            sylvanTarget.Areas.Single().GermanZone == "Ostwald" &&
            sylvanTarget.Areas.Single().GermanLocation == "Brombeerlichtung" &&
            HuntingLogNavigation.Choose(sylvanTarget, Array.Empty<MobData>(), 0) is
                { Kind: HuntingLogDestinationKind.ApproximateArea, Mob: not null },
            "rendered Silvanische Schreierin resolves to the official East Shroud / Bramble Patch map marker");
        var dungeonSlots = 0;
        foreach (var row in logFixture.Rows)
        {
            var pageBase = (row.EntryId - 1) / 10 * 10;
            var pageEntries = Enumerable.Range(1,10).Select(i=>pageBase+(uint)i).ToHashSet();
            if (!actualLog.TryGet(row.DisplayName,out var scopedRow,pageEntries) ||
                scopedRow.EnglishNames.Length!=1 || !HuntingLogIndex.SameName(row.EnglishName,scopedRow.EnglishNames[0]))
                throw new Exception($"Missing full-log identity for {row.EntryId}: {row.DisplayName}");
            var destination = HuntingLogNavigation.Choose(scopedRow,Array.Empty<MobData>(),0);
            if (HuntingLogNavigation.IsDungeonOnly(scopedRow))
            {
                dungeonSlots++;
                if (destination is not { Kind:HuntingLogDestinationKind.DungeonMessage, Mob:null })
                    throw new Exception($"Dungeon must be chat-only for {row.EntryId}: {row.DisplayName}");
            }
            else if (destination is not { Kind:HuntingLogDestinationKind.ApproximateArea, Mob:not null })
                throw new Exception($"Missing full-log outdoor destination for {row.EntryId}: {row.DisplayName}");
        }
        Assert(dungeonSlots>0 && dungeonSlots<logFixture.Rows.Length,
            $"all 666 actual log slots resolve without the remote API: {dungeonSlots} dungeon slots use chat only, {logFixture.Rows.Length-dungeonSlots} outdoor slots mark an approximate area");
        foreach (var a in actualAreas.Values.Where(a=>a.IsDungeon).OrderBy(a=>a.Location))
            Console.WriteLine($"Dungeon: {a.Location} in {a.Zone}; {a.Map}, X={a.Points[0].X:F1}, Y={a.Points[0].Y:F1}");
    }
    else foreach (var zone in args.Skip(1))
        Console.WriteLine($"{zone}: " + (actual.TryResolve(zone, 0, 0, out var selected) ? selected.ToString() : "unresolved; " + string.Join(", ", actual.GetCandidates(zone))));
}

// Optional verification against exported AozAction, AozActionTransient,
 // and EN/DE Action sheets. The game itself supplies names in production.
if (args.Length > 4 && args[3] == "--blue-mage")
{
    var exported = JsonSerializer.Deserialize<BlueMageFixtureRow[]>(File.ReadAllText(args[4]))!;
    var official = new BlueMageNameIndex(exported.Select(r => new BlueMageNameRow(r.Number, r.ActionId, r.English, r.German)));
    Assert(exported.Length == 124 && exported.Select(r => r.ActionId).Distinct().Count() == 124 &&
        exported.Select(r=>r.Number).Order().SequenceEqual(Enumerable.Range(1,124)),
        "official Blue Mage sheets contain 124 unique numbered learnable actions");
    foreach (var spell in exported)
    {
        if (!official.TryGet(spell.Number, spell.YamlName, out var resolved) || resolved.ActionId != spell.ActionId ||
            string.IsNullOrWhiteSpace(spell.German) || official.Display(spell.Number,spell.YamlName,true) != spell.German.Trim())
            throw new Exception($"Missing localized spellbook action {spell.Number}: {spell.YamlName}");
    }
    Assert(true, "all 124 YAML spell names resolve to exact official German action IDs and names");
    Assert(official.Display(1,"Water Cannon",true) == "Wasserkanone", "actual official spellbook data: Water Cannon is Wasserkanone");
}

internal sealed record BlueMageFixtureRow(int Number,uint ActionId,string English,string German,string YamlName);
internal sealed record MapFixture(MapRow[] Maps, TerritoryRow[] Territories, MapLanguage[] Languages);

internal sealed record HuntingFixture(HuntingFixtureRow[] Rows,Dictionary<uint,HuntingFixtureMap> Maps,
    Dictionary<uint,HuntingLogMarker[]> Markers,string[] DungeonNames);
internal sealed record HuntingFixtureRow(uint EntryId,uint TargetId,string DisplayName,string EnglishName,HuntingFixtureArea[] Areas);
internal sealed record HuntingFixtureArea(uint ZoneId,uint LocationId,string Zone,string Location,string GermanZone,string GermanLocation);
internal sealed record HuntingFixtureMap(uint SizeFactor,uint MarkerRange);
