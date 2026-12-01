using System.Collections.Immutable;
using System.Text.Json;
using Rutitas.Application.Interfaces;
using Rutitas.Application.RecurringPublications;
using Rutitas.Domain.Entities;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class RecurringPublicationTests
{
    private readonly MemoryRepository repository = new();
    private readonly SyntheticAuthority authority = new();
    private PublicationService Service => new(repository, authority);
    private static CreatePublication Valid() => new(null, new("Synthetic origin", 19, -99),
        new("Synthetic destination", 20, -99), true, ["SUN", "MON"], "08:30", "America/Mexico_City", 4,
        new(0, "MXN"), 5, 0, [new(new("Synthetic pickup", 19, -99), 0)]);

    [Fact]
    public async Task CreateSetsOwnerIdVersionAndStablePickupId()
    {
        var v = await Service.CreateIsolatedAsync("owner", Valid());
        Assert.Equal("OWNER", v.Projection);
        Assert.Equal(1L, v.Version);
        Assert.Equal(new[] { "MON", "SUN" }, v.Days.ToArray());
        Assert.Equal("owner", (await repository.FindAsync(v.PublishedRouteId, default))!.OwnerId);
        Assert.Equal(v.PickupPoints[0].PickupPointId, (await Service.GetAsync("owner", v.PublishedRouteId)).PickupPoints[0].PickupPointId);
    }

    [Theory]
    [InlineData(0,0,5,0)] [InlineData(5,0,5,0)] [InlineData(1,-1,5,0)]
    [InlineData(1,10001,5,0)] [InlineData(1,0,4,0)] [InlineData(1,0,241,0)]
    [InlineData(1,0,5,-1)] [InlineData(1,0,5,11)]
    public async Task RejectsNumericBounds(int capacity, int price, int duration, int wait)
    {
        var ex = await Assert.ThrowsAsync<PublicationRuleException>(() => Service.CreateIsolatedAsync("owner",
            Valid() with { DefaultCapacity = capacity, DefaultPricePerSeat = new(price, "MXN"),
                DefaultOperationalDurationMinutes = duration, DefaultWaitMinutes = wait }));
        Assert.Equal("INVALID_REQUEST", ex.Code);
        Assert.Empty(await repository.SnapshotAsync(default));
    }

    [Fact]
    public async Task AcceptsUpperBoundsAndNonRecurring()
    {
        var v = await Service.CreateIsolatedAsync("owner", Valid() with { Recurring = false, Days = [],
            DefaultPricePerSeat = new(10000, "MXN"), DefaultOperationalDurationMinutes = 240, DefaultWaitMinutes = 10 });
        Assert.Empty(v.Days);
        Assert.Equal(10000, v.DefaultPricePerSeat.AmountMinor);
    }

    [Theory]
    [InlineData("24:00", "America/Mexico_City", "MXN")]
    [InlineData("8:00", "America/Mexico_City", "MXN")]
    [InlineData("08:00", "UTC", "MXN")]
    [InlineData("08:00", "America/Mexico_City", "USD")]
    public async Task RejectsTimeZoneAndCurrency(string time, string zone, string currency)
    {
        var ex = await Assert.ThrowsAsync<PublicationRuleException>(() => Service.CreateIsolatedAsync("owner",
            Valid() with { DepartureLocalTime = time, TimeZoneId = zone, DefaultPricePerSeat = new(0, currency) }));
        Assert.Equal(400, ex.Status);
    }

    [Fact]
    public async Task RejectsDuplicateDaysAndPickupOrdersAndUnverifiedLocation()
    {
        var input = Valid();
        await Assert.ThrowsAsync<PublicationRuleException>(() => Service.CreateIsolatedAsync("owner", input with { Days = ["MON", "MON"] }));
        await Assert.ThrowsAsync<PublicationRuleException>(() => Service.CreateIsolatedAsync("owner", input with { PickupPoints = [input.PickupPoints[0], input.PickupPoints[0]] }));
        await Assert.ThrowsAsync<PublicationRuleException>(() => Service.CreateIsolatedAsync("owner", input with { Origin = new("Invalid", double.NaN, 0) }));
        authority.AllowWrite = false;
        var ex = await Assert.ThrowsAsync<PublicationRuleException>(() => Service.CreateIsolatedAsync("owner", input));
        Assert.Equal(403, ex.Status);
        Assert.Empty(await repository.SnapshotAsync(default));
    }

    [Fact]
    public async Task OwnerAndVisibleProjectionDoNotLeakPrivateFields()
    {
        var created = await Service.CreateIsolatedAsync("owner", Valid());
        var v = await Service.GetAsync("other", created.PublishedRouteId);
        Assert.Equal("VISIBLE", v.Projection);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(v, options));
        Assert.False(doc.RootElement.TryGetProperty("ownerId", out _));
        Assert.False(doc.RootElement.TryGetProperty("editableFields", out _));
        Assert.False(doc.RootElement.TryGetProperty("licensePlate", out _));
        Assert.True(doc.RootElement.TryGetProperty("catalogRouteId", out var catalog));
        Assert.Equal(JsonValueKind.Null, catalog.ValueKind);
        using var owner = JsonDocument.Parse(JsonSerializer.Serialize(created, options));
        Assert.Equal(7, owner.RootElement.GetProperty("editableFields").GetArrayLength());
        Assert.False(owner.RootElement.TryGetProperty("ownerId", out _));
    }

    [Fact]
    public async Task MineAndVisibleRespectOwnershipVisibilityAndPagination()
    {
        var first = await Service.CreateIsolatedAsync("owner", Valid());
        var second = await Service.CreateIsolatedAsync("other", Valid());
        var item = (await repository.FindAsync(second.PublishedRouteId, default))!;
        await repository.TryReplaceAsync(item with { Status = "INACTIVE", Version = 2 }, "other", 1, default);
        var visible = await Service.ListAsync("owner", pageSize: 1);
        Assert.Equal(first.PublishedRouteId, Assert.Single(visible.Items).PublishedRouteId);
        Assert.Equal(1L, visible.Total);
        Assert.Equal("VISIBLE", visible.Items[0].Projection);
        Assert.Empty((await Service.ListAsync("owner", page: 2, pageSize: 1)).Items);
        Assert.Equal("INACTIVE", Assert.Single((await Service.ListAsync("other", "mine")).Items).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<PublicationRuleException>(() => Service.GetAsync("owner", second.PublishedRouteId))).Status);
    }

    [Fact]
    public async Task InactiveActorAndDeniedVisibilityFailClosed()
    {
        var item = await Service.CreateIsolatedAsync("owner", Valid());
        authority.AllowView = false;
        Assert.Empty((await Service.ListAsync("other")).Items);
        Assert.Equal(404, (await Assert.ThrowsAsync<PublicationRuleException>(() => Service.GetAsync("other", item.PublishedRouteId))).Status);
        authority.Active = false;
        Assert.Equal(401, (await Assert.ThrowsAsync<PublicationRuleException>(() => Service.ListAsync("owner"))).Status);
    }

    [Fact]
    public async Task UpdateOwnerOnlyAndVersionedNoOp()
    {
        var v = await Service.CreateIsolatedAsync("owner", Valid());
        var id = v.PublishedRouteId;
        Assert.Equal(404, (await Assert.ThrowsAsync<PublicationRuleException>(() => Service.UpdateIsolatedAsync("other", id, new(1, DefaultCapacity: 2)))).Status);
        var updated = await Service.UpdateIsolatedAsync("owner", id, new(1, DefaultCapacity: 2));
        Assert.Equal(2L, updated.Version);
        Assert.Equal(v.PickupPoints[0].PickupPointId, updated.PickupPoints[0].PickupPointId);
        Assert.Equal("VERSION_CONFLICT", (await Assert.ThrowsAsync<PublicationRuleException>(() => Service.UpdateIsolatedAsync("owner", id, new(1, DefaultCapacity: 3)))).Code);
        Assert.Equal(2L, (await Service.UpdateIsolatedAsync("owner", id, new(2, DefaultCapacity: 2))).Version);
    }

    [Fact]
    public async Task PatchValidatesCombinedStateAndRejectsEmptyUpdate()
    {
        var v = await Service.CreateIsolatedAsync("owner", Valid());
        await Assert.ThrowsAsync<PublicationRuleException>(() => Service.UpdateIsolatedAsync("owner", v.PublishedRouteId, new(1)));
        await Assert.ThrowsAsync<PublicationRuleException>(() => Service.UpdateIsolatedAsync("owner", v.PublishedRouteId, new(1, Recurring: false)));
        var updated = await Service.UpdateIsolatedAsync("owner", v.PublishedRouteId, new(1, Recurring: false, Days: []));
        Assert.False(updated.Recurring);
        Assert.Empty(updated.Days);
    }

    [Fact]
    public async Task SimultaneousUpdatesWithSameVersionHaveOneWinner()
    {
        var v = await Service.CreateIsolatedAsync("owner", Valid());
        // Rendezvous inside the synthetic authority forces both writers to read version 1.
        authority.WriteBarrier = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<string> Attempt(int capacity)
        {
            try { await Service.UpdateIsolatedAsync("owner", v.PublishedRouteId, new(1, DefaultCapacity: capacity)); return "OK"; }
            catch (PublicationRuleException ex) { return ex.Code; }
        }
        var a = Attempt(2);
        var b = Attempt(3);
        var outcomes = await Task.WhenAll(a, b).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(outcomes, x => x == "OK");
        Assert.Single(outcomes, x => x == "VERSION_CONFLICT");
        Assert.Equal(2L, (await Service.GetAsync("owner", v.PublishedRouteId)).Version);
    }

    private sealed class SyntheticAuthority : IPublicationAuthority
    {
        public bool Active { get; set; } = true;
        public bool AllowView { get; set; } = true;
        public bool AllowWrite { get; set; } = true;
        public TaskCompletionSource<bool>? WriteBarrier { get; set; }
        private int arrivals;
        public Task<bool> IsActiveAsync(string actorId, CancellationToken cancellationToken) => Task.FromResult(Active);
        public Task<bool> CanViewAsync(string actorId, PublishedRoute publication, CancellationToken cancellationToken) => Task.FromResult(AllowView);
        public async Task<bool> CanWriteAsync(string actorId, PublishedRoute proposed, CancellationToken cancellationToken)
        {
            var barrier = WriteBarrier;
            if (barrier is not null)
            {
                if (Interlocked.Increment(ref arrivals) == 2) barrier.TrySetResult(true);
                await barrier.Task.WaitAsync(cancellationToken);
            }
            return AllowWrite && proposed.OwnerId == actorId;
        }
    }

    private sealed class MemoryRepository : IPublishedRouteRepository
    {
        private readonly Dictionary<string, PublishedRoute> items = new(StringComparer.Ordinal);
        private readonly object sync = new();
        public Task<IReadOnlyList<PublishedRoute>> SnapshotAsync(CancellationToken cancellationToken)
        { lock (sync) return Task.FromResult<IReadOnlyList<PublishedRoute>>(items.Values.ToArray()); }
        public Task<PublishedRoute?> FindAsync(string id, CancellationToken cancellationToken)
        { lock (sync) return Task.FromResult(items.GetValueOrDefault(id)); }
        public Task<bool> TryInsertAsync(PublishedRoute publication, CancellationToken cancellationToken)
        { lock (sync) return Task.FromResult(items.TryAdd(publication.PublishedRouteId, publication)); }
        public Task<bool> TryReplaceAsync(PublishedRoute publication, string expectedOwnerId, long expectedVersion, CancellationToken cancellationToken)
        {
            lock (sync)
            {
                if (!items.TryGetValue(publication.PublishedRouteId, out var current) || current.OwnerId != expectedOwnerId || current.Version != expectedVersion)
                    return Task.FromResult(false);
                items[publication.PublishedRouteId] = publication;
                return Task.FromResult(true);
            }
        }
    }
}
