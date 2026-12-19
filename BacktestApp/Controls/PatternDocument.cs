using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BacktestApp.Controls;

internal sealed record PatternDocument(int Version, string Name, CandleSequencePreview Sequence,
    PatternPreset[] Presets, PatternRule Conditions, double Zoom, double OffsetX, double OffsetY)
{
    internal const int CurrentVersion = 5;
    public RectanglePreviewAxis PreviewAxis { get; init; } = RectanglePreviewAxis.Default;
    public ImmutableArray<PatternRectangle> Rectangles { get; init; } = [];
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IgnoreReadOnlyProperties = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    internal static PatternDocument New(PatternPreset[] presets) =>
        new(CurrentVersion, "", CandleSequencePreview.Create(0), presets, PatternRule.Group([]), 1, 0, 0);

    internal PatternDocument Duplicate(string name)
    {
        var ids = Sequence.Candles.ToDictionary(c => c.Id, _ => Guid.NewGuid());
        PatternRule Copy(PatternRule rule) => rule with
        {
            Id = Guid.NewGuid(),
            Comparison = rule.Comparison is { } c ? c with { CandleId = ids[c.CandleId] } : null,
            Children = rule.Children.Select(Copy).ToImmutableArray()
        };
        var root = Copy(Conditions);
        var sequence = Sequence with
        {
            Id = Guid.NewGuid(),
            Candles = CandleTimingRules.Remap(Sequence.Candles.Select(c => c with { Id = ids[c.Id] }), ids)
        };
        return this with
        {
            Name = name, Conditions = root, Sequence = Link(sequence, root),
            Rectangles = Rectangles.Select(r => r.Duplicate(ids) with { Options = r.Options.Duplicate(Copy) }).ToImmutableArray()
        };
    }

    internal static CandleSequencePreview Link(CandleSequencePreview sequence, PatternRule root)
    {
        var links = root.Leaves().ToLookup(rule => rule.Comparison!.CandleId, rule => rule.Id.ToString("D"));
        return sequence with
        {
            Candles = sequence.Candles.Select(c => c with { FilterReferences = links[c.Id].ToArray() }).ToArray()
        };
    }

    internal static PatternDocument Load(SavedPatternDefinition entry)
    {
        var doc = JsonSerializer.Deserialize<PatternDocument>(entry.Json, Options);
        if (doc == null || doc.Sequence?.Id != entry.Id || doc.Name != entry.Name || string.IsNullOrWhiteSpace(doc.Name))
            throw new InvalidDataException("Identité du pattern incohérente.");
        doc.Validate();
        return doc;
    }

    /// <summary>The saved form of the document (same format as the library), for a pattern kept inside a strategy.</summary>
    internal string ToJson()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name != Name.Trim())
            throw new InvalidDataException("Donnez un nom au pattern.");
        Validate();
        return JsonSerializer.Serialize(this, Options);
    }

    /// <summary>
    /// The document under the identity of the library pattern of the same name, if any: saving it then updates that
    /// pattern, with its indicators and the strategies using it. Its drawings keep their identifiers by rank, unless
    /// some were removed (the rank no longer tells which one is which).
    /// </summary>
    internal PatternDocument Replacing(PatternDefinitionStore storage)
    {
        if (storage.LoadAll().FirstOrDefault(e => string.Equals(e.Name, Name, StringComparison.OrdinalIgnoreCase)) is not { } entry)
            return this;
        var existing = Load(entry).Rectangles;
        return this with
        {
            Sequence = Sequence with { Id = entry.Id },
            Rectangles = existing.Length > Rectangles.Length ? Rectangles
                : Rectangles.Select((r, i) => i < existing.Length ? r with { Id = existing[i].Id } : r).ToImmutableArray()
        };
    }

    internal void Save(PatternDefinitionStore storage)
    {
        if (string.IsNullOrWhiteSpace(Name) || Name != Name.Trim())
            throw new InvalidDataException("Donnez un nom au pattern.");
        Validate();
        if (CandleTimingRules.External(Sequence).FirstOrDefault() is { } external)
            throw new InvalidDataException($"{external.ReferenceLabel} dépend de l'heure d'une bougie d'un autre objet : " +
                "regroupez-les avant d'enregistrer le pattern.");
        var entries = storage.LoadAll();
        if (entries.Any(e => e.Id != Sequence.Id && string.Equals(e.Name, Name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Ce nom de pattern est déjà utilisé.");
        var previous = entries.SingleOrDefault(e => e.Id == Sequence.Id);
        if (previous != null) Load(previous);
        storage.Save(Sequence.Id, Name, "", JsonSerializer.Serialize(this, Options));
    }

    internal PatternPresetLibrary Validate()
    {
        if (Version is < 1 or > CurrentVersion || (Version == 1 && !Rectangles.IsEmpty))
            throw new InvalidDataException($"Version du pattern non prise en charge ({Version}).");
        if (PreviewAxis == null || (Version < 3 && PreviewAxis != RectanglePreviewAxis.Default))
            throw new InvalidDataException("Axe temporel absent ou incompatible.");
        PreviewAxis.Validate();
        if (Sequence?.Candles == null || Sequence.Candles.Any(c => c == null || !Enum.IsDefined(c.Direction)) ||
            !Sequence.IsValid || Sequence.Candles.DistinctBy(c => c.Id).Count() != Sequence.Candles.Count ||
            Sequence.Candles.Where((c, i) => c.BarsAgo != Sequence.PreviousCandleCount - i).Any())
            throw new InvalidDataException("Bougies ou références temporelles invalides.");
        if (CandleTimingRules.Problem(Sequence) is string timing) throw new InvalidDataException(timing);
        if (!double.IsFinite(Zoom) || Zoom <= 0 || !double.IsFinite(OffsetX) || !double.IsFinite(OffsetY) ||
            OffsetX < 0 || OffsetY < 0 || Conditions == null || Conditions.Comparison != null || Presets == null)
            throw new InvalidDataException("Configuration du pattern incomplète.");
        var library = PatternPresetLibrary.FromDefinitions(Presets, Conditions);
        var ids = new HashSet<Guid>();
        void Visit(PatternRule rule)
        {
            if (rule == null || rule.Id == Guid.Empty || !ids.Add(rule.Id) || rule.Children.IsDefault)
                throw new InvalidDataException("Groupe ou identifiant de condition invalide.");
            if (rule.Comparison is { } c)
            {
                if (!rule.Children.IsEmpty || c.Left == null || c.Right == null || c.Tolerance < 0 ||
                    !PatternComparison.Operators.Contains(c.Operator) || !Sequence.Candles.Any(x => x.Id == c.CandleId) ||
                    c.RequiredHistory(Sequence) > Sequence.PreviousCandleCount)
                    throw new InvalidDataException("Comparaison ou bougie référencée invalide.");
                library.ValidateTerms(null, "", c.Left, c.Right);
            }
            foreach (var child in rule.Children) Visit(child);
        }
        Visit(Conditions);
        foreach (var rectangle in Rectangles)
        {
            if (rectangle == null || !ids.Add(rectangle.Id))
                throw new InvalidDataException("Rectangle absent ou identifiant en double.");
            rectangle.Validate(Sequence);
            if (Version < 5 && rectangle.Options.IsLine)
                throw new InvalidDataException("Ligne horizontale incompatible avec cette version.");
            if (Version < 3 && (rectangle.LeftTime != null || rectangle.RightTime != null))
                throw new InvalidDataException("Ancrage temporel incompatible avec cette version.");
            rectangle.Options.Validate(Sequence, library, ids);
            var (left, right) = rectangle.Horizontal(PreviewAxis);
            rectangle.ExtendedHorizontal(PreviewAxis, left, right);
        }
        var linked = Link(Sequence, Conditions);
        foreach (var (candle, expected) in Sequence.Candles.Zip(linked.Candles))
            if (!(candle.FilterReferences ?? []).SequenceEqual(expected.FilterReferences!))
                throw new InvalidDataException($"Référence de condition incohérente sur {candle.ReferenceLabel}.");
        return library;
    }
}
