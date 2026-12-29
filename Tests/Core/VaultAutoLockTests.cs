namespace Vault.Tests.Core;

public sealed class VaultAutoLockTests
{
    private readonly ManualClock _clock = new();
    private readonly VaultService _vault = new(new MemoryVaultStorage(), new TestCryptoService(), new VaultEncryptionOptions());

    [Fact]
    public async Task The_vault_is_locked_after_the_inactivity_delay()
    {
        var autoLock = await OpenAsync();

        _clock.Advance(TimeSpan.FromMinutes(4.9));
        autoLock.Check();
        Assert.True(_vault.IsUnlocked);

        _clock.Advance(TimeSpan.FromMinutes(0.1));
        autoLock.Check();
        Assert.False(_vault.IsUnlocked);
        Assert.True(autoLock.LockedAutomatically);
    }

    [Fact]
    public async Task Activity_starts_the_delay_again()
    {
        var autoLock = await OpenAsync();

        for (var i = 0; i < 3; i++)
        {
            _clock.Advance(TimeSpan.FromMinutes(4));
            autoLock.ReportActivity();
        }

        Assert.True(_vault.IsUnlocked);
    }

    [Fact]
    public async Task The_activity_that_wakes_up_the_device_locks_an_expired_vault()
    {
        var autoLock = await OpenAsync();

        // No check in between: the timers were suspended
        _clock.Advance(TimeSpan.FromHours(8));
        autoLock.ReportActivity();

        Assert.False(_vault.IsUnlocked);
    }

    [Theory]
    [InlineData(59, true)]
    [InlineData(60, false)]
    public async Task The_vault_is_locked_when_the_page_stays_hidden(int seconds, bool unlocked)
    {
        var autoLock = await OpenAsync();

        autoLock.ReportVisibility(false);
        _clock.Advance(TimeSpan.FromSeconds(seconds));
        autoLock.ReportVisibility(true);

        Assert.Equal(unlocked, _vault.IsUnlocked);
    }

    [Fact]
    public async Task On_hold_the_vault_stays_open_until_the_delay_starts_again()
    {
        var autoLock = await OpenAsync();

        autoLock.ToggleHold();
        autoLock.ReportVisibility(false);
        _clock.Advance(TimeSpan.FromHours(1));
        autoLock.ReportVisibility(true);
        Assert.True(_vault.IsUnlocked);

        autoLock.ToggleHold();
        autoLock.Check();
        Assert.True(_vault.IsUnlocked);
        _clock.Advance(TimeSpan.FromMinutes(5));
        autoLock.Check();
        Assert.False(_vault.IsUnlocked);
    }

    [Fact]
    public async Task Locking_ends_the_hold_and_unlocking_starts_a_full_delay()
    {
        var autoLock = await OpenAsync();
        autoLock.ToggleHold();

        _vault.Lock();
        Assert.False(autoLock.IsOnHold);
        Assert.False(autoLock.LockedAutomatically);

        _clock.Advance(TimeSpan.FromHours(1));
        await UnlockAsync();
        autoLock.Check();
        Assert.True(_vault.IsUnlocked);
    }

    [Fact]
    public async Task A_zero_delay_disables_its_rule()
    {
        var autoLock = await OpenAsync(new VaultAutoLockOptions { Inactivity = TimeSpan.Zero, Hidden = TimeSpan.Zero });

        autoLock.ReportVisibility(false);
        _clock.Advance(TimeSpan.FromDays(1));
        autoLock.Check();

        Assert.False(autoLock.IsEnabled);
        Assert.True(_vault.IsUnlocked);
    }

    [Fact]
    public async Task Changes_received_from_another_device_are_not_an_activity()
    {
        var autoLock = await OpenAsync();
        var other = new VaultService(new MemoryVaultStorage(), new TestCryptoService(), new VaultEncryptionOptions());
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        await other.UnlockAsync(TestCryptoService.Passphrase, cancellationToken);
        var date = DateTimeOffset.UtcNow;
        await other.AddAsync(new PasswordEntry { Id = Guid.NewGuid(), Label = "Entry", Password = "p", CreatedAt = date, UpdatedAt = date }, cancellationToken);

        _clock.Advance(TimeSpan.FromMinutes(4));
        Assert.True(await _vault.MergeAsync(other.GetStoredFile(), cancellationToken));
        _clock.Advance(TimeSpan.FromMinutes(1));
        autoLock.Check();

        Assert.False(_vault.IsUnlocked);
    }

    private async Task<VaultAutoLock> OpenAsync(VaultAutoLockOptions? options = null)
    {
        var autoLock = new VaultAutoLock(_vault, options ?? new VaultAutoLockOptions(), _clock);
        await UnlockAsync();
        return autoLock;
    }

    private Task UnlockAsync()
    {
        return _vault.UnlockAsync(TestCryptoService.Passphrase, Xunit.TestContext.Current.CancellationToken);
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public void Advance(TimeSpan time)
        {
            _now += time;
        }

        public override DateTimeOffset GetUtcNow()
        {
            return _now;
        }
    }
}
