using Rutitas.Application.Interfaces;
using Rutitas.Infrastructure.Moderation;
using SkiaSharp;
using Xunit;

namespace Rutitas.UnitTests;

[Collection("Content Safety Exclusive Concurrency")]
public sealed class ContentSafetyImageValidatorTests
{
    private readonly SkiaImageContentValidator _validator =
        new();

    private static byte[] CreateImage(
        int width = 32,
        int height = 32,
        SKEncodedImageFormat format =
            SKEncodedImageFormat.Png)
    {
        using var bitmap = new SKBitmap(
            width,
            height);

        bitmap.Erase(SKColors.Blue);

        using var image = SKImage.FromBitmap(bitmap);

        using var encoded = image.Encode(
            format,
            90);

        return encoded.ToArray();
    }

    [Theory]
    [InlineData(
        SKEncodedImageFormat.Png,
        "image/png")]
    [InlineData(
        SKEncodedImageFormat.Jpeg,
        "image/jpeg")]
    public void ValidImage_IsDecodedAndReencoded(
        SKEncodedImageFormat format,
        string contentType)
    {
        var original = CreateImage(
            32, 48, format);

        var result = _validator.Validate(
            original,
            contentType);

        Assert.Equal(32, result.Width);
        Assert.Equal(48, result.Height);

        Assert.Equal(
            contentType,
            result.ContentType);

        Assert.False(result.Content.IsEmpty);

        using var data =
            SKData.CreateCopy(result.Content.ToArray());

        using var codec = SKCodec.Create(data);

        Assert.NotNull(codec);
        Assert.Equal(format, codec.EncodedFormat);

        using var decoded =
            SKBitmap.Decode(result.Content.ToArray());

        Assert.NotNull(decoded);
        Assert.Equal(32, decoded.Width);
        Assert.Equal(48, decoded.Height);
    }

    [Fact]
    public void EmptyImage_IsRejected()
    {
        AssertFailure(
            [],
            "image/png",
            ImageValidationFailure.InvalidContent);
    }

    [Fact]
    public void OversizedImage_IsRejected()
    {
        AssertFailure(
            new byte[
                SkiaImageContentValidator.MaxImageBytes + 1],
            "image/png",
            ImageValidationFailure.TooLarge);
    }

    [Fact]
    public void UnsupportedMediaType_IsRejected()
    {
        AssertFailure(
            CreateImage(),
            "image/gif",
            ImageValidationFailure.UnsupportedFormat);
    }

    [Fact]
    public void ForgedContentType_IsRejected()
    {
        AssertFailure(
            CreateImage(),
            "image/jpeg",
            ImageValidationFailure.UnsupportedFormat);
    }

    [Fact]
    public void ArbitraryBytes_AreRejected()
    {
        AssertFailure(
            [1, 2, 3, 4],
            "image/png",
            ImageValidationFailure.UnsupportedFormat);
    }

    [Fact]
    public void ArbitraryUrl_IsRejected()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(
            "https://example.invalid/synthetic.png");

        AssertFailure(
            bytes,
            "image/png",
            ImageValidationFailure.UnsupportedFormat);
    }

    [Theory]
    [InlineData(
        SKEncodedImageFormat.Png,
        "image/png")]
    [InlineData(
        SKEncodedImageFormat.Jpeg,
        "image/jpeg")]
    public void TruncatedImage_IsRejected(
        SKEncodedImageFormat format,
        string contentType)
    {
        var bytes = CreateImage(
            format: format);

        var truncated = bytes[..^8];

        AssertFailure(
            truncated,
            contentType,
            ImageValidationFailure.InvalidContent);
    }

    [Fact]
    public void ForgedPngSignature_IsRejected()
    {
        byte[] forged =
        [
            137, 80, 78, 71, 13, 10, 26, 10,
            1, 2, 3, 4,
            0, 0, 0, 0,
            73, 69, 78, 68,
            174, 66, 96, 130
        ];

        AssertFailure(
            forged,
            "image/png",
            ImageValidationFailure.InvalidContent);
    }

    [Theory]
    [InlineData(4097, 16)]
    [InlineData(16, 4097)]
    public void OversizedDimensions_AreRejected(
        int width,
        int height)
    {
        AssertFailure(
            CreateImage(width, height),
            "image/png",
            ImageValidationFailure.TooLarge);
    }

    [Fact]
    public void MaximumAllowedWidth_IsAccepted()
    {
        var result = _validator.Validate(
            CreateImage(4096, 16),
            "image/png");

        Assert.Equal(4096, result.Width);
        Assert.Equal(16, result.Height);
    }

    [Fact]
    public void Cancellation_IsPropagated()
    {
        using var source =
            new CancellationTokenSource();

        source.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(
            () => _validator.Validate(
                CreateImage(),
                "image/png",
                source.Token));
    }

    [Fact]
    public void PngWithInvalidChunkCrc_IsRejected()
    {
        var bytes = CreateImage();

        // Corrupt the original IHDR CRC, not its dimensions.
        bytes[32] ^= 1;

        AssertFailure(
            bytes,
            "image/png",
            ImageValidationFailure.InvalidContent);
    }

    [Fact]
    public void ConcatenatedPngFiles_AreRejected()
    {
        var first = CreateImage();
        var second = CreateImage();

        AssertFailure(
            first.Concat(second).ToArray(),
            "image/png",
            ImageValidationFailure.InvalidContent);
    }

    [Fact]
    public void PngWithAnimationControl_IsRejected()
    {
        byte[] animationControl =
        [
            0, 0, 0, 2,
            0, 0, 0, 0
        ];

        var input = InsertPngChunk(
            CreateImage(),
            "acTL",
            animationControl);

        AssertFailure(
            input,
            "image/png",
            ImageValidationFailure.UnsupportedFormat);
    }

    [Fact]
    public void PngTextMetadata_IsNotForwarded()
    {
        const string marker =
            "SYNTHETIC_PRIVATE_METADATA_001";

        var metadata =
            System.Text.Encoding.ASCII.GetBytes(
                "Comment\0" + marker);

        var input = InsertPngChunk(
            CreateImage(),
            "tEXt",
            metadata);

        Assert.Contains(
            marker,
            System.Text.Encoding.ASCII.GetString(input));

        var result = _validator.Validate(
            input,
            "image/png");

        Assert.DoesNotContain(
            marker,
            System.Text.Encoding.ASCII.GetString(
                result.Content.ToArray()));

        Assert.Equal(32, result.Width);
        Assert.Equal(32, result.Height);
    }

    [Fact]
    public void JpegCommentMetadata_IsNotForwarded()
    {
        const string marker =
            "SYNTHETIC_PRIVATE_METADATA_002";

        var original = CreateImage(
            format: SKEncodedImageFormat.Jpeg);

        var payload =
            System.Text.Encoding.ASCII.GetBytes(marker);

        var length = payload.Length + 2;

        var segment = new byte[payload.Length + 4];

        segment[0] = 0xFF;
        segment[1] = 0xFE;
        segment[2] = (byte)(length >> 8);
        segment[3] = (byte)length;

        payload.CopyTo(segment, 4);

        var input = original[..2]
            .Concat(segment)
            .Concat(original[2..])
            .ToArray();

        Assert.Contains(
            marker,
            System.Text.Encoding.ASCII.GetString(input));

        var result = _validator.Validate(
            input,
            "image/jpeg");

        Assert.DoesNotContain(
            marker,
            System.Text.Encoding.ASCII.GetString(
                result.Content.ToArray()));

        Assert.Equal(32, result.Width);
        Assert.Equal(32, result.Height);
    }

    [Fact]
    public void MaximumPixelBudget_IsAccepted()
    {
        var input = CreateImage(
            SkiaImageContentValidator.MaxDimension,
            SkiaImageContentValidator.MaxDimension);

        var result = _validator.Validate(
            input,
            "image/png");

        var decodedBytes =
            (long)result.Width * result.Height * 4;

        Assert.Equal(
            SkiaImageContentValidator.MaxDecodedBytes,
            decodedBytes);

        Assert.True(
            result.Content.Length <=
            SkiaImageContentValidator.MaxImageBytes);
    }

    private static byte[] InsertPngChunk(
        byte[] original,
        string type,
        byte[] payload)
    {
        var chunk = new byte[payload.Length + 12];

        System.Buffers.Binary.BinaryPrimitives
            .WriteUInt32BigEndian(
                chunk.AsSpan(0, 4),
                (uint)payload.Length);

        System.Text.Encoding.ASCII.GetBytes(type)
            .CopyTo(chunk, 4);

        payload.CopyTo(chunk, 8);

        var crc = uint.MaxValue;

        foreach (var value in
            chunk.AsSpan(4, payload.Length + 4))
        {
            crc ^= value;

            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0
                    ? 0xEDB88320u ^ (crc >> 1)
                    : crc >> 1;
            }
        }

        System.Buffers.Binary.BinaryPrimitives
            .WriteUInt32BigEndian(
                chunk.AsSpan(payload.Length + 8, 4),
                ~crc);

        // Insert after the PNG signature and IHDR.
        return original[..33]
            .Concat(chunk)
            .Concat(original[33..])
            .ToArray();
    }

    [Fact]
    public void ConcatenatedJpegFiles_AreRejected()
    {
        var first = CreateImage(
            format: SKEncodedImageFormat.Jpeg);

        var second = CreateImage(
            format: SKEncodedImageFormat.Jpeg);

        AssertFailure(
            first.Concat(second).ToArray(),
            "image/jpeg",
            ImageValidationFailure.InvalidContent);
    }

    [Fact]
    public void JpegWithDataAfterEndMarker_IsRejected()
    {
        var original = CreateImage(
            format: SKEncodedImageFormat.Jpeg);

        byte[] trailing = [1, 2, 3, 0xFF, 0xD9];

        AssertFailure(
            original.Concat(trailing).ToArray(),
            "image/jpeg",
            ImageValidationFailure.InvalidContent);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(255, 255)]
    public void JpegWithInvalidSegmentLength_IsRejected(
        int high,
        int low)
    {
        var original = CreateImage(
            format: SKEncodedImageFormat.Jpeg);

        byte[] invalidSegment =
        [
            0xFF, 0xE1,
            (byte)high, (byte)low
        ];

        var input = original[..2]
            .Concat(invalidSegment)
            .Concat(original[2..])
            .ToArray();

        AssertFailure(
            input,
            "image/jpeg",
            ImageValidationFailure.InvalidContent);
    }

    [Fact]
    public void JpegWithOversizedDimensions_IsRejected()
    {
        var input = CreateImage(
            4097,
            16,
            SKEncodedImageFormat.Jpeg);

        AssertFailure(
            input,
            "image/jpeg",
            ImageValidationFailure.TooLarge);
    }

    [Fact]
    public void JpegExifMetadata_IsNotForwarded()
    {
        const string marker =
            "SYNTHETIC_EXIF_DESCRIPTION_001";

        var original = CreateImage(
            format: SKEncodedImageFormat.Jpeg);

        var text = System.Text.Encoding.ASCII.GetBytes(
            marker + "\0");

        // EXIF header and little-endian TIFF IFD.
        using var buffer = new MemoryStream();

        using (var writer = new BinaryWriter(
            buffer,
            System.Text.Encoding.ASCII,
            leaveOpen: true))
        {
            writer.Write(
                System.Text.Encoding.ASCII.GetBytes("Exif\0\0"));

            writer.Write((byte)'I');
            writer.Write((byte)'I');
            writer.Write((ushort)42);
            writer.Write((uint)8);

            writer.Write((ushort)1);

            // ImageDescription, ASCII.
            writer.Write((ushort)0x010E);
            writer.Write((ushort)2);
            writer.Write((uint)text.Length);
            writer.Write((uint)26);

            writer.Write((uint)0);
            writer.Write(text);
        }

        var payload = buffer.ToArray();

        var length = payload.Length + 2;

        var segment = new byte[payload.Length + 4];

        segment[0] = 0xFF;
        segment[1] = 0xE1;
        segment[2] = (byte)(length >> 8);
        segment[3] = (byte)length;

        payload.CopyTo(segment, 4);

        var input = original[..2]
            .Concat(segment)
            .Concat(original[2..])
            .ToArray();

        Assert.Contains(
            marker,
            System.Text.Encoding.ASCII.GetString(input));

        var result = _validator.Validate(
            input,
            "image/jpeg");

        var output = System.Text.Encoding.ASCII.GetString(
            result.Content.ToArray());

        Assert.DoesNotContain(marker, output);
        Assert.DoesNotContain("Exif\0\0", output);

        Assert.Equal(32, result.Width);
        Assert.Equal(32, result.Height);
    }

    private void AssertFailure(
        byte[] content,
        string contentType,
        ImageValidationFailure expected)
    {
        var exception =
            Assert.Throws<ImageContentValidationException>(
                () => _validator.Validate(
                    content,
                    contentType));

        Assert.Equal(
            expected,
            exception.Failure);
    }
}
