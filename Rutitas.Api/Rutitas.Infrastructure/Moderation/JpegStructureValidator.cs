using System.Buffers.Binary;
using Rutitas.Application.Interfaces;

namespace Rutitas.Infrastructure.Moderation;

internal static class JpegStructureValidator
{
    public static void Validate(
        ReadOnlySpan<byte> bytes,
        CancellationToken cancellationToken)
    {
        if (bytes.Length < 4 ||
            bytes[0] != 0xFF ||
            bytes[1] != 0xD8)
        {
            throw Invalid();
        }

        var offset = 2;
        var inScan = false;
        var seenScan = false;
        var seenFrame = false;

        while (offset < bytes.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (inScan)
            {
                while (offset < bytes.Length &&
                       bytes[offset] != 0xFF)
                {
                    offset++;

                    if ((offset & 4095) == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                }
            }

            if (offset >= bytes.Length ||
                bytes[offset] != 0xFF)
            {
                throw Invalid();
            }

            offset++;

            while (offset < bytes.Length &&
                   bytes[offset] == 0xFF)
            {
                offset++;

                if ((offset & 4095) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
            }

            if (offset >= bytes.Length)
            {
                throw Invalid();
            }

            var marker = bytes[offset++];

            if (inScan &&
                (marker == 0x00 ||
                 marker is >= 0xD0 and <= 0xD7))
            {
                continue;
            }

            inScan = false;

            if (marker == 0xD9)
            {
                if (!seenScan ||
                    !seenFrame ||
                    offset != bytes.Length)
                {
                    throw Invalid();
                }

                return;
            }

            if (marker == 0xD8 ||
                marker == 0x00 ||
                marker == 0x01 ||
                marker is >= 0xD0 and <= 0xD7)
            {
                throw Invalid();
            }

            if (bytes.Length - offset < 2)
            {
                throw Invalid();
            }

            var length =
                BinaryPrimitives.ReadUInt16BigEndian(
                    bytes.Slice(offset, 2));

            if (length < 2 ||
                length > bytes.Length - offset)
            {
                throw Invalid();
            }

            // Baseline, extended sequential and progressive DCT.
            if (marker is 0xC0 or 0xC1 or 0xC2)
            {
                if (seenFrame || length < 8)
                {
                    throw Invalid();
                }

                var height =
                    BinaryPrimitives.ReadUInt16BigEndian(
                        bytes.Slice(offset + 3, 2));

                var width =
                    BinaryPrimitives.ReadUInt16BigEndian(
                        bytes.Slice(offset + 5, 2));

                if (width == 0 || height == 0)
                {
                    throw Invalid();
                }

                if (width > SkiaImageContentValidator.MaxDimension ||
                    height > SkiaImageContentValidator.MaxDimension ||
                    (long)width * height * 4 >
                        SkiaImageContentValidator.MaxDecodedBytes)
                {
                    throw new ImageContentValidationException(
                        ImageValidationFailure.TooLarge);
                }

                seenFrame = true;
            }

            if (marker == 0xDA)
            {
                if (!seenFrame || length < 6)
                {
                    throw Invalid();
                }

                seenScan = true;
                inScan = true;
            }

            offset += length;
        }

        throw Invalid();
    }

    private static ImageContentValidationException Invalid() =>
        new(ImageValidationFailure.InvalidContent);
}
