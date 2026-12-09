namespace Dynotch.Core.Islands;

/// <summary>
/// Turns pointer input, activities and user commands into an <see cref="IslandPresentation"/>.
/// Pure logic (no UI), timers come from <see cref="TimeProvider"/> so it is fully unit-testable.
/// </summary>
/// <remarks>
/// Thread-safe. <see cref="PresentationChanged"/> can be raised on a thread-pool thread when a timer fires;
/// UI subscribers must marshal to their dispatcher.
/// </remarks>
public sealed class IslandInteractionController : IDisposable
{
    // A zero due time could fire synchronously before the slot is assigned; keep timers strictly in the future.
    private static readonly TimeSpan MinimumDue = TimeSpan.FromMilliseconds(1);

    private readonly TimeProvider _time;
    private readonly object _gate = new();

    private InteractionOptions _options;
    private bool _pointerOver;
    private bool _openedByUser;
    private bool _panel;
    private bool _peeking;
    private bool _hasActivity;
    private bool _paused;
    private bool _userHidden;
    private bool _held;
    private IslandPresentation? _preview;

    private ITimer? _hoverTimer;
    private ITimer? _collapseTimer;
    private ITimer? _peekTimer;
    private ITimer? _previewTimer;

    private IslandPresentation _presentation;

    public IslandInteractionController(InteractionOptions? options = null, TimeProvider? timeProvider = null)
    {
        _options = options ?? new InteractionOptions();
        _time = timeProvider ?? TimeProvider.System;
        _presentation = Compute();
    }

    public event EventHandler<IslandPresentationChangedEventArgs>? PresentationChanged;

    public IslandPresentation Presentation
    {
        get { lock (_gate) { return _presentation; } }
    }

    public InteractionOptions Options
    {
        get { lock (_gate) { return _options; } }
    }

    public bool IsPaused
    {
        get { lock (_gate) { return _paused; } }
    }

    public bool IsUserHidden
    {
        get { lock (_gate) { return _userHidden; } }
    }

    /// <summary>True while the island is held open (e.g. the user is typing in it).</summary>
    public bool IsHeld
    {
        get { lock (_gate) { return _held; } }
    }

    /// <summary>
    /// Keeps the panel open regardless of the pointer (keyboard input). Releasing starts the normal dwell if the
    /// pointer is not over the island.
    /// </summary>
    public void SetHeld(bool held) => Mutate(() =>
    {
        if (_held == held)
        {
            return;
        }

        _held = held;
        if (held)
        {
            CancelTimer(ref _collapseTimer);
            _openedByUser = true;
            _panel = true;
        }
        else if (!_pointerOver && (_openedByUser || _panel))
        {
            StartTimer(ref _collapseTimer, _options.Dwell, CollapseNow);
        }
    });

    public void SetOptions(InteractionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Mutate(() =>
        {
            _options = options;
            CancelTimer(ref _hoverTimer);
        });
    }

    public void PointerEntered() => Mutate(() =>
    {
        _pointerOver = true;
        CancelTimer(ref _collapseTimer);

        if (_paused || _userHidden)
        {
            return;
        }

        switch (_options.Mode)
        {
            case InteractionMode.Hover:
            case InteractionMode.Smart:
                _openedByUser = true;
                break;
            case InteractionMode.HoverDelay:
                StartTimer(ref _hoverTimer, _options.HoverDelay, () =>
                {
                    if (_pointerOver)
                    {
                        _openedByUser = true;
                    }
                });
                break;
        }
    });

    public void PointerExited() => Mutate(() =>
    {
        _pointerOver = false;
        CancelTimer(ref _hoverTimer);

        if ((_openedByUser || _panel) && !_held)
        {
            StartTimer(ref _collapseTimer, _options.Dwell, CollapseNow);
        }
    });

    /// <summary>
    /// Something is being dragged over the island: open it (in every interaction mode, even paused) so the drop zone
    /// is visible. <see cref="DragExited"/> behaves like the pointer leaving.
    /// </summary>
    public void DragEntered() => Mutate(() =>
    {
        if (_userHidden)
        {
            return;
        }

        _pointerOver = true;
        CancelTimer(ref _hoverTimer);
        CancelTimer(ref _collapseTimer);
        _openedByUser = true;
    });

    public void DragExited() => PointerExited();

    public void Clicked() => Mutate(() =>
    {
        if (_userHidden)
        {
            return;
        }

        CancelTimer(ref _hoverTimer);
        if (_options.Mode == InteractionMode.Click && !_openedByUser)
        {
            _openedByUser = true;
            return;
        }

        // Second click (or first click in hover modes) toggles the big panel.
        _openedByUser = true;
        _panel = !_panel;
    });

    /// <summary>Immediately returns to the resting presentation (e.g. Escape key).</summary>
    public void Collapse() => Mutate(() =>
    {
        CancelTimer(ref _hoverTimer);
        CancelTimer(ref _collapseTimer);
        // Explicit request: collapse even while the pointer is still over the island (and release any hold).
        _held = false;
        _openedByUser = false;
        _panel = false;
        _peeking = false;
        CancelTimer(ref _peekTimer);
        _preview = null;
        CancelTimer(ref _previewTimer);
    });

    /// <summary>Opens the panel programmatically (hotkey, tray).</summary>
    public void OpenPanel() => Mutate(() =>
    {
        _userHidden = false;
        _openedByUser = true;
        _panel = true;
        if (!_pointerOver)
        {
            StartTimer(ref _collapseTimer, _options.Dwell + TimeSpan.FromSeconds(4), CollapseNow);
        }
    });

    /// <summary>
    /// Shows <paramref name="presentation"/> for <paramref name="duration"/> so a settings change can be seen while it
    /// is made (Configuración → Isla). Every call restarts the time; Hidden ends the preview. It shows even while paused
    /// or in Smart mode with nothing to show, but not while the user has hidden the island.
    /// </summary>
    public void Preview(IslandPresentation presentation, TimeSpan duration) => Mutate(() =>
    {
        if (presentation == IslandPresentation.Hidden)
        {
            _preview = null;
            CancelTimer(ref _previewTimer);
            return;
        }

        _preview = presentation;
        StartTimer(ref _previewTimer, duration, () => _preview = null);
    });

    /// <summary>The presentation being previewed, if any.</summary>
    public IslandPresentation? Previewing
    {
        get { lock (_gate) { return _preview; } }
    }

    /// <summary>Informs the controller about the state machine's current activity.</summary>
    /// <param name="current">The current activity (null when idle).</param>
    /// <param name="peek">True when this change should briefly expand the island (see <see cref="ActivityPeek"/>).</param>
    public void ActivityChanged(IslandActivity? current, bool peek) => Mutate(() =>
    {
        _hasActivity = current is not null;
        if (current is null || !peek || !current.RequestsPeek)
        {
            return;
        }

        if (_paused && current.Priority < IslandPriority.Critical)
        {
            return;
        }

        _peeking = true;
        StartTimer(ref _peekTimer, _options.PeekDuration, () => _peeking = false);
    });

    /// <summary>"Do not disturb": ignores hover and non-critical peeks.</summary>
    public void SetPaused(bool paused) => Mutate(() =>
    {
        _paused = paused;
        if (paused)
        {
            CollapseNow();
            _peeking = false;
        }
    });

    /// <summary>Hidden from the tray menu.</summary>
    public void SetUserHidden(bool hidden) => Mutate(() =>
    {
        _userHidden = hidden;
        if (hidden)
        {
            CollapseNow();
            _peeking = false;
        }
    });

    private void CollapseNow()
    {
        if (_held)
        {
            return;
        }

        if (_pointerOver && !_paused && !_userHidden && _options.Mode is InteractionMode.Hover or InteractionMode.Smart)
        {
            // Still hovering: only leave the panel.
            _panel = false;
            return;
        }

        _openedByUser = false;
        _panel = false;
    }

    private IslandPresentation Compute()
    {
        if (_userHidden)
        {
            return IslandPresentation.Hidden;
        }

        if (_preview is { } preview)
        {
            return preview;
        }

        if (_panel)
        {
            return IslandPresentation.Panel;
        }

        if (_openedByUser || _peeking)
        {
            return IslandPresentation.Expanded;
        }

        return _options.Mode switch
        {
            InteractionMode.AlwaysVisible when !_paused => IslandPresentation.Expanded,
            InteractionMode.Smart when !_hasActivity => IslandPresentation.Hidden,
            _ => IslandPresentation.Compact,
        };
    }

    private void Mutate(Action change)
    {
        IslandPresentationChangedEventArgs? args = null;
        lock (_gate)
        {
            change();
            var next = Compute();
            if (next != _presentation)
            {
                args = new IslandPresentationChangedEventArgs(_presentation, next);
                _presentation = next;
            }
        }

        if (args is not null)
        {
            PresentationChanged?.Invoke(this, args);
        }
    }

    private void StartTimer(ref ITimer? slot, TimeSpan due, Action onFire)
    {
        slot?.Dispose();
        ITimer? created = null;
        created = _time.CreateTimer(_ =>
        {
            Mutate(() =>
            {
                // Ignore if this timer was cancelled/replaced after it was scheduled.
                if (!ReferenceEquals(_hoverTimer, created) && !ReferenceEquals(_collapseTimer, created) && !ReferenceEquals(_peekTimer, created)
                    && !ReferenceEquals(_previewTimer, created))
                {
                    return;
                }

                onFire();
            });
        }, null, due < MinimumDue ? MinimumDue : due, Timeout.InfiniteTimeSpan);
        slot = created;
    }

    private static void CancelTimer(ref ITimer? slot)
    {
        slot?.Dispose();
        slot = null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            CancelTimer(ref _hoverTimer);
            CancelTimer(ref _collapseTimer);
            CancelTimer(ref _peekTimer);
            CancelTimer(ref _previewTimer);
        }
    }
}
