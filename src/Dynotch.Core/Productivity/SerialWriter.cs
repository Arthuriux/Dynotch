using Microsoft.Extensions.Logging;

namespace Dynotch.Core.Productivity;

/// <summary>
/// Runs store writes one after another, in the order they were asked for, off the caller's thread. A failed write
/// is logged and never blocks the next one.
/// </summary>
internal sealed class SerialWriter(ILogger logger, string what)
{
    private readonly object _gate = new();
    private Task _tail = Task.CompletedTask;

    public void Enqueue(Func<Task> write)
    {
        lock (_gate)
        {
            _tail = _tail.ContinueWith(async _ =>
            {
                try
                {
                    await write().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "{What} could not be saved.", what);
                }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
        }
    }

    /// <summary>Completes when every write asked for so far is done.</summary>
    public Task FlushAsync()
    {
        lock (_gate)
        {
            return _tail;
        }
    }
}
