using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BacktestApp.Controls;

internal sealed record SavedPriceActionWorkspace(
    Guid Id,
    string Name,
    string Description,
    string Json,
    DateTimeOffset UpdatedAtUtc);

internal sealed class PriceActionWorkspacePersistence
{
    private const int CurrentSchemaVersion = 1;
    private const string LibraryFileName = "price-action-workspaces.json";
    private readonly string _directory;
    private readonly string _libraryPath;
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    internal PriceActionWorkspacePersistence(string? directory = null)
    {
        _directory = Path.GetFullPath(directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BacktestApp",
            "PriceActionStudio"));
        _libraryPath = Path.Combine(_directory, LibraryFileName);
    }

    internal PriceActionWorkspacePersistence ForPatterns() => new(Path.Combine(_directory, "Patterns"));

    internal IReadOnlyList<SavedPriceActionWorkspace> LoadAll() =>
        ReadLibrary().Workspaces
            .OrderBy(workspace => workspace.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    internal SavedPriceActionWorkspace? LoadStartup()
    {
        LibraryDocument library = ReadLibrary();
        return library.StartupWorkspaceId is Guid id
            ? library.Workspaces.FirstOrDefault(workspace => workspace.Id == id)
            : null;
    }

    internal IReadOnlyList<SavedPriceActionWorkspace> LoadActive()
    {
        LibraryDocument library = ReadLibrary();
        HashSet<Guid> activeIds = ActiveIds(library);
        return library.Workspaces
            .Where(workspace => activeIds.Contains(workspace.Id))
            .OrderBy(workspace => workspace.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    internal SavedPriceActionWorkspace Save(
        Guid id,
        string name,
        string description,
        string json)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException(
                "A workspace identifier cannot be empty.",
                nameof(id));
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        LibraryDocument library = ReadLibrary();
        var saved = new SavedPriceActionWorkspace(
            id,
            name.Trim(),
            description?.Trim() ?? string.Empty,
            json,
            DateTimeOffset.UtcNow);
        int index = library.Workspaces.FindIndex(workspace => workspace.Id == id);
        if (index >= 0)
        {
            library.Workspaces[index] = saved;
        }
        else
        {
            library.Workspaces.Add(saved);
        }
        library.StartupWorkspaceId = id;
        if (!library.ActiveWorkspaceIds.Contains(id))
        {
            library.ActiveWorkspaceIds.Add(id);
        }
        WriteLibrary(library);
        return saved;
    }

    internal bool Delete(Guid id)
    {
        LibraryDocument library = ReadLibrary();
        int removed = library.Workspaces.RemoveAll(workspace => workspace.Id == id);
        if (removed == 0)
        {
            return false;
        }
        library.ActiveWorkspaceIds.RemoveAll(activeId => activeId == id);
        if (library.StartupWorkspaceId == id)
        {
            Guid fallback = library.ActiveWorkspaceIds.LastOrDefault();
            library.StartupWorkspaceId = fallback == Guid.Empty ? null : fallback;
        }
        WriteLibrary(library);
        return true;
    }

    internal void SelectStartup(Guid id)
    {
        LibraryDocument library = ReadLibrary();
        if (library.Workspaces.All(workspace => workspace.Id != id))
        {
            throw new KeyNotFoundException("Unknown saved Price Action workspace.");
        }
        if (library.StartupWorkspaceId == id)
        {
            return;
        }
        library.StartupWorkspaceId = id;
        if (!library.ActiveWorkspaceIds.Contains(id))
        {
            library.ActiveWorkspaceIds.Add(id);
        }
        WriteLibrary(library);
    }

    internal void SetActive(Guid id, bool isActive)
    {
        LibraryDocument library = ReadLibrary();
        if (library.Workspaces.All(workspace => workspace.Id != id))
        {
            throw new KeyNotFoundException("Unknown saved Price Action workspace.");
        }
        library.ActiveWorkspaceIds.RemoveAll(activeId => activeId == id);
        if (isActive)
        {
            library.ActiveWorkspaceIds.Add(id);
            library.StartupWorkspaceId = id;
        }
        else if (library.StartupWorkspaceId == id)
        {
            Guid fallback = library.ActiveWorkspaceIds.LastOrDefault();
            library.StartupWorkspaceId = fallback == Guid.Empty ? null : fallback;
        }
        WriteLibrary(library);
    }

    internal void ClearStartup()
    {
        LibraryDocument library = ReadLibrary();
        if (library.StartupWorkspaceId is null && library.ActiveWorkspaceIds.Count == 0)
        {
            return;
        }
        library.StartupWorkspaceId = null;
        library.ActiveWorkspaceIds.Clear();
        WriteLibrary(library);
    }

    private LibraryDocument ReadLibrary()
    {
        if (!File.Exists(_libraryPath))
        {
            return new LibraryDocument(CurrentSchemaVersion, null, [], []);
        }

        string json = File.ReadAllText(_libraryPath);
        LibraryDocument library;
        try
        {
            library = JsonSerializer.Deserialize<LibraryDocument>(json, Options)
                ?? throw new InvalidDataException(
                    "The Price Action workspace library is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                "The Price Action workspace library is invalid.",
                exception);
        }
        if (library.SchemaVersion != CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported Price Action library schema {library.SchemaVersion}.");
        }
        library.Workspaces ??= [];
        library.ActiveWorkspaceIds ??= [];
        return library;
    }

    private static HashSet<Guid> ActiveIds(LibraryDocument library)
    {
        var ids = library.ActiveWorkspaceIds.ToHashSet();
        if (ids.Count == 0 && library.StartupWorkspaceId is Guid startupId)
        {
            ids.Add(startupId);
        }
        return ids;
    }

    private void WriteLibrary(LibraryDocument library)
    {
        Directory.CreateDirectory(_directory);
        string temporaryPath = _libraryPath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(library, Options));
        File.Move(temporaryPath, _libraryPath, overwrite: true);
    }

    private sealed class LibraryDocument
    {
        public LibraryDocument(
            int schemaVersion,
            Guid? startupWorkspaceId,
            List<SavedPriceActionWorkspace> workspaces,
            List<Guid>? activeWorkspaceIds = null)
        {
            SchemaVersion = schemaVersion;
            StartupWorkspaceId = startupWorkspaceId;
            Workspaces = workspaces;
            ActiveWorkspaceIds = activeWorkspaceIds ?? [];
        }

        public int SchemaVersion { get; set; }
        public Guid? StartupWorkspaceId { get; set; }
        public List<SavedPriceActionWorkspace> Workspaces { get; set; }
        public List<Guid> ActiveWorkspaceIds { get; set; }
    }
}
