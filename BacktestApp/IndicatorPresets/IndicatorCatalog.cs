using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.IndicatorPresets;

internal enum IndicatorCatalogKind { Function, Data, Constant, Preset, MathPreset }

internal sealed record IndicatorCatalogParameter(string Name, string Type, string? Default = null, string? Constraint = null);

/// <summary>
/// Metadata of one catalogue element: stable identifier, name, category, description, typed parameters with
/// defaults and constraints, return type, example and text inserted in the editor. Grid tiles, tooltips,
/// completion and arity checks are generated from these entries.
/// </summary>
internal sealed record IndicatorCatalogEntry(
    string Id,
    string Name,
    IndicatorCatalogKind Kind,
    string Category,
    string Description,
    IReadOnlyList<IndicatorCatalogParameter> Parameters,
    string ReturnType,
    string Example,
    Guid? PresetId = null)
{
    internal int MinimumArguments => Parameters.Count(p => p.Default == null);
    internal int MaximumArguments => Parameters.Count;

    internal string Signature => Kind is IndicatorCatalogKind.Function || (Kind == IndicatorCatalogKind.Preset && Parameters.Count > 0)
        ? IndicatorSyntax.Quote(Name) + "(" + string.Join(", ", Parameters.Select(p => p.Default == null ? p.Name : $"{p.Name} = {p.Default}")) + ")"
        : IndicatorSyntax.Quote(Name);

    /// <summary>Text inserted at the caret: <c>SUM(</c> for a function, the quoted name otherwise.</summary>
    internal string Insert => Kind == IndicatorCatalogKind.Function || (Kind == IndicatorCatalogKind.Preset && Parameters.Count > 0)
        ? IndicatorSyntax.Quote(Name) + "(" : IndicatorSyntax.Quote(Name);
}

/// <summary>
/// The primitives offered by the engine (data, functions, constants). Composite calculations — SMA, EMA,
/// RMA, STDEV, CHANGE, ROC, the derived data and the indicators — are not here: they are presets of the
/// library, built from these primitives and editable like any user preset.
/// </summary>
internal static class IndicatorCatalog
{
    internal const string MarketData = "Données de marché";
    internal const string TradeData = "Transactions";
    internal const string Arithmetic = "Arithmétique";
    internal const string Logic = "Comparaisons et logique";
    internal const string TimeSeries = "Séries temporelles";
    internal const string Statistics = "Statistiques";
    internal const string Aggregation = "Agrégation par bougie";
    internal const string State = "États et réinitialisations";
    internal const string Constants = "Constantes";
    internal const string MathPresets = "Math Preset";

    private static IndicatorCatalogParameter P(string name, string type = "Série", string? value = null, string? constraint = null) =>
        new(name, type, value, constraint);

    private static IndicatorCatalogEntry F(string name, string category, string description, string returns, string example,
        params IndicatorCatalogParameter[] parameters) =>
        new("fn." + name.ToLowerInvariant(), name, IndicatorCatalogKind.Function, category, description, parameters, returns, example);

    private static IndicatorCatalogEntry D(string name, string category, string description, string returns = "Série") =>
        new("data." + name.ToLowerInvariant(), name, IndicatorCatalogKind.Data, category, description, [], returns, name);

    private static IndicatorCatalogEntry C(string name, string description, string returns) =>
        new("const." + name.ToLowerInvariant(), name, IndicatorCatalogKind.Constant, Constants, description, [], returns, name);

    internal static IReadOnlyList<IndicatorCatalogEntry> Primitives { get; } =
    [
        D("Open", MarketData, "Premier prix de la bougie."),
        D("High", MarketData, "Prix maximum de la bougie."),
        D("Low", MarketData, "Prix minimum de la bougie."),
        D("Close", MarketData, "Dernier prix de la bougie."),
        D("Volume", MarketData, "Somme des quantités de la bougie (des transactions quand elles sont disponibles)."),
        D("BuyVolume", MarketData, "Volume des achats agressifs de la bougie."),
        D("SellVolume", MarketData, "Volume des ventes agressives de la bougie."),
        D("UnknownVolume", MarketData, "Volume dont le côté agressif est inconnu."),
        D("TradeCount", MarketData, "Nombre de transactions de la bougie."),
        D("PriceVolume", MarketData, "Somme exacte de Price × Size sur la bougie."),
        D("PriceSquaredVolume", MarketData, "Somme exacte de Price² × Size sur la bougie."),
        D("Timestamp", MarketData, "Début de la bougie en secondes Unix (UTC)."),
        D("Time", MarketData, "Heure locale de la bourse au début de la bougie, en HHMM (930 pour 09:30)."),
        D("DayOfWeek", MarketData, "Jour de la semaine local (1 = lundi … 7 = dimanche)."),
        D("BarIndex", MarketData, "Rang de la bougie depuis le début du calcul (0 pour la première)."),
        D("Price", TradeData, "Prix exécuté de la transaction (série transactionnelle)."),
        D("Size", TradeData, "Quantité exécutée de la transaction (série transactionnelle)."),
        D("Side", TradeData, "Côté agressif de la transaction : Buy, Sell ou Unknown.", "Côté"),

        F("ABS", Arithmetic, "Valeur absolue.", "Série", "ABS(Close - Open)", P("x")),
        F("SIGN", Arithmetic, "Signe : -1, 0 ou 1.", "Série", "SIGN(Close - Open)", P("x")),
        F("SQRT", Arithmetic, "Racine carrée (invalide pour une valeur négative).", "Série", "SQRT(VAR(Close, 20))", P("x")),
        F("POW", Arithmetic, "Puissance x^n ; POW(x, 2) donne le carré.", "Série", "POW(Close, 2)", P("x"), P("n")),
        F("MIN", Arithmetic, "Minimum de deux valeurs, valeur par valeur.", "Série", "MIN(Open, Close)", P("a"), P("b")),
        F("MAX", Arithmetic, "Maximum de deux valeurs, valeur par valeur.", "Série", "MAX(change, 0)", P("a"), P("b")),
        F("CLAMP", Arithmetic, "Limite x entre min et max.", "Série", "CLAMP(rsi, 0, 100)", P("x"), P("min"), P("max")),
        F("ROUND", Arithmetic, "Arrondi à n décimales (0 par défaut).", "Série", "ROUND(Close, 2)", P("x"), P("n", "Entier", "0", "0 à 15")),
        F("FLOOR", Arithmetic, "Arrondi à l'entier inférieur.", "Série", "FLOOR(Close)", P("x")),
        F("CEIL", Arithmetic, "Arrondi à l'entier supérieur.", "Série", "CEIL(Close)", P("x")),
        F("MOD", Arithmetic, "Modulo (également opérateur %).", "Série", "MOD(BarIndex, 2)", P("a"), P("b")),
        F("LOG", Arithmetic, "Logarithme népérien.", "Série", "LOG(Close)", P("x")),
        F("EXP", Arithmetic, "Exponentielle.", "Série", "EXP(x)", P("x")),

        F("IF", Logic, "Valeur selon une condition : trueValue si vraie, falseValue sinon.", "Série",
            "IF(Close > Open, 1, -1)", P("condition", "Booléen"), P("trueValue"), P("falseValue")),
        F("AND", Logic, "Vrai si les deux conditions sont vraies (également opérateur and, &&).", "Booléen", "AND(a > 0, b > 0)",
            P("a", "Booléen"), P("b", "Booléen")),
        F("OR", Logic, "Vrai si une condition est vraie (également opérateur or, ||).", "Booléen", "OR(a > 0, b > 0)",
            P("a", "Booléen"), P("b", "Booléen")),
        F("NOT", Logic, "Négation (également opérateur not, !).", "Booléen", "NOT(Close > Open)", P("a", "Booléen")),
        F("IS_VALID", Logic, "Vrai si la valeur est disponible.", "Booléen", "IS_VALID(PREV(x, 1))", P("x")),
        F("NZ", Logic, "La valeur, ou default (0) si elle est invalide.", "Série", "NZ(PREV(x, 1), 0)", P("x"), P("default", "Série", "0")),
        F("SAFE_DIVIDE", Logic, "a / b, ou default si b vaut 0 (invalide par défaut).", "Série",
            "SAFE_DIVIDE(100 * gain, gain + loss, 50)", P("a"), P("b"), P("default", "Série", "NA")),

        F("PREV", TimeSeries, "Valeur n périodes avant ; dans sa propre définition, une variable peut lire sa valeur précédente.",
            "Série", "PREV(Close, 1)", P("x"), P("n", "Entier", "1", "≥ 0, constant")),
        F("SUM", TimeSeries, "Somme glissante des n dernières valeurs.", "Série", "SUM(Volume, 20)", P("x"), P("n", "Entier", null, "≥ 1, constant")),
        F("HIGHEST", TimeSeries, "Maximum glissant (file monotone, O(1)).", "Série", "HIGHEST(High, 20)", P("x"), P("n", "Entier", null, "≥ 1, constant")),
        F("LOWEST", TimeSeries, "Minimum glissant (file monotone, O(1)).", "Série", "LOWEST(Low, 20)", P("x"), P("n", "Entier", null, "≥ 1, constant")),
        F("COUNT", TimeSeries, "Nombre de valeurs valides parmi les n dernières.", "Série", "COUNT(rsi, 14)", P("x"), P("n", "Entier", null, "≥ 1, constant")),
        F("WMA", TimeSeries, "Moyenne pondérée linéaire (poids n pour la valeur courante).", "Série", "WMA(Close, 10)", P("x"), P("n", "Entier", null, "≥ 1, constant")),
        F("VAR", Statistics, "Variance glissante (population), calcul décalé numériquement stable.", "Série", "VAR(Close, 20)",
            P("x"), P("n", "Entier", null, "≥ 1, constant")),
        F("MEDIAN", Statistics, "Médiane glissante.", "Série", "MEDIAN(Close, 5)", P("x"), P("n", "Entier", null, "≥ 1, constant")),

        F("CUMSUM", State, "Somme cumulative des valeurs valides, remise à zéro à chaque période (Session, Day…) ou quand une condition est vraie.",
            "Série", "CUMSUM(Volume, Session)", P("x"), P("reset", "Période ou condition", "Never")),
        F("CUMCOUNT", State, "Nombre cumulatif de valeurs valides depuis la dernière réinitialisation.", "Série",
            "CUMCOUNT(Close, Session)", P("x"), P("reset", "Période ou condition", "Never")),
        F("NEW_PERIOD", State, "Vrai sur la première bougie d'une nouvelle période.", "Booléen", "NEW_PERIOD(Day)",
            P("period", "Période")),

        F("AGG_FIRST", Aggregation, "Première valeur d'une série transactionnelle dans la bougie.", "Série", "AGG_FIRST(Price)", P("x", "Série transactionnelle")),
        F("AGG_LAST", Aggregation, "Dernière valeur d'une série transactionnelle dans la bougie.", "Série", "AGG_LAST(cvd)", P("x", "Série transactionnelle")),
        F("AGG_MAX", Aggregation, "Maximum d'une série transactionnelle dans la bougie.", "Série", "AGG_MAX(Price)", P("x", "Série transactionnelle")),
        F("AGG_MIN", Aggregation, "Minimum d'une série transactionnelle dans la bougie.", "Série", "AGG_MIN(Price)", P("x", "Série transactionnelle")),
        F("AGG_SUM", Aggregation, "Somme d'une série transactionnelle dans la bougie.", "Série", "AGG_SUM(Price * Size)", P("x", "Série transactionnelle")),
        F("AGG_COUNT", Aggregation, "Nombre de valeurs valides d'une série transactionnelle dans la bougie.", "Série", "AGG_COUNT(Price)", P("x", "Série transactionnelle")),
        F("AGG_OHLC", Aggregation, "Bougies d'une série transactionnelle : Open = start au premier trade (x par défaut), extrêmes atteints, Close = dernière valeur. Composantes : .Open .High .Low .Close.",
            "OHLC", "AGG_OHLC(cvd, cvd - delta)", P("x", "Série transactionnelle"), P("start", "Série transactionnelle", "x")),

        C("NA", "Valeur invalide ou indisponible.", "Série"),
        C("Invalid", "Valeur invalide ou indisponible (synonyme de NA).", "Série"),
        C("true", "Vrai.", "Booléen"),
        C("false", "Faux.", "Booléen"),
        C("Buy", "Côté agressif acheteur.", "Côté"),
        C("Sell", "Côté agressif vendeur.", "Côté"),
        C("Unknown", "Côté agressif inconnu.", "Côté"),
        C("Never", "Aucune réinitialisation.", "Période"),
        C("Session", "Session de trading (Globex 18:00–17:00, heure de New York).", "Période"),
        C("Rth", "Séance régulière (ouverture 09:30, heure de New York).", "Période"),
        C("Day", "Jour civil de la bourse.", "Période"),
        C("Week", "Semaine de trading.", "Période"),
        C("Month", "Mois de trading.", "Période"),
        C("Quarter", "Trimestre de trading.", "Période"),
        C("Year", "Année de trading.", "Période"),

        // Functions of the Math Preset editor, with the same meaning.
        new("fn.avg", "avg", IndicatorCatalogKind.Function, MathPresets,
            "Moyenne simple sur une période (fonction du Math Preset, équivalente à SUM(x, n) / n).",
            [P("x"), P("n", "Entier", null, "≥ 1, constant")], "Série", "avg(Close, 14)"),
        new("fn.param", "param", IndicatorCatalogKind.Function, MathPresets,
            "Paramètre nommé du Math Preset : la valeur du paramètre déclaré de ce nom, sinon la valeur par défaut.",
            [P("name", "Nom"), P("default", "Nombre")], "Nombre", "param(period, 14)")
    ];

    private static readonly Dictionary<string, IndicatorCatalogEntry> ByName =
        Primitives.ToDictionary(e => e.Name, StringComparer.OrdinalIgnoreCase);

    internal static IndicatorCatalogEntry? Find(string name) => ByName.GetValueOrDefault(name);

    internal static bool IsReserved(string name) => ByName.ContainsKey(name) ||
        name.Equals("and", StringComparison.OrdinalIgnoreCase) || name.Equals("or", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("not", StringComparison.OrdinalIgnoreCase);

    /// <summary>Noms interdits pour une variable ou un paramètre : les fonctions restent
    /// utilisables comme noms car elles ne sont résolues qu'en position d'appel.</summary>
    internal static bool IsReservedValueName(string name) =>
        (ByName.TryGetValue(name, out var entry) && entry.Kind != IndicatorCatalogKind.Function) ||
        name.Equals("and", StringComparison.OrdinalIgnoreCase) || name.Equals("or", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("not", StringComparison.OrdinalIgnoreCase);

    internal static IndicatorCatalogEntry ForPreset(IndicatorPresetDefinition preset) => new(
        "preset." + preset.Id.ToString("N"), preset.Name, IndicatorCatalogKind.Preset,
        string.IsNullOrWhiteSpace(preset.Category) ? "Presets" : preset.Category,
        string.IsNullOrWhiteSpace(preset.Description) ? "Preset de la bibliothèque." : preset.Description,
        preset.Parameters.Select(p => new IndicatorCatalogParameter(p.Name, p.Type.ToString(), p.Default,
            p.Minimum is null && p.Maximum is null ? null : $"{p.Minimum?.ToString() ?? "−∞"} … {p.Maximum?.ToString() ?? "+∞"}")).ToArray(),
        preset.PrimaryOutput is { } primary ? $"Série ({primary.Name})" : "Aucune série",
        preset.Signature, preset.Id);
}
