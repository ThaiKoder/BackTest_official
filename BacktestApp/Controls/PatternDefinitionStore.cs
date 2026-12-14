using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BacktestApp.Controls;

internal sealed record SavedPatternDefinition(Guid Id, string Name, string Description, string Json, DateTimeOffset UpdatedAtUtc);

internal sealed partial class PatternDefinitionStore
{
    // Keep the deployed file and field names, without importing activation state.
    private sealed class Library
    {
        public required int SchemaVersion { get; init; }
        [JsonPropertyName("workspaces")]
        public required List<SavedPatternDefinition> Definitions { get; init; }
        public Dictionary<string, List<Guid>> PatternCategories { get; set; } = [];
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };
    private readonly string _path;

    internal PatternDefinitionStore(string? root = null)
    {
        root ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BacktestApp", "PriceActionStudio");
        _path = Path.Combine(Path.GetFullPath(root), "Patterns", "price-action-workspaces.json");
    }

    private Library ReadLibrary()
    {
        if (!File.Exists(_path)) return new() { SchemaVersion = 1, Definitions = [] };
        var library = JsonSerializer.Deserialize<Library>(File.ReadAllText(_path), Options);
        if (library?.SchemaVersion != 1 || library.Definitions == null ||
            library.Definitions.Any(d => d == null || d.Id == Guid.Empty) ||
            library.Definitions.DistinctBy(d => d.Id).Count() != library.Definitions.Count)
            throw new InvalidDataException("Bibliothèque de patterns invalide ou incompatible.");
        var categories = library.PatternCategories ??= [];
        var members = new HashSet<Guid>();
        if (categories.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value == null ||
            pair.Value.Any(id => !members.Add(id))) ||
            categories.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != categories.Count)
            throw new InvalidDataException("Catégories de patterns invalides ou dupliquées.");
        return library;
    }

    private void WriteLibrary(Library library)
        => WriteFile(_path, library);

    private static void WriteFile<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, Options));
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    internal IReadOnlyList<SavedPatternDefinition> LoadAll() =>
        ReadLibrary().Definitions.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToArray();

    internal PatternDocument LoadIndicator(Guid id)
    {
        var entry = ReadLibrary().Definitions.SingleOrDefault(d => d.Id == id)
            ?? throw new InvalidDataException("Enregistrez d’abord le pattern.");
        var document = PatternDocument.Load(entry);
        if (document.Rectangles.IsEmpty)
            throw new InvalidDataException("Ajoutez un dessin puis enregistrez le pattern.");
        return document;
    }

    internal void Save(Guid id, string name, string description, string json)
    {
        if (id == Guid.Empty) throw new InvalidDataException("Identifiant de pattern vide.");
        var library = ReadLibrary();
        var saved = new SavedPatternDefinition(id, name, description, json, DateTimeOffset.UtcNow);
        int index = library.Definitions.FindIndex(d => d.Id == id);
        if (index < 0) library.Definitions.Add(saved);
        else library.Definitions[index] = saved;
        WriteLibrary(library);
        Publish(id, saved);
    }

    internal bool Delete(Guid id)
    {
        var library = ReadLibrary();
        if (library.Definitions.RemoveAll(d => d.Id == id) == 0) return false;
        foreach (var members in library.PatternCategories.Values) members.RemoveAll(member => member == id);
        WriteLibrary(library);
        Publish(id, null);
        return true;
    }

    internal Dictionary<string, List<Guid>> LoadPatternCategories() => ReadLibrary().PatternCategories;

    internal void SavePatternCategory(string name, string? previous = null)
    {
        name = name.Trim();
        if (name.Length == 0 || name.Equals("Toutes les catégories", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Sans catégorie", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choisissez un nom de catégorie non vide et non réservé.");
        var library = ReadLibrary();
        var categories = library.PatternCategories;
        if (categories.Keys.Any(key => key != previous && key.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Cette catégorie existe déjà.");
        List<Guid> members = [];
        if (previous != null)
        {
            if (!categories.Remove(previous, out var existing))
                throw new InvalidOperationException("Catégorie introuvable.");
            members = existing;
        }
        categories.Add(name, members);
        WriteLibrary(library);
    }

    internal void ClassifyPattern(Guid id, string? category)
    {
        var library = ReadLibrary();
        var categories = library.PatternCategories;
        if (!library.Definitions.Any(entry => entry.Id == id) ||
            (category != null && !categories.ContainsKey(category)))
            throw new InvalidOperationException("Pattern ou catégorie introuvable.");
        foreach (var members in categories.Values) members.RemoveAll(member => member == id);
        if (category != null) categories[category].Add(id);
        WriteLibrary(library);
    }
}
