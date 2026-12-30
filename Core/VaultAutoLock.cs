namespace Vault.Core;

/// <summary>
/// Delays of the automatic lock.
/// </summary>
public sealed class VaultAutoLockOptions
{
    /// <summary>The number of minutes without activity used when the settings give none.</summary>
    public const int DefaultInactivityMinutes = 5;

    /// <summary>The number of seconds with the page hidden used when the settings give none.</summary>
    public const int DefaultHiddenSeconds = 60;

    /// <summary>Gets or sets the time without activity after which the vault is locked; zero disables this rule.</summary>
    public TimeSpan Inactivity { get; set; } = TimeSpan.FromMinutes(DefaultInactivityMinutes);

    /// <summary>Gets or sets the time with the page hidden after which the vault is locked; zero disables this rule.</summary>
    public TimeSpan Hidden { get; set; } = TimeSpan.FromSeconds(DefaultHiddenSeconds);
}

/// <summary>
/// Locks the vault after a time without activity, or with the page hidden.
/// </summary>
/// <remarks>
/// The delays are compared with the clock instead of relying on timers, which browsers slow down or suspend for a
/// hidden page or a sleeping device. Every report checks the delays first: the activity that wakes up the device
/// locks an expired vault instead of extending its time.
/// </remarks>
public sealed class VaultAutoLock
{
    private readonly VaultService _vault;
    private readonly VaultAutoLockOptions _options;
    private readonly TimeProvider _timeProvider;
    private DateTimeOffset _lastActivity;
    private DateTimeOffset? _hiddenSince;
    private bool _wasUnlocked;

    /// <summary>
    /// Initializes a new instance of the <see cref="VaultAutoLock"/> class.
    /// </summary>
    /// <param name="vault">The vault to lock.</param>
    /// <param name="options">The delays.</param>
    /// <param name="timeProvider">The clock.</param>
    public VaultAutoLock(VaultService vault, VaultAutoLockOptions options, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Inactivity, TimeSpan.Zero, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Hidden, TimeSpan.Zero, nameof(options));

        _vault = vault;
        _options = options;
        _timeProvider = timeProvider;
        _lastActivity = timeProvider.GetUtcNow();
        _wasUnlocked = vault.IsUnlocked;
        // This object and the vault have the same lifetime: no need to unsubscribe
        _vault.StateChanged += OnVaultStateChanged;
    }

    /// <summary>
    /// Gets whether at least one rule is enabled.
    /// </summary>
    public bool IsEnabled => _options.Inactivity > TimeSpan.Zero || _options.Hidden > TimeSpan.Zero;

    /// <summary>
    /// Gets whether the automatic lock is on hold; it starts again when the vault is locked.
    /// </summary>
    public bool IsOnHold { get; private set; }

    /// <summary>
    /// Gets whether the vault was last locked automatically, until it is unlocked again.
    /// </summary>
    public bool LockedAutomatically { get; private set; }

    /// <summary>
    /// Put the automatic lock on hold, or start it again with its full delay.
    /// </summary>
    public void ToggleHold()
    {
        IsOnHold = !IsOnHold && _vault.IsUnlocked;
        _lastActivity = _timeProvider.GetUtcNow();
    }

    /// <summary>
    /// Report that the user is active (keyboard, pointer...).
    /// </summary>
    public void ReportActivity()
    {
        Check();
        _lastActivity = _timeProvider.GetUtcNow();
    }

    /// <summary>
    /// Report that the page is hidden (other tab, minimized window, other application) or visible again.
    /// </summary>
    /// <param name="visible">Indicates whether the page is visible.</param>
    public void ReportVisibility(bool visible)
    {
        Check();
        var now = _timeProvider.GetUtcNow();
        if (visible)
        {
            _hiddenSince = null;
            _lastActivity = now;
        }
        else
        {
            _hiddenSince ??= now;
        }
    }

    /// <summary>
    /// Lock the vault when a delay is over; to call regularly.
    /// </summary>
    public void Check()
    {
        if (!_vault.IsUnlocked || IsOnHold)
        {
            return;
        }

        var now = _timeProvider.GetUtcNow();
        if (IsOver(_options.Inactivity, _lastActivity, now) ||
            (_hiddenSince is { } hiddenSince && IsOver(_options.Hidden, hiddenSince, now)))
        {
            // Set first: the views are refreshed by the lock itself
            LockedAutomatically = true;
            _vault.Lock();
        }
    }

    private static bool IsOver(TimeSpan delay, DateTimeOffset start, DateTimeOffset now)
    {
        return delay > TimeSpan.Zero && now - start >= delay;
    }

    private void OnVaultStateChanged()
    {
        if (!_vault.IsUnlocked)
        {
            IsOnHold = false;
        }
        else if (!_wasUnlocked)
        {
            // Not when the vault only received changes of another device: this is not an activity of the user
            LockedAutomatically = false;
            _lastActivity = _timeProvider.GetUtcNow();
        }

        _wasUnlocked = _vault.IsUnlocked;
    }
}
