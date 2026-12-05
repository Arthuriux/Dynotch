namespace Dynotch.Core.Transfer;

/// <summary>
/// One phone ↔ PC session: secret token (in the QR code), a 6-digit code as an alternative, expiry, size limit,
/// files offered to the phone and the confirmation hook for incoming files. Thread-safe.
/// </summary>
public sealed class TransferSession
{
    public const int MaxCodeAttempts = 5;
    private readonly object _gate = new();
    private readonly List<OfferedFile> _offered = [];
    private readonly List<TransferRecord> _records = [];
    private readonly TimeProvider _time;
    private int _failedCodes;
    private PhoneDevice? _device;

    public TransferSession(TimeSpan lifetime, long maxBytes, string destinationFolder, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFolder);
        _time = time ?? TimeProvider.System;
        Token = TransferSecurity.NewToken();
        Code = TransferSecurity.NewCode();
        ExpiresAt = _time.GetUtcNow() + lifetime;
        MaxBytes = Math.Max(1, maxBytes);
        DestinationFolder = destinationFolder;
    }

    public string Token { get; }

    public string Code { get; }

    public DateTimeOffset ExpiresAt { get; }

    public long MaxBytes { get; }

    public string DestinationFolder { get; }

    /// <summary>Base address of the session page (set when the server starts).</summary>
    public Uri? Url { get; set; }

    /// <summary>Address without the token, where the 6-digit code can be typed.</summary>
    public Uri? CodeUrl { get; set; }

    public bool IsClosed { get; private set; }

    public bool IsCodeLocked
    {
        get { lock (_gate) { return _failedCodes >= MaxCodeAttempts; } }
    }

    public bool IsActive => !IsClosed && _time.GetUtcNow() < ExpiresAt;

    public TimeSpan Remaining => IsClosed ? TimeSpan.Zero : ExpiresAt - _time.GetUtcNow() is { } r && r > TimeSpan.Zero ? r : TimeSpan.Zero;

    /// <summary>Decides whether an incoming file is accepted (the UI asks the user). Null = reject everything.</summary>
    public Func<IncomingFile, CancellationToken, Task<bool>>? ConfirmAsync { get; set; }

    public IReadOnlyList<OfferedFile> Offered
    {
        get { lock (_gate) { return _offered.ToArray(); } }
    }

    public IReadOnlyList<TransferRecord> Records
    {
        get { lock (_gate) { return _records.ToArray(); } }
    }

    /// <summary>
    /// The phone that opened the session page, or null. The page asks for the file list every few seconds, so a
    /// device not heard from for <see cref="PhoneDevice.ConnectedWindow"/> has left (closed the page, screen off).
    /// </summary>
    public PhoneDevice? Device
    {
        get { lock (_gate) { return _device; } }
    }

    public bool IsDeviceConnected
    {
        get { lock (_gate) { return _device is { } d && IsActive && _time.GetUtcNow() - d.LastSeen < PhoneDevice.ConnectedWindow; } }
    }

    /// <summary>Called on every request with a valid token. Raises <see cref="Changed"/> when a phone arrives or changes.</summary>
    public void NoteDevice(string address, string? userAgent)
    {
        var now = _time.GetUtcNow();
        bool changed;
        lock (_gate)
        {
            var name = PhoneDevice.NameFrom(userAgent);
            var returning = _device is { } d && now - d.LastSeen >= PhoneDevice.ConnectedWindow;
            changed = _device is null || returning || _device.Address != address || _device.Name != name;
            _device = changed
                ? new PhoneDevice(name, address, now, now)
                : _device! with { LastSeen = now };
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Offers, records or state changed (any thread).</summary>
    public event EventHandler? Changed;

    public event EventHandler<TransferRecord>? Completed;

    public bool IsValidToken(string? token) => IsActive && TransferSecurity.FixedTimeEquals(token, Token);

    /// <summary>Checks the typed code. After <see cref="MaxCodeAttempts"/> wrong codes only the QR code works.</summary>
    public bool TryCode(string? code)
    {
        lock (_gate)
        {
            if (!IsActive || _failedCodes >= MaxCodeAttempts)
            {
                return false;
            }

            if (TransferSecurity.FixedTimeEquals(code?.Trim(), Code))
            {
                return true;
            }

            _failedCodes++;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return false;
    }

    public OfferedFile Offer(string path, string name, long size)
    {
        var file = new OfferedFile(Guid.NewGuid().ToString("N")[..12], path, name, size);
        lock (_gate)
        {
            _offered.Add(file);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return file;
    }

    public void RemoveOffer(string id)
    {
        lock (_gate)
        {
            _offered.RemoveAll(o => o.Id == id);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public OfferedFile? FindOffer(string id)
    {
        lock (_gate)
        {
            return _offered.FirstOrDefault(o => o.Id == id);
        }
    }

    public void Record(TransferRecord record)
    {
        lock (_gate)
        {
            _records.Insert(0, record);
        }

        Completed?.Invoke(this, record);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Close()
    {
        if (IsClosed)
        {
            return;
        }

        IsClosed = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>Serves a session on the local network (implemented in Infrastructure).</summary>
public interface IPhoneTransferProvider
{
    /// <summary>Starts listening on the LAN address; sets <see cref="TransferSession.Url"/>. Port 0 = random.</summary>
    Task StartAsync(TransferSession session, int port, CancellationToken cancellationToken = default);

    Task StopAsync();
}
