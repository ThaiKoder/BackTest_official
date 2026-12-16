using System;
using System.Collections.Generic;
using System.Linq;
using static BacktestApp.Controls.PatternTermKind;

namespace BacktestApp.Controls;

// The names are part of the stable preset IDs stored in pattern documents.
internal enum CommonMathematicalPreset
{
    Range,
    Body,
    BodyHigh,
    BodyLow,
    UpperWick,
    LowerWick,
    Midpoint,
    BodyMidpoint,
    TotalWicks,
    BodyPercentage,
    UpperWickPercentage,
    LowerWickPercentage,
    UpperWickToBodyRatio,
    LowerWickToBodyRatio,
    ClosePosition,
    OpenPosition,
    Direction,
    AverageBody,
    AverageRange,
    RelativeBodySize,
    RelativeRangeSize,
    TrueRange,
    ATR
}

internal enum PatternTermKind
{
    Open, High, Low, Close, Constant, Parameter, Preset,
    Add, Subtract, Multiply, Divide, Minimum, Maximum, Absolute, Sign, Average,
    Percent, Negate, Group,
    RectangleTop, RectangleBottom, RectangleHeight, InitialTop, InitialBottom, InitialHeight, LinePrice
}

internal sealed record PatternTerm(
    PatternTermKind Kind,
    PatternTerm? Left = null,
    PatternTerm? Right = null,
    Guid? Reference = null,
    bool FromN = false,
    int Offset = 0,
    decimal Value = 0,
    string ParameterName = "")
{
    internal static int Arity(PatternTermKind kind) => kind switch
    {
        Absolute or Sign or Negate or Group => 1,
        Add or Subtract or Multiply or Divide or Minimum or Maximum or Average => 2,
        _ => 0
    };

    internal IEnumerable<PatternTerm> Nodes()
    {
        yield return this;
        if (Left != null)
        {
            foreach (var node in Left.Nodes()) yield return node;
        }
        if (Right != null)
        {
            foreach (var node in Right.Nodes()) yield return node;
        }
    }

    internal string Describe(Func<Guid, string> resolve)
    {
        string anchor = FromN ? "N" : "entrée";
        string time = Offset == 0 ? anchor : $"{anchor} − {Offset}";
        string? left = Left?.Describe(resolve);
        string? right = Right?.Describe(resolve);
        return Kind switch
        {
            Open or High or Low or Close => $"{Kind}({time})",
            Preset => $"{resolve(Reference!.Value)}({time})",
            Constant => Value.ToString(),
            Percent => $"{Value} %",
            Negate => $"−({left})",
            Group => $"({left})",
            Parameter => $"{ParameterName} [{Value}]",
            >= RectangleTop => Kind.ToString(),
            Add => $"({left} + {right})",
            Subtract => $"({left} − {right})",
            Multiply => $"({left} × {right})",
            Divide => $"({left} / {right})",
            Absolute => $"abs({left})",
            Sign => $"sign({left})",
            _ => $"{Kind}({left}, {right})"
        };
    }
}

internal sealed record PatternPreset(Guid Id, string Name, PatternTerm Expression)
{
    public override string ToString() => Name;
}

internal sealed class PatternPresetLibrary
{
    private static readonly Dictionary<Guid, PatternPreset> Defaults = CreateDefaults();
    private readonly Dictionary<Guid, PatternPreset> _items = new(Defaults);

    internal IEnumerable<PatternPreset> Items => _items.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase);
    internal IEnumerable<PatternPreset> MissingDefaults => Defaults.Values.Where(p => !_items.ContainsKey(p.Id));
    internal bool IsDefault(Guid id) => Defaults.ContainsKey(id);
    internal string Describe(PatternPreset preset) => preset.Expression.Describe(id => _items[id].Name);
    internal string Resolve(Guid id) => _items[id].Name;
    internal PatternRule Conditions { get; set; } = PatternRule.Group([]);

    internal static PatternPresetLibrary FromDefinitions(IEnumerable<PatternPreset> definitions, PatternRule conditions)
    {
        var library = new PatternPresetLibrary { Conditions = conditions };
        library._items.Clear();
        foreach (var preset in definitions)
        {
            if (preset == null || preset.Id == Guid.Empty || preset.Expression == null ||
                string.IsNullOrWhiteSpace(preset.Name) || !library._items.TryAdd(preset.Id, preset))
                throw new InvalidOperationException("Définition de preset invalide ou dupliquée.");
        }
        // All IDs must exist before validating forward references.
        foreach (var preset in library._items.Values.ToArray()) library.Save(preset);
        return library;
    }

    /// <summary>
    /// Default presets plus the custom presets saved with each source (the presets of every saved pattern),
    /// so that a strategy can reuse them without recreating them. A preset that clashes with those already
    /// merged (same identifier with another definition, same name) is left out; a source that becomes
    /// invalid without it (reference to a missing preset) is skipped as a
    /// whole when it cannot be validated; clashing presets are left out. Both are counted in
    /// <paramref name="skipped"/>; nothing is renamed or rewritten.
    /// </summary>
    internal static PatternPresetLibrary Union(IEnumerable<IEnumerable<PatternPreset>> sources, out int skipped)
    {
        skipped = 0;
        var merged = new List<PatternPreset>(Defaults.Values);
        var library = FromDefinitions(merged, PatternRule.Group([]));
        foreach (var source in sources)
        {
            var added = new List<PatternPreset>();
            bool clash = false;
            foreach (var preset in source)
            {
                if (merged.FirstOrDefault(p => p.Id == preset.Id) is { } known)
                {
                    // A pattern may adapt a default preset for itself: the strategy keeps the default one.
                    if (known != preset && !Defaults.ContainsKey(preset.Id)) clash = true;
                    continue;
                }
                if (merged.Concat(added).Any(p => string.Equals(p.Name.Trim(), preset.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
                    clash = true;
                else added.Add(preset);
            }
            if (added.Count == 0) { if (clash) skipped++; continue; }
            try
            {
                library = FromDefinitions(merged.Concat(added), PatternRule.Group([]));
                merged.AddRange(added);
                if (clash) skipped++;
            }
            catch (InvalidOperationException) { skipped++; }
        }
        return library;
    }

    internal void Save(PatternPreset preset)
    {
        string name = preset.Name.Trim();
        if (name.Length == 0 || _items.Values.Any(p => p.Id != preset.Id &&
            string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Choisissez un nom non vide et unique.");
        }

        ValidateTerms(preset.Id, name, preset.Expression);
        _items[preset.Id] = preset with { Name = name };
    }

    internal void ValidateTerms(Guid? owner, string name, params PatternTerm[] roots)
        => ValidateExpressions(owner, name, false, roots);

    internal void ValidateExpressions(Guid? owner, string name, bool tracking, params PatternTerm[] roots)
    {
        var visited = new HashSet<Guid>();
        void CheckReference(Guid id)
        {
            if (id == owner)
                throw new InvalidOperationException($"Dépendance circulaire vers {name}.");
            if (!visited.Add(id)) return;
            if (!_items.TryGetValue(id, out var dependency))
                throw new InvalidOperationException("Preset référencé introuvable. Restaurez sa définition.");
            foreach (var term in dependency.Expression.Nodes().Where(t => t.Kind == Preset))
                CheckReference(term.Reference!.Value);
        }

        var parameters = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var term in roots.SelectMany(root => root.Nodes()))
        {
            int arity = PatternTerm.Arity(term.Kind);
            if (term.Kind >= RectangleTop && (!tracking || term.Offset != 0 || term.FromN))
                throw new InvalidOperationException("Niveau du rectangle réservé au suivi.");
            if (!Enum.IsDefined(term.Kind) || (term.Kind == Preset) != term.Reference.HasValue ||
                (term.Left != null) != (arity > 0) || (term.Right != null) != (arity == 2) || term.Offset < 0)
                throw new InvalidOperationException("Expression incomplète ou décalage invalide.");
            if (term.Kind == Preset)
                CheckReference(term.Reference ?? throw new InvalidOperationException("Choisissez un preset."));
            if (term.Kind == Parameter)
            {
                if (string.IsNullOrWhiteSpace(term.ParameterName))
                    throw new InvalidOperationException("Nommez chaque paramètre.");
                if (parameters.TryGetValue(term.ParameterName, out decimal value) && value != term.Value)
                    throw new InvalidOperationException("Un même paramètre doit avoir une seule valeur par défaut.");
                parameters[term.ParameterName] = term.Value;
            }
            if (term.Kind == Average && (term.Right!.Kind is not (Constant or Parameter) ||
                term.Right.Value < 1 || decimal.Truncate(term.Right.Value) != term.Right.Value))
                throw new InvalidOperationException("La période doit être un entier positif.");
        }
    }

    internal void Restore(Guid id)
    {
        var original = Defaults[id];
        Save(original with { Name = _items.GetValueOrDefault(id)?.Name ?? original.Name });
    }

    internal void Remove(Guid id)
    {
        if (Conditions.Comparisons().SelectMany(c => c.Terms()).Any(t => t.Reference == id))
            throw new InvalidOperationException("Ce preset est utilisé dans une condition du pattern.");
        var consumer = _items.Values.FirstOrDefault(p => p.Expression.Nodes().Any(t => t.Reference == id));
        if (consumer != null)
            throw new InvalidOperationException($"Suppression impossible. Ce preset est utilisé par {consumer.Name}.");
        _items.Remove(id);
    }

    private static Dictionary<Guid, PatternPreset> CreateDefaults()
    {
        var items = new Dictionary<CommonMathematicalPreset, PatternPreset>();
        void Define(CommonMathematicalPreset key, PatternTerm expression)
        {
            // These names are persistent keys, independent of the editable display names.
            byte[] keyBytes = System.Text.Encoding.UTF8.GetBytes($"PriceActionStudio.Preset.{key}");
            var id = new Guid(System.Security.Cryptography.SHA256.HashData(keyBytes).AsSpan(0, 16));
            items.Add(key, new PatternPreset(id, key.ToString(), expression));
        }
        PatternTerm Ref(CommonMathematicalPreset key) => new(Preset, Reference: items[key].Id);
        PatternTerm Percent(PatternTerm numerator) =>
            new(Multiply, new(Divide, numerator, Ref(CommonMathematicalPreset.Range)), new(Constant, Value: 100));
        PatternTerm Mean(CommonMathematicalPreset key) =>
            new(Average, Ref(key), new(Parameter, Value: 14, ParameterName: "period"));

        PatternTerm open = new(Open), close = new(Close), high = new(High), low = new(Low);
        PatternTerm previous = new(Close, Offset: 1);
        PatternTerm change = new(Subtract, close, open);
        Define(CommonMathematicalPreset.Range, new(Subtract, high, low));
        Define(CommonMathematicalPreset.Body, new(Absolute, change));
        Define(CommonMathematicalPreset.BodyHigh, new(Maximum, open, close));
        Define(CommonMathematicalPreset.BodyLow, new(Minimum, open, close));
        Define(CommonMathematicalPreset.UpperWick, new(Subtract, high, Ref(CommonMathematicalPreset.BodyHigh)));
        Define(CommonMathematicalPreset.LowerWick, new(Subtract, Ref(CommonMathematicalPreset.BodyLow), low));
        Define(CommonMathematicalPreset.Midpoint, new(Divide, new(Add, high, low), new(Constant, Value: 2)));
        Define(CommonMathematicalPreset.BodyMidpoint, new(Divide, new(Add, open, close), new(Constant, Value: 2)));
        var upper = Ref(CommonMathematicalPreset.UpperWick);
        var lower = Ref(CommonMathematicalPreset.LowerWick);
        var body = Ref(CommonMathematicalPreset.Body);
        Define(CommonMathematicalPreset.TotalWicks, new(Add, upper, lower));
        Define(CommonMathematicalPreset.BodyPercentage, Percent(body));
        Define(CommonMathematicalPreset.UpperWickPercentage, Percent(upper));
        Define(CommonMathematicalPreset.LowerWickPercentage, Percent(lower));
        Define(CommonMathematicalPreset.UpperWickToBodyRatio, new(Divide, upper, body));
        Define(CommonMathematicalPreset.LowerWickToBodyRatio, new(Divide, lower, body));
        Define(CommonMathematicalPreset.ClosePosition, Percent(new(Subtract, close, low)));
        Define(CommonMathematicalPreset.OpenPosition, Percent(new(Subtract, open, low)));
        Define(CommonMathematicalPreset.Direction, new(Sign, change));
        Define(CommonMathematicalPreset.AverageBody, Mean(CommonMathematicalPreset.Body));
        Define(CommonMathematicalPreset.AverageRange, Mean(CommonMathematicalPreset.Range));
        Define(CommonMathematicalPreset.RelativeBodySize, new(Divide, body, Ref(CommonMathematicalPreset.AverageBody)));
        Define(CommonMathematicalPreset.RelativeRangeSize,
            new(Divide, Ref(CommonMathematicalPreset.Range), Ref(CommonMathematicalPreset.AverageRange)));
        Define(CommonMathematicalPreset.TrueRange, new(Maximum, Ref(CommonMathematicalPreset.Range),
            new(Maximum, new(Absolute, new(Subtract, high, previous)), new(Absolute, new(Subtract, low, previous)))));
        Define(CommonMathematicalPreset.ATR, Mean(CommonMathematicalPreset.TrueRange));
        return items.Values.ToDictionary(p => p.Id);
    }
}
