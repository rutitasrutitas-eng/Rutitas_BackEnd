using System.Reflection;
using Microsoft.AspNetCore.Http;
using Rutitas.Api.Services;
using Rutitas.Application.Interfaces;
using Rutitas.Application.Moderation;
using Rutitas.Infrastructure.Moderation;
using Xunit;

namespace Rutitas.UnitTests;

[CollectionDefinition(
    "Content Safety Exclusive Concurrency",
    DisableParallelization = true)]
public sealed class ContentSafetyExclusiveConcurrencyCollection
{
}

[Collection("Content Safety Exclusive Concurrency")]
public sealed class ContentSafetyConcurrencyTests
{
    private static SemaphoreSlim GetSlots(
        Type type,
        string fieldName)
    {
        var field = type.GetField(
            fieldName,
            BindingFlags.Static |
            BindingFlags.NonPublic);

        Assert.NotNull(field);

        return Assert.IsType<SemaphoreSlim>(
            field.GetValue(null));
    }

    private static SemaphoreSlim DecoderSlots()
    {
        return GetSlots(
            typeof(SkiaImageContentValidator),
            "DecoderSlots");
    }

    private static SemaphoreSlim RequestSlots()
    {
        return GetSlots(
            typeof(ModerationBodyLimitMiddleware),
            "RequestSlots");
    }

    private static DefaultHttpContext CreateContext()
    {
        var context = new DefaultHttpContext();

        context.Request.Body = new MemoryStream();
        context.Request.ContentLength = 0;
        context.Response.Body = new MemoryStream();

        context.SetEndpoint(
            new Endpoint(
                _ => Task.CompletedTask,
                new EndpointMetadataCollection(
                    new ModerationBodyLimitAttribute(1024)),
                "Synthetic moderation endpoint"));

        return context;
    }

    private static void DisposeContext(
        DefaultHttpContext context)
    {
        context.Request.Body.Dispose();
        context.Response.Body.Dispose();
    }

    [Fact]
    public void Decoder_WhenBothSlotsOccupied_RejectsSafely()
    {
        var slots = DecoderSlots();

        Assert.Equal(2, slots.CurrentCount);

        var acquired = 0;

        try
        {
            Assert.True(slots.Wait(0));
            acquired++;

            Assert.True(slots.Wait(0));
            acquired++;

            Assert.Equal(0, slots.CurrentCount);

            var validator = new SkiaImageContentValidator();

            var exception =
                Assert.Throws<ImageContentValidationException>(
                    () => validator.Validate(
                        SyntheticImageFixture.CreateApprovedPng(),
                        "image/png"));

            Assert.Equal(
                ImageValidationFailure.Busy,
                exception.Failure);

            Assert.Equal(0, slots.CurrentCount);
        }
        finally
        {
            if (acquired > 0)
            {
                slots.Release(acquired);
            }
        }

        Assert.Equal(2, slots.CurrentCount);
    }

    [Fact]
    public void Decoder_AfterSaturation_Recovers()
    {
        var slots = DecoderSlots();

        Assert.Equal(2, slots.CurrentCount);

        var acquired = 0;

        try
        {
            Assert.True(slots.Wait(0));
            acquired++;

            Assert.True(slots.Wait(0));
            acquired++;

            var validator = new SkiaImageContentValidator();

            var failure =
                Assert.Throws<ImageContentValidationException>(
                    () => validator.Validate(
                        SyntheticImageFixture.CreateApprovedPng(),
                        "image/png"));

            Assert.Equal(
                ImageValidationFailure.Busy,
                failure.Failure);

            slots.Release();
            acquired--;

            var result = validator.Validate(
                SyntheticImageFixture.CreateApprovedPng(),
                "image/png");

            Assert.Equal(8, result.Width);
            Assert.Equal(8, result.Height);
            Assert.False(result.Content.IsEmpty);

            Assert.Equal(1, slots.CurrentCount);
        }
        finally
        {
            if (acquired > 0)
            {
                slots.Release(acquired);
            }
        }

        Assert.Equal(2, slots.CurrentCount);
    }

    [Fact]
    public void Decoder_InvalidStructure_ReleasesSlot()
    {
        var slots = DecoderSlots();

        Assert.Equal(2, slots.CurrentCount);

        var invalid =
            SyntheticImageFixture.CreateApprovedPng();

        invalid[32] ^= 1;

        var validator = new SkiaImageContentValidator();

        var failure =
            Assert.Throws<ImageContentValidationException>(
                () => validator.Validate(
                    invalid,
                    "image/png"));

        Assert.Equal(
            ImageValidationFailure.InvalidContent,
            failure.Failure);

        Assert.Equal(2, slots.CurrentCount);

        var valid = validator.Validate(
            SyntheticImageFixture.CreateApprovedPng(),
            "image/png");

        Assert.Equal(8, valid.Width);
        Assert.Equal(2, slots.CurrentCount);
    }

    [Fact]
    public async Task Middleware_FifthRequest_Returns503()
    {
        var slots = RequestSlots();

        Assert.Equal(4, slots.CurrentCount);

        var entered = 0;

        var allEntered = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var release = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var middleware =
            new ModerationBodyLimitMiddleware(
                async _ =>
                {
                    if (Interlocked.Increment(ref entered) == 4)
                    {
                        allEntered.TrySetResult(true);
                    }

                    await release.Task;
                });

        var contexts = Enumerable.Range(0, 4)
            .Select(_ => CreateContext())
            .ToArray();

        var overflow = CreateContext();

        Task[] tasks = [];

        try
        {
            tasks = contexts
                .Select(middleware.InvokeAsync)
                .ToArray();

            await allEntered.Task.WaitAsync(
                TimeSpan.FromSeconds(5));

            Assert.Equal(0, slots.CurrentCount);

            await middleware.InvokeAsync(overflow)
                .WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(
                StatusCodes.Status503ServiceUnavailable,
                overflow.Response.StatusCode);

            Assert.Equal(
                "no-store",
                overflow.Response.Headers.CacheControl.ToString());

            Assert.Equal(
                "application/problem+json",
                overflow.Response.ContentType);

            Assert.Equal(4, entered);
        }
        finally
        {
            release.TrySetResult(true);

            try
            {
                await Task.WhenAll(tasks).WaitAsync(
                    TimeSpan.FromSeconds(5));
            }
            finally
            {
                foreach (var context in contexts)
                {
                    DisposeContext(context);
                }

                DisposeContext(overflow);
            }
        }

        Assert.Equal(4, slots.CurrentCount);

        var recovered = CreateContext();

        try
        {
            var recoveryMiddleware =
                new ModerationBodyLimitMiddleware(
                    _ => Task.CompletedTask);

            await recoveryMiddleware.InvokeAsync(recovered);

            Assert.Equal(200, recovered.Response.StatusCode);
            Assert.Equal(4, slots.CurrentCount);
        }
        finally
        {
            DisposeContext(recovered);
        }
    }

    [Fact]
    public async Task Middleware_DownstreamFailure_ReleasesSlot()
    {
        var slots = RequestSlots();

        Assert.Equal(4, slots.CurrentCount);

        var context = CreateContext();
        var originalBody = context.Request.Body;

        var middleware =
            new ModerationBodyLimitMiddleware(
                _ => throw new InvalidOperationException(
                    "Synthetic downstream failure."));

        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => middleware.InvokeAsync(context));

            Assert.Equal(4, slots.CurrentCount);

            Assert.Same(
                originalBody,
                context.Request.Body);
        }
        finally
        {
            DisposeContext(context);
        }
    }
}
