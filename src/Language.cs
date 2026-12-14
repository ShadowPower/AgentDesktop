using System;
using System.Globalization;
using System.Resources;

internal static class Language
{
    // Keep all three compiled resource sets in each executable. A standalone CLI
    // works even without satellite DLLs beside it. English is the neutral locale.
    private static readonly string Locale = Resolve(CultureInfo.CurrentUICulture);
    private static readonly ResourceManager Resources =
        new ResourceManager("Strings." + Locale, typeof(Language).Assembly);

    internal static string Resolve(CultureInfo culture)
    {
        string name = culture.Name.ToLowerInvariant();
        if (culture.TwoLetterISOLanguageName == "yue") return "zh-Hant";
        if (culture.TwoLetterISOLanguageName != "zh") return "en";
        if (name.Contains("-hans")) return "zh-Hans";
        if (name.Contains("-hant") || name == "zh-cht" || name == "zh-tw" || name == "zh-hk" || name == "zh-mo")
            return "zh-Hant";
        return "zh-Hans";
    }

    public static string Get(string key)
    {
        string text = Resources.GetString(key, CultureInfo.InvariantCulture);
        if (text == null) throw new MissingManifestResourceException(key);
        return text;
    }

    public static bool Chinese { get { return Locale != "en"; } }
    public static string Font
    {
        get
        {
            switch (Locale)
            {
                case "zh-Hans": return "Microsoft YaHei, Microsoft YaHei UI";
                case "zh-Hant": return "Microsoft JhengHei, Microsoft JhengHei UI";
                default: return "Segoe UI";
            }
        }
    }
}
