using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Modules;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Productivity;

/// <summary>Island payload of a task reminder.</summary>
public sealed record TaskReminderPayload(TaskItem Task);

/// <summary>
/// Local tasks (spec §25): create, edit, complete, delete, priority, due date and reminder, with the Today / Upcoming /
/// Completed views. Reminders use a single timer armed for the next one (no polling); a reminder that came due while
/// Dynotch was closed goes off once at start.
/// </summary>
public sealed class TasksModule : IIslandModule, IDisposable
{
    public const string ReminderPrefix = "task.reminder.";

    public static readonly TimeSpan ReminderVisibleFor = TimeSpan.FromSeconds(8);

    private readonly ITaskStore _store;
    private readonly IslandStateMachine _states;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private readonly SerialWriter _writer;
    private List<TaskItem> _tasks = [];
    private ITimer? _reminder;
    private bool _disposed;

    public TasksModule(ITaskStore store, IslandStateMachine states, TimeProvider? time = null, ILogger<TasksModule>? logger = null)
    {
        _store = store;
        _states = states;
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _writer = new SerialWriter(_logger, "A task");
    }

    public string Id => "dynotch.tasks";

    /// <summary>The list changed. Raised on the caller's or a background thread.</summary>
    public event EventHandler? Changed;

    /// <summary>A reminder went off (the app adds a Windows notification). Raised on a background thread.</summary>
    public event EventHandler<TaskItem>? ReminderDue;

    public IReadOnlyList<TaskItem> All
    {
        get
        {
            lock (_gate)
            {
                return _tasks.ToArray();
            }
        }
    }

    public DateOnly Today => DateOnly.FromDateTime(_time.GetLocalNow().DateTime);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var stored = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                _tasks = stored.ToList();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Tasks could not be loaded.");
        }

        CheckReminders();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _reminder?.Dispose();
            _reminder = null;
        }

        return FlushAsync();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_gate)
        {
            _reminder?.Dispose();
            _reminder = null;
        }
    }

    // ------------------------------------------------------------ views

    /// <summary>
    /// Today: open tasks without a date or due today or earlier (overdue first). Upcoming: open tasks due later, by
    /// date. Completed: newest first. Within a day, higher priority first.
    /// </summary>
    public IReadOnlyList<TaskItem> View(TaskView view) => Filter(All, view, Today);

    public static IReadOnlyList<TaskItem> Filter(IEnumerable<TaskItem> tasks, TaskView view, DateOnly today) => view switch
    {
        TaskView.Today => tasks.Where(t => !t.Completed && (t.Due is null || t.Due <= today))
            .OrderBy(t => t.Due is null ? 1 : 0).ThenBy(t => t.Due).ThenByDescending(t => t.Priority).ThenBy(t => t.CreatedAt).ToList(),
        TaskView.Upcoming => tasks.Where(t => !t.Completed && t.Due > today)
            .OrderBy(t => t.Due).ThenByDescending(t => t.Priority).ThenBy(t => t.CreatedAt).ToList(),
        _ => tasks.Where(t => t.Completed).OrderByDescending(t => t.CompletedAt).ToList(),
    };

    // ------------------------------------------------------------ commands

    public TaskItem Add(string title, TaskPriority priority = TaskPriority.None, DateOnly? due = null, DateTimeOffset? remindAt = null)
    {
        var task = new TaskItem
        {
            Title = Clean(title),
            Priority = priority,
            Due = due,
            RemindAt = remindAt,
            CreatedAt = _time.GetUtcNow(),
        };
        Apply(task);
        return task;
    }

    /// <summary>Saves an edited task. A new or moved reminder goes off again.</summary>
    public void Update(TaskItem task)
    {
        TaskItem? before;
        lock (_gate)
        {
            before = _tasks.FirstOrDefault(t => t.Id == task.Id);
        }

        if (before is null)
        {
            return;
        }

        var updated = task with { Title = Clean(task.Title) };
        if (updated.RemindAt != before.RemindAt)
        {
            updated = updated with { Reminded = false };
        }

        Apply(updated);
    }

    public void SetCompleted(string id, bool completed)
    {
        if (Find(id) is { } task && task.Completed != completed)
        {
            Apply(task with { Completed = completed, CompletedAt = completed ? _time.GetUtcNow() : null });
            if (completed)
            {
                _states.Dismiss(ReminderPrefix + id);
            }
        }
    }

    public void Delete(string id)
    {
        bool removed;
        lock (_gate)
        {
            removed = _tasks.RemoveAll(t => t.Id == id) > 0;
        }

        if (!removed)
        {
            return;
        }

        _states.Dismiss(ReminderPrefix + id);
        Persist(store => store.DeleteAsync(id));
        CheckReminders();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Removes every completed task.</summary>
    public void ClearCompleted()
    {
        foreach (var task in View(TaskView.Completed))
        {
            Delete(task.Id);
        }
    }

    public TaskItem? Find(string id)
    {
        lock (_gate)
        {
            return _tasks.FirstOrDefault(t => t.Id == id);
        }
    }

    internal const int MaxTitleLength = 500;

    private static string Clean(string title)
    {
        var clean = (title ?? string.Empty).ReplaceLineEndings(" ").Trim();
        return clean.Length > MaxTitleLength ? clean[..MaxTitleLength] : clean;
    }

    private void Apply(TaskItem task)
    {
        lock (_gate)
        {
            var index = _tasks.FindIndex(t => t.Id == task.Id);
            if (index >= 0)
            {
                _tasks[index] = task;
            }
            else
            {
                _tasks.Add(task);
            }
        }

        Persist(store => store.UpsertAsync(task));
        CheckReminders();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Persist(Func<ITaskStore, Task> write) => _writer.Enqueue(() => write(_store));

    /// <summary>Completes when every change so far is saved.</summary>
    public Task FlushAsync() => _writer.FlushAsync();

    // ------------------------------------------------------------ reminders

    /// <summary>Fires reminders that are due and arms the timer for the next one. Public for tests.</summary>
    public void CheckReminders()
    {
        var now = _time.GetUtcNow();
        List<TaskItem> due;
        DateTimeOffset? next;
        lock (_gate)
        {
            due = _tasks.Where(t => t.HasPendingReminder && t.RemindAt <= now).ToList();
            foreach (var t in due)
            {
                var index = _tasks.FindIndex(x => x.Id == t.Id);
                _tasks[index] = t with { Reminded = true };
            }

            next = _tasks.Where(t => t.HasPendingReminder && t.RemindAt > now).Min(t => t.RemindAt);
            _reminder?.Dispose();
            _reminder = next is { } at && !_disposed
                ? _time.CreateTimer(_ => CheckReminders(), null, Clamp(at - now), Timeout.InfiniteTimeSpan)
                : null;
        }

        foreach (var task in due)
        {
            var fired = task with { Reminded = true };
            Persist(store => store.UpsertAsync(fired));
            _logger.LogInformation("Task reminder.");
            _states.Post(new IslandActivity
            {
                Id = ReminderPrefix + task.Id,
                Kind = IslandActivityKind.SystemEvent,
                Priority = IslandPriority.High,
                Duration = ReminderVisibleFor,
                RequestsPeek = true,
                Glyph = "",
                Title = task.Title,
                Subtitle = Loc.Get("Tasks_Reminder"),
                Payload = new TaskReminderPayload(fired),
            });
            ReminderDue?.Invoke(this, fired);
        }

        if (due.Count > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Timers cannot wait longer than ~49 days; a far reminder re-arms on the way.</summary>
    private static TimeSpan Clamp(TimeSpan wait) =>
        wait < TimeSpan.Zero ? TimeSpan.Zero : wait > TimeSpan.FromDays(30) ? TimeSpan.FromDays(30) : wait;
}
