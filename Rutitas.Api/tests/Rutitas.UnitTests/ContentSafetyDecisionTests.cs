using Rutitas.Application.Interfaces;
using Rutitas.Application.Moderation;
using Rutitas.Infrastructure.Moderation;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class ContentSafetyDecisionTests
{
    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now =
            new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration) =>
            _now = _now.Add(duration);
    }

    private readonly TestClock _clock = new();

    private static TextModerationRequest Request(
        string text = "SYNTHETIC_TEXT_ALLOW_001") =>
        new(ModerationContext.Review, text);

    private static ModerationBinding Binding() =>
        ModerationBinding.ForText(
            "synthetic-owner-a",
            1,
            "synthetic-resource-a",
            1,
            Request());

    private ModerationDecisionStore Store(
        int capacity = 100) =>
        new(_clock, TimeSpan.FromMinutes(2), capacity);

    private ContentModerationService Service(
        ModerationDecisionStore store,
        IContentSafetyProvider? provider = null,
        TimeSpan? timeout = null) =>
        new(
            provider ?? new MockContentSafetyProvider(),
            new ModerationPolicy(),
            store,
            _clock,
            timeout ?? TimeSpan.FromSeconds(8));

    private static Task<ModerationResult> Evaluate(
        ContentModerationService service,
        string text = "SYNTHETIC_TEXT_ALLOW_001",
        CancellationToken cancellationToken = default) =>
        service.EvaluateSyntheticTextAsync(
            Request(text),
            "synthetic-owner-a",
            1,
            "synthetic-resource-a",
            1,
            cancellationToken);

    [Fact]
    public async Task Decision_CanBeConsumedExactlyOnce()
    {
        var store = Store();

        var result = await Evaluate(Service(store));

        Assert.Equal(
            ModerationDecision.Approved,
            result.Decision);

        Assert.True(
            store.TryConsume(
                result.ModerationId, Binding()));

        Assert.False(
            store.TryConsume(
                result.ModerationId, Binding()));
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("session")]
    [InlineData("resource")]
    [InlineData("version")]
    [InlineData("context")]
    [InlineData("content")]
    [InlineData("policy")]
    public async Task Decision_RejectsChangedBinding(
        string field)
    {
        var store = Store();
        var original = Binding();

        var result = await Evaluate(Service(store));

        var modified = field switch
        {
            "owner" => original with
                { OwnerId = "synthetic-owner-b" },

            "session" => original with
                { SessionVersion = 2 },

            "resource" => original with
                { ResourceId = "synthetic-resource-b" },

            "version" => original with
                { ContentVersion = 2 },

            "context" => original with
                { Context = ModerationContext.ProfileDescription },

            "content" => original with
                {
                    ContentHash = ModerationBinding.ForText(
                        original.OwnerId,
                        original.SessionVersion,
                        original.ResourceId,
                        original.ContentVersion,
                        Request("Modified synthetic text"))
                        .ContentHash
                },

            "policy" => original with
                { PolicyVersion = "different-policy" },

            _ => throw new InvalidOperationException()
        };

        Assert.False(
            store.TryConsume(
                result.ModerationId, modified));

        Assert.True(
            store.TryConsume(
                result.ModerationId, original));
    }

    [Fact]
    public async Task Decision_ExpiresAtBoundary()
    {
        var store = Store();

        var result = await Evaluate(Service(store));

        _clock.Advance(TimeSpan.FromMinutes(2));

        Assert.False(
            store.TryConsume(
                result.ModerationId, Binding()));
    }

    [Fact]
    public void Decision_RejectsUnknownIdentifier()
    {
        var store = Store();

        Assert.False(
            store.TryConsume(
                Guid.NewGuid(), Binding()));
    }

    [Theory]
    [InlineData("SYNTHETIC_TEXT_REVIEW_001",
        ModerationDecision.PendingReview)]
    [InlineData("SYNTHETIC_TEXT_REJECT_001",
        ModerationDecision.Rejected)]
    public async Task Decision_NonApprovedCannotBeConsumed(
        string text,
        ModerationDecision expected)
    {
        var store = Store();

        var result = await Evaluate(Service(store), text);

        Assert.Equal(expected, result.Decision);

        Assert.False(
            store.TryConsume(
                result.ModerationId, Binding()));
    }

    [Fact]
    public async Task Decision_ConcurrentConsumptionHasOneWinner()
    {
        var store = Store();

        var result = await Evaluate(Service(store));

        var tasks = Enumerable.Range(0, 32)
            .Select(_ => Task.Run(() =>
                store.TryConsume(
                    result.ModerationId, Binding())));

        var results = await Task.WhenAll(tasks);

        Assert.Single(results, value => value);
    }

    [Fact]
    public async Task Decision_FullStoreFailsClosed()
    {
        var store = Store(capacity: 1);
        var service = Service(store);

        await Evaluate(service);

        await Assert.ThrowsAsync<ModerationUnavailableException>(
            () => Evaluate(service));
    }

    [Fact]
    public async Task Decision_ExpiredEntryReleasesCapacity()
    {
        var store = Store(capacity: 1);
        var service = Service(store);

        await Evaluate(service);

        _clock.Advance(TimeSpan.FromMinutes(2));

        var result = await Evaluate(service);

        Assert.Equal(
            ModerationDecision.Approved,
            result.Decision);
    }

    [Fact]
    public async Task Decision_RejectsDuplicateRegistration()
    {
        var store = Store();

        var result = await Evaluate(Service(store));

        Assert.False(
            store.TryRegister(result, Binding()));
    }

    [Fact]
    public async Task Service_PropagatesClientCancellation()
    {
        using var cancellation =
            new CancellationTokenSource();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Evaluate(
                Service(Store()),
                cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task Service_InvalidProviderResultFailsClosed()
    {
        var provider = new StubProvider(
            (_, _) => Task.FromResult(
                new ModerationProviderResult(
                    new Dictionary<ModerationCategory, int>())));

        await Assert.ThrowsAsync<
            InvalidModerationProviderResultException>(
                () => Evaluate(Service(Store(), provider)));
    }

    [Fact]
    public async Task Service_UnavailableProviderFailsClosed()
    {
        var provider = new StubProvider(
            (_, _) => Task.FromException<ModerationProviderResult>(
                new InvalidOperationException(
                    "Synthetic failure")));

        await Assert.ThrowsAsync<ModerationUnavailableException>(
            () => Evaluate(Service(Store(), provider)));
    }

    [Fact]
    public async Task Service_ProviderTimeoutFailsClosed()
    {
        var provider = new StubProvider(
            async (_, cancellationToken) =>
            {
                await Task.Delay(
                    Timeout.InfiniteTimeSpan,
                    cancellationToken);

                throw new InvalidOperationException();
            });

        await Assert.ThrowsAsync<TimeoutException>(
            () => Evaluate(
                Service(
                    Store(),
                    provider,
                    TimeSpan.FromMilliseconds(50))));
    }

    [Fact]
    public async Task Decision_ConsumedCannotBeRegisteredAgain()
    {
        var store = Store();
        var result = await Evaluate(Service(store));

        Assert.True(store.TryConsume(
            result.ModerationId, Binding()));

        Assert.False(
            store.TryRegister(result, Binding()));

        Assert.False(store.TryConsume(
            result.ModerationId, Binding()));
    }

    [Fact]
    public async Task Decision_ConsumedEntryRetainsCapacityUntilExpiry()
    {
        var store = Store(capacity: 1);
        var service = Service(store);

        var result = await Evaluate(service);

        Assert.True(store.TryConsume(
            result.ModerationId, Binding()));

        await Assert.ThrowsAsync<ModerationUnavailableException>(
            () => Evaluate(service));

        _clock.Advance(TimeSpan.FromMinutes(2));

        var next = await Evaluate(service);

        Assert.Equal(
            ModerationDecision.Approved,
            next.Decision);
    }

    private sealed class StubProvider(
        Func<TextModerationRequest,
            CancellationToken,
            Task<ModerationProviderResult>> evaluate)
        : IContentSafetyProvider
    {
        public Task<ModerationProviderResult> ModerateTextAsync(
            TextModerationRequest request,
            CancellationToken cancellationToken = default) =>
            evaluate(request, cancellationToken);

        public Task<ModerationProviderResult> ModerateImageAsync(
            ImageModerationRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
