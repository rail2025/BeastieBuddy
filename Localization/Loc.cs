using Dalamud.Game;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace BeastieBuddy.Localization;

/// <summary>Plugin text only. English source strings are also the fallback keys.</summary>
internal static class Loc
{
    private static Configuration? configuration;
    private static ClientLanguage clientLanguage = ClientLanguage.English;
    private static readonly Lazy<Dictionary<string, string>> GermanStrings = new(LoadGerman);

    public static void Initialize(Configuration config, ClientLanguage language)
    {
        configuration = config;
        clientLanguage = language;
    }

    public static ClientLanguage Language =>
        LanguageSelection.Resolve(configuration?.Language ?? LanguagePreference.Automatic,
            clientLanguage == ClientLanguage.German) == LanguagePreference.German
            ? ClientLanguage.German : ClientLanguage.English;

    public static string T(string english) => Language == ClientLanguage.German &&
        GermanStrings.Value.TryGetValue(english, out var translated) ? translated : english;

    public static string F(string english, params object?[] args) => string.Format(T(english), args);

    // Preserve the widget's identity when its visible label changes.
    public static string Label(string english, string? id = null) => T(english) + "###" + (id ?? english);

    private static Dictionary<string, string> LoadGerman()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("BeastieBuddy.Localization.de.json");
            if (stream != null)
            {
                using var reader = new StreamReader(stream);
                return JsonConvert.DeserializeObject<Dictionary<string, string>>(reader.ReadToEnd()) ?? new();
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Failed to load German localization; using English.");
        }
        return new();
    }
}
