using Dynotch.Core.Modules;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Productivity;

/// <summary>Opens a quick-launch item with the shell. Implemented in the app.</summary>
public interface IQuickLauncher
{
    /// <summary>False when the target is missing or Windows refused to open it.</summary>
    bool Launch(QuickLaunchItem item);
}

/// <summary>
/// Quick launch (spec §29): pinned apps, folders, files and URLs, each with icon, name, command and arguments, in an
/// order the user sets by dragging. Only what the user pinned is ever launched.
/// </summary>
public sealed class QuickLaunchModule : IIslandModule
{
    public const int MaxItems = 24;

    private static readonly string[] BlockedSchemes = ["javascript", "vbscript", "data", "file"];

    private readonly IQuickLaunchStore _store;
    private readonly IQuickLauncher _launcher;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private readonly SerialWriter _writer;
    private List<QuickLaunchItem> _items = [];

    public QuickLaunchModule(IQuickLaunchStore store, IQuickLauncher launcher, ILogger<QuickLaunchModule>? logger = null)
    {
        _store = store;
        _launcher = launcher;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _writer = new SerialWriter(_logger, "Quick launch");
    }

    public string Id => "dynotch.quicklaunch";

    public event EventHandler? Changed;

    public IReadOnlyList<QuickLaunchItem> Items
    {
        get
        {
            lock (_gate)
            {
                return _items.ToArray();
            }
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var stored = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                _items = stored.Where(IsValid).Take(MaxItems).ToList();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Quick launch items could not be loaded.");
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public Task StopAsync(CancellationToken cancellationToken) => _writer.FlushAsync();

    public Task FlushAsync() => _writer.FlushAsync();

    /// <summary>A target that can be pinned: an absolute path, or a URL whose scheme is not script or data.</summary>
    public static bool IsValid(QuickLaunchItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Target))
        {
            return false;
        }

        if (item.Kind == QuickLaunchKind.Url)
        {
            return Uri.TryCreate(item.Target.Trim(), UriKind.Absolute, out var uri)
                   && !BlockedSchemes.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase);
        }

        return Path.IsPathFullyQualified(item.Target.Trim());
    }

    /// <summary>The name shown when the user gives none: file or folder name, or the URL's host.</summary>
    public static string DefaultName(QuickLaunchKind kind, string target)
    {
        var t = target.Trim();
        if (kind == QuickLaunchKind.Url)
        {
            return Uri.TryCreate(t, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host)
                ? uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host
                : t;
        }

        var trimmed = t.TrimEnd('\\', '/');
        var name = kind == QuickLaunchKind.App ? Path.GetFileNameWithoutExtension(trimmed) : Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? t : name;
    }

    /// <summary>Adds an item at the end. False when invalid or the list is full.</summary>
    public bool Add(QuickLaunchItem item)
    {
        var clean = Clean(item);
        if (!IsValid(clean))
        {
            return false;
        }

        lock (_gate)
        {
            if (_items.Count >= MaxItems)
            {
                return false;
            }

            _items.Add(clean);
        }

        Save();
        return true;
    }

    public bool Update(QuickLaunchItem item)
    {
        var clean = Clean(item);
        if (!IsValid(clean))
        {
            return false;
        }

        lock (_gate)
        {
            var index = _items.FindIndex(i => i.Id == item.Id);
            if (index < 0)
            {
                return false;
            }

            _items[index] = clean;
        }

        Save();
        return true;
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            if (_items.RemoveAll(i => i.Id == id) == 0)
            {
                return;
            }
        }

        Save();
    }

    /// <summary>Applies an order (after a drag). Ids not given keep their place at the end.</summary>
    public void Reorder(IReadOnlyList<string> ids)
    {
        lock (_gate)
        {
            var byId = _items.ToDictionary(i => i.Id);
            var ordered = ids.Where(byId.ContainsKey).Distinct().Select(id => byId[id]).ToList();
            ordered.AddRange(_items.Where(i => !ordered.Contains(i)));
            if (ordered.SequenceEqual(_items))
            {
                return;
            }

            _items = ordered;
        }

        Save();
    }

    public bool Launch(string id)
    {
        QuickLaunchItem? item;
        lock (_gate)
        {
            item = _items.FirstOrDefault(i => i.Id == id);
        }

        if (item is null)
        {
            return false;
        }

        try
        {
            return _launcher.Launch(item);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Quick launch failed.");
            return false;
        }
    }

    private static QuickLaunchItem Clean(QuickLaunchItem item)
    {
        var target = item.Target?.Trim() ?? string.Empty;
        var name = string.IsNullOrWhiteSpace(item.Name) ? DefaultName(item.Kind, target) : item.Name.Trim();
        return item with
        {
            Target = target,
            Name = name.Length > 60 ? name[..60] : name,
            Arguments = item.Kind == QuickLaunchKind.App ? item.Arguments?.Trim() ?? string.Empty : string.Empty,
            IconPath = string.IsNullOrWhiteSpace(item.IconPath) ? null : item.IconPath.Trim(),
        };
    }

    private void Save()
    {
        var snapshot = Items;
        _writer.Enqueue(() => _store.SaveAsync(snapshot));
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
