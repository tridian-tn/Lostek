using System.Globalization;
using static Lostek.Native;

namespace Lostek;

/// <summary>
/// Which language Lostek's text is in. Strings.resx holds British English, the default, and each
/// Strings.&lt;language&gt;.resx a translation, of everything or only what differs.
/// </summary>
/// <remarks>
/// .NET would usually pick the language from the current UI culture, but Lostek runs with
/// invariant globalisation, where that's always the invariant culture and cultures have no
/// parents to fall back through. So the language is worked out here, from Windows and the
/// language setting, matched against the ones Lostek has, and given to the resources directly.
/// </remarks>
internal static unsafe class Language
{
    public const string Default = "en-GB";

    /// <summary>
    /// Each language there's text for, the default first, with its name in that language for the
    /// Settings window. A new translation needs its Strings.&lt;name&gt;.resx and a line here.
    /// </summary>
    public static readonly (string Name, string NativeName)[] Available =
    [
        ("en-GB", "English (United Kingdom)"),
        ("en-US", "English (United States)"),
    ];

    /// <summary>
    /// Gets the language in use.
    /// </summary>
    public static string Current { get; private set; } = Default;

    /// <summary>
    /// Uses a language for all the text from now on.
    /// </summary>
    /// <param name="name">One of <see cref="Available"/></param>
    public static void Use(string name)
    {
        Current = name;
        Strings.Culture = CultureInfo.GetCultureInfo(name);
    }

    /// <summary>
    /// Picks the language to use: the one the setting names, if Lostek has it, and otherwise the
    /// first of the user's languages it has; British English if it has none of them.
    /// </summary>
    /// <param name="setting">The language setting: auto, or a language's name, such as en-US</param>
    /// <param name="preferred">The user's languages, most preferred first</param>
    /// <returns>One of <see cref="Available"/></returns>
    public static string Choose(string setting, IEnumerable<string> preferred)
    {
        var wanted = setting.Equals("auto", StringComparison.OrdinalIgnoreCase) ? preferred : preferred.Prepend(setting);
        foreach (string name in wanted)
        {
            if (Match(name) is { } match) return match;
        }

        return Default;
    }

    /// <summary>
    /// Lists the user's languages from Windows, most preferred first: the display languages, with
    /// the regional format's language put first when it's a kind of the first display language.
    /// Plenty of people in the UK have a US English Windows set to UK regional settings, and
    /// their region's the better guess at which English they write.
    /// </summary>
    /// <returns>The languages' names, such as en-GB</returns>
    public static List<string> FromWindows()
    {
        var languages = new List<string>();
        uint count, size = 0;
        if (GetUserPreferredUILanguages(MUI_LANGUAGE_NAME, &count, null, &size) != 0 && size > 0)
        {
            char* buffer = stackalloc char[(int)size];
            if (GetUserPreferredUILanguages(MUI_LANGUAGE_NAME, &count, buffer, &size) != 0)
            {
                // Each name ends in a null, and the list in another.
                languages.AddRange(new string(buffer, 0, (int)size).Split('\0', StringSplitOptions.RemoveEmptyEntries));
            }
        }

        char* locale = stackalloc char[LOCALE_NAME_MAX_LENGTH];
        if (GetUserDefaultLocaleName(locale, LOCALE_NAME_MAX_LENGTH) > 0)
        {
            string region = new(locale);
            if (languages.Count == 0 || SameLanguage(region, languages[0])) languages.Insert(0, region);
        }

        return languages;
    }

    /// <summary>
    /// Says whether a count takes the singular in the language in use. Each translation says
    /// whether nothing counts as one (it does in French) with PluralZeroIsSingular.
    /// </summary>
    public static bool IsSingular(long count) => count == 1 || (count == 0 && Strings.PluralZeroIsSingular == "yes");

    /// <summary>
    /// Picks the singular or plural form of some text for a count, and fills it in.
    /// </summary>
    /// <param name="count">The count, which is {0} in the text</param>
    /// <param name="singular">The text for one</param>
    /// <param name="plural">The text for more</param>
    /// <returns>The text</returns>
    public static string Plural(long count, string singular, string plural) =>
        string.Format(CultureInfo.InvariantCulture, IsSingular(count) ? singular : plural, count);

    /// <summary>
    /// Finds the language Lostek has that best matches one: the same one, or failing that one of
    /// the same language for a different country, the default first.
    /// </summary>
    private static string? Match(string name)
    {
        foreach (var (available, _) in Available)
        {
            if (available.Equals(name, StringComparison.OrdinalIgnoreCase)) return available;
        }

        foreach (var (available, _) in Available)
        {
            if (SameLanguage(available, name)) return available;
        }

        return null;
    }

    private static bool SameLanguage(string a, string b) =>
        a.Split('-')[0].Equals(b.Split('-')[0], StringComparison.OrdinalIgnoreCase);
}
