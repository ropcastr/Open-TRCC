using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace WatercoolerLcd.Renderer;

/// <summary>Portable, versioned Open-TRCC theme bundle (.otrcc).</summary>
public static class OpenTrccThemePackage
{
    public const string Extension = ".otrcc";
    public const int CurrentFormatVersion = 1;
    private const string PackageFormat = "Open-TRCC Theme Package";
    private const string ManifestEntryName = "manifest.json";
    private const string ThemeEntryName = "theme.json";
    private const long MaxManifestBytes = 128 * 1024;
    private const long MaxThemeBytes = 16 * 1024 * 1024;
    private const long MaxMediaBytes = 512L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static void Save(string outputPath, ThemeConfig sourceTheme)
    {
        ArgumentNullException.ThrowIfNull(sourceTheme);
        var theme = sourceTheme.Clone();
        var manifest = new PackageManifest
        {
            Format = PackageFormat,
            FormatVersion = CurrentFormatVersion,
            CreatedUtc = DateTimeOffset.UtcNow,
            AppVersion = typeof(OpenTrccThemePackage).Assembly.GetName().Version?.ToString() ?? "unknown"
        };
        var assets = new List<(string Entry, string FilePath)>();

        if (!string.IsNullOrWhiteSpace(sourceTheme.BackgroundMediaFile))
        {
            if (!File.Exists(sourceTheme.BackgroundMediaFile))
                throw new FileNotFoundException("The theme background media file was not found.", sourceTheme.BackgroundMediaFile);
            string entry = MakeMediaEntry("background", sourceTheme.BackgroundMediaFile);
            manifest.BackgroundMedia = CreateMediaDescriptor(entry, sourceTheme.BackgroundMediaFile);
            assets.Add((entry, sourceTheme.BackgroundMediaFile));
            theme.BackgroundMediaFile = entry;
        }

        if (!string.IsNullOrWhiteSpace(sourceTheme.MaskPngFile))
        {
            if (!File.Exists(sourceTheme.MaskPngFile))
                throw new FileNotFoundException("The theme mask file was not found.", sourceTheme.MaskPngFile);
            string entry = MakeMediaEntry("mask", sourceTheme.MaskPngFile);
            manifest.MaskMedia = CreateMediaDescriptor(entry, sourceTheme.MaskPngFile);
            assets.Add((entry, sourceTheme.MaskPngFile));
            theme.MaskPngFile = entry;
        }

        string themeJson = JsonSerializer.Serialize(theme, JsonOptions);
        byte[] themeBytes = System.Text.Encoding.UTF8.GetBytes(themeJson);
        if (themeBytes.LongLength > MaxThemeBytes)
            throw new InvalidDataException("The serialized theme exceeds the package size limit.");

        string fullOutput = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullOutput)!);
        string tempPath = fullOutput + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Create))
            {
                WriteEntry(archive, ManifestEntryName, JsonSerializer.SerializeToUtf8Bytes(manifest, JsonOptions));
                WriteEntry(archive, ThemeEntryName, themeBytes);
                foreach (var asset in assets)
                {
                    var entry = archive.CreateEntry(asset.Entry, CompressionLevel.Optimal);
                    using var output = entry.Open();
                    using var input = File.OpenRead(asset.FilePath);
                    if (input.Length > MaxMediaBytes)
                        throw new InvalidDataException($"Media file exceeds the package size limit: {asset.FilePath}");
                    input.CopyTo(output);
                }
            }
            File.Move(tempPath, fullOutput, true);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    public static ThemeConfig Load(string packagePath, string extractionDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packagePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(extractionDirectory);
        using var file = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var archive = new ZipArchive(file, ZipArchiveMode.Read);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            if (!entries.TryAdd(entry.FullName, entry))
                throw new InvalidDataException($"Duplicate package entry: {entry.FullName}");
        }

        byte[] manifestBytes = ReadRequiredEntry(entries, ManifestEntryName, MaxManifestBytes);
        var manifest = JsonSerializer.Deserialize<PackageManifest>(manifestBytes)
            ?? throw new InvalidDataException("The package manifest is empty or invalid.");
        if (!string.Equals(manifest.Format, PackageFormat, StringComparison.Ordinal) ||
            manifest.FormatVersion != CurrentFormatVersion)
            throw new InvalidDataException($"Unsupported Open-TRCC theme package version: {manifest.FormatVersion}.");

        byte[] themeBytes = ReadRequiredEntry(entries, ThemeEntryName, MaxThemeBytes);
        var theme = JsonSerializer.Deserialize<ThemeConfig>(themeBytes)
            ?? throw new InvalidDataException("The package theme is empty or invalid.");
        string destination = Path.GetFullPath(extractionDirectory);
        Directory.CreateDirectory(destination);

        theme.BackgroundMediaFile = ExtractAsset(entries, manifest.BackgroundMedia, destination);
        theme.MaskPngFile = ExtractAsset(entries, manifest.MaskMedia, destination);
        return theme;
    }

    private static string? ExtractAsset(Dictionary<string, ZipArchiveEntry> entries, MediaDescriptor? descriptor, string destination)
    {
        if (descriptor is null) return null;
        if (!IsAllowedMediaEntry(descriptor.Entry))
            throw new InvalidDataException("The package contains an invalid media path.");
        byte[] bytes = ReadRequiredEntry(entries, descriptor.Entry, MaxMediaBytes);
        if (bytes.LongLength != descriptor.Size ||
            !CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), Convert.FromHexString(descriptor.Sha256)))
            throw new InvalidDataException($"Package media failed integrity validation: {descriptor.Entry}");
        string name = Path.GetFileName(descriptor.Entry);
        string fullPath = Path.Combine(destination, name);
        File.WriteAllBytes(fullPath, bytes);
        return fullPath;
    }

    private static MediaDescriptor CreateMediaDescriptor(string entry, string path)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxMediaBytes)
            throw new InvalidDataException($"Media file exceeds the package size limit: {path}");
        using var stream = File.OpenRead(path);
        return new MediaDescriptor
        {
            Entry = entry,
            Size = info.Length,
            Sha256 = Convert.ToHexString(SHA256.HashData(stream))
        };
    }

    private static string MakeMediaEntry(string stem, string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension.Length < 2 || extension.Length > 10 || extension.Skip(1).Any(c => !char.IsAsciiLetterOrDigit(c)))
            throw new InvalidDataException($"Unsupported media filename extension: {extension}");
        return $"media/{stem}{extension}";
    }

    private static bool IsAllowedMediaEntry(string entry)
    {
        string extension;
        if (entry.StartsWith("media/background.", StringComparison.Ordinal))
            extension = entry["media/background.".Length..];
        else if (entry.StartsWith("media/mask.", StringComparison.Ordinal))
            extension = entry["media/mask.".Length..];
        else
            return false;
        return extension.Length is > 0 and <= 9 && extension.All(char.IsAsciiLetterOrDigit);
    }

    private static byte[] ReadRequiredEntry(Dictionary<string, ZipArchiveEntry> entries, string name, long maxBytes)
    {
        if (!entries.TryGetValue(name, out var entry))
            throw new InvalidDataException($"Required package entry is missing: {name}");
        if (entry.Length < 0 || entry.Length > maxBytes)
            throw new InvalidDataException($"Package entry exceeds the size limit: {name}");
        using var input = entry.Open();
        using var output = new MemoryStream((int)entry.Length);
        byte[] buffer = new byte[81_920];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (output.Length + read > maxBytes)
                throw new InvalidDataException($"Package entry exceeds the size limit: {name}");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static void WriteEntry(ZipArchive archive, string name, byte[] bytes)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(bytes);
    }

    private sealed class PackageManifest
    {
        public PackageManifest() { }
        public string Format { get; set; } = PackageFormat;
        public int FormatVersion { get; set; }
        public DateTimeOffset CreatedUtc { get; set; }
        public string AppVersion { get; set; } = "";
        public MediaDescriptor? BackgroundMedia { get; set; }
        public MediaDescriptor? MaskMedia { get; set; }
    }

    private sealed class MediaDescriptor
    {
        public MediaDescriptor() { }
        public string Entry { get; set; } = "";
        public long Size { get; set; }
        public string Sha256 { get; set; } = "";
    }
}
