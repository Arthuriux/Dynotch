using System.Globalization;
using System.Text;
using Dynotch.App.Settings.Pages;
using Dynotch.Core.Localization;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Settings;

/// <summary>
/// Search box of the settings window: finds an option by its title, its description or its section name (accents
/// and case ignored), opens that section and scrolls to the option, which flashes briefly.
/// </summary>
public sealed partial class SettingsWindow
{
    private const int MaxResults = 12;

    /// <summary>One search result; the text is what the suggestion list shows.</summary>
    private sealed record SearchHit(string Section, string Key, string Text)
    {
        public override string ToString() => Text;
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.SuggestionChosen)
        {
            return;
        }

        var query = sender.Text.Trim();
        if (query.Length < 2)
        {
            sender.ItemsSource = null;
            return;
        }

        var hits = Search(query);
        sender.ItemsSource = hits.Count > 0 ? hits : new List<object> { Loc.Format("Settings_SearchNone", query) };
    }

    private void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var hit = args.ChosenSuggestion as SearchHit ?? (sender.Text.Trim().Length >= 2 ? Search(sender.Text.Trim()).FirstOrDefault() : null);
        if (hit is null)
        {
            return;
        }

        sender.Text = string.Empty;
        sender.ItemsSource = null;
        ShowSection(hit.Section);
        if (Nav.Content is SettingsPageBase page && !page.Reveal(hit.Key))
        {
            App.LogUnexpected(new InvalidOperationException($"Settings search: {hit.Key} not on page {hit.Section}"), "Settings search");
        }
    }

    /// <summary>Ranks options: title starts with the query, then title contains it, then description or section.</summary>
    private static List<SearchHit> Search(string query)
    {
        var words = Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var results = new List<(int Score, SearchHit Hit)>();
        foreach (var (section, key, description) in SettingsIndex.Entries)
        {
            var title = Loc.Get(key);
            var sectionName = Loc.Get($"Section_{section}");
            var foldedTitle = Fold(title);
            var all = $"{foldedTitle} {Fold(description is null ? string.Empty : Loc.Get(description))} {Fold(sectionName)}";
            if (!words.All(w => all.Contains(w, StringComparison.Ordinal)))
            {
                continue;
            }

            var score = foldedTitle.StartsWith(words[0], StringComparison.Ordinal) ? 0
                : words.All(w => foldedTitle.Contains(w, StringComparison.Ordinal)) ? 1
                : 2;
            results.Add((score, new SearchHit(section, key, $"{title} — {sectionName}")));
        }

        return results.OrderBy(r => r.Score).Select(r => r.Hit).DistinctBy(h => h.Text).Take(MaxResults).ToList();
    }

    /// <summary>Lower case without accents ("Notificación" → "notificacion").</summary>
    private static string Fold(string text)
    {
        var decomposed = text.ToLower(CultureInfo.CurrentCulture).Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }
}
