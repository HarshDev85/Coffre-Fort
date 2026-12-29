namespace Vault.Tests.Core;

public sealed class VaultSynchronizerTests
{
    private const string PcFile = "PC-1a2b.enc";
    private const string PhoneFile = "Android-3c4d.enc";
    private static readonly VaultRemoteCredentials _credentials = new("coffre", "throwaway");

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_device_writes_its_own_file_and_receives_the_changes_of_the_other()
    {
        var remote = new MemoryVaultRemote();
        var (pc, phone) = (await NewDeviceAsync(remote), await NewDeviceAsync(remote));
        await pc.Vault.AddAsync(NewEntry("From the PC"), Token);
        await phone.Vault.AddAsync(NewEntry("From the phone"), Token);

        Assert.Empty(await pc.Synchronizer.SynchronizeAsync(PcFile, _credentials, Token));
        Assert.Empty(await phone.Synchronizer.SynchronizeAsync(PhoneFile, _credentials, Token));
        Assert.Empty(await pc.Synchronizer.SynchronizeAsync(PcFile, _credentials, Token));

        Assert.Equal(["From the PC", "From the phone"], Labels(pc.Vault));
        Assert.Equal(["From the PC", "From the phone"], Labels(phone.Vault));
        Assert.Equal([PcFile, PhoneFile, PcFile], remote.Writes);
        Assert.Equal(pc.Vault.GetStoredFile(), remote.Files[PcFile]);
        Assert.Equal(phone.Vault.GetStoredFile(), remote.Files[PhoneFile]);
    }

    [Fact]
    public async Task Nothing_is_written_when_everything_is_up_to_date()
    {
        var remote = new MemoryVaultRemote();
        var pc = await NewDeviceAsync(remote);
        await pc.Synchronizer.SynchronizeAsync(PcFile, _credentials, Token);
        var stored = pc.Vault.GetStoredFile();

        await pc.Synchronizer.SynchronizeAsync(PcFile, _credentials, Token);

        Assert.Single(remote.Writes);
        Assert.Equal(stored, pc.Vault.GetStoredFile());
    }

    [Theory]
    [InlineData("not a vault", VaultErrorCode.DecryptionFailed)]
    [InlineData("""{"version":3""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":4,"entries":[]}""", VaultErrorCode.NewerContent)]
    public async Task A_file_that_cannot_be_read_is_reported_left_as_it_is_and_does_not_block_the_others(string content, VaultErrorCode code)
    {
        var remote = new MemoryVaultRemote();
        var phone = await NewDeviceAsync(remote);
        await phone.Vault.AddAsync(NewEntry("From the phone"), Token);
        await phone.Synchronizer.SynchronizeAsync(PhoneFile, _credentials, Token);
        var damaged = content.StartsWith('{') ? TestCryptoService.Seal(content) : content;
        remote.Files["A-damaged.enc"] = damaged;
        var pc = await NewDeviceAsync(remote);

        var problems = await pc.Synchronizer.SynchronizeAsync(PcFile, _credentials, Token);

        Assert.Equal([new VaultSyncProblem("A-damaged.enc", code)], problems);
        Assert.Equal(damaged, remote.Files["A-damaged.enc"]);
        Assert.Equal(["From the phone"], Labels(pc.Vault));
        Assert.Equal(pc.Vault.GetStoredFile(), remote.Files[PcFile]);
    }

    [Fact]
    public async Task The_damaged_file_of_this_device_is_written_again()
    {
        var remote = new MemoryVaultRemote();
        var pc = await NewDeviceAsync(remote);
        remote.Files[PcFile] = "interrupted";

        Assert.Empty(await pc.Synchronizer.SynchronizeAsync(PcFile, _credentials, Token));

        Assert.Equal(pc.Vault.GetStoredFile(), remote.Files[PcFile]);
    }

    [Fact]
    public async Task The_file_of_this_device_written_by_a_newer_application_is_not_replaced()
    {
        var remote = new MemoryVaultRemote();
        var pc = await NewDeviceAsync(remote);
        var newer = TestCryptoService.Seal("""{"version":4}""");
        remote.Files[PcFile] = newer;

        var error = await Assert.ThrowsAsync<VaultException>(() => pc.Synchronizer.SynchronizeAsync(PcFile, _credentials, Token));

        Assert.Equal(VaultErrorCode.NewerContent, error.Code);
        Assert.Equal(newer, remote.Files[PcFile]);
    }

    [Fact]
    public async Task A_vault_restored_from_an_old_backup_gets_back_the_changes_of_its_own_file()
    {
        var remote = new MemoryVaultRemote();
        var pc = await NewDeviceAsync(remote);
        var backup = await pc.Vault.ExportAsync(Token);
        await pc.Vault.AddAsync(NewEntry("After the backup"), Token);
        await pc.Synchronizer.SynchronizeAsync(PcFile, _credentials, Token);

        await pc.Vault.ImportAsync(backup, TestCryptoService.Passphrase, Token);
        await pc.Synchronizer.SynchronizeAsync(PcFile, _credentials, Token);

        Assert.Equal(["After the backup"], Labels(pc.Vault));
    }

    [Fact]
    public async Task An_unreachable_router_changes_nothing_and_the_exchange_carries_on_later()
    {
        var remote = new MemoryVaultRemote { IsReachable = false };
        var pc = await NewDeviceAsync(remote);

        var error = await Assert.ThrowsAsync<VaultException>(() => pc.Synchronizer.SynchronizeAsync(PcFile, _credentials, Token));
        await pc.Vault.AddAsync(NewEntry("Away from home"), Token);
        remote.IsReachable = true;
        await pc.Synchronizer.SynchronizeAsync(PcFile, _credentials, Token);

        Assert.Equal(VaultErrorCode.RemoteUnreachable, error.Code);
        Assert.Equal(pc.Vault.GetStoredFile(), remote.Files[PcFile]);
    }

    [Fact]
    public async Task A_change_made_in_another_tab_is_reloaded_then_merged()
    {
        var remote = new MemoryVaultRemote();
        var phone = await NewDeviceAsync(remote);
        await phone.Vault.AddAsync(NewEntry("From the phone"), Token);
        await phone.Synchronizer.SynchronizeAsync(PhoneFile, _credentials, Token);
        var pc = await NewDeviceAsync(remote);
        var otherTab = await NewDeviceAsync(remote, pc.Storage);
        await otherTab.Vault.AddAsync(NewEntry("From the other tab"), Token);

        await pc.Synchronizer.SynchronizeAsync(PcFile, _credentials, Token);

        Assert.Equal(["From the other tab", "From the phone"], Labels(pc.Vault));
        Assert.Equal(await pc.Storage.LoadAsync(Token), remote.Files[PcFile]);
    }

    [Fact]
    public async Task Nothing_is_sent_once_the_vault_is_locked()
    {
        var remote = new MemoryVaultRemote();
        var pc = await NewDeviceAsync(remote);
        remote.OnListed = pc.Vault.Lock;

        var error = await Assert.ThrowsAsync<VaultException>(() => pc.Synchronizer.SynchronizeAsync(PcFile, _credentials, Token));

        Assert.Equal(VaultErrorCode.Locked, error.Code);
        Assert.Empty(remote.Files);
    }

    [Theory]
    [InlineData("PC-bureau_7f3a.enc", true)]
    [InlineData("PC bureau.enc", false)]
    [InlineData("../autre.enc", false)]
    [InlineData("PC.txt", false)]
    [InlineData("PC.enc\n", false)]
    [InlineData(".enc", false)]
    [InlineData(null, false)]
    public void Only_simple_file_names_are_accepted(string? fileName, bool expected)
    {
        Assert.Equal(expected, VaultSynchronizer.IsValidFileName(fileName));
    }

    [Fact]
    public void The_password_of_the_account_is_never_part_of_a_text()
    {
        Assert.DoesNotContain("throwaway", $"{_credentials}", StringComparison.Ordinal);
    }

    private static async Task<Device> NewDeviceAsync(MemoryVaultRemote remote, MemoryVaultStorage? storage = null)
    {
        storage ??= new MemoryVaultStorage();
        var vault = new VaultService(storage, new TestCryptoService(), new VaultEncryptionOptions());
        await vault.UnlockAsync(TestCryptoService.Passphrase, Token);
        return new Device(vault, storage, new VaultSynchronizer(vault, remote));
    }

    private static IEnumerable<string> Labels(VaultService vault)
    {
        return vault.Search(null).Select(entry => entry.Label).Order(StringComparer.Ordinal);
    }

    private static PasswordEntry NewEntry(string label)
    {
        var now = DateTimeOffset.UtcNow;
        return new PasswordEntry { Id = Guid.NewGuid(), Label = label, Password = "secret-value", CreatedAt = now, UpdatedAt = now };
    }

    private sealed record Device(VaultService Vault, MemoryVaultStorage Storage, VaultSynchronizer Synchronizer);

    /// <summary>
    /// Remote folder in memory, shared by the devices of a test.
    /// </summary>
    private sealed class MemoryVaultRemote : IVaultRemote
    {
        public SortedDictionary<string, string> Files { get; } = new(StringComparer.Ordinal);

        public List<string> Writes { get; } = [];

        public bool IsReachable { get; set; } = true;

        public Action? OnListed { get; set; }

        public Task<IReadOnlyList<string>> ListAsync(VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
        {
            EnsureReachable();
            OnListed?.Invoke();
            return Task.FromResult<IReadOnlyList<string>>([.. Files.Keys]);
        }

        public Task<string?> ReadAsync(string fileName, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
        {
            EnsureReachable();
            return Task.FromResult(Files.GetValueOrDefault(fileName));
        }

        public Task WriteAsync(string fileName, string encryptedFileJson, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
        {
            EnsureReachable();
            Files[fileName] = encryptedFileJson;
            Writes.Add(fileName);
            return Task.CompletedTask;
        }

        private void EnsureReachable()
        {
            if (!IsReachable)
            {
                throw new VaultException(VaultErrorCode.RemoteUnreachable);
            }
        }
    }
}
