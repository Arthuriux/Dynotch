using Dynotch.App.Lyrics;

namespace Dynotch.App.Widgets;

/// <summary>Pinned lyrics (spec §9): previous, current and next line of what is playing.</summary>
internal sealed class LyricsWidgetView : WidgetView
{
    private readonly LyricsView _view;

    public LyricsWidgetView(WidgetContext context, LyricsView view) : base(context)
    {
        _view = view;
        Content.Children.Add(view);
    }

    public override void Refresh()
    {
    }

    protected override void OnActivated() => _view.SetActive(true);

    protected override void OnDeactivated() => _view.SetActive(false);
}
