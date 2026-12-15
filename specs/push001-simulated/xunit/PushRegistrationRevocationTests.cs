using Rutitas.Infrastructure.Repositories;
using Xunit;

public sealed class PushRegistrationRevocationTests
{
    private static readonly PushBinding BindingA = new("account-a", "session-a", "binding-a", "\"a\"", "dest-a", "key-a");
    private static readonly PushBinding BindingB = new("account-b", "session-b", "binding-b", "\"b\"", "dest-b", "key-b");
    private readonly Store store = new();
    private readonly PushRegistrationCommitService.Scope owner = new("account-a", "session-a", Guid.NewGuid());

    private PushRegistrationCommitService Service => new(store, TimeProvider.System);

    [Fact]
    public async Task RepeatingDeleteRevokesOnlyOnce()
    {
        store.Seed(owner.Installation, BindingA);
        Assert.Equal(204, (await Service.DeleteAsync(owner, BindingA.ETag, default)).Status);
        Assert.Equal(204, (await Service.DeleteAsync(owner, BindingA.ETag, default)).Status);
        Assert.Equal(1, store.Writes);
        Assert.Null(store.Rows[owner.Installation].Binding);
    }

    [Fact]
    public async Task StaleTagForOwnBindingReturns412WithoutWriting()
    {
        store.Seed(owner.Installation, BindingA);
        Assert.Equal(412, (await Service.DeleteAsync(owner, "\"stale\"", default)).Status);
        Assert.Equal(0, store.Writes);
        Assert.Equal(BindingA, store.Rows[owner.Installation].Binding);
    }

    [Fact]
    public async Task RevocationPreservesAnotherInstallationOfTheSameAccount()
    {
        var other = Guid.NewGuid();
        var otherBinding = BindingA with { BindingId = "other-device", ETag = "\"other\"" };
        store.Seed(owner.Installation, BindingA);
        store.Seed(other, otherBinding);
        Assert.Equal(204, (await Service.DeleteAsync(owner, BindingA.ETag, default)).Status);
        Assert.Null(store.Rows[owner.Installation].Binding);
        Assert.Equal(otherBinding, store.Rows[other].Binding);
        Assert.Equal(1, store.Writes);
    }

    [Fact]
    public async Task LateDeleteFromARechecksOwnershipAfterBBinds()
    {
        store.Seed(owner.Installation, BindingA);
        var service = Service;
        var sessionB = owner with { Account = BindingB.AccountRef, Session = BindingB.SessionRef };
        Assert.Equal(204, (await service.DeleteAsync(sessionB, BindingA.ETag, default)).Status);
        Assert.Equal(BindingA, store.Rows[owner.Installation].Binding);
        store.BeforeCommit = () => store.Seed(owner.Installation, BindingB, revision: 2);

        Assert.Equal(204, (await service.DeleteAsync(owner, BindingA.ETag, default)).Status);
        Assert.Equal(BindingB, store.Rows[owner.Installation].Binding);
        Assert.Equal(0, store.Writes);
    }

    private sealed class Store : IPushRegistrationCommitStore
    {
        internal Dictionary<Guid, PushCommitState> Rows { get; } = new();
        internal Action? BeforeCommit { get; set; }
        internal int Writes { get; private set; }

        internal void Seed(Guid id, PushBinding binding, long revision = 1) =>
            Rows[id] = new(id.ToString("D"), revision, binding, []);

        public Task<PushCommitState?> ReadAsync(Guid installation, CancellationToken cancellationToken) =>
            Task.FromResult(Rows.GetValueOrDefault(installation));

        public Task<bool> TryCommitAsync(Guid installation, long? expectedRevision, PushBinding? binding,
            PushReceipt[] receipts, CancellationToken cancellationToken)
        {
            var competingWrite = BeforeCommit;
            BeforeCommit = null;
            competingWrite?.Invoke();
            if (Rows.GetValueOrDefault(installation)?.Revision != expectedRevision)
                return Task.FromResult(false);
            Rows[installation] = new(installation.ToString("D"), (expectedRevision ?? 0) + 1, binding, receipts);
            Writes++;
            return Task.FromResult(true);
        }
    }
}
