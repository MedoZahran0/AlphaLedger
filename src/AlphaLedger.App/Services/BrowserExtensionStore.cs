using System.IO;
using System.Text.Json;

namespace AlphaLedger.App.Services;

public sealed class BrowserExtensionEntry
{
    public string Name { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
    public string ExtensionId { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
}

public sealed class RemovedBrowserExtensionEntry
{
    public string Name { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
    public string ExtensionId { get; set; } = string.Empty;
}

public static class BrowserExtensionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static event EventHandler? ConfigurationChanged;

    public static string RootFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AlphaLedger", "BrowserExtensions");

    private static string SettingsPath => Path.Combine(RootFolder, "extensions.json");
    private static string RemovedSettingsPath => Path.Combine(RootFolder, "removed-extensions.json");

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

    public static List<RemovedBrowserExtensionEntry> LoadRemoved()
    {
        try
        {
            if (!File.Exists(RemovedSettingsPath))
                return new List<RemovedBrowserExtensionEntry>();

            return JsonSerializer.Deserialize<List<RemovedBrowserExtensionEntry>>(
                File.ReadAllText(RemovedSettingsPath)) ?? new List<RemovedBrowserExtensionEntry>();
        }
        catch
        {
            return new List<RemovedBrowserExtensionEntry>();
        }
    }

    public static void Save(IEnumerable<BrowserExtensionEntry> entries)
    {
        WriteJson(SettingsPath, entries);
        ConfigurationChanged?.Invoke(null, EventArgs.Empty);
    }

    public static BrowserExtensionEntry AddFromFolder(string sourceFolder)
    {
        if (string.IsNullOrWhiteSpace(sourceFolder) || !Directory.Exists(sourceFolder))
            throw new DirectoryNotFoundException("The selected extension folder does not exist.");

        var source = Path.GetFullPath(sourceFolder);
        var managedRoot = Path.GetFullPath(RootFolder);
        var sourceWithSeparator = source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var rootWithSeparator = managedRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        if (string.Equals(source, managedRoot, StringComparison.OrdinalIgnoreCase)
            || sourceWithSeparator.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase)
            || rootWithSeparator.StartsWith(sourceWithSeparator, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose the original extension folder, not Alpha Ledger's extension storage folder or one of its parent folders.");

        var manifestPath = Path.Combine(source, "manifest.json");
        if (!File.Exists(manifestPath))
            throw new InvalidDataException("manifest.json was not found in the selected folder.");

        using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var root = manifest.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("The extension manifest must be a JSON object.");

        if (!root.TryGetProperty("name", out var nameElement)
            || nameElement.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(nameElement.GetString()))
            throw new InvalidDataException("The extension manifest does not contain a valid name.");

        if (!root.TryGetProperty("manifest_version", out var versionElement)
            || !versionElement.TryGetInt32(out var manifestVersion)
            || manifestVersion is not (2 or 3))
            throw new InvalidDataException("Only Chromium extensions using manifest version 2 or 3 are supported.");

        var name = nameElement.GetString()!;
        Directory.CreateDirectory(RootFolder);
        var safeName = string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        if (string.IsNullOrWhiteSpace(safeName))
            safeName = "Extension";

        var destination = Path.Combine(RootFolder, $"{safeName}-{Guid.NewGuid():N}");
        try
        {
            CopyDirectory(source, destination);
            return new BrowserExtensionEntry { Name = name, FolderPath = destination, IsEnabled = true };
        }
        catch
        {
            if (Directory.Exists(destination))
                Directory.Delete(destination, recursive: true);
            throw;
        }
    }

    // Keep removed extension files until WebView2 confirms that the profile has
    // uninstalled them. This avoids deleting files still in use by the browser.
    public static void Remove(BrowserExtensionEntry entry)
    {
        var removed = LoadRemoved();
        if (!removed.Any(item =>
                (!string.IsNullOrWhiteSpace(entry.ExtensionId)
                    && string.Equals(item.ExtensionId, entry.ExtensionId, StringComparison.OrdinalIgnoreCase))
                || string.Equals(item.FolderPath, entry.FolderPath, StringComparison.OrdinalIgnoreCase)))
        {
            removed.Add(new RemovedBrowserExtensionEntry
            {
                Name = entry.Name,
                FolderPath = entry.FolderPath,
                ExtensionId = entry.ExtensionId
            });
            WriteJson(RemovedSettingsPath, removed);
        }
    }

    public static void CompleteRemoval(RemovedBrowserExtensionEntry entry)
    {
        var root = Path.GetFullPath(RootFolder) + Path.DirectorySeparatorChar;
        if (!string.IsNullOrWhiteSpace(entry.FolderPath))
        {
            var folder = Path.GetFullPath(entry.FolderPath);
            if (folder.StartsWith(root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }

        var removed = LoadRemoved();
        removed.RemoveAll(item =>
            string.Equals(item.FolderPath, entry.FolderPath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.ExtensionId, entry.ExtensionId, StringComparison.OrdinalIgnoreCase));
        WriteJson(RemovedSettingsPath, removed);
    }

    private static void WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(RootFolder);
        var temporaryPath = path + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(value, JsonOptions));
        File.Move(temporaryPath, path, overwrite: true);
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            var attributes = File.GetAttributes(file);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                continue;

            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        }

        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            var attributes = File.GetAttributes(directory);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                continue;

            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }
    }
}
