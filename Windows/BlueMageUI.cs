using BeastieBuddy.Localization;
using BeastieBuddy.Data;
using Dalamud.Bindings.ImGui;
using Dalamud.Game;
using Dalamud.Plugin.Services;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using static Dalamud.Interface.Utility.Raii.ImRaii;

namespace BeastieBuddy.Windows
{
    public class BlueMageUI
    {
        private enum FilterState { All, Learned, NotLearned }
        private FilterState currentFilter = FilterState.All;

        private string searchText = string.Empty;
        private BlueMageSpell? selectedSpell;
        private sealed record Spellbook(List<BlueMageSpell> Spells, BlueMageNameIndex Names);
        private readonly Task<Spellbook?> spellsTask;
        internal Task Initialization => spellsTask;
        private readonly HashSet<int> learnedSpells = new();
        private readonly Action<string> switchToSearchTab;
        private readonly Action<string, float, float> openMap;

        internal BlueMageUI(Action<string> switchToSearchTab, Action<string, float, float> openMap,
            IDataManager dataManager, Task prerequisite, CancellationToken token)
        {
            this.switchToSearchTab = switchToSearchTab;
            this.openMap = openMap;

            // YAML deserialization is CPU-heavy on a cold load. It must not
            // run in the framework constructor or the first draw callback.
            spellsTask = Task.Run(async () =>
            {
                try
                {
                    await prerequisite.WaitAsync(token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    var timer = Stopwatch.StartNew();
                    using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("BeastieBuddy.BlueMageSpells.yaml");
                    if (stream == null) return null;
                    using var reader = new StreamReader(stream);
                    var yamlContent = await reader.ReadToEndAsync(token).ConfigureAwait(false);
                    var deserializer = new DeserializerBuilder()
                        .WithNamingConvention(PascalCaseNamingConvention.Instance)
                        .Build();
                    var spells = deserializer.Deserialize<List<BlueMageSpell>>(yamlContent);
                    token.ThrowIfCancellationRequested();
                    BlueMageNameIndex names;
                    try { names = GameBlueMageNames.Build(dataManager, token); }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception ex)
                    {
                        Plugin.Log.Warning(ex, "[BlueMage] Could not resolve Blue Mage action IDs; using original spell names.");
                        names = new BlueMageNameIndex(Array.Empty<BlueMageNameRow>());
                    }
                    token.ThrowIfCancellationRequested();
                    var mapped = spells.Count(s => names.TryGet(s.Number, s.Name, out var row) && !string.IsNullOrWhiteSpace(row.German));
                    Plugin.Log.Info($"[Startup] Blue Mage spellbook loaded in {timer.ElapsedMilliseconds} ms (background); {mapped}/{spells.Count} spell numbers mapped to official localized action IDs.");
                    return new Spellbook(spells, names);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
                catch (Exception ex)
                {
                    if (!token.IsCancellationRequested) Plugin.Log.Error(ex, "Failed to load or parse BlueMageSpells.yaml");
                    return null;
                }
            });
        }

        public void Draw()
        {
            if (!spellsTask.IsCompleted)
            {
                ImGui.Text(Loc.T("Loading Blue Mage spellbook..."));
                return;
            }
            if (!spellsTask.IsCompletedSuccessfully || spellsTask.Result is not { } book)
            {
                ImGui.Text(Loc.T("The Blue Mage spellbook could not be loaded."));
                return;
            }
            if (selectedSpell != null)
            {
                DrawDetailView(book.Names);
            }
            else
            {
                DrawListView(book.Spells, book.Names);
            }
        }

        private void DrawListView(List<BlueMageSpell> spells, BlueMageNameIndex names)
        {
            ImGui.InputTextWithHint("##bluSearch", Loc.T("Search spells..."), ref searchText, 100);

            if (ImGui.RadioButton(Loc.Label("All"), currentFilter == FilterState.All)) currentFilter = FilterState.All;
            ImGui.SameLine();
            if (ImGui.RadioButton(Loc.Label("Learned"), currentFilter == FilterState.Learned)) currentFilter = FilterState.Learned;
            ImGui.SameLine();
            if (ImGui.RadioButton(Loc.Label("Not Learned"), currentFilter == FilterState.NotLearned)) currentFilter = FilterState.NotLearned;

            ImGui.Separator();

            if (ImGui.BeginChild("##bluScrollingRegion"))
            {
                var filteredSpells = spells.Where(s =>
                {
                    bool searchMatch = string.IsNullOrWhiteSpace(searchText) || names.Matches(s.Number, s.Name, searchText);
                    if (!searchMatch) return false;

                    return currentFilter switch
                    {
                        FilterState.Learned => learnedSpells.Contains(s.Number),
                        FilterState.NotLearned => !learnedSpells.Contains(s.Number),
                        _ => true,
                    };
                });

                foreach (var spell in filteredSpells)
                {
                    bool isLearned = learnedSpells.Contains(spell.Number);
                    if (ImGui.Checkbox($"##learned_{spell.Number}", ref isLearned))
                    {
                        if (isLearned)
                            learnedSpells.Add(spell.Number);
                        else
                            learnedSpells.Remove(spell.Number);
                    }

                    ImGui.SameLine();
                    if (ImGui.Selectable($"{spell.Number}. {SpellName(spell, names)}###spell_{spell.Number}"))
                    {
                        selectedSpell = spell;
                    }
                }
                ImGui.EndChild();
            }
        }

        private static string SourceName(SpellSource source) => source.Type == "Default" ? Loc.T(source.Name) : Plugin.GameNames.Mob(source.Name);
        private static string SourceLocation(SpellSource source) => source.Type == "Default" ? Loc.T(source.Location) : Plugin.GameNames.Location(source.Location);

        private static string SpellName(BlueMageSpell spell, BlueMageNameIndex names) =>
            names.Display(spell.Number, spell.Name, Loc.Language == ClientLanguage.German);

        private void DrawDetailView(BlueMageNameIndex names)
        {
            if (ImGui.Button(Loc.Label("← Back to Spell List")))
            {
                selectedSpell = null;
                return;
            }

            ImGui.Separator();
            ImGui.Text($"{selectedSpell!.Number}. {SpellName(selectedSpell, names)}");
            ImGui.TextWrapped(selectedSpell.Description);
            ImGui.Separator();

            foreach (var source in selectedSpell.Sources)
            {
                ImGui.Text(Loc.T(source.Type));
                ImGui.BulletText(Loc.F("Source: {0}", SourceName(source)));
                ImGui.BulletText(Loc.F("Location: {0}", SourceLocation(source)));

                if (source.Type == "Open World")
                {
                    if (source.X != 0 || source.Y != 0)
                    {
                        ImGui.BulletText(Loc.F("Coordinates: ({0:F1}, {1:F1})", source.X, source.Y));
                        if (ImGui.Button(Loc.Label("Show on Map", $"map_{source.Name}_{source.Location}_{source.X}_{source.Y}")))
                        {
                            openMap(source.Location, source.X, source.Y);
                        }
                    }
                    else
                    {
                        if (ImGui.Button(Loc.Label("Find Spawn Points", $"find_{source.Name}_{source.Location}")))
                        {
                            switchToSearchTab(source.Name);
                        }
                        if (ImGui.IsItemHovered())
                        {
                            ImGui.SetTooltip(Loc.T("Switches to the Beastie Search tab to find possible spawn locations."));
                        }
                    }
                }
                else if (source.Type == "Dungeon" || source.Type == "Trial" || source.Type == "Raid")
                {
                    if (ImGui.Button(Loc.Label("Link in Chat", $"chat_{source.Name}_{source.Location}")))
                    {
                        var chatMessage = new XivChatEntry
                        {
                            Message = new SeStringBuilder()
                                .Append(Loc.F("[BeastieBuddy] Blue Mage spell '{0}' is learned from '{1}' in '{2}'.", SpellName(selectedSpell, names), SourceName(source), SourceLocation(source)))
                                .Build()
                        };
                        Plugin.ChatGui.Print(chatMessage);
                    }
                }
                ImGui.Spacing();
            }
        }
    }
}
