using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BacktestApp.Strategy;

/// <summary>
/// Saves strategies in their own JSON file, next to (not inside) the Price Action
/// Studio library, with the same conventions: schema version, camelCase, enums by
/// name and atomic replacement through a temporary file. Patterns are referenced by
/// their stable identifier, never copied.
/// </summary>
internal sealed class StrategyDefinitionStore
{
    private const int SchemaVersion = 1;

    private sealed class Library
    {
        public required int SchemaVersion { get; init; }
        public required List<StrategyDocument> Strategies { get; init; }
    }

    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    internal string FilePath { get; }

    /// <param name="root">Storage folder; by default the user's local application data.</param>
    internal StrategyDefinitionStore(string? root = null) : this(root, "strategies.json") { }

    private StrategyDefinitionStore(string? root, string fileName)
    {
        root ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BacktestApp", "StrategyBuilder");
        FilePath = Path.Combine(Path.GetFullPath(root), "Strategies", fileName);
    }

    /// <summary>
    /// Constructions of the Strategy Builder (refonte §14–15), saved apart from the strategy presets of this store:
    /// saving a construction never publishes nor changes a preset, and the selector lists constructions only.
    /// Migration: the first time, when no construction file exists yet, every document of this store is copied
    /// (same identifiers, so layouts and results follow) and the presets themselves are left untouched. The
    /// construction file is written at once, even empty, so that presets published later are never taken for
    /// constructions. Nothing is written while this store cannot be read, so a damaged library is never hidden by
    /// an empty construction file.
    /// </summary>
    internal StrategyDefinitionStore Constructions()
    {
        var constructions = new StrategyDefinitionStore(Path.GetDirectoryName(Path.GetDirectoryName(FilePath)), "constructions.json");
        if (!File.Exists(constructions.FilePath))
        {
            try { constructions.Write(new() { SchemaVersion = SchemaVersion, Strategies = Read().Strategies }); }
            catch (Exception error) when (IsStorageError(error)) { }
        }
        return constructions;
    }

    internal event Action? Changed;

    private Library Read()
    {
        if (!File.Exists(FilePath)) return new() { SchemaVersion = SchemaVersion, Strategies = [] };
        var library = JsonSerializer.Deserialize<Library>(File.ReadAllText(FilePath), Options);
        if (library?.SchemaVersion != SchemaVersion || library.Strategies == null)
            throw new InvalidDataException("Bibliothèque de stratégies invalide ou incompatible.");
        foreach (var strategy in library.Strategies) Validate(strategy);
        if (library.Strategies.DistinctBy(s => s.Id).Count() != library.Strategies.Count)
            throw new InvalidDataException("Identifiants de stratégies dupliqués.");
        return library;
    }

    /// <summary>Structural checks only; references are diagnosed by <see cref="StrategyDocument.Diagnose"/>.</summary>
    private static void Validate(StrategyDocument? strategy)
    {
        if (strategy == null || strategy.Id == Guid.Empty || strategy.Name == null || strategy.Description == null ||
            strategy.Steps.IsDefault || strategy.Steps.Any(step => step == null || step.Id == Guid.Empty ||
                step.Name == null || step.Description == null || step.Timeout == null ||
                !IsComplete(step.Validation) || !IsComplete(step.Invalidation)))
            throw new InvalidDataException("Stratégie incomplète ou corrompue.");
    }

    private static bool IsComplete(StrategyCondition? condition) => condition != null && !condition.Children.IsDefault &&
        (condition.Comparison == null || condition.Comparison.Left != null && condition.Comparison.Right != null) &&
        condition.Children.All(IsComplete);

    private void Write(Library library)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(library, Options));
            File.Move(temporary, FilePath, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    internal IReadOnlyList<StrategyDocument> LoadAll() =>
        Read().Strategies.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToArray();

    internal void Save(StrategyDocument strategy)
    {
        Validate(strategy);
        var library = Read();
        int index = library.Strategies.FindIndex(s => s.Id == strategy.Id);
        if (index < 0) library.Strategies.Add(strategy);
        else library.Strategies[index] = strategy;
        Write(library);
        Changed?.Invoke();
    }

    internal bool Delete(Guid id)
    {
        var library = Read();
        if (library.Strategies.RemoveAll(s => s.Id == id) == 0) return false;
        Write(library);
        Changed?.Invoke();
        return true;
    }

    internal static bool IsStorageError(Exception error) => error is InvalidDataException or IOException or
        UnauthorizedAccessException or JsonException or NotSupportedException;
}
