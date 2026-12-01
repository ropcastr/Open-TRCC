using System.Text.Json;

namespace WatercoolerLcd.Renderer;

/// <summary>Portable JSON theme files with media stored in a sibling .assets folder.</summary>
public static class OpenTrccThemeJson
{
    private const long MaxThemeBytes = 16 * 1024 * 1024;
    private const long MaxMediaBytes = 512L * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static void Save(string outputPath, ThemeConfig sourceTheme)
    {
        ArgumentNullException.ThrowIfNull(sourceTheme);
        string fullOutput = Path.GetFullPath(outputPath);
        string outputDirectory = Path.GetDirectoryName(fullOutput)!;
        Directory.CreateDirectory(outputDirectory);
        string assetDirectoryName = Path.GetFileNameWithoutExtension(fullOutput) + ".assets";
        string assetDirectory = Path.Combine(outputDirectory, assetDirectoryName);
        Directory.CreateDirectory(assetDirectory);

        var theme = sourceTheme.Clone();
        CopyMedia(sourceTheme.BackgroundMediaFile, "background", assetDirectory, assetDirectoryName,
            path => theme.BackgroundMediaFile = path);
        CopyMedia(sourceTheme.MaskPngFile, "mask", assetDirectory, assetDirectoryName,
            path => theme.MaskPngFile = path);

        byte[] json = JsonSerializer.SerializeToUtf8Bytes(theme, JsonOptions);
        if (json.LongLength > MaxThemeBytes)
            throw new InvalidDataException("The serialized theme exceeds the JSON size limit.");
        string tempPath = fullOutput + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(tempPath, json);
            File.Move(tempPath, fullOutput, true);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    public static ThemeConfig Load(string jsonPath, string importedMediaRoot)
    {
        string fullJsonPath = Path.GetFullPath(jsonPath);
        var info = new FileInfo(fullJsonPath);
        if (info.Length > MaxThemeBytes)
            throw new InvalidDataException("The theme JSON exceeds the file size limit.");
        var theme = JsonSerializer.Deserialize<ThemeConfig>(File.ReadAllBytes(fullJsonPath))
            ?? throw new InvalidDataException("The theme JSON is empty or invalid.");
        string jsonDirectory = Path.GetDirectoryName(fullJsonPath)!;
        string importedDirectory = Path.Combine(Path.GetFullPath(importedMediaRoot), Guid.NewGuid().ToString("N"));
        theme.BackgroundMediaFile = ImportMedia(theme.BackgroundMediaFile, jsonDirectory, importedDirectory, "background");
        theme.MaskPngFile = ImportMedia(theme.MaskPngFile, jsonDirectory, importedDirectory, "mask");
        return theme;
    }

    private static void CopyMedia(
        string? sourcePath,
        string stem,
        string assetDirectory,
        string assetDirectoryName,
        Action<string?> setReference)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            setReference(null);
            return;
        }
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException($"Theme {stem} media file was not found.", sourcePath);
        string extension = Path.GetExtension(sourcePath);
        if (new FileInfo(sourcePath).Length > MaxMediaBytes)
            throw new InvalidDataException($"Theme {stem} media exceeds the file size limit.");
        if (extension.Length is < 2 or > 10 || extension.Skip(1).Any(c => !char.IsAsciiLetterOrDigit(c)))
            throw new InvalidDataException($"Unsupported theme {stem} media extension: {extension}");
        string fileName = stem + extension.ToLowerInvariant();
        File.Copy(sourcePath, Path.Combine(assetDirectory, fileName), true);
        string relative = Path.Combine(assetDirectoryName, fileName).Replace('\\', '/');
        setReference(relative);
    }

    private static string? ImportMedia(string? reference, string jsonDirectory, string importedDirectory, string stem)
    {
        if (string.IsNullOrWhiteSpace(reference)) return null;
        string sourcePath;
        if (Path.IsPathRooted(reference))
        {
            // Existing absolute paths from older Open-TRCC JSON themes remain usable.
            sourcePath = Path.GetFullPath(reference);
        }
        else
        {
            string normalized = reference.Replace('/', Path.DirectorySeparatorChar);
            sourcePath = Path.GetFullPath(Path.Combine(jsonDirectory, normalized));
            string rootPrefix = Path.GetFullPath(jsonDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!sourcePath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Theme media path escapes its JSON folder: {reference}");
        }

        if (!File.Exists(sourcePath))
            throw new FileNotFoundException($"Theme {stem} media is missing. Keep the JSON file with its .assets folder, or open the bundled .otrcc file.", sourcePath);
        string extension = Path.GetExtension(sourcePath);
        if (new FileInfo(sourcePath).Length > MaxMediaBytes)
            throw new InvalidDataException($"Theme {stem} media exceeds the file size limit.");
        string destination = Path.Combine(importedDirectory, stem + extension.ToLowerInvariant());
        Directory.CreateDirectory(importedDirectory);
        File.Copy(sourcePath, destination, true);
        return destination;
    }
}
