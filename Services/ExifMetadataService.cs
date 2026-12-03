using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Windows.Media.Imaging;

namespace VibeSee.Services;

public sealed record ExifMetadataItem(string Property, string Value);

public sealed record ExifMetadataGroup(string Category, IReadOnlyList<ExifMetadataItem> Entries);

public sealed record ExifMetadataResult(
    IReadOnlyList<ExifMetadataGroup> Groups,
    bool HasCameraMetadata,
    double? Latitude,
    double? Longitude,
    string? FormattedCoordinates)
{
    public bool HasGpsCoordinates => Latitude.HasValue && Longitude.HasValue;
}

public sealed class ExifMetadataService
{
    private static readonly string[] CategoryOrder =
    [
        "Camera",
        "Exposure & Optics",
        "Image & Color",
        "Dates",
        "GPS Location",
        "Description & Credits"
    ];

    public ExifMetadataResult Read(string path, CancellationToken cancellationToken = default)
    {
        var entries = CategoryOrder.ToDictionary(
            category => category,
            _ => new List<ExifMetadataItem>(),
            StringComparer.Ordinal);
        var hasCameraMetadata = false;
        double? latitude = null;
        double? longitude = null;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fullPath = Path.GetFullPath(path);
            using var stream = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var decoder = BitmapDecoder.Create(
                stream,
                BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.None);
            cancellationToken.ThrowIfCancellationRequested();
            if (decoder.Frames.Count == 0)
            {
                return CreateResult(entries, hasCameraMetadata, latitude, longitude);
            }

            var frame = decoder.Frames[0];
            var metadata = frame.Metadata as BitmapMetadata;
            var orientationValue = ReadUInt16(metadata, RootQueries(0x0112));
            var orientation = orientationValue ?? 1;
            var colorSpaceValue = ReadUInt16(metadata, ExifQueries(0xA001));

            if (metadata is not null)
            {
                AddString(entries, "Camera", "Camera Make", TryGetText(metadata, RootQueries(0x010F)),
                    ref hasCameraMetadata);
                if (entries["Camera"].All(item => item.Property != "Camera Make"))
                {
                    AddString(
                        entries,
                        "Camera",
                        "Camera Make",
                        TryGetProperty(() => metadata.CameraManufacturer),
                        ref hasCameraMetadata);
                }

                AddString(entries, "Camera", "Camera Model", TryGetText(metadata, RootQueries(0x0110)),
                    ref hasCameraMetadata);
                if (entries["Camera"].All(item => item.Property != "Camera Model"))
                {
                    AddString(
                        entries,
                        "Camera",
                        "Camera Model",
                        TryGetProperty(() => metadata.CameraModel),
                        ref hasCameraMetadata);
                }
                AddString(entries, "Camera", "Lens Model", TryGetText(metadata, ExifQueries(0xA434)),
                    ref hasCameraMetadata);
                var software = TryGetText(metadata, RootQueries(0x0131));
                if (software is not null)
                {
                    AddString(entries, "Camera", "Software", software, ref hasCameraMetadata);
                }
                else
                {
                    Add(entries, "Camera", "Software", TryGetProperty(() => metadata.ApplicationName));
                }

                AddExposure(entries, metadata, ref hasCameraMetadata);

                AddExifDates(entries, metadata);
                ReadGps(entries, metadata, out latitude, out longitude);
                AddDescriptionAndCredits(entries, metadata);
            }

            var width = frame.PixelWidth;
            var height = frame.PixelHeight;
            if (orientation is 5 or 6 or 7 or 8)
            {
                (width, height) = (height, width);
            }

            if (width > 0 && height > 0)
            {
                Add(entries, "Image & Color", "Dimensions",
                    $"{width.ToString(CultureInfo.InvariantCulture)} x {height.ToString(CultureInfo.InvariantCulture)} px");
            }

            Add(entries, "Image & Color", "Format", GetFormatName(fullPath));
            if (frame.Format.BitsPerPixel > 0)
            {
                Add(entries, "Image & Color", "Bit Depth",
                    $"{frame.Format.BitsPerPixel.ToString(CultureInfo.InvariantCulture)}-bit");
            }

            if (frame.DpiX > 0 && frame.DpiY > 0)
            {
                Add(entries, "Image & Color", "Resolution (DPI)",
                    $"{FormatDecimal(frame.DpiX)} x {FormatDecimal(frame.DpiY)} dpi");
            }

            AddMappedValue(
                entries,
                "Image & Color",
                "Color Space",
                colorSpaceValue,
                FormatColorSpace);
            if (orientationValue is { } value)
            {
                Add(
                    entries,
                    "Image & Color",
                    "EXIF Orientation",
                    FormatOrientation(value));
            }

            return CreateResult(entries, hasCameraMetadata, latitude, longitude);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException or
                                           InvalidOperationException or FormatException or
                                           SecurityException or COMException)
        {
            return CreateResult(entries, hasCameraMetadata, latitude, longitude);
        }
    }

    private static void AddExposure(
        IDictionary<string, List<ExifMetadataItem>> entries,
        BitmapMetadata metadata,
        ref bool hasCameraMetadata)
    {
        var exposureTime = ReadUnsignedRational(metadata, ExifQueries(0x829A));
        AddString(entries, "Exposure & Optics", "Exposure Time",
            exposureTime is { } time ? FormatExposureTime(time) : null, ref hasCameraMetadata);

        var aperture = ReadUnsignedRational(metadata, ExifQueries(0x829D));
        AddString(entries, "Exposure & Optics", "Aperture",
            aperture is { } apertureValue ? $"f/{FormatDecimal(apertureValue.Value)}" : null,
            ref hasCameraMetadata);

        var iso = ReadIso(metadata);
        AddString(entries, "Exposure & Optics", "ISO Speed",
            iso.HasValue ? $"ISO {iso.Value.ToString(CultureInfo.InvariantCulture)}" : null,
            ref hasCameraMetadata);

        var exposureBias = ReadSignedRational(metadata, ExifQueries(0x9204));
        AddString(entries, "Exposure & Optics", "Exposure Bias",
            exposureBias is { } bias ? FormatExposureBias(bias.Value) : null,
            ref hasCameraMetadata);

        var focalLength = ReadUnsignedRational(metadata, ExifQueries(0x920A));
        AddString(entries, "Exposure & Optics", "Focal Length",
            focalLength is { } focal ? $"{FormatDecimal(focal.Value)} mm" : null,
            ref hasCameraMetadata);

        var focalLength35 = ReadUInt16(metadata, ExifQueries(0xA405));
        AddString(entries, "Exposure & Optics", "Focal Length (35mm)",
            focalLength35.HasValue
                ? $"{focalLength35.Value.ToString(CultureInfo.InvariantCulture)} mm"
                : null,
            ref hasCameraMetadata);

        AddMappedValue(
            entries,
            "Exposure & Optics",
            "Exposure Program",
            ReadUInt16(metadata, ExifQueries(0x8822)),
            FormatExposureProgram,
            ref hasCameraMetadata);
        AddMappedValue(
            entries,
            "Exposure & Optics",
            "Metering Mode",
            ReadUInt16(metadata, ExifQueries(0x9207)),
            FormatMeteringMode,
            ref hasCameraMetadata);
        AddMappedValue(
            entries,
            "Exposure & Optics",
            "Flash",
            ReadUInt16(metadata, ExifQueries(0x9209)),
            FormatFlash,
            ref hasCameraMetadata);
        AddMappedValue(
            entries,
            "Exposure & Optics",
            "White Balance",
            ReadUInt16(metadata, ExifQueries(0xA403)),
            FormatWhiteBalance,
            ref hasCameraMetadata);
    }

    private static void AddExifDates(
        IDictionary<string, List<ExifMetadataItem>> entries,
        BitmapMetadata metadata)
    {
        AddDate(entries, "Date Taken",
            TryGetText(metadata, ExifQueries(0x9003)) ?? TryGetProperty(() => metadata.DateTaken));
        AddDate(entries, "Date Digitized",
            TryGetText(metadata, ExifQueries(0x9004)));
        AddDate(entries, "EXIF Date Modified",
            TryGetText(metadata, RootQueries(0x0132)));
    }

    private static void ReadGps(
        IDictionary<string, List<ExifMetadataItem>> entries,
        BitmapMetadata metadata,
        out double? latitude,
        out double? longitude)
    {
        latitude = null;
        longitude = null;

        var latitudeRaw = ReadRationalArray(metadata, GpsQueries(0x0002));
        var longitudeRaw = ReadRationalArray(metadata, GpsQueries(0x0004));
        var latitudeReference = TryGetText(metadata, GpsQueries(0x0001));
        var longitudeReference = TryGetText(metadata, GpsQueries(0x0003));
        if (TryCreateCoordinate(latitudeRaw, latitudeReference, isLatitude: true, out var parsedLatitude) &&
            TryCreateCoordinate(longitudeRaw, longitudeReference, isLatitude: false, out var parsedLongitude))
        {
            latitude = parsedLatitude;
            longitude = parsedLongitude;
            Add(entries, "GPS Location", "Coordinates",
                FormatCoordinates(parsedLatitude, parsedLongitude));
        }

        var altitude = ReadUnsignedRational(metadata, GpsQueries(0x0006));
        if (altitude is { } altitudeValue && altitudeValue.Value >= 0)
        {
            var altitudeReference = ReadByte(metadata, GpsQueries(0x0005));
            var prefix = altitudeReference == 1 ? "-" : string.Empty;
            Add(entries, "GPS Location", "Altitude",
                $"{prefix}{FormatDecimal(altitudeValue.Value)} m");
        }
    }

    private static void AddDescriptionAndCredits(
        IDictionary<string, List<ExifMetadataItem>> entries,
        BitmapMetadata metadata)
    {
        AddText(
            entries,
            "Title",
            TryGetProperty(() => metadata.Title));
        AddText(
            entries,
            "Subject / Description",
            TryGetText(metadata, RootQueries(0x010E)) ?? TryGetProperty(() => metadata.Subject));
        AddText(
            entries,
            "Author / Artist",
            TryGetText(metadata, RootQueries(0x013B)) ?? TryGetCollectionProperty(() => metadata.Author));
        AddText(
            entries,
            "Copyright",
            TryGetText(metadata, RootQueries(0x8298)) ?? TryGetProperty(() => metadata.Copyright));
        AddText(
            entries,
            "Keywords / Tags",
            TryGetCollectionProperty(() => metadata.Keywords));
        AddText(
            entries,
            "Rating",
            TryGetRating(metadata));
    }

    private static ExifMetadataResult CreateResult(
        IDictionary<string, List<ExifMetadataItem>> entries,
        bool hasCameraMetadata,
        double? latitude,
        double? longitude)
    {
        var groups = CategoryOrder
            .Where(category => entries[category].Count > 0)
            .Select(category => new ExifMetadataGroup(category, entries[category]))
            .ToArray();
        var coordinates = latitude.HasValue && longitude.HasValue
            ? FormatCoordinates(latitude.Value, longitude.Value)
            : null;
        return new ExifMetadataResult(groups, hasCameraMetadata, latitude, longitude, coordinates);
    }

    private static bool TryGetQuery(
        BitmapMetadata metadata,
        IReadOnlyList<string> queries,
        out object? value)
    {
        foreach (var query in queries)
        {
            try
            {
                value = metadata.GetQuery(query);
                if (value is not null)
                {
                    return true;
                }
            }
            catch (Exception exception) when (exception is COMException or NotSupportedException or
                                               InvalidOperationException or ArgumentException or
                                               FormatException or IOException)
            {
            }
        }

        value = null;
        return false;
    }

    private static string? TryGetText(BitmapMetadata metadata, IReadOnlyList<string> queries) =>
        TryGetQuery(metadata, queries, out var value) ? NormalizeText(value) : null;

    private static string? TryGetProperty(Func<object?> reader)
    {
        try
        {
            return NormalizeText(reader());
        }
        catch (Exception exception) when (exception is COMException or NotSupportedException or
                                           InvalidOperationException or ArgumentException or
                                           FormatException or IOException)
        {
            return null;
        }
    }

    private static string? TryGetCollectionProperty(Func<IEnumerable<string>?> reader)
    {
        try
        {
            var values = reader()?.Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => NormalizeText(value)!)
                .ToArray();
            return values is { Length: > 0 } ? string.Join("; ", values) : null;
        }
        catch (Exception exception) when (exception is COMException or NotSupportedException or
                                           InvalidOperationException or ArgumentException or
                                           FormatException or IOException)
        {
            return null;
        }
    }

    private static string? TryGetRating(BitmapMetadata metadata)
    {
        try
        {
            return metadata.Rating is > 0
                ? $"{metadata.Rating.ToString(CultureInfo.InvariantCulture)} / 5"
                : null;
        }
        catch (Exception exception) when (exception is COMException or NotSupportedException or
                                           InvalidOperationException or ArgumentException or
                                           FormatException or IOException)
        {
            return null;
        }
    }

    private static string? NormalizeText(object? value)
    {
        string? text = value switch
        {
            string stringValue => stringValue,
            char[] characters => new string(characters),
            byte[] bytes => Encoding.ASCII.GetString(bytes),
            _ => null
        };

        text = text?.Trim().TrimEnd('\0').Trim();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static UnsignedRational? ReadUnsignedRational(
        BitmapMetadata metadata,
        IReadOnlyList<string> queries)
    {
        if (!TryGetQuery(metadata, queries, out var value) || value is null)
        {
            return null;
        }

        try
        {
            var raw = value switch
            {
                ulong unsigned => unsigned,
                ulong[] { Length: > 0 } values => values[0],
                _ => Convert.ToUInt64(value, CultureInfo.InvariantCulture)
            };
            var numerator = (uint)(raw & 0xFFFFFFFF);
            var denominator = (uint)(raw >> 32);
            return denominator == 0
                ? null
                : new UnsignedRational(numerator, denominator, (double)numerator / denominator);
        }
        catch (Exception exception) when (exception is InvalidCastException or OverflowException or
                                           FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static SignedRational? ReadSignedRational(
        BitmapMetadata metadata,
        IReadOnlyList<string> queries)
    {
        if (!TryGetQuery(metadata, queries, out var value) || value is null)
        {
            return null;
        }

        try
        {
            var raw = value switch
            {
                long signed => signed,
                long[] { Length: > 0 } values => values[0],
                _ => Convert.ToInt64(value, CultureInfo.InvariantCulture)
            };
            var numerator = (int)(raw & 0xFFFFFFFF);
            var denominator = (int)(raw >> 32);
            return denominator == 0
                ? null
                : new SignedRational(numerator, denominator, (double)numerator / denominator);
        }
        catch (Exception exception) when (exception is InvalidCastException or OverflowException or
                                           FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static double[]? ReadRationalArray(
        BitmapMetadata metadata,
        IReadOnlyList<string> queries)
    {
        if (!TryGetQuery(metadata, queries, out var value))
        {
            return null;
        }

        try
        {
            if (value is not ulong[] values || values.Length < 3)
            {
                return null;
            }

            var result = new double[3];
            for (var index = 0; index < result.Length; index++)
            {
                var numerator = (uint)(values[index] & 0xFFFFFFFF);
                var denominator = (uint)(values[index] >> 32);
                if (denominator == 0)
                {
                    return null;
                }

                result[index] = (double)numerator / denominator;
            }

            return result;
        }
        catch (Exception exception) when (exception is InvalidCastException or OverflowException or
                                           FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static ushort? ReadUInt16(BitmapMetadata? metadata, IReadOnlyList<string> queries)
    {
        if (metadata is null || !TryGetQuery(metadata, queries, out var value))
        {
            return null;
        }

        try
        {
            return Convert.ToUInt16(value, CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is InvalidCastException or OverflowException or
                                           FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static byte? ReadByte(BitmapMetadata metadata, IReadOnlyList<string> queries)
    {
        if (!TryGetQuery(metadata, queries, out var value))
        {
            return null;
        }

        try
        {
            return value switch
            {
                byte byteValue => byteValue,
                byte[] { Length: > 0 } bytes => bytes[0],
                _ => Convert.ToByte(value, CultureInfo.InvariantCulture)
            };
        }
        catch (Exception exception) when (exception is InvalidCastException or OverflowException or
                                           FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static ushort? ReadIso(BitmapMetadata metadata)
    {
        if (TryGetQuery(metadata, ExifQueries(0x8827), out var iso))
        {
            if (iso is ushort[] { Length: > 0 } isoArray)
            {
                return isoArray[0] > 0 ? isoArray[0] : null;
            }

            var parsed = TryConvertUInt16(iso);
            if (parsed.HasValue && parsed.Value > 0)
            {
                return parsed;
            }
        }

        if (TryGetQuery(metadata, ExifQueries(0x8833), out iso))
        {
            var parsed = TryConvertUInt16(iso);
            return parsed.HasValue && parsed.Value > 0 ? parsed : null;
        }

        return null;
    }

    private static ushort? TryConvertUInt16(object? value)
    {
        try
        {
            return value switch
            {
                ushort[] { Length: > 0 } values => values[0],
                short[] { Length: > 0 } values => checked((ushort)values[0]),
                null => null,
                _ => Convert.ToUInt16(value, CultureInfo.InvariantCulture)
            };
        }
        catch (Exception exception) when (exception is InvalidCastException or OverflowException or
                                           FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static string FormatExposureTime(UnsignedRational rational)
    {
        if (rational.Value >= 1)
        {
            return $"{FormatDecimal(rational.Value)} s";
        }

        var divisor = GreatestCommonDivisor(rational.Numerator, rational.Denominator);
        var numerator = rational.Numerator / divisor;
        var denominator = rational.Denominator / divisor;
        return $"{numerator.ToString(CultureInfo.InvariantCulture)}/{denominator.ToString(CultureInfo.InvariantCulture)} s";
    }

    private static string FormatExposureBias(double value)
    {
        var rounded = Math.Round(value, 3);
        if (Math.Abs(rounded) < 0.0005)
        {
            return "0 EV";
        }

        var format = Math.Abs(rounded % 1) < 0.0005 ? "0.0" : "0.###";
        var sign = rounded > 0 ? "+" : string.Empty;
        return $"{sign}{rounded.ToString(format, CultureInfo.InvariantCulture)} EV";
    }

    private static string? FormatExposureProgram(ushort value) => value switch
    {
        0 => "Not defined",
        1 => "Manual",
        2 => "Normal Program",
        3 => "Aperture Priority",
        4 => "Shutter Priority",
        5 => "Creative Program",
        6 => "Action Program",
        7 => "Portrait Mode",
        8 => "Landscape Mode",
        _ => null
    };

    private static string? FormatMeteringMode(ushort value) => value switch
    {
        0 => "Unknown",
        1 => "Average",
        2 => "Center-Weighted Average",
        3 => "Spot",
        4 => "Multi-Spot",
        5 => "Pattern",
        6 => "Partial",
        255 => "Other",
        _ => null
    };

    private static string? FormatFlash(ushort value)
    {
        if (value is 0) return "Did not fire";
        if (value is 1) return "Fired";
        if ((value & 0x20) != 0) return "No flash function";
        if ((value & 0x18) == 0x18) return (value & 1) == 1 ? "Auto, fired" : "Auto, did not fire";
        if ((value & 0x08) != 0) return "Forced on, did not fire";
        if ((value & 0x01) == 1) return "Fired";
        return "Did not fire";
    }

    private static string? FormatWhiteBalance(ushort value) => value switch
    {
        0 => "Auto",
        1 => "Manual",
        _ => null
    };

    private static string? FormatColorSpace(ushort value) => value switch
    {
        1 => "sRGB",
        65535 => "Uncalibrated",
        _ => null
    };

    private static string? FormatOrientation(ushort value) => value switch
    {
        1 => "1 - Normal",
        2 => "2 - Mirrored horizontally",
        3 => "3 - Rotate 180°",
        4 => "4 - Mirrored vertically",
        5 => "5 - Mirrored and rotated 90° CCW",
        6 => "6 - Rotate 90° CW",
        7 => "7 - Mirrored and rotated 90° CW",
        8 => "8 - Rotate 90° CCW",
        _ => null
    };

    private static bool TryCreateCoordinate(
        double[]? values,
        string? reference,
        bool isLatitude,
        out double coordinate)
    {
        coordinate = default;
        if (values is not { Length: >= 3 } ||
            string.IsNullOrWhiteSpace(reference) ||
            reference.Trim().Length == 0)
        {
            return false;
        }

        var degrees = values[0];
        var minutes = values[1];
        var seconds = values[2];
        var maximumDegrees = isLatitude ? 90 : 180;
        if (degrees < 0 || degrees > maximumDegrees ||
            minutes is < 0 or >= 60 || seconds is < 0 or >= 60)
        {
            return false;
        }

        coordinate = degrees + minutes / 60 + seconds / 3600;
        var hemisphere = char.ToUpperInvariant(reference.Trim()[0]);
        var validPositive = isLatitude ? 'N' : 'E';
        var validNegative = isLatitude ? 'S' : 'W';
        if (hemisphere == validNegative)
        {
            coordinate = -coordinate;
        }
        else if (hemisphere != validPositive)
        {
            return false;
        }

        if (degrees == maximumDegrees && (minutes != 0 || seconds != 0))
        {
            return false;
        }

        return true;
    }

    private static string FormatCoordinates(double latitude, double longitude) =>
        $"{Math.Abs(latitude).ToString("0.00000", CultureInfo.InvariantCulture)}° {(latitude < 0 ? "S" : "N")}, " +
        $"{Math.Abs(longitude).ToString("0.00000", CultureInfo.InvariantCulture)}° {(longitude < 0 ? "W" : "E")}";

    private static void AddDate(
        IDictionary<string, List<ExifMetadataItem>> entries,
        string property,
        string? value)
    {
        var normalized = NormalizeText(value);
        if (string.IsNullOrWhiteSpace(normalized) ||
            normalized.StartsWith("0000:", StringComparison.Ordinal) ||
            !DateTime.TryParseExact(
                normalized,
                "yyyy:MM:dd HH:mm:ss",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces,
                out var parsed) &&
            !DateTime.TryParse(
                normalized,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces,
                out parsed))
        {
            return;
        }

        Add(entries, "Dates", property,
            parsed.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
    }

    private static void AddMappedValue(
        IDictionary<string, List<ExifMetadataItem>> entries,
        string category,
        string property,
        ushort? value,
        Func<ushort, string?> formatter)
    {
        bool unused = false;
        AddMappedValue(entries, category, property, value, formatter, ref unused);
    }

    private static void AddMappedValue(
        IDictionary<string, List<ExifMetadataItem>> entries,
        string category,
        string property,
        ushort? value,
        Func<ushort, string?> formatter,
        ref bool hasCameraMetadata)
    {
        if (value is not { } raw)
        {
            return;
        }

        AddString(entries, category, property, formatter(raw), ref hasCameraMetadata);
    }

    private static void AddText(
        IDictionary<string, List<ExifMetadataItem>> entries,
        string property,
        string? value) =>
        Add(entries, "Description & Credits", property, NormalizeText(value));

    private static void AddString(
        IDictionary<string, List<ExifMetadataItem>> entries,
        string category,
        string property,
        string? value,
        ref bool hasCameraMetadata)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        Add(entries, category, property, value);
        if (category is "Camera" or "Exposure & Optics")
        {
            hasCameraMetadata = true;
        }
    }

    private static void Add(
        IDictionary<string, List<ExifMetadataItem>> entries,
        string category,
        string property,
        string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            entries[category].Add(new ExifMetadataItem(property, value));
        }
    }

    private static string GetFormatName(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "JPEG",
            ".png" => "PNG",
            ".bmp" => "BMP",
            ".gif" => "GIF",
            ".tif" or ".tiff" => "TIFF",
            ".webp" => "WebP",
            ".ico" => "ICO",
            _ => Path.GetExtension(path).TrimStart('.').ToUpperInvariant()
        };

    private static string FormatDecimal(double value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);

    private static uint GreatestCommonDivisor(uint left, uint right)
    {
        while (right != 0)
        {
            (left, right) = (right, left % right);
        }

        return left == 0 ? 1 : left;
    }

    private static string[] RootQueries(ushort tag) =>
    [
        $"/app1/ifd/{{ushort={tag}}}",
        $"/ifd/{{ushort={tag}}}"
    ];

    private static string[] ExifQueries(ushort tag) =>
    [
        $"/app1/ifd/exif:{{ushort={tag}}}",
        $"/app1/ifd/exif/{{ushort={tag}}}",
        $"/ifd/exif:{{ushort={tag}}}",
        $"/ifd/exif/{{ushort={tag}}}"
    ];

    private static string[] GpsQueries(ushort tag) =>
    [
        $"/app1/ifd/gps:{{ushort={tag}}}",
        $"/app1/ifd/gps/{{ushort={tag}}}",
        $"/ifd/gps:{{ushort={tag}}}",
        $"/ifd/gps/{{ushort={tag}}}"
    ];

    private readonly record struct UnsignedRational(uint Numerator, uint Denominator, double Value);

    private readonly record struct SignedRational(int Numerator, int Denominator, double Value);
}
