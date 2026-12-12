using System.IO;
using System.Text.Json;

namespace AlphaLedger.App.Services;

public sealed class BrowserExtensionEntry
{
    public string Name { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
}

public static class BrowserExtensionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string RootFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AlphaLedger", "BrowserExtensions");

    private static string SettingsPath => Path.Combine(RootFolder, "extensions.json");

    public static List<BrowserExtensionEntry> Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new List<BrowserExtensionEntry>();

            return JsonSerializer.Deserialize<List<BrowserExtensionEntry>>(
                File.ReadAllText(SettingsPath)) ?? new List<BrowserExtensionEntry>();
        }
        catch
        {
            return new List<BrowserExtensionEntry>();
        }
    }

    public static void Save(IEnumerable<BrowserExtensionEntry> entries)
    {
        Directory.CreateDirectory(RootFolder);
        var temporaryPath = SettingsPath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(entries, JsonOptions));
        File.Move(temporaryPath, SettingsPath, overwrite: true);
    }

    public static BrowserExtensionEntry AddFromFolder(string sourceFolder)
    {
        var manifestPath = Path.Combine(sourceFolder, "manifest.json");
        if (!File.Exists(manifestPath))
            throw new InvalidDataException("manifest.json was not found.");

        using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        if (!manifest.RootElement.TryGetProperty("name", out var nameElement)
            || nameElement.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(nameElement.GetString()))
            throw new InvalidDataException("The extension manifest does not contain a valid name.");

        var name = nameElement.GetString()!;
        Directory.CreateDirectory(RootFolder);
        var safeName = string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        if (string.IsNullOrWhiteSpace(safeName))
            safeName = "Extension";

        var destination = Path.Combine(RootFolder, $"{safeName}-{Guid.NewGuid():N}");
        CopyDirectory(sourceFolder, destination);
        return new BrowserExtensionEntry { Name = name, FolderPath = destination, IsEnabled = true };
    }

    public static void Remove(BrowserExtensionEntry entry)
    {
        var root = Path.GetFullPath(RootFolder) + Path.DirectorySeparatorChar;
        var folder = Path.GetFullPath(entry.FolderPath);
        if (folder.StartsWith(root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        foreach (var directory in Directory.EnumerateDirectories(source))
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
    }
}
