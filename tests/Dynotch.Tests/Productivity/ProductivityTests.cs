using Dynotch.Core.Islands;
using Dynotch.Core.Productivity;
using Dynotch.Infrastructure.Persistence;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Productivity;

public class ProductivityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dynotch-prod-" + Guid.NewGuid().ToString("N"));

    public ProductivityTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class MemoryTasks : ITaskStore
    {
        public Dictionary<string, TaskItem> Rows { get; } = [];
        public Task<IReadOnlyList<TaskItem>> LoadAsync(CancellationToken c = default) => Task.FromResult<IReadOnlyList<TaskItem>>(Rows.Values.ToList());
        public Task UpsertAsync(TaskItem task, CancellationToken c = default) { Rows[task.Id] = task; return Task.CompletedTask; }
        public Task DeleteAsync(string id, CancellationToken c = default) { Rows.Remove(id); return Task.CompletedTask; }
    }

    private sealed class MemoryNotes : INoteStore
    {
        public Dictionary<string, NoteItem> Rows { get; } = [];
        public Task<IReadOnlyList<NoteItem>> LoadAsync(CancellationToken c = default) => Task.FromResult<IReadOnlyList<NoteItem>>(Rows.Values.ToList());
        public Task UpsertAsync(NoteItem note, CancellationToken c = default) { Rows[note.Id] = note; return Task.CompletedTask; }
        public Task DeleteAsync(string id, CancellationToken c = default) { Rows.Remove(id); return Task.CompletedTask; }
    }

    private sealed class MemoryLaunch : IQuickLaunchStore
    {
        public List<QuickLaunchItem> Saved { get; private set; } = [];
        public Task<IReadOnlyList<QuickLaunchItem>> LoadAsync(CancellationToken c = default) => Task.FromResult<IReadOnlyList<QuickLaunchItem>>(Saved);
        public Task SaveAsync(IReadOnlyList<QuickLaunchItem> items, CancellationToken c = default) { Saved = items.ToList(); return Task.CompletedTask; }
    }

    private sealed class FakeLauncher : IQuickLauncher
    {
        public List<string> Launched { get; } = [];
        public bool Launch(QuickLaunchItem item) { Launched.Add(item.Target); return true; }
    }

    // ------------------------------------------------------------ tasks

    private static (TasksModule Module, MemoryTasks Store, IslandStateMachine States, FakeTimeProvider Time) Tasks()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero));
        time.SetLocalTimeZone(TimeZoneInfo.Utc);
        var states = new IslandStateMachine(time);
        var store = new MemoryTasks();
        return (new TasksModule(store, states, time), store, states, time);
    }

    [Fact]
    public async Task Tasks_split_into_today_upcoming_and_completed()
    {
        var (tasks, store, _, _) = Tasks();
        await tasks.StartAsync(default);
        var today = tasks.Today;

        var noDate = tasks.Add("Sin fecha");
        var overdue = tasks.Add("Atrasada", due: today.AddDays(-2));
        var important = tasks.Add("Importante hoy", TaskPriority.High, today);
        var normal = tasks.Add("Normal hoy", due: today);
        var later = tasks.Add("Luego", due: today.AddDays(3));
        var done = tasks.Add("Hecha");
        tasks.SetCompleted(done.Id, true);
        await tasks.FlushAsync();

        Assert.Equal([overdue.Id, important.Id, normal.Id, noDate.Id], tasks.View(TaskView.Today).Select(t => t.Id));
        Assert.Equal([later.Id], tasks.View(TaskView.Upcoming).Select(t => t.Id));
        Assert.Equal([done.Id], tasks.View(TaskView.Completed).Select(t => t.Id));
        Assert.True(store.Rows[done.Id].Completed);

        tasks.SetCompleted(done.Id, false);
        Assert.Empty(tasks.View(TaskView.Completed));
        tasks.SetCompleted(done.Id, true);
        tasks.ClearCompleted();
        await tasks.FlushAsync();
        Assert.False(store.Rows.ContainsKey(done.Id));
        Assert.Equal(5, store.Rows.Count);
    }

    [Fact]
    public async Task Task_edits_are_cleaned_and_saved()
    {
        var (tasks, store, _, _) = Tasks();
        await tasks.StartAsync(default);
        var task = tasks.Add("  Comprar\r\npan  ");
        Assert.Equal("Comprar pan", task.Title);

        tasks.Update(task with { Title = "Comprar leche", Priority = TaskPriority.Medium });
        await tasks.FlushAsync();
        Assert.Equal("Comprar leche", store.Rows[task.Id].Title);
        Assert.Equal(TaskPriority.Medium, store.Rows[task.Id].Priority);

        tasks.Delete(task.Id);
        await tasks.FlushAsync();
        Assert.Empty(store.Rows);
    }

    [Fact]
    public async Task Reminder_goes_off_once_at_its_time()
    {
        var (tasks, store, states, time) = Tasks();
        await tasks.StartAsync(default);
        var fired = new List<TaskItem>();
        tasks.ReminderDue += (_, t) => fired.Add(t);

        var task = tasks.Add("Llamar", remindAt: time.GetUtcNow().AddMinutes(30));
        time.Advance(TimeSpan.FromMinutes(29));
        Assert.Empty(fired);

        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Single(fired);
        Assert.Contains(states.Active, a => a.Id == TasksModule.ReminderPrefix + task.Id && a.RequestsPeek);
        await tasks.FlushAsync();
        Assert.True(store.Rows[task.Id].Reminded);

        time.Advance(TimeSpan.FromHours(1));
        Assert.Single(fired);

        // Moving the reminder arms it again.
        tasks.Update(tasks.Find(task.Id)! with { RemindAt = time.GetUtcNow().AddMinutes(5) });
        time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(2, fired.Count);
    }

    [Fact]
    public async Task Missed_reminder_goes_off_at_start_but_not_for_completed_tasks()
    {
        var (tasks, store, _, time) = Tasks();
        var past = time.GetUtcNow().AddHours(-1);
        store.Rows["a"] = new TaskItem { Id = "a", Title = "Pendiente", RemindAt = past, CreatedAt = past };
        store.Rows["b"] = new TaskItem { Id = "b", Title = "Hecha", RemindAt = past, Completed = true, CreatedAt = past };
        var fired = new List<string>();
        tasks.ReminderDue += (_, t) => fired.Add(t.Id);

        await tasks.StartAsync(default);
        Assert.Equal(["a"], fired);
    }

    // ------------------------------------------------------------ notes

    [Fact]
    public async Task Notes_create_edit_pin_color_search_and_delete()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero));
        var store = new MemoryNotes();
        var notes = new NotesModule(store, time);
        await notes.StartAsync(default);

        var shopping = notes.Create("Compras\nleche\npan");
        time.Advance(TimeSpan.FromMinutes(1));
        var idea = notes.Create("Idea de canción");
        Assert.Equal("Compras", shopping.Title);
        Assert.Equal("leche pan", shopping.Preview);
        Assert.Equal([idea.Id, shopping.Id], notes.Search().Select(n => n.Id)); // newest first

        notes.SetPinned(shopping.Id, true);
        notes.SetColor(shopping.Id, NoteColor.Yellow);
        Assert.Equal([shopping.Id, idea.Id], notes.Search().Select(n => n.Id)); // pinned first

        Assert.Equal([idea.Id], notes.Search("CANCION").Select(n => n.Id)); // case and accents ignored
        Assert.Empty(notes.Search("nada"));

        var before = notes.Find(idea.Id)!.UpdatedAt;
        time.Advance(TimeSpan.FromMinutes(1));
        notes.SetText(idea.Id, "Idea de canción");
        Assert.Equal(before, notes.Find(idea.Id)!.UpdatedAt); // unchanged text keeps its date
        notes.SetText(idea.Id, "Idea de canción\nestribillo");
        Assert.True(notes.Find(idea.Id)!.UpdatedAt > before);

        var empty = notes.Create();
        notes.DeleteIfEmpty(empty.Id);
        notes.Delete(idea.Id);
        await notes.FlushAsync();
        Assert.Equal([shopping.Id], store.Rows.Keys);
        Assert.Equal(NoteColor.Yellow, store.Rows[shopping.Id].Color);
        Assert.True(store.Rows[shopping.Id].Pinned);
    }

    // ------------------------------------------------------------ quick launch

    [Fact]
    public async Task Quick_launch_validates_names_orders_and_launches()
    {
        var store = new MemoryLaunch();
        var launcher = new FakeLauncher();
        var launch = new QuickLaunchModule(store, launcher);
        await launch.StartAsync(default);

        Assert.True(launch.Add(new QuickLaunchItem { Kind = QuickLaunchKind.App, Target = @"C:\Windows\notepad.exe", Arguments = " -x " }));
        Assert.True(launch.Add(new QuickLaunchItem { Kind = QuickLaunchKind.Url, Target = "https://www.github.com/" }));
        Assert.True(launch.Add(new QuickLaunchItem { Kind = QuickLaunchKind.Folder, Target = @"D:\Proyectos\", Arguments = "ignored" }));
        Assert.False(launch.Add(new QuickLaunchItem { Kind = QuickLaunchKind.Url, Target = "javascript:alert(1)" }));
        Assert.False(launch.Add(new QuickLaunchItem { Kind = QuickLaunchKind.File, Target = "relative.txt" }));

        var items = launch.Items;
        Assert.Equal(["notepad", "github.com", "Proyectos"], items.Select(i => i.Name));
        Assert.Equal("-x", items[0].Arguments);
        Assert.Equal(string.Empty, items[2].Arguments);

        launch.Reorder([items[2].Id, items[0].Id]);
        Assert.Equal(["Proyectos", "notepad", "github.com"], launch.Items.Select(i => i.Name));

        Assert.True(launch.Launch(items[1].Id));
        Assert.Equal(["https://www.github.com/"], launcher.Launched);

        launch.Remove(items[0].Id);
        await launch.FlushAsync();
        Assert.Equal(["Proyectos", "github.com"], store.Saved.Select(i => i.Name));
    }

    // ------------------------------------------------------------ SQLite

    [Fact]
    public async Task Stores_roundtrip_in_sqlite()
    {
        var db = new SqliteDatabase(Path.Combine(_dir, "p.db"));
        var tasks = new SqliteTaskStore(db);
        var notes = new SqliteNoteStore(db);
        var launch = new SqliteQuickLaunchStore(db);
        var at = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(-6));

        var task = new TaskItem { Title = "Té", Priority = TaskPriority.High, Due = new DateOnly(2026, 12, 3), RemindAt = at, CreatedAt = at };
        await tasks.UpsertAsync(task);
        await tasks.UpsertAsync(task with { Completed = true, CompletedAt = at });
        Assert.Equal(task with { Completed = true, CompletedAt = at }, Assert.Single(await tasks.LoadAsync()));
        await tasks.DeleteAsync(task.Id);
        Assert.Empty(await tasks.LoadAsync());

        var note = new NoteItem { Text = "Hola\nmundo", Color = NoteColor.Purple, Pinned = true, CreatedAt = at, UpdatedAt = at };
        await notes.UpsertAsync(note);
        Assert.Equal(note, Assert.Single(await notes.LoadAsync()));

        var a = new QuickLaunchItem { Kind = QuickLaunchKind.Url, Name = "A", Target = "https://a.example" };
        var b = new QuickLaunchItem { Kind = QuickLaunchKind.App, Name = "B", Target = @"C:\b.exe", Arguments = "--x", IconPath = @"C:\b.png" };
        await launch.SaveAsync([b, a]);
        Assert.Equal([b, a], await launch.LoadAsync());
        await launch.SaveAsync([a]);
        Assert.Equal([a], await launch.LoadAsync());
    }
}
