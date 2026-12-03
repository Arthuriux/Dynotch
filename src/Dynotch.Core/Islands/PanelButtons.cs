namespace Dynotch.Core.Islands;

/// <summary>
/// Order and visibility of the panel header buttons. Stored as one string ("search,record,!pause,…"): ids in order,
/// hidden ones prefixed with '!'. Unknown ids are dropped and buttons missing from the string (added in a later
/// version) are appended, visible. Settings is not part of it: it always stays last so the settings stay reachable.
/// </summary>
public static class PanelButtons
{
    public const string Search = "search";
    public const string Record = "record";
    public const string Notes = "notes";
    public const string Timers = "timers";
    public const string Control = "control";
    public const string Widgets = "widgets";
    public const string Files = "files";
    public const string Clipboard = "clipboard";
    public const string Pause = "pause";
    public const string Hide = "hide";

    /// <summary>Factory order.</summary>
    public static readonly IReadOnlyList<string> All = [Search, Record, Notes, Timers, Control, Widgets, Files, Clipboard, Pause, Hide];

    public static string Default { get; } = Format(All.Select(id => new PanelButton(id, true)));

    public static IReadOnlyList<PanelButton> Parse(string? layout)
    {
        var list = new List<PanelButton>();
        foreach (var raw in (layout ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var hidden = raw.StartsWith('!');
            var id = (hidden ? raw[1..] : raw).Trim().ToLowerInvariant();
            if (All.Contains(id) && list.All(b => b.Id != id))
            {
                list.Add(new PanelButton(id, !hidden));
            }
        }

        list.AddRange(All.Where(id => list.All(b => b.Id != id)).Select(id => new PanelButton(id, true)));
        return list;
    }

    public static string Format(IEnumerable<PanelButton> buttons) =>
        string.Join(',', buttons.Select(b => b.Visible ? b.Id : "!" + b.Id));

    /// <summary>The same layout in canonical form (what settings store).</summary>
    public static string Normalize(string? layout) => Format(Parse(layout));
}

public sealed record PanelButton(string Id, bool Visible);
