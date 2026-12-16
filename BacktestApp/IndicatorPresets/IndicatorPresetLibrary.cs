using BacktestApp.Controls;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BacktestApp.IndicatorPresets;

/// <summary>Serialized form of a set of presets: the stored library, the built-in data and exports share it.</summary>
internal sealed class IndicatorPresetDocument
{
    public int FormatVersion { get; set; } = IndicatorPresetDefinition.CurrentFormatVersion;
    public List<IndicatorPresetDefinition> Presets { get; set; } = [];

    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    internal static IndicatorPresetDocument Parse(string json)
    {
        var document = JsonSerializer.Deserialize<IndicatorPresetDocument>(json, Options)
            ?? throw new InvalidDataException("Document de presets vide.");
        if (document.FormatVersion < 1 || document.FormatVersion > IndicatorPresetDefinition.CurrentFormatVersion)
            throw new InvalidDataException($"Format de presets {document.FormatVersion} non pris en charge.");
        if (document.Presets.Any(p => p == null || p.Id == Guid.Empty || p.Parameters == null || p.Outputs == null || p.Script == null) ||
            document.Presets.DistinctBy(p => p.Id).Count() != document.Presets.Count)
            throw new InvalidDataException("Document de presets invalide ou dupliqué.");
        return document;
    }

    internal string Serialize() => JsonSerializer.Serialize(this, Options);
}

/// <summary>
/// Presets of the Indicator Preset editor. Built-in presets are read from <c>DefaultIndicatorPresets.json</c>
/// (same format as user presets) and can be modified, duplicated, removed and restored like any other.
/// Names resolve first to indicator presets, then to the default Math Preset definitions translated by
/// <see cref="MathPresetBridge"/>, so the Math Preset characteristics (Body, Range, ATR…) are usable too.
/// </summary>
internal sealed class IndicatorPresetLibrary
{
    private static readonly Lazy<IReadOnlyDictionary<Guid, IndicatorPresetDefinition>> DefaultItems = new(LoadDefaults);
    private readonly Dictionary<Guid, IndicatorPresetDefinition> _items;

    internal IndicatorPresetLibrary(IEnumerable<IndicatorPresetDefinition>? presets = null)
    {
        _items = (presets ?? DefaultItems.Value.Values).ToDictionary(p => p.Id);
    }

    internal static IReadOnlyCollection<IndicatorPresetDefinition> Defaults => DefaultItems.Value.Values.ToArray();

    internal event Action? Changed;

    internal IEnumerable<IndicatorPresetDefinition> Items =>
        _items.Values.OrderBy(p => p.Category, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase);

    internal IEnumerable<IndicatorPresetDefinition> MissingDefaults =>
        DefaultItems.Value.Values.Where(p => !_items.ContainsKey(p.Id)).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase);

    internal bool IsDefault(Guid id) => DefaultItems.Value.ContainsKey(id);

    internal IndicatorPresetDefinition? Get(Guid id) => _items.GetValueOrDefault(id);

    internal IndicatorPresetDefinition? Find(string name) =>
        _items.Values.FirstOrDefault(p => string.Equals(p.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Name resolution of the compiler: indicator presets first, then the Math Preset characteristics.</summary>
    internal IndicatorPresetDefinition? Resolve(string name) => Find(name) ?? MathPresetBridge.Find(name);

    internal IndicatorProgram Compile(IndicatorPresetDefinition preset, IndicatorSessionCalendar? calendar = null,
        IReadOnlyDictionary<string, string>? parameterValues = null) =>
        IndicatorCompiler.Compile(preset, name => string.Equals(name, preset.Name, StringComparison.OrdinalIgnoreCase) ? preset : Resolve(name),
            calendar, parameterValues);

    /// <summary>
    /// Names used by a preset that are neither its variables, its parameters nor primitives of the catalogue:
    /// the presets it calls, whether they exist or not.
    /// </summary>
    internal static IReadOnlyList<string> ReferencedNames(IndicatorPresetDefinition preset)
    {
        var texts = new[] { preset.Script }
            .Concat(preset.Outputs.SelectMany(o => new[] { o.Expression, o.FillTo, o.ColorCondition }))
            .Concat(preset.Parameters.Where(p => p.Type == IndicatorParameterType.Series).Select(p => p.Default));
        var variables = new HashSet<string>(IndicatorSyntax.AssignedNames(preset.Script), StringComparer.OrdinalIgnoreCase);
        var local = new HashSet<string>(preset.Parameters.Select(p => p.Name)
            .Concat(preset.Parameters.SelectMany(p => p.Type == IndicatorParameterType.Enum ? p.Choices ?? [] : [])), StringComparer.OrdinalIgnoreCase);
        // A call such as RSI(...) designates a preset even when a local variable is named "rsi":
        // variables and parameters are values, they are never called.
        return texts.SelectMany(IndicatorSyntax.References)
            .Where(r => r.IsCall || (!variables.Contains(r.Name) && !local.Contains(r.Name)))
            .Select(r => r.Name)
            .Where(name => IndicatorCatalog.Find(name) == null &&
                           !string.Equals(name, preset.Name, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>Presets and Math Preset characteristics named in the script, outputs and default values of a preset.</summary>
    internal IReadOnlyList<string> Dependencies(IndicatorPresetDefinition preset) =>
        ReferencedNames(preset)
            .Select(Resolve)
            .OfType<IndicatorPresetDefinition>()
            .Select(p => p.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>Presets whose definition names <paramref name="id"/>.</summary>
    internal IEnumerable<IndicatorPresetDefinition> Consumers(Guid id) =>
        _items.TryGetValue(id, out var preset)
            ? _items.Values.Where(p => p.Id != id && Dependencies(p).Contains(preset.Name, StringComparer.OrdinalIgnoreCase))
            : [];

    /// <summary>
    /// Validates and stores a preset (new or modified). A renamed preset keeps working in the presets that use
    /// it: their references are rewritten. The whole definition must compile.
    /// </summary>
    internal IndicatorPresetDefinition Save(IndicatorPresetDefinition preset)
    {
        string name = (preset.Name ?? "").Trim();
        if (name.Length == 0 || name.Contains('\n') || name.Contains('\r'))
            throw new InvalidOperationException("Choisissez un nom non vide sur une seule ligne.");
        if (IndicatorCatalog.IsReserved(name))
            throw new InvalidOperationException($"« {name} » est un nom réservé du catalogue.");
        if (_items.Values.Any(p => p.Id != preset.Id && string.Equals(p.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Choisissez un nom unique.");
        preset = preset with { Name = name, FormatVersion = IndicatorPresetDefinition.CurrentFormatVersion };

        string? previousName = _items.GetValueOrDefault(preset.Id)?.Name;
        var previous = new Dictionary<Guid, IndicatorPresetDefinition>(_items);
        try
        {
            _items[preset.Id] = preset;
            if (previousName != null && !string.Equals(previousName, name, StringComparison.Ordinal))
            {
                foreach (var consumer in _items.Values.Where(p => p.Id != preset.Id).ToArray())
                {
                    var renamed = Rename(consumer, previousName, name);
                    if (renamed != consumer) _items[consumer.Id] = renamed with { Dependencies = Dependencies(renamed) };
                }
            }
            Validate(preset);
            foreach (var consumer in _items.Values.Where(p => p.Id != preset.Id && Dependencies(p).Contains(name, StringComparer.OrdinalIgnoreCase)))
                Validate(consumer);
            _items[preset.Id] = preset = preset with { Dependencies = Dependencies(preset) };
        }
        catch
        {
            _items.Clear();
            foreach (var pair in previous) _items[pair.Key] = pair.Value;
            throw;
        }
        Changed?.Invoke();
        return preset;
    }

    private void Validate(IndicatorPresetDefinition preset)
    {
        try { Compile(preset); }
        catch (IndicatorCompileException exception)
        {
            throw new InvalidOperationException($"{preset.Name} : {Describe(exception)}");
        }
    }

    internal static string Describe(IndicatorCompileException exception) => exception.Location switch
    {
        "script" => exception.Message,
        var location when location.StartsWith("output:", StringComparison.Ordinal) =>
            $"sortie {location["output:".Length..].Split(':')[0]} · {exception.Message}",
        var location when location.StartsWith("parameter:", StringComparison.Ordinal) =>
            $"paramètre {location["parameter:".Length..]} · {exception.Message}",
        _ => exception.Message
    };

    private static IndicatorPresetDefinition Rename(IndicatorPresetDefinition preset, string oldName, string newName)
    {
        string R(string text) => IndicatorSyntax.RenameReferences(text, oldName, newName);
        var renamed = preset with
        {
            Script = R(preset.Script),
            Outputs = preset.Outputs.Select(o => o with { Expression = R(o.Expression), FillTo = R(o.FillTo), ColorCondition = R(o.ColorCondition) }).ToArray(),
            Parameters = preset.Parameters.Select(p => p.Type == IndicatorParameterType.Series ? p with { Default = R(p.Default) } : p).ToArray()
        };
        bool same = renamed.Script == preset.Script &&
                    renamed.Outputs.Zip(preset.Outputs).All(pair => pair.First == pair.Second) &&
                    renamed.Parameters.Zip(preset.Parameters).All(pair => pair.First == pair.Second);
        return same ? preset : renamed;
    }

    /// <summary>Removes a preset; refused while another preset uses it (remove or change that one first).</summary>
    internal void Remove(Guid id)
    {
        if (!_items.ContainsKey(id)) return;
        var consumer = Consumers(id).FirstOrDefault();
        if (consumer != null)
            throw new InvalidOperationException($"Suppression impossible : ce preset est utilisé par {consumer.Name}.");
        _items.Remove(id);
        Changed?.Invoke();
    }

    /// <summary>Restores the original definition of a built-in preset, keeping its current name if it still exists.</summary>
    internal IndicatorPresetDefinition Restore(Guid id)
    {
        var original = DefaultItems.Value[id];
        return Save(original with { Name = _items.GetValueOrDefault(id)?.Name ?? original.Name });
    }

    internal IndicatorPresetDocument ToDocument() => new() { Presets = Items.ToList() };

    private static IReadOnlyDictionary<Guid, IndicatorPresetDefinition> LoadDefaults()
    {
        var assembly = typeof(IndicatorPresetLibrary).Assembly;
        string resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith("DefaultIndicatorPresets.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return IndicatorPresetDocument.Parse(reader.ReadToEnd()).Presets.ToDictionary(p => p.Id);
    }
}

/// <summary>
/// Stores the Indicator Preset library as one JSON document (<see cref="IndicatorPresetDocument"/>), written
/// atomically. Without a file the library starts from the built-in presets.
/// </summary>
internal sealed class IndicatorPresetStore
{
    internal IndicatorPresetStore(string? root = null)
    {
        root ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BacktestApp");
        FilePath = Path.Combine(Path.GetFullPath(root), "IndicatorPresets", "indicator-presets.json");
    }

    internal string FilePath { get; }

    internal IndicatorPresetLibrary Load() => File.Exists(FilePath)
        ? new IndicatorPresetLibrary(IndicatorPresetDocument.Parse(File.ReadAllText(FilePath)).Presets)
        : new IndicatorPresetLibrary();

    internal void Save(IndicatorPresetLibrary library)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, library.ToDocument().Serialize());
            File.Move(temporary, FilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}

/// <summary>
/// Exposes the default Math Preset definitions (<see cref="PatternPresetLibrary"/>) to the Indicator Presets:
/// each <see cref="PatternTerm"/> tree is written as an indicator expression (<c>N-1.Close</c> becomes
/// <c>PREV(Close, 1)</c>, <c>avg</c> keeps its meaning) and compiled by the same engine. The definitions
/// stay owned by the Math Preset; they are read-only here.
/// </summary>
internal static class MathPresetBridge
{
    private static readonly Lazy<IReadOnlyList<IndicatorPresetDefinition>> Items = new(Create);

    internal static IReadOnlyList<IndicatorPresetDefinition> Definitions => Items.Value;

    internal static IndicatorPresetDefinition? Find(string name) =>
        Items.Value.FirstOrDefault(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    internal static bool IsMathPreset(Guid id) => Items.Value.Any(p => p.Id == id);

    private static IReadOnlyList<IndicatorPresetDefinition> Create()
    {
        var library = new PatternPresetLibrary();
        var result = new List<IndicatorPresetDefinition>();
        foreach (var preset in library.Items)
        {
            string? expression;
            try { expression = Translate(preset.Expression, library); }
            catch (InvalidOperationException) { expression = null; }
            if (expression == null || IndicatorCatalog.IsReserved(preset.Name)) continue;
            result.Add(new IndicatorPresetDefinition(preset.Id, preset.Name, "Caractéristique du Math Preset : " + library.Describe(preset),
                IndicatorCatalog.MathPresets, [], "", [new IndicatorOutput(preset.Name, expression)]));
        }
        return result;
    }

    internal static string Translate(PatternTerm term, PatternPresetLibrary library)
    {
        string Child(PatternTerm? child) => Translate(child ?? throw new InvalidOperationException("Expression incomplète."), library);
        string Shift(string series) => term.Offset == 0 ? series : $"PREV({series}, {term.Offset})";
        string Number(decimal value) => value.ToString(CultureInfo.InvariantCulture);
        return term.Kind switch
        {
            PatternTermKind.Open or PatternTermKind.High or PatternTermKind.Low or PatternTermKind.Close => Shift(term.Kind.ToString()),
            PatternTermKind.Preset => Shift(IndicatorSyntax.Quote(library.Resolve(term.Reference!.Value))),
            PatternTermKind.Constant => Number(term.Value),
            PatternTermKind.Percent => Number(term.Value) + "%",
            PatternTermKind.Parameter => $"param({term.ParameterName}, {Number(term.Value)})",
            PatternTermKind.Negate => $"-({Child(term.Left)})",
            PatternTermKind.Group => $"({Child(term.Left)})",
            PatternTermKind.Add => $"({Child(term.Left)} + {Child(term.Right)})",
            PatternTermKind.Subtract => $"({Child(term.Left)} - {Child(term.Right)})",
            PatternTermKind.Multiply => $"({Child(term.Left)} * {Child(term.Right)})",
            PatternTermKind.Divide => $"({Child(term.Left)} / {Child(term.Right)})",
            PatternTermKind.Absolute => $"abs({Child(term.Left)})",
            PatternTermKind.Sign => $"sign({Child(term.Left)})",
            PatternTermKind.Minimum => $"min({Child(term.Left)}, {Child(term.Right)})",
            PatternTermKind.Maximum => $"max({Child(term.Left)}, {Child(term.Right)})",
            PatternTermKind.Average => $"avg({Child(term.Left)}, {Child(term.Right)})",
            _ => throw new InvalidOperationException("Niveau de rectangle non disponible hors du Pattern Builder.")
        };
    }
}
