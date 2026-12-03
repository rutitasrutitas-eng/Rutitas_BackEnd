using System.Buffers.Binary;
using Rutitas.Application.Interfaces;

namespace Rutitas.Infrastructure.Moderation;

internal static class PngStructureValidator
{
    private static readonly uint[] CrcTable = CreateCrcTable();

    public static void Validate(
        ReadOnlySpan<byte> bytes,
        CancellationToken cancellationToken)
    {
        var offset = 8;
        var seenHeader = false;
        var seenData = false;
        var dataEnded = false;

        while (offset < bytes.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (bytes.Length - offset < 12)
            {
                throw Invalid();
            }

            var length = BinaryPrimitives.ReadUInt32BigEndian(
                bytes.Slice(offset, 4));

            if (length > (uint)(bytes.Length - offset - 12))
            {
                throw Invalid();
            }

            var count = (int)length;

            var type = bytes.Slice(offset + 4, 4);

            var payload = bytes.Slice(offset + 8, count);

            var expectedCrc =
                BinaryPrimitives.ReadUInt32BigEndian(
                    bytes.Slice(offset + 8 + count, 4));

            foreach (var character in type)
            {
                if (character is not (>= 65 and <= 90)
                    and not (>= 97 and <= 122))
                {
                    throw Invalid();
                }
            }

            // The reserved bit must remain zero.
            if ((type[2] & 32) != 0)
            {
                throw Invalid();
            }

            if (CalculateCrc(
                    bytes.Slice(offset + 4, count + 4),
                    cancellationToken) != expectedCrc)
            {
                throw Invalid();
            }

            if (!seenHeader &&
                !type.SequenceEqual("IHDR"u8))
            {
                throw Invalid();
            }

            if (type.SequenceEqual("IHDR"u8))
            {
                if (seenHeader || count != 13)
                {
                    throw Invalid();
                }

                var width =
                    BinaryPrimitives.ReadUInt32BigEndian(
                        payload[..4]);

                var height =
                    BinaryPrimitives.ReadUInt32BigEndian(
                        payload.Slice(4, 4));

                if (width == 0 || height == 0)
                {
                    throw Invalid();
                }

                if (width > SkiaImageContentValidator.MaxDimension ||
                    height > SkiaImageContentValidator.MaxDimension)
                {
                    throw new ImageContentValidationException(
                        ImageValidationFailure.TooLarge);
                }

                if ((long)width * height * 4 >
                    SkiaImageContentValidator.MaxDecodedBytes)
                {
                    throw new ImageContentValidationException(
                        ImageValidationFailure.TooLarge);
                }

                seenHeader = true;
            }
            else if (
                type.SequenceEqual("acTL"u8) ||
                type.SequenceEqual("fcTL"u8) ||
                type.SequenceEqual("fdAT"u8))
            {
                throw new ImageContentValidationException(
                    ImageValidationFailure.UnsupportedFormat);
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                if (dataEnded)
                {
                    throw Invalid();
                }

                seenData = true;
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                if (count != 0 ||
                    !seenHeader ||
                    !seenData ||
                    offset + 12 != bytes.Length)
                {
                    throw Invalid();
                }

                return;
            }
            else
            {
                if (seenData)
                {
                    dataEnded = true;
                }

                // Unknown critical chunks are not supported.
                if ((type[0] & 32) == 0 &&
                    !type.SequenceEqual("PLTE"u8))
                {
                    throw Invalid();
                }
            }

            offset += count + 12;
        }

        throw Invalid();
    }

    private static uint CalculateCrc(
        ReadOnlySpan<byte> bytes,
        CancellationToken cancellationToken)
    {
        var crc = uint.MaxValue;

        for (var i = 0; i < bytes.Length; i++)
        {
            if ((i & 4095) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            crc = CrcTable[(int)((crc ^ bytes[i]) & 255)]
                ^ (crc >> 8);
        }

        return ~crc;
    }

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];

        for (var i = 0; i < table.Length; i++)
        {
            var value = (uint)i;

            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0
                    ? 0xEDB88320u ^ (value >> 1)
                    : value >> 1;
            }

            table[i] = value;
        }

        return table;
    }

    private static ImageContentValidationException Invalid() =>
        new(ImageValidationFailure.InvalidContent);
}
