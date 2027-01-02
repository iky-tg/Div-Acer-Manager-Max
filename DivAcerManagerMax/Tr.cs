using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Markup.Xaml;

namespace DivAcerManagerMax;

/// <summary>
///     The texts in the language of the desktop. The English text is the key in Languages/*.json, and is shown when
///     there is no translation. In XAML: <c>Text="{l:Tr 'Some text'}"</c>.
///     scripts/check-translations.py tells which texts have none.
/// </summary>
public class Tr(string text) : MarkupExtension
{
    private static readonly string Language = FindLanguage();
    private static readonly Dictionary<string, string> Texts = Load();

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        return Get(text);
    }

    public static string Get(string text)
    {
        return Texts.GetValueOrDefault(text, text);
    }

    /// <summary>
    ///     For an English text whose translation depends on where it is. The key is "text (context)".
    /// </summary>
    public static string Get(string text, string context)
    {
        return Texts.GetValueOrDefault($"{text} ({context})", text);
    }

    public static string Format(string text, params object?[] values)
    {
        return string.Format(Get(text), values);
    }

    /// <summary>
    ///     Translates an error that was already put together, such as one from the daemon, which only speaks English.
    /// </summary>
    public static string Error(string message)
    {
        if (Texts.TryGetValue(message, out var translation)) return translation;

        foreach (var (english, translated) in Texts)
        {
            // Only the texts that are mostly words: "{0} FPS" would match too much
            if (!english.Contains("{0}") || english.StartsWith("{0}")) continue;
            var pattern = Regex.Replace(Regex.Escape(english), @"\\\{\d(:\w+)?}", "(.+?)");
            var match = Regex.Match(message, $"^{pattern}$", RegexOptions.Singleline);
            if (match.Success)
                return string.Format(translated, match.Groups.Values.Skip(1).Select(g => (object)g.Value).ToArray());
        }

        return message;
    }

    /// <summary>
    ///     A day such as "2 January 2027".
    /// </summary>
    public static string Date(DateOnly date)
    {
        if (Language != "fr") return date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        var text = date.ToString("d MMMM yyyy", CultureInfo.GetCultureInfo("fr-FR"));
        return date.Day == 1 ? text.Replace("1 ", "1er ") : text;
    }

    // Same rules as DAMX-Installer
    private static string FindLanguage()
    {
        var locale = new[] { "LC_ALL", "LC_MESSAGES", "LANG" }.Select(Environment.GetEnvironmentVariable)
            .FirstOrDefault(value => !string.IsNullOrEmpty(value)) ?? "";
        if (locale is "" or "C" or "POSIX") return "en";
        // LANGUAGE has priority over the locale, unless the locale is C
        var languages = Environment.GetEnvironmentVariable("LANGUAGE");
        return (string.IsNullOrEmpty(languages) ? locale : languages).Split('_', '.', ':', '@')[0];
    }

    private static Dictionary<string, string> Load()
    {
        // Not an Avalonia asset: some texts are read before Avalonia starts
        using var file = typeof(Tr).Assembly.GetManifestResourceStream($"Languages.{Language}.json");
        return file == null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(file) ?? [];
    }
}
