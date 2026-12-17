using System.Globalization;

namespace IpDash.Core.Localization;

/// <summary>
/// Minimal localization: the Spanish text is the key, and <see cref="Strings.English"/> holds its translation.
/// A missing translation falls back to Spanish, so the UI never shows an empty label.
/// </summary>
public static class L
{
    public const string Spanish = "es";
    public const string English = "en";

    public static string Language { get; private set; } = Spanish;

    /// <summary>"auto" (or empty) follows the Windows display language: Spanish for es-*, English otherwise.</summary>
    public static void SetLanguage(string? preference)
    {
        Language = preference switch
        {
            Spanish => Spanish,
            English => English,
            _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == Spanish ? Spanish : English,
        };
    }

    public static string T(string spanish) =>
        Language == English && Strings.English.TryGetValue(spanish, out var en) ? en : spanish;

    public static string T(string spanish, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(spanish), args);
}
