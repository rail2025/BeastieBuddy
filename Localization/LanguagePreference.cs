namespace BeastieBuddy.Localization;

public enum LanguagePreference
{
    Automatic = 0,
    English = 1,
    German = 2
}

internal static class LanguageSelection
{
    public static LanguagePreference Resolve(LanguagePreference preference, bool germanClient) => preference switch
    {
        LanguagePreference.English => LanguagePreference.English,
        LanguagePreference.German => LanguagePreference.German,
        _ => germanClient ? LanguagePreference.German : LanguagePreference.English
    };
}
