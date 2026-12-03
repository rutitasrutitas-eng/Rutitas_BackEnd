using System.Collections.Concurrent;
using System.Diagnostics;
using Rutitas.Infrastructure.Moderation;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;

namespace Rutitas.UnitTests;

[Collection("Content Safety Exclusive Concurrency")]
public sealed class ContentSafetyMemoryTests(
    ITestOutputHelper output)
{
    private sealed record MemorySample(
        long PrivateBytes,
        long WorkingSet,
        long ManagedBytes);

    private static MemorySample Capture()
    {
        using var process = Process.GetCurrentProcess();

        process.Refresh();

        return new MemorySample(
            process.PrivateMemorySize64,
            process.WorkingSet64,
            GC.GetTotalMemory(false));
    }

    private static void CollectManagedMemory()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static byte[] CreateSyntheticImage()
    {
        using var bitmap = new SKBitmap(4096, 4096);

        bitmap.Erase(SKColors.Blue);

        using var image = SKImage.FromBitmap(bitmap);

        using var encoded = image.Encode(
            SKEncodedImageFormat.Png,
            100);

        return encoded.ToArray();
    }

    private static double MiB(long bytes)
    {
        return Math.Round(bytes / 1048576d, 2);
    }

    private void Report(
        string label,
        MemorySample sample)
    {
        output.WriteLine(
            $"{label}: " +
            $"PrivateMiB={MiB(sample.PrivateBytes)}; " +
            $"WorkingSetMiB={MiB(sample.WorkingSet)}; " +
            $"ManagedMiB={MiB(sample.ManagedBytes)}");
    }

    [Fact]
    public async Task ConcurrentDecoding_MeasuresMemoryAndRecovers()
    {
        var input = CreateSyntheticImage();

        Assert.True(
            input.Length <=
            SkiaImageContentValidator.MaxImageBytes);

        var validator = new SkiaImageContentValidator();

        var warmup = validator.Validate(
            input,
            "image/png");

        Assert.Equal(4096, warmup.Width);

        CollectManagedMemory();

        var baseline = Capture();

        var samples =
            new ConcurrentQueue<MemorySample>();

        samples.Enqueue(baseline);

        using var stop = new CancellationTokenSource();

        using var barrier = new Barrier(2);

        var completed = 0;

        var active = 0;

        var maximumActive = 0;

        var stopwatch = Stopwatch.StartNew();

        var sampler = Task.Run(async () =>
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    samples.Enqueue(Capture());

                    await Task.Delay(
                        10,
                        stop.Token);
                }
            }
            catch (OperationCanceledException)
                when (stop.IsCancellationRequested)
            {
            }
        });

        void DecodeWorker()
        {
            for (var cycle = 0; cycle < 5; cycle++)
            {
                Assert.True(
                    barrier.SignalAndWait(
                        TimeSpan.FromSeconds(30)));

                var current =
                    Interlocked.Increment(ref active);

                while (true)
                {
                    var previous =
                        Volatile.Read(ref maximumActive);

                    if (current <= previous)
                    {
                        break;
                    }

                    if (Interlocked.CompareExchange(
                            ref maximumActive,
                            current,
                            previous) == previous)
                    {
                        break;
                    }
                }

                try
                {
                    var result = validator.Validate(
                        input,
                        "image/png");

                    Assert.Equal(4096, result.Width);
                    Assert.Equal(4096, result.Height);

                    Assert.False(result.Content.IsEmpty);

                    Assert.True(
                        result.Content.Length <=
                        SkiaImageContentValidator.MaxImageBytes);

                    Interlocked.Increment(
                        ref completed);

                    samples.Enqueue(Capture());
                }
                finally
                {
                    Interlocked.Decrement(ref active);
                }
            }
        }

        try
        {
            var first = Task.Factory.StartNew(
                DecodeWorker,
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);

            var second = Task.Factory.StartNew(
                DecodeWorker,
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);

            await Task.WhenAll(first, second);
        }
        finally
        {
            stop.Cancel();

            await sampler;
        }

        stopwatch.Stop();

        var afterLoad = Capture();

        await Task.Delay(2000);

        var afterIdle = Capture();

        CollectManagedMemory();

        var afterCollection = Capture();

        var recovery = validator.Validate(
            input,
            "image/png");

        Assert.Equal(4096, recovery.Width);

        Assert.Equal(10, completed);
        Assert.Equal(0, active);

        var peakPrivate =
            samples.Max(x => x.PrivateBytes);

        var peakWorkingSet =
            samples.Max(x => x.WorkingSet);

        var peakManaged =
            samples.Max(x => x.ManagedBytes);

        output.WriteLine(
            "=== CONTENT SAFETY MEMORY REPORT ===");

        output.WriteLine(
            $"PROCESS_ID={Environment.ProcessId}");

        output.WriteLine(
            $"INPUT_BYTES={input.Length}");

        output.WriteLine(
            $"COMPLETED_DECODES={completed}");

        output.WriteLine(
            $"MAX_ACTIVE_VALIDATION_CALLS={maximumActive}");

        output.WriteLine(
            $"MEMORY_SAMPLES={samples.Count}");

        output.WriteLine(
            $"ELAPSED_MS={stopwatch.ElapsedMilliseconds}");

        Report("BASELINE", baseline);
        Report("AFTER_LOAD", afterLoad);
        Report("AFTER_IDLE", afterIdle);
        Report("AFTER_GC", afterCollection);

        output.WriteLine(
            $"PEAK_PRIVATE_MIB={MiB(peakPrivate)}");

        output.WriteLine(
            $"PEAK_WORKING_SET_MIB={MiB(peakWorkingSet)}");

        output.WriteLine(
            $"PEAK_MANAGED_MIB={MiB(peakManaged)}");

        output.WriteLine(
            $"PRIVATE_PEAK_DELTA_MIB=" +
            $"{MiB(peakPrivate - baseline.PrivateBytes)}");

        output.WriteLine(
            $"PRIVATE_RESIDUAL_DELTA_MIB=" +
            $"{MiB(afterCollection.PrivateBytes - baseline.PrivateBytes)}");

        output.WriteLine(
            "RECOVERY=PASS");

        output.WriteLine(
            "MEMORY_MEASUREMENT=COMPLETE");

        // Measurements do not constitute a production
        // memory budget or a native leak certification.
    }
}
