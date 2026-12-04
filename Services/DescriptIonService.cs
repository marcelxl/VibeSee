using System.IO;
using System.Security;
using System.Text;

namespace VibeSee.Services;

public static class DescriptIonService
{
    private const string DescriptionFileName = "descript.ion";
    private static readonly object Gate = new();
    private static readonly Encoding Windows1252;
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    static DescriptIonService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Windows1252 = Encoding.GetEncoding(1252);
    }

    public static IReadOnlyDictionary<string, string> LoadDescriptions(string folderPath)
    {
        lock (Gate)
        {
            var fullFolderPath = Path.GetFullPath(folderPath);
            var document = ReadDocument(fullFolderPath);
            var descriptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in document.Lines)
            {
                if (line is not { FileName: not null } entry)
                {
                    continue;
                }

                var separator = entry.Text.IndexOf('\x04');
                var description = separator >= 0 ? entry.Text[..separator] : entry.Text;
                if (!string.IsNullOrWhiteSpace(description))
                {
                    descriptions[entry.FileName] = description;
                }
            }

            return descriptions;
        }
    }

    public static void SetDescription(string filePath, string? description)
    {
        var fullPath = Path.GetFullPath(filePath);
        var folderPath = Path.GetDirectoryName(fullPath)
            ?? throw new IOException("The selected item has no parent folder.");
        var fileName = Path.GetFileName(fullPath.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar));
        var normalizedDescription = NormalizeDescription(description);

        lock (Gate)
        {
            var document = ReadDocument(folderPath);
            var existingIndex = -1;
            var metadata = string.Empty;
            var remaining = new List<DescriptionLine>(document.Lines.Count);
            foreach (var line in document.Lines)
            {
                if (line.FileName is null ||
                    !line.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                {
                    if (line.FileName is null || !string.IsNullOrWhiteSpace(GetDisplayText(line.Text)))
                    {
                        remaining.Add(line);
                    }

                    continue;
                }

                if (existingIndex < 0)
                {
                    existingIndex = remaining.Count;
                }

                if (metadata.Length == 0)
                {
                    metadata = GetMetadata(line.Text);
                }
            }

            if (normalizedDescription.Length > 0)
            {
                remaining.Insert(
                    Math.Clamp(existingIndex < 0 ? remaining.Count : existingIndex, 0, remaining.Count),
                    DescriptionLine.Create(fileName, normalizedDescription + metadata));
            }

            WriteDocument(folderPath, document, remaining);
        }
    }

    public static void RenameEntry(string oldFilePath, string newFilePath)
    {
        var fullOldPath = Path.GetFullPath(oldFilePath);
        var fullNewPath = Path.GetFullPath(newFilePath);
        var oldFolder = Path.GetDirectoryName(fullOldPath.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar));
        var newFolder = Path.GetDirectoryName(fullNewPath.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar));
        if (oldFolder is null || newFolder is null)
        {
            throw new IOException("Cannot update the description for an item without a parent folder.");
        }

        var oldName = Path.GetFileName(fullOldPath.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar));
        var newName = Path.GetFileName(fullNewPath.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar));
        lock (Gate)
        {
            var source = ReadDocument(oldFolder);
            var matches = source.Lines
                .Where(line => line.FileName?.Equals(oldName, StringComparison.OrdinalIgnoreCase) == true)
                .ToList();
            if (matches.Count == 0)
            {
                return;
            }

            var sourceIndex = source.Lines.FindIndex(line =>
                line.FileName?.Equals(oldName, StringComparison.OrdinalIgnoreCase) == true);
            var sourceLines = source.Lines
                .Where(line => line.FileName is null ||
                               !line.FileName.Equals(oldName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (oldFolder.Equals(newFolder, StringComparison.OrdinalIgnoreCase))
            {
                var retained = DescriptionLine.Create(
                    newName,
                    matches[0].Text);
                sourceLines.Insert(Math.Clamp(sourceIndex, 0, sourceLines.Count), retained);
                WriteDocument(oldFolder, source, sourceLines);
                return;
            }

            WriteDocument(oldFolder, source, sourceLines);
            var destination = ReadDocument(newFolder);
            var destinationLines = destination.Lines
                .Where(line => line.FileName is null ||
                               !line.FileName.Equals(newName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            destinationLines.Add(DescriptionLine.Create(newName, matches[0].Text));
            WriteDocument(newFolder, destination, destinationLines);
        }
    }

    public static void RemoveEntry(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var folderPath = Path.GetDirectoryName(fullPath.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar))
            ?? throw new IOException("The selected item has no parent folder.");
        var fileName = Path.GetFileName(fullPath.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar));
        lock (Gate)
        {
            var document = ReadDocument(folderPath);
            var remaining = document.Lines
                .Where(line => line.FileName is null ||
                               !line.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (remaining.Count != document.Lines.Count)
            {
                WriteDocument(folderPath, document, remaining);
            }
        }
    }

    private static DescriptionDocument ReadDocument(string folderPath)
    {
        var path = Path.Combine(folderPath, DescriptionFileName);
        if (!File.Exists(path))
        {
            return new DescriptionDocument([], StrictUtf8, null);
        }

        byte[] bytes;
        using (var stream = new FileStream(
                   path,
                   FileMode.Open,
                   FileAccess.Read,
                   FileShare.ReadWrite | FileShare.Delete))
        {
            bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
        }

        Encoding encoding;
        string text;
        try
        {
            text = StrictUtf8.GetString(bytes);
            encoding = StrictUtf8;
        }
        catch (DecoderFallbackException)
        {
            text = Windows1252.GetString(bytes);
            encoding = Windows1252;
        }

        var lines = text
            .TrimStart('\uFEFF')
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(DescriptionLine.Parse)
            .ToList();
        return new DescriptionDocument(lines, encoding, File.GetAttributes(path));
    }

    private static void WriteDocument(
        string folderPath,
        DescriptionDocument original,
        IReadOnlyList<DescriptionLine> lines)
    {
        var entries = lines
            .Where(line => line.FileName is null || !string.IsNullOrWhiteSpace(GetDisplayText(line.Text)))
            .ToList();
        var path = Path.Combine(folderPath, DescriptionFileName);
        if (!entries.Any(line => line.FileName is not null))
        {
            if (File.Exists(path))
            {
                var attributes = File.GetAttributes(path);
                try
                {
                    ClearWritableAttributes(path);
                    File.Delete(path);
                }
                catch
                {
                    if (File.Exists(path))
                    {
                        File.SetAttributes(path, attributes);
                    }

                    throw;
                }
            }

            return;
        }

        var content = string.Join(
            Environment.NewLine,
            entries.Select(line => line.FileName is null
                ? line.Raw
                : FormatLine(line.FileName, line.Text)));
        var text = content + Environment.NewLine;
        var encoding = original.Encoding;
        if (!encoding.GetString(encoding.GetBytes(text)).Equals(text, StringComparison.Ordinal))
        {
            encoding = StrictUtf8;
        }

        var bytes = encoding.GetBytes(text);
        var temporaryPath = Path.Combine(
            folderPath,
            $".descript.ion.{Guid.NewGuid():N}.vibesee-tmp");
        var originalAttributes = original.Attributes;
        var replaced = false;

        try
        {
            File.WriteAllBytes(temporaryPath, bytes);
            if (File.Exists(path))
            {
                ClearWritableAttributes(path);
                File.Move(temporaryPath, path, overwrite: true);
                File.SetAttributes(path, originalAttributes ?? FileAttributes.Normal);
                replaced = true;
            }
            else
            {
                File.Move(temporaryPath, path);
                File.SetAttributes(path, FileAttributes.Hidden);
                replaced = true;
            }
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }

            if (!replaced && originalAttributes is { } attributes && File.Exists(path))
            {
                File.SetAttributes(path, attributes);
            }
        }
    }

    private static void ClearWritableAttributes(string path)
    {
        var attributes = File.GetAttributes(path);
        var writable = attributes & ~(FileAttributes.Hidden | FileAttributes.ReadOnly);
        if (writable != attributes)
        {
            File.SetAttributes(path, writable);
        }
    }

    private static string FormatLine(string fileName, string text) =>
        $"{QuoteFileNameIfNeeded(fileName)} {text}";

    private static string QuoteFileNameIfNeeded(string fileName) =>
        fileName.Any(char.IsWhiteSpace) ? $"\"{fileName}\"" : fileName;

    private static string NormalizeDescription(string? description) =>
        (description ?? string.Empty)
            .Replace("\x04", string.Empty, StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Trim();

    private static string GetDisplayText(string text)
    {
        var separator = text.IndexOf('\x04');
        return separator >= 0 ? text[..separator] : text;
    }

    private static string GetMetadata(string text)
    {
        var separator = text.IndexOf('\x04');
        return separator >= 0 ? text[separator..] : string.Empty;
    }

    private sealed record DescriptionDocument(
        List<DescriptionLine> Lines,
        Encoding Encoding,
        FileAttributes? Attributes);

    private sealed record DescriptionLine(string Raw, string? FileName, string Text)
    {
        public static DescriptionLine Create(string fileName, string text) =>
            new(FormatLine(fileName, text), fileName, text);

        public static DescriptionLine Parse(string raw)
        {
            if (raw.Length == 0)
            {
                return new DescriptionLine(raw, null, string.Empty);
            }

            var index = 0;
            if (raw[index] == '"')
            {
                var closingQuote = raw.IndexOf('"', 1);
                if (closingQuote > 1)
                {
                    var fileName = raw[1..closingQuote];
                    index = closingQuote + 1;
                    while (index < raw.Length && char.IsWhiteSpace(raw[index]))
                    {
                        index++;
                    }

                    return new DescriptionLine(raw, fileName, raw[index..]);
                }
            }

            while (index < raw.Length && !char.IsWhiteSpace(raw[index]))
            {
                index++;
            }

            if (index == 0 || index == raw.Length)
            {
                return new DescriptionLine(raw, null, string.Empty);
            }

            var name = raw[..index];
            while (index < raw.Length && char.IsWhiteSpace(raw[index]))
            {
                index++;
            }

            return new DescriptionLine(raw, name, raw[index..]);
        }
    }
}
