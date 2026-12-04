using Rutitas.Application.Interfaces;
using SkiaSharp;

namespace Rutitas.Infrastructure.Moderation;

/// <summary>
/// Experimental synthetic image validation.
/// Not a production decoder security boundary.
/// </summary>
public sealed class SkiaImageContentValidator
    : IImageContentValidator
{
    public const int MaxImageBytes = 4 * 1024 * 1024;
    public const int MaxDimension = 4096;
    public const long MaxDecodedBytes = 64L * 1024 * 1024;

    private static readonly SemaphoreSlim DecoderSlots =
        new(2, 2);

    private static readonly byte[] PngSignature =
        [137, 80, 78, 71, 13, 10, 26, 10];

    public ValidatedImage Validate(
        ReadOnlyMemory<byte> content,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        return ValidateCore(
            content,
            contentType,
            TimeSpan.Zero,
            cancellationToken);
    }

    public ValidatedImage ValidateStartupFixture()
    {
        return ValidateCore(
            Rutitas.Application.Moderation
                .SyntheticImageFixture.CreateApprovedPng(),
            "image/png",
            TimeSpan.FromSeconds(8),
            CancellationToken.None);
    }

    private ValidatedImage ValidateCore(
        ReadOnlyMemory<byte> content,
        string contentType,
        TimeSpan admissionTimeout,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (content.IsEmpty)
        {
            throw Failure(
                ImageValidationFailure.InvalidContent);
        }

        if (content.Length > MaxImageBytes)
        {
            throw Failure(
                ImageValidationFailure.TooLarge);
        }

        if (contentType is not ("image/jpeg" or "image/png"))
        {
            throw Failure(
                ImageValidationFailure.UnsupportedFormat);
        }

        // Work with an independent snapshot of the input.
        var bytes = content.ToArray();

        var expectedFormat = contentType == "image/png"
            ? SKEncodedImageFormat.Png
            : SKEncodedImageFormat.Jpeg;

        if (!HasExpectedSignature(bytes, expectedFormat))
        {
            throw Failure(
                ImageValidationFailure.UnsupportedFormat);
        }

        if (!HasExpectedEnding(bytes, expectedFormat))
        {
            throw Failure(
                ImageValidationFailure.InvalidContent);
        }

        if (!DecoderSlots.Wait(admissionTimeout, cancellationToken))
        {
            throw Failure(ImageValidationFailure.Busy);
        }

        try
        {
            if (expectedFormat == SKEncodedImageFormat.Png)
            {
                PngStructureValidator.Validate(
                    bytes,
                    cancellationToken);
            }
            else
            {
                JpegStructureValidator.Validate(
                    bytes,
                    cancellationToken);
            }

            using var data = SKData.CreateCopy(bytes);

            using var codec = SKCodec.Create(data);

            if (codec is null)
            {
                throw Failure(
                    ImageValidationFailure.InvalidContent);
            }

            if (codec.EncodedFormat != expectedFormat)
            {
                throw Failure(
                    ImageValidationFailure.UnsupportedFormat);
            }

            var width = codec.Info.Width;
            var height = codec.Info.Height;

            if (width < 1 || height < 1)
            {
                throw Failure(
                    ImageValidationFailure.InvalidContent);
            }

            if (width > MaxDimension ||
                height > MaxDimension ||
                (long)width * height * 4 > MaxDecodedBytes)
            {
                throw Failure(
                    ImageValidationFailure.TooLarge);
            }

            if (codec.FrameCount > 1)
            {
                throw Failure(
                    ImageValidationFailure.UnsupportedFormat);
            }

            cancellationToken.ThrowIfCancellationRequested();

            var info = new SKImageInfo(
                width,
                height,
                SKColorType.Rgba8888,
                SKAlphaType.Premul);

            using var bitmap = new SKBitmap(info);

            var pixels = bitmap.GetPixels();

            if (pixels == IntPtr.Zero)
            {
                throw Failure(
                    ImageValidationFailure.Busy);
            }

            var result = codec.GetPixels(
                info,
                pixels);

            if (result != SKCodecResult.Success)
            {
                throw Failure(
                    ImageValidationFailure.InvalidContent);
            }

            cancellationToken.ThrowIfCancellationRequested();

            // Re-encode decoded pixels, rather than forwarding
            // the original file and its original metadata.
            using var image = SKImage.FromBitmap(bitmap);

            using var encoded = image.Encode(
                expectedFormat,
                expectedFormat == SKEncodedImageFormat.Jpeg
                    ? 90
                    : 100);

            if (encoded is null || encoded.Size == 0)
            {
                throw Failure(
                    ImageValidationFailure.InvalidContent);
            }

            if (encoded.Size > MaxImageBytes)
            {
                throw Failure(
                    ImageValidationFailure.TooLarge);
            }

            cancellationToken.ThrowIfCancellationRequested();

            return new ValidatedImage(
                encoded.ToArray(),
                contentType,
                width,
                height);
        }
        finally
        {
            DecoderSlots.Release();
        }
    }

    private static bool HasExpectedSignature(
        ReadOnlySpan<byte> bytes,
        SKEncodedImageFormat format)
    {
        return format == SKEncodedImageFormat.Png
            ? bytes.StartsWith(PngSignature)
            : bytes.Length >= 3 &&
              bytes[0] == 0xFF &&
              bytes[1] == 0xD8 &&
              bytes[2] == 0xFF;
    }

    private static bool HasExpectedEnding(
        ReadOnlySpan<byte> bytes,
        SKEncodedImageFormat format)
    {
        if (format == SKEncodedImageFormat.Jpeg)
        {
            return bytes.Length >= 4 &&
                bytes[^2] == 0xFF &&
                bytes[^1] == 0xD9;
        }

        ReadOnlySpan<byte> pngEnd =
        [
            0, 0, 0, 0,
            73, 69, 78, 68,
            174, 66, 96, 130
        ];

        return bytes.EndsWith(pngEnd);
    }

    private static ImageContentValidationException Failure(
        ImageValidationFailure failure)
    {
        return new ImageContentValidationException(failure);
    }
}
