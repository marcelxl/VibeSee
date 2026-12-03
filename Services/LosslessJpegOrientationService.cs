using System.Buffers.Binary;
using System.IO;

namespace VibeSee.Services;

public static class LosslessJpegOrientationService
{
    private static readonly byte[] ExifSignature = [0x45, 0x78, 0x69, 0x66, 0, 0];

    public static void SaveRotation(string path, int clockwiseDegrees)
    {
        var fullPath = Path.GetFullPath(path);
        var creationTimeUtc = File.GetCreationTimeUtc(fullPath);
        var lastWriteTimeUtc = File.GetLastWriteTimeUtc(fullPath);
        var lastAccessTimeUtc = File.GetLastAccessTimeUtc(fullPath);
        var temporaryPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";

        try
        {
            var jpeg = File.ReadAllBytes(fullPath);
            var exif = FindExifSegment(jpeg, out var scanStart);
            var orientation = exif is null ? (ushort)1 : ReadOrientation(jpeg, exif.Value);
            var updatedOrientation = CombineOrientation(orientation, clockwiseDegrees);
            var updatedJpeg = exif is null
                ? InsertExifSegment(jpeg, scanStart, updatedOrientation)
                : UpdateExifSegment(jpeg, exif.Value, updatedOrientation);

            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(updatedJpeg);
                stream.Flush(flushToDisk: true);
            }

            File.Replace(temporaryPath, fullPath, null);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }

            File.SetCreationTimeUtc(fullPath, creationTimeUtc);
            File.SetLastWriteTimeUtc(fullPath, lastWriteTimeUtc);
            File.SetLastAccessTimeUtc(fullPath, lastAccessTimeUtc);
        }
    }

    private static ushort CombineOrientation(ushort orientation, int clockwiseDegrees)
    {
        var normalizedDegrees = ((clockwiseDegrees % 360) + 360) % 360;
        if (normalizedDegrees % 90 != 0 || orientation is < 1 or > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(clockwiseDegrees));
        }

        var orientationMatrix = GetOrientationMatrix(orientation);
        var rotationMatrix = normalizedDegrees switch
        {
            0 => (1, 0, 0, 1),
            90 => (0, -1, 1, 0),
            180 => (-1, 0, 0, -1),
            270 => (0, 1, -1, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(clockwiseDegrees))
        };
        var composed = Multiply(rotationMatrix, orientationMatrix);

        for (ushort candidate = 1; candidate <= 8; candidate++)
        {
            if (GetOrientationMatrix(candidate) == composed)
            {
                return candidate;
            }
        }

        throw new InvalidDataException("The resulting JPEG orientation is invalid.");
    }

    private static (int, int, int, int) GetOrientationMatrix(ushort orientation) => orientation switch
    {
        1 => (1, 0, 0, 1),
        2 => (-1, 0, 0, 1),
        3 => (-1, 0, 0, -1),
        4 => (1, 0, 0, -1),
        5 => (0, 1, 1, 0),
        6 => (0, -1, 1, 0),
        7 => (0, -1, -1, 0),
        8 => (0, 1, -1, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(orientation))
    };

    private static (int, int, int, int) Multiply(
        (int, int, int, int) left,
        (int, int, int, int) right) =>
        (
            left.Item1 * right.Item1 + left.Item2 * right.Item3,
            left.Item1 * right.Item2 + left.Item2 * right.Item4,
            left.Item3 * right.Item1 + left.Item4 * right.Item3,
            left.Item3 * right.Item2 + left.Item4 * right.Item4
        );

    private static ExifSegment? FindExifSegment(byte[] jpeg, out int scanStart)
    {
        if (jpeg.Length < 4 || jpeg[0] != 0xff || jpeg[1] != 0xd8)
        {
            throw new InvalidDataException("The selected file is not a valid JPEG image.");
        }

        var offset = 2;
        while (offset < jpeg.Length)
        {
            var markerStart = offset;
            if (jpeg[offset++] != 0xff)
            {
                throw new InvalidDataException("The JPEG marker sequence is invalid.");
            }

            while (offset < jpeg.Length && jpeg[offset] == 0xff)
            {
                offset++;
            }

            if (offset >= jpeg.Length)
            {
                break;
            }

            var marker = jpeg[offset++];
            if (marker == 0xda)
            {
                scanStart = markerStart;
                return null;
            }

            if (marker is 0xd8 or 0xd9 or 0x01 or >= 0xd0 and <= 0xd7)
            {
                continue;
            }

            if (offset + 2 > jpeg.Length)
            {
                throw new InvalidDataException("The JPEG segment length is incomplete.");
            }

            var segmentLength = ReadBigEndianUInt16(jpeg, offset);
            if (segmentLength < 2 || offset + segmentLength > jpeg.Length)
            {
                throw new InvalidDataException("The JPEG segment length is invalid.");
            }

            var payloadStart = offset + 2;
            var payloadLength = segmentLength - 2;
            var segmentEnd = offset + segmentLength;
            if (marker == 0xe1 && payloadLength >= ExifSignature.Length &&
                jpeg.AsSpan(payloadStart, ExifSignature.Length).SequenceEqual(ExifSignature))
            {
                scanStart = markerStart;
                return new ExifSegment(markerStart, payloadStart, payloadLength);
            }

            offset = segmentEnd;
        }

        throw new InvalidDataException("The JPEG image has no start-of-scan marker.");
    }

    private static ushort ReadOrientation(byte[] jpeg, ExifSegment segment)
    {
        var tiff = segment.PayloadStart + ExifSignature.Length;
        var tiffEnd = segment.PayloadStart + segment.PayloadLength;
        var ifd = GetIfd0Offset(jpeg, tiff, tiffEnd, out var littleEndian);
        var entryCount = ReadUInt16(jpeg, ifd, littleEndian);
        EnsureRange(ifd + 2, checked(entryCount * 12 + 4), tiffEnd);

        for (var index = 0; index < entryCount; index++)
        {
            var entry = ifd + 2 + index * 12;
            if (ReadUInt16(jpeg, entry, littleEndian) != 0x0112)
            {
                continue;
            }

            ValidateOrientationEntry(jpeg, entry, littleEndian);
            var valueOffset = ReadUInt32(jpeg, entry + 4, littleEndian) <= 2
                ? entry + 8
                : tiff + checked((int)ReadUInt32(jpeg, entry + 8, littleEndian));
            EnsureRange(valueOffset, 2, tiffEnd);
            var value = ReadUInt16(jpeg, valueOffset, littleEndian);
            return value is >= 1 and <= 8 ? value : (ushort)1;
        }

        return 1;
    }

    private static byte[] UpdateExifSegment(byte[] jpeg, ExifSegment segment, ushort orientation)
    {
        var tiff = segment.PayloadStart + ExifSignature.Length;
        var tiffEnd = segment.PayloadStart + segment.PayloadLength;
        var ifd = GetIfd0Offset(jpeg, tiff, tiffEnd, out var littleEndian);
        var entryCount = ReadUInt16(jpeg, ifd, littleEndian);
        EnsureRange(ifd + 2, checked(entryCount * 12 + 4), tiffEnd);

        for (var index = 0; index < entryCount; index++)
        {
            var entry = ifd + 2 + index * 12;
            if (ReadUInt16(jpeg, entry, littleEndian) == 0x0112)
            {
                ValidateOrientationEntry(jpeg, entry, littleEndian);
                    var valueOffset = ReadUInt32(jpeg, entry + 4, littleEndian) <= 2
                    ? entry + 8
                    : tiff + checked((int)ReadUInt32(jpeg, entry + 8, littleEndian));
                EnsureRange(valueOffset, 2, tiffEnd);
                var updated = (byte[])jpeg.Clone();
                WriteUInt16(updated, valueOffset, orientation, littleEndian);
                return updated;
            }
        }

        var minimalExif = CreateExifSegment(orientation);
        var updatedJpeg = new byte[checked(jpeg.Length + minimalExif.Length)];
        Array.Copy(jpeg, 0, updatedJpeg, 0, segment.MarkerStart);
        Array.Copy(minimalExif, 0, updatedJpeg, segment.MarkerStart, minimalExif.Length);
        Array.Copy(jpeg, segment.MarkerStart, updatedJpeg, segment.MarkerStart + minimalExif.Length,
            jpeg.Length - segment.MarkerStart);
        return updatedJpeg;
    }

    private static byte[] InsertExifSegment(byte[] jpeg, int scanStart, ushort orientation)
    {
        var exifSegment = CreateExifSegment(orientation);
        var updatedJpeg = new byte[checked(jpeg.Length + exifSegment.Length)];
        Array.Copy(jpeg, 0, updatedJpeg, 0, scanStart);
        Array.Copy(exifSegment, 0, updatedJpeg, scanStart, exifSegment.Length);
        Array.Copy(jpeg, scanStart, updatedJpeg, scanStart + exifSegment.Length, jpeg.Length - scanStart);
        return updatedJpeg;
    }

    private static byte[] CreateExifSegment(ushort orientation)
    {
        const int payloadLength = 32;
        var exifSegment = new byte[payloadLength + 4];
        exifSegment[0] = 0xff;
        exifSegment[1] = 0xe1;
        WriteBigEndianUInt16(exifSegment, 2, payloadLength + 2);
        ExifSignature.CopyTo(exifSegment, 4);
        var tiff = 10;
        exifSegment[tiff] = (byte)'I';
        exifSegment[tiff + 1] = (byte)'I';
        WriteUInt16(exifSegment, tiff + 2, 42, littleEndian: true);
        WriteUInt32(exifSegment, tiff + 4, 8, littleEndian: true);
        WriteUInt16(exifSegment, tiff + 8, 1, littleEndian: true);
        WriteUInt16(exifSegment, tiff + 10, 0x0112, littleEndian: true);
        WriteUInt16(exifSegment, tiff + 12, 3, littleEndian: true);
        WriteUInt32(exifSegment, tiff + 14, 1, littleEndian: true);
        WriteUInt16(exifSegment, tiff + 18, orientation, littleEndian: true);
        return exifSegment;
    }

    private static int GetIfd0Offset(byte[] jpeg, int tiff, int tiffEnd, out bool littleEndian)
    {
        EnsureRange(tiff, 8, tiffEnd);
        if (jpeg[tiff] == (byte)'I' && jpeg[tiff + 1] == (byte)'I')
        {
            littleEndian = true;
        }
        else if (jpeg[tiff] == (byte)'M' && jpeg[tiff + 1] == (byte)'M')
        {
            littleEndian = false;
        }
        else
        {
            throw new InvalidDataException("The EXIF byte order is invalid.");
        }

        if (ReadUInt16(jpeg, tiff + 2, littleEndian) != 42)
        {
            throw new InvalidDataException("The EXIF TIFF header is invalid.");
        }

        var relativeIfdOffset = ReadUInt32(jpeg, tiff + 4, littleEndian);
        var ifd = checked(tiff + (int)relativeIfdOffset);
        EnsureRange(ifd, 2, tiffEnd);
        return ifd;
    }

    private static void ValidateOrientationEntry(byte[] jpeg, int entry, bool littleEndian)
    {
        var type = ReadUInt16(jpeg, entry + 2, littleEndian);
        var count = ReadUInt32(jpeg, entry + 4, littleEndian);
        if (type != 3 || count == 0)
        {
            throw new InvalidDataException("The EXIF Orientation tag has an unsupported format.");
        }
    }

    private static void EnsureRange(int offset, int length, int end)
    {
        if (offset < 0 || length < 0 || offset > end - length)
        {
            throw new InvalidDataException("The EXIF data is truncated or invalid.");
        }
    }

    private static ushort ReadUInt16(byte[] data, int offset, bool littleEndian) =>
        littleEndian
            ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset, 2))
            : BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset, 2));

    private static uint ReadUInt32(byte[] data, int offset, bool littleEndian) =>
        littleEndian
            ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4))
            : BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));

    private static ushort ReadBigEndianUInt16(byte[] data, int offset) =>
        BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset, 2));

    private static void WriteUInt16(byte[] data, int offset, ushort value, bool littleEndian)
    {
        if (littleEndian)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset, 2), value);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset, 2), value);
        }
    }

    private static void WriteUInt32(byte[] data, int offset, uint value, bool littleEndian)
    {
        if (littleEndian)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset, 4), value);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset, 4), value);
        }
    }

    private static void WriteBigEndianUInt16(byte[] data, int offset, int value) =>
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset, 2), checked((ushort)value));

    private readonly record struct ExifSegment(int MarkerStart, int PayloadStart, int PayloadLength);
}
