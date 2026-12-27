using System.Globalization;

namespace SiennaEditor.TextPreview.Profiles.Inazuma.VictoryRoad.Chronicle;

internal static class ChronicleProfile
{
    internal const string Game = "INAZUMA ELEVEN Victory Road";
    internal const string NameKey = "Ui.ChronicleModeVictoryRoad";

    internal static string? LanguageForPath(string path)
    {
        string[] parts = path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        int text = Array.FindLastIndex(parts, segment => segment.Equals("text", StringComparison.OrdinalIgnoreCase));
        if (text < 0 || text + 2 >= parts.Length) return null;
        return parts[text + 1].Replace('-', '_').ToLowerInvariant() switch
        {
            "zh_cn" => "zh_hans",
            "zh_tw" => "zh_hant",
            string language when language is "en" or "es" or "fr" or "de" or "it" or "pt" or "ja" or "zh_hans" or "zh_hant" => language,
            _ => null
        };
    }

    internal static string LanguageForCulture(CultureInfo culture)
    {
        string language = culture.TwoLetterISOLanguageName;
        if (language == "zh")
        {
            string[] parts = culture.Name.Split('-');
            if (parts.Contains("Hans", StringComparer.OrdinalIgnoreCase)) return "zh_hans";
            return parts.Any(part => part.Equals("Hant", StringComparison.OrdinalIgnoreCase) || part is "TW" or "HK" or "MO")
                ? "zh_hant" : "zh_hans";
        }

        return language is "en" or "es" or "fr" or "de" or "it" or "pt" or "ja" ? language : "en";
    }

    internal static string FontForLanguage(string? language) => language switch
    {
            "ja" => "font_ja",
            "zh_hans" or "zh_cn" => "font_zh_hans",
            "zh_hant" or "zh_tw" => "font_zh_hant",
            _ => "font_def"
    };
}
