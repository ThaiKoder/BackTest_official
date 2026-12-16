using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BacktestApp.IndicatorPresets;

/// <summary>A located compilation problem. <see cref="Location"/> is <c>script</c>, <c>output:Name</c> or <c>parameter:Name</c>.</summary>
internal sealed class IndicatorCompileException(string message, int start, int length, string location) : Exception(message)
{
    internal int Start { get; } = start;
    internal int Length { get; } = length;
    internal string Location { get; } = location;
}

/// <summary>An output ready to evaluate: its definition and the nodes giving its values.</summary>
internal sealed record IndicatorProgramOutput(IndicatorOutput Definition, IndicatorNode Node, IndicatorNode? FillTo, IndicatorNode? Condition);

/// <summary>
/// A compiled preset: the nodes in evaluation order, split by frequency. It owns the state of its nodes and is
/// evaluated by one <see cref="IndicatorRuntime"/>.
/// </summary>
internal sealed class IndicatorProgram
{
    internal required IReadOnlyList<IndicatorNode> TickNodes { get; init; }
    internal required IReadOnlyList<IndicatorNode> BarNodes { get; init; }
    internal required IReadOnlyList<AggregateNode> Aggregators { get; init; }
    internal required IReadOnlyList<IndicatorProgramOutput> Outputs { get; init; }
    internal required bool ReadsTrades { get; init; }
    internal required bool ReadsSide { get; init; }
    internal int NodeCount => TickNodes.Count + BarNodes.Count;
}

/// <summary>
/// Turns a preset definition into an <see cref="IndicatorProgram"/>. It checks the types (number, Boolean,
/// side, period, OHLC), refuses implicit mixes of trade and candle series, expands the presets called by
/// name (each distinct call once), lets a variable read its own previous value through <c>PREV</c> and
/// reports any other circular dependency. Identical calculations are shared.
/// </summary>
internal sealed class IndicatorCompiler
{
    private readonly Func<string, IndicatorPresetDefinition?> _findPreset;
    private readonly IndicatorSessionCalendar _calendar;
    private readonly IndicatorSyntax _syntax;
    private readonly Dictionary<string, IndicatorNode> _interned = new(StringComparer.Ordinal);
    private readonly Dictionary<IndicatorNode, int> _serials = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, Instance> _instances = new(StringComparer.Ordinal);
    private readonly List<Guid> _presetStack = [];
    private readonly IndicatorContext _foldContext;
    private int _delayDepth;

    internal IndicatorCompiler(Func<string, IndicatorPresetDefinition?> findPreset, IndicatorSessionCalendar? calendar = null)
    {
        _findPreset = findPreset;
        _calendar = calendar ?? IndicatorSessionCalendar.CmeEquityFutures;
        _foldContext = new IndicatorContext(_calendar);
        _syntax = new IndicatorSyntax(_ => IndicatorNameKind.Unknown, () => []);
    }

    /// <summary>Compiles a preset with its default parameter values, optionally overridden by name.</summary>
    internal static IndicatorProgram Compile(IndicatorPresetDefinition preset, Func<string, IndicatorPresetDefinition?> findPreset,
        IndicatorSessionCalendar? calendar = null, IReadOnlyDictionary<string, string>? parameterValues = null)
    {
        if (parameterValues != null)
        {
            preset = preset with
            {
                Parameters = preset.Parameters.Select(p => parameterValues.TryGetValue(p.Name, out var value) ? p with { Default = value } : p).ToArray()
            };
        }
        return new IndicatorCompiler(findPreset, calendar).CompileTop(preset);
    }

    // ----- Scopes and instances ---------------------------------------------------------------

    private sealed class Scope
    {
        internal required IndicatorPresetDefinition Preset { get; init; }
        internal Dictionary<string, IndicatorStatement> Statements { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, IndicatorNode> Variables { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, int> InProgress { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, List<SlotNode>> Slots { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, IndicatorNode?> Arguments { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, IndicatorNode> Parameters { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal HashSet<string> ParametersInProgress { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class Instance(Scope scope)
    {
        internal Scope Scope { get; } = scope;
        internal Dictionary<string, IndicatorNode> Outputs { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static IndicatorCompileException Error(string message, IndicatorAst at, string location) =>
        new(message, at.Start, Math.Max(1, at.End - at.Start), location);

    private Scope CreateScope(IndicatorPresetDefinition preset, IReadOnlyList<IndicatorNode?> arguments, string location, IndicatorAst? at)
    {
        var parsed = _syntax.ParseScript(preset.Script);
        if (parsed.Diagnostic is { } diagnostic)
            throw new IndicatorCompileException(diagnostic.Message, diagnostic.Start, diagnostic.Length, "script");
        var scope = new Scope { Preset = preset };
        var parameterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in preset.Parameters)
        {
            if (!IndicatorSyntax.IsIdentifier(parameter.Name) || IndicatorCatalog.IsReservedValueName(parameter.Name))
                throw new IndicatorCompileException($"Nom de paramètre invalide ou réservé « {parameter.Name} ».", 0, 0, "parameter:" + parameter.Name);
            if (!parameterNames.Add(parameter.Name))
                throw new IndicatorCompileException($"Paramètre « {parameter.Name} » déclaré deux fois.", 0, 0, "parameter:" + parameter.Name);
        }
        for (int i = 0; i < preset.Parameters.Count; i++)
            scope.Arguments[preset.Parameters[i].Name] = i < arguments.Count ? arguments[i] : null;
        foreach (var statement in parsed.Statements)
        {
            if (IndicatorCatalog.IsReservedValueName(statement.Name) || parameterNames.Contains(statement.Name) ||
                preset.Parameters.Any(p => p.Type == IndicatorParameterType.Enum && (p.Choices ?? []).Contains(statement.Name, StringComparer.OrdinalIgnoreCase)))
                throw new IndicatorCompileException($"« {statement.Name} » est déjà un nom de donnée, de fonction ou de paramètre.",
                    statement.NameStart, statement.NameEnd - statement.NameStart, "script");
            scope.Statements[statement.Name] = statement;
        }
        return scope;
    }

    private IndicatorProgram CompileTop(IndicatorPresetDefinition preset)
    {
        var scope = CreateScope(preset, [], "script", null);
        _presetStack.Add(preset.Id);
        foreach (var parameter in preset.Parameters) Parameter(scope, parameter.Name);
        foreach (var name in scope.Statements.Keys.ToArray()) Variable(scope, name, scope.Statements[name].Expression);
        var outputs = new List<IndicatorProgramOutput>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var output in preset.Outputs)
        {
            string location = "output:" + output.Name;
            if (string.IsNullOrWhiteSpace(output.Name) || !names.Add(output.Name.Trim()))
                throw new IndicatorCompileException("Chaque sortie doit avoir un nom unique.", 0, 0, location);
            var node = CompileText(output.Expression, scope, location);
            ValidateOutput(output, node, location);
            IndicatorNode? fill = null, condition = null;
            if (output.Kind == IndicatorPlotKind.FillBetween)
            {
                fill = CompileText(output.FillTo, scope, location + ":fill");
                ValidateSeries(fill, location + ":fill", "La seconde limite du remplissage");
            }
            if (!string.IsNullOrWhiteSpace(output.ColorCondition))
            {
                condition = CompileText(output.ColorCondition, scope, location + ":condition");
                ValidateSeries(condition, location + ":condition", "La condition de couleur");
            }
            outputs.Add(new IndicatorProgramOutput(output, node, fill, condition));
        }
        _presetStack.Remove(preset.Id);
        return Assemble(outputs);
    }

    private static void ValidateSeries(IndicatorNode node, string location, string what)
    {
        if (node.Frequency == IndicatorFrequency.Tick)
            throw new IndicatorCompileException($"{what} est une série transactionnelle : projetez-la sur les bougies avec AGG_LAST(…).", 0, 0, location);
        if (node.Kind is not (IndicatorValueKind.Number or IndicatorValueKind.Bool))
            throw new IndicatorCompileException($"{what} doit être numérique.", 0, 0, location);
    }

    private static void ValidateOutput(IndicatorOutput output, IndicatorNode node, string location)
    {
        string name = $"La sortie « {output.Name} »";
        if (node.Frequency == IndicatorFrequency.Tick)
            throw new IndicatorCompileException($"{name} est une série transactionnelle : projetez-la sur les bougies avec AGG_LAST(…) ou AGG_OHLC(…).", 0, 0, location);
        if (output.Kind == IndicatorPlotKind.Candlestick)
        {
            if (node is not OhlcAggregateNode)
                throw new IndicatorCompileException($"{name} est affichée en bougies : elle demande une série OHLC (AGG_OHLC).", 0, 0, location);
            return;
        }
        if (node.Kind == IndicatorValueKind.Ohlc)
            throw new IndicatorCompileException($"{name} est une série OHLC : choisissez le type Candlestick ou lisez .Close.", 0, 0, location);
        if (node.Kind is IndicatorValueKind.Side or IndicatorValueKind.Reset)
            throw new IndicatorCompileException($"{name} doit être numérique.", 0, 0, location);
        if (output.Kind == IndicatorPlotKind.HorizontalLine && node is not ConstantNode)
            throw new IndicatorCompileException($"{name} est une ligne horizontale : sa valeur doit être constante.", 0, 0, location);
    }

    private IndicatorNode CompileText(string text, Scope scope, string location)
    {
        var parsed = _syntax.ParseExpression(text);
        if (!parsed.Succeeded)
        {
            var d = parsed.Diagnostic!;
            throw new IndicatorCompileException(d.Message, d.Start, d.Length, location);
        }
        return Compile(parsed.Expression!, scope, location);
    }

    private IndicatorNode Variable(Scope scope, string name, IndicatorAst at)
    {
        if (scope.Variables.TryGetValue(name, out var compiled)) return compiled;
        var statement = scope.Statements[name];
        if (scope.InProgress.TryGetValue(name, out int depth))
        {
            if (_delayDepth <= depth)
                throw new IndicatorCompileException(
                    $"Dépendance circulaire : « {name} » dépend de sa propre valeur courante. Lisez sa valeur précédente avec PREV({name}, 1).",
                    at.Start, Math.Max(1, at.End - at.Start), "script");
            var slot = Register(new SlotNode { Frequency = IndicatorFrequency.Constant });
            if (!scope.Slots.TryGetValue(name, out var slots)) scope.Slots[name] = slots = [];
            slots.Add(slot);
            return slot;
        }
        scope.InProgress[name] = _delayDepth;
        IndicatorNode node;
        try { node = Compile(statement.Expression, scope, "script"); }
        finally { scope.InProgress.Remove(name); }
        scope.Variables[name] = node;
        if (scope.Slots.Remove(name, out var pending))
        {
            if (node.Kind is not (IndicatorValueKind.Number or IndicatorValueKind.Bool))
                throw new IndicatorCompileException($"« {name} » ne peut lire sa valeur précédente que si elle est numérique.",
                    statement.NameStart, statement.NameEnd - statement.NameStart, "script");
            foreach (var slot in pending)
            {
                slot.Target = node;
                slot.Frequency = node.Frequency;
            }
        }
        return node;
    }

    private IndicatorNode Parameter(Scope scope, string name)
    {
        if (scope.Parameters.TryGetValue(name, out var bound)) return bound;
        var parameter = scope.Preset.Parameters.First(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        string location = "parameter:" + parameter.Name;
        if (!scope.ParametersInProgress.Add(name))
            throw new IndicatorCompileException($"La valeur par défaut de « {name} » dépend d'elle-même.", 0, 0, location);
        try
        {
            var node = scope.Arguments.GetValueOrDefault(name) is { } argument
                ? BindArgument(parameter, argument, location)
                : Default(scope, parameter, location);
            CheckRange(parameter, node, location);
            return scope.Parameters[name] = node;
        }
        finally { scope.ParametersInProgress.Remove(name); }
    }

    private static void CheckRange(IndicatorParameter parameter, IndicatorNode node, string location)
    {
        if (node is not ConstantNode constant || constant.Kind != IndicatorValueKind.Number) return;
        double value = constant.Value;
        if (parameter.Type == IndicatorParameterType.Integer && double.IsFinite(value) && value != Math.Floor(value))
            throw new IndicatorCompileException($"{parameter.Name} doit être un entier.", 0, 0, location);
        if (parameter.Minimum is double min && value < min)
            throw new IndicatorCompileException($"{parameter.Name} doit être supérieur ou égal à {IndicatorParameter.Number(min)}.", 0, 0, location);
        if (parameter.Maximum is double max && value > max)
            throw new IndicatorCompileException($"{parameter.Name} doit être inférieur ou égal à {IndicatorParameter.Number(max)}.", 0, 0, location);
    }

    private IndicatorNode BindArgument(IndicatorParameter parameter, IndicatorNode argument, string location)
    {
        string name = parameter.Name;
        switch (parameter.Type)
        {
            case IndicatorParameterType.Integer or IndicatorParameterType.Float or IndicatorParameterType.Timeframe or IndicatorParameterType.Timestamp:
                if (argument is not ConstantNode { Kind: IndicatorValueKind.Number or IndicatorValueKind.Bool })
                    throw new IndicatorCompileException($"{name} attend une valeur constante.", 0, 0, location);
                return argument;
            case IndicatorParameterType.Boolean:
                if (argument is not ConstantNode { Kind: IndicatorValueKind.Number or IndicatorValueKind.Bool })
                    throw new IndicatorCompileException($"{name} attend true ou false.", 0, 0, location);
                return Register(new ConstantNode(argument.Value != 0 ? 1 : 0, IndicatorValueKind.Bool));
            case IndicatorParameterType.Enum:
                if (argument is not ConstantNode { Kind: IndicatorValueKind.Number } choice || choice.Value < 0 ||
                    choice.Value >= (parameter.Choices?.Count ?? 0) || choice.Value != Math.Floor(choice.Value))
                    throw new IndicatorCompileException($"{name} attend le rang d'un choix (0 à {(parameter.Choices?.Count ?? 1) - 1}).", 0, 0, location);
                return argument;
            case IndicatorParameterType.Session:
                if (argument is not ConstantNode { Kind: IndicatorValueKind.Reset } session ||
                    (IndicatorResetPeriod)(int)session.Value is not (IndicatorResetPeriod.Session or IndicatorResetPeriod.Rth))
                    throw new IndicatorCompileException($"{name} attend Session ou Rth.", 0, 0, location);
                return argument;
            case IndicatorParameterType.ResetPeriod:
                if (argument.Kind is not (IndicatorValueKind.Reset or IndicatorValueKind.Bool or IndicatorValueKind.Number))
                    throw new IndicatorCompileException($"{name} attend une période (Session, Day…) ou une condition.", 0, 0, location);
                return argument;
            default:
                if (argument.Kind is not (IndicatorValueKind.Number or IndicatorValueKind.Bool))
                    throw new IndicatorCompileException($"{name} attend une série numérique.", 0, 0, location);
                return argument;
        }
    }

    private IndicatorNode Default(Scope scope, IndicatorParameter parameter, string location)
    {
        string text = parameter.Default?.Trim() ?? "";
        double Number()
        {
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                throw new IndicatorCompileException($"Valeur par défaut invalide pour {parameter.Name} : « {text} ».", 0, 0, location);
            return value;
        }
        switch (parameter.Type)
        {
            case IndicatorParameterType.Integer or IndicatorParameterType.Float or IndicatorParameterType.Timeframe:
                return Register(new ConstantNode(Number()));
            case IndicatorParameterType.Timestamp:
                if (text.Length == 0) return Register(new ConstantNode(double.NaN));
                if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant))
                    throw new IndicatorCompileException($"Horodatage invalide pour {parameter.Name} : « {text} ».", 0, 0, location);
                return Register(new ConstantNode(instant.ToUnixTimeMilliseconds() / 1000d));
            case IndicatorParameterType.Boolean:
                if (!bool.TryParse(text, out bool flag))
                    throw new IndicatorCompileException($"{parameter.Name} vaut true ou false.", 0, 0, location);
                return Register(new ConstantNode(flag ? 1 : 0, IndicatorValueKind.Bool));
            case IndicatorParameterType.Enum:
                int index = (parameter.Choices ?? []).ToList().FindIndex(c => string.Equals(c, text, StringComparison.OrdinalIgnoreCase));
                if (index < 0)
                    throw new IndicatorCompileException($"« {text} » n'est pas un choix de {parameter.Name}.", 0, 0, location);
                return Register(new ConstantNode(index));
            case IndicatorParameterType.Session or IndicatorParameterType.ResetPeriod:
                if (Enum.TryParse<IndicatorResetPeriod>(text, true, out var period) && Enum.IsDefined(period) &&
                    (parameter.Type == IndicatorParameterType.ResetPeriod || period is IndicatorResetPeriod.Session or IndicatorResetPeriod.Rth))
                    return Register(new ConstantNode((int)period, IndicatorValueKind.Reset));
                throw new IndicatorCompileException($"Période invalide pour {parameter.Name} : « {text} ».", 0, 0, location);
            default:
                var node = CompileText(text, scope, location);
                if (node.Kind is not (IndicatorValueKind.Number or IndicatorValueKind.Bool))
                    throw new IndicatorCompileException($"{parameter.Name} attend une série numérique.", 0, 0, location);
                return node;
        }
    }

    // ----- Expressions ------------------------------------------------------------------------

    private IndicatorNode Compile(IndicatorAst ast, Scope scope, string location)
    {
        switch (ast)
        {
            case IndicatorNumberAst number:
                return Register(new ConstantNode(number.Value));
            case IndicatorNameAst name:
                return Name(name.Name, ast, scope, location);
            case IndicatorCallAst call:
                return Call(call, scope, location);
            case IndicatorMemberAst member:
                return Member(member, scope, location);
            case IndicatorUnaryAst unary:
            {
                var operand = Compile(unary.Operand, scope, location);
                if (unary.Operator == "not")
                    return Pure(new UnaryNode(UnaryOperation.Not, Logical(operand, unary.Operand, location)) { Kind = IndicatorValueKind.Bool }, ast, location, operand);
                return Pure(new UnaryNode(UnaryOperation.Negate, Numeric(operand, unary.Operand, location)), ast, location, operand);
            }
            case IndicatorBinaryAst binary:
                return Binary(binary, scope, location);
            default:
                throw Error("Expression non prise en charge.", ast, location);
        }
    }

    private IndicatorNode Binary(IndicatorBinaryAst binary, Scope scope, string location)
    {
        var left = Compile(binary.Left, scope, location);
        var right = Compile(binary.Right, scope, location);
        switch (binary.Operator)
        {
            case "and" or "or":
                return Pure(new BinaryNode(binary.Operator == "and" ? BinaryOperation.And : BinaryOperation.Or,
                    Logical(left, binary.Left, location), Logical(right, binary.Right, location)) { Kind = IndicatorValueKind.Bool },
                    binary, location, left, right);
            case "==" or "!=":
            {
                bool sides = left.Kind == IndicatorValueKind.Side || right.Kind == IndicatorValueKind.Side;
                if (sides && left.Kind != right.Kind)
                    throw Error("Comparez Side avec Buy, Sell ou Unknown.", binary, location);
                if (!sides)
                {
                    Numeric(left, binary.Left, location);
                    Numeric(right, binary.Right, location);
                }
                return Pure(new BinaryNode(binary.Operator == "==" ? BinaryOperation.Equal : BinaryOperation.NotEqual, left, right)
                    { Kind = IndicatorValueKind.Bool }, binary, location, left, right);
            }
            case "<" or ">" or "<=" or ">=":
                return Pure(new BinaryNode(binary.Operator switch
                {
                    "<" => BinaryOperation.Less,
                    ">" => BinaryOperation.Greater,
                    "<=" => BinaryOperation.LessOrEqual,
                    _ => BinaryOperation.GreaterOrEqual
                }, Numeric(left, binary.Left, location), Numeric(right, binary.Right, location)) { Kind = IndicatorValueKind.Bool },
                    binary, location, left, right);
            default:
                var operation = binary.Operator switch
                {
                    "+" => BinaryOperation.Add,
                    "-" => BinaryOperation.Subtract,
                    "*" => BinaryOperation.Multiply,
                    "/" => BinaryOperation.Divide,
                    "%" => BinaryOperation.Modulo,
                    _ => throw Error($"Opérateur inconnu « {binary.Operator} ».", binary, location)
                };
                return Pure(new BinaryNode(operation, Numeric(left, binary.Left, location), Numeric(right, binary.Right, location)),
                    binary, location, left, right);
        }
    }

    private static IndicatorNode Numeric(IndicatorNode node, IndicatorAst at, string location) => node.Kind switch
    {
        IndicatorValueKind.Number or IndicatorValueKind.Bool => node,
        IndicatorValueKind.Ohlc => throw Error("Série OHLC : lisez une composante (.Open, .High, .Low ou .Close).", at, location),
        IndicatorValueKind.Side => throw Error("Side se compare à Buy, Sell ou Unknown ; il n'est pas numérique.", at, location),
        _ => throw Error("Une période (Session, Day…) s'utilise comme réinitialisation, pas comme nombre.", at, location)
    };

    private static IndicatorNode Logical(IndicatorNode node, IndicatorAst at, string location) => Numeric(node, at, location);

    private IndicatorNode Name(string name, IndicatorAst at, Scope scope, string location)
    {
        if (scope.Statements.ContainsKey(name)) return Variable(scope, name, at);
        if (scope.Preset.Parameters.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            return Parameter(scope, name);
        foreach (var parameter in scope.Preset.Parameters.Where(p => p.Type == IndicatorParameterType.Enum))
        {
            int index = (parameter.Choices ?? []).ToList().FindIndex(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) return Register(new ConstantNode(index));
        }
        if (IndicatorCatalog.Find(name) is { } entry)
        {
            switch (entry.Kind)
            {
                case IndicatorCatalogKind.Constant:
                    return Register(Constant(entry.Name));
                case IndicatorCatalogKind.Data:
                    return Intern(new FieldNode(Enum.Parse<IndicatorField>(entry.Name, true)));
                case IndicatorCatalogKind.Function:
                    throw Error($"« {entry.Name} » est une fonction : ajoutez ses arguments, par exemple {entry.Example}.", at, location);
            }
        }
        if (_findPreset(name) is { } preset)
            return PresetOutput(preset, [], null, scope, at, location);
        throw Error($"Référence inconnue « {name} ».", at, location);
    }

    private static ConstantNode Constant(string name) => name.ToLowerInvariant() switch
    {
        "na" or "invalid" => new ConstantNode(double.NaN),
        "true" => new ConstantNode(1, IndicatorValueKind.Bool),
        "false" => new ConstantNode(0, IndicatorValueKind.Bool),
        "buy" => new ConstantNode((double)MarketData.Core.Trades.TradeSide.Buy, IndicatorValueKind.Side),
        "sell" => new ConstantNode((double)MarketData.Core.Trades.TradeSide.Sell, IndicatorValueKind.Side),
        "unknown" => new ConstantNode((double)MarketData.Core.Trades.TradeSide.Unknown, IndicatorValueKind.Side),
        _ => new ConstantNode((int)Enum.Parse<IndicatorResetPeriod>(name, true), IndicatorValueKind.Reset)
    };

    private IndicatorNode Member(IndicatorMemberAst member, Scope scope, string location)
    {
        IndicatorPresetDefinition? preset = member.Target switch
        {
            IndicatorCallAst call when IndicatorCatalog.Find(call.Name) == null => _findPreset(call.Name),
            IndicatorNameAst name when !scope.Statements.ContainsKey(name.Name) &&
                                       !scope.Preset.Parameters.Any(p => string.Equals(p.Name, name.Name, StringComparison.OrdinalIgnoreCase)) &&
                                       IndicatorCatalog.Find(name.Name) == null => _findPreset(name.Name),
            _ => null
        };
        if (preset != null)
        {
            var arguments = member.Target is IndicatorCallAst c ? c.Arguments : [];
            return PresetOutput(preset, arguments, member.Member, scope, member, location);
        }
        var target = Compile(member.Target, scope, location);
        if (target is OhlcAggregateNode ohlc && Enum.TryParse<OhlcComponent>(member.Member, true, out var component) &&
            Enum.IsDefined(component))
            return Intern(new OhlcComponentNode(ohlc, component) { Frequency = IndicatorFrequency.Bar }, ohlc);
        throw Error(target.Kind == IndicatorValueKind.Ohlc
            ? "Composante OHLC attendue : .Open, .High, .Low ou .Close."
            : $"« .{member.Member} » ne s'applique qu'à une sortie de preset ou à une série OHLC.", member, location);
    }

    private IndicatorNode PresetOutput(IndicatorPresetDefinition preset, IReadOnlyList<IndicatorAst> arguments, string? output,
        Scope caller, IndicatorAst at, string location)
    {
        if (arguments.Count > preset.Parameters.Count)
            throw Error($"{preset.Name} attend au plus {preset.Parameters.Count} argument{(preset.Parameters.Count > 1 ? "s" : "")}.", at, location);
        var values = arguments.Select(a => (IndicatorNode?)Compile(a, caller, location)).ToArray();
        string key = preset.Id.ToString("N") + "(" + string.Join(",", values.Select(v => v is null ? "_" : Serial(v).ToString(CultureInfo.InvariantCulture))) + ")";
        if (_presetStack.Contains(preset.Id))
            throw Error($"Dépendance circulaire entre presets : {preset.Name} s'utilise lui-même.", at, location);
        if (!_instances.TryGetValue(key, out var instance))
        {
            _presetStack.Add(preset.Id);
            try
            {
                instance = new Instance(CreateScope(preset, values, location, at));
                // Validate the arguments against the declared types and limits.
                foreach (var parameter in preset.Parameters) Parameter(instance.Scope, parameter.Name);
            }
            catch (IndicatorCompileException exception)
            {
                throw Error($"{preset.Name} : {exception.Message}", at, location);
            }
            finally { _presetStack.Remove(preset.Id); }
            _instances[key] = instance;
        }
        var definition = output == null
            ? preset.PrimaryOutput ?? throw Error($"{preset.Name} ne renvoie aucune série.", at, location)
            : preset.Outputs.FirstOrDefault(o => string.Equals(o.Name, output, StringComparison.OrdinalIgnoreCase))
              ?? throw Error($"{preset.Name} n'a pas de sortie « {output} » ({string.Join(", ", preset.Outputs.Select(o => o.Name))}).", at, location);
        if (instance.Outputs.TryGetValue(definition.Name, out var node)) return node;
        _presetStack.Add(preset.Id);
        try
        {
            node = CompileText(definition.Expression, instance.Scope, "output:" + definition.Name);
            if (definition.Kind == IndicatorPlotKind.Candlestick && node.Kind != IndicatorValueKind.Ohlc)
                throw new IndicatorCompileException("Sortie Candlestick sans série OHLC.", 0, 0, "output:" + definition.Name);
        }
        catch (IndicatorCompileException exception)
        {
            throw Error($"{preset.Name} : {exception.Message}", at, location);
        }
        finally { _presetStack.Remove(preset.Id); }
        return instance.Outputs[definition.Name] = node;
    }

    private IndicatorNode Call(IndicatorCallAst call, Scope scope, string location)
    {
        var entry = IndicatorCatalog.Find(call.Name);
        if (entry is not { Kind: IndicatorCatalogKind.Function })
        {
            if (_findPreset(call.Name) is { } preset)
                return PresetOutput(preset, call.Arguments, null, scope, call, location);
            if (entry != null)
                throw Error($"« {entry.Name} » n'est pas une fonction.", call, location);
            throw Error($"Fonction ou preset inconnu « {call.Name} ».", new IndicatorNameAst(call.Name, call.Start, call.NameEnd), location);
        }
        int count = call.Arguments.Count;
        if (count < entry.MinimumArguments || count > entry.MaximumArguments)
            throw Error(entry.MinimumArguments == entry.MaximumArguments
                ? $"{entry.Name} attend {entry.MaximumArguments} argument{(entry.MaximumArguments > 1 ? "s" : "")} : {entry.Signature}."
                : $"{entry.Name} attend de {entry.MinimumArguments} à {entry.MaximumArguments} arguments : {entry.Signature}.", call, location);
        string name = entry.Name.ToUpperInvariant();

        // Arguments compiled on demand: PREV reads its first argument from the history only.
        IndicatorNode Arg(int index) => Compile(call.Arguments[index], scope, location);
        IndicatorNode Num(int index) => Numeric(Arg(index), call.Arguments[index], location);
        IndicatorNode Optional(int index, double fallback) => index < count ? Num(index) : Register(new ConstantNode(fallback));
        int Length(int index, int minimum, int fallback = -1)
        {
            if (index >= count) return fallback;
            var node = Arg(index);
            if (node is not ConstantNode { Kind: IndicatorValueKind.Number } constant || !double.IsFinite(constant.Value) ||
                constant.Value != Math.Floor(constant.Value) || constant.Value < minimum || constant.Value > 1_000_000)
                throw Error($"La période de {entry.Name} doit être un entier constant supérieur ou égal à {minimum}.", call.Arguments[index], location);
            return (int)constant.Value;
        }

        switch (name)
        {
            case "ABS" or "SIGN" or "SQRT" or "FLOOR" or "CEIL" or "LOG" or "EXP":
            {
                var x = Num(0);
                var operation = name switch
                {
                    "ABS" => UnaryOperation.Absolute,
                    "SIGN" => UnaryOperation.Sign,
                    "SQRT" => UnaryOperation.SquareRoot,
                    "FLOOR" => UnaryOperation.Floor,
                    "CEIL" => UnaryOperation.Ceiling,
                    "LOG" => UnaryOperation.Log,
                    _ => UnaryOperation.Exp
                };
                return Pure(new UnaryNode(operation, x), call, location, x);
            }
            case "POW" or "MIN" or "MAX" or "MOD":
            {
                var a = Num(0);
                var b = Num(1);
                var operation = name switch
                {
                    "POW" => BinaryOperation.Power,
                    "MIN" => BinaryOperation.Minimum,
                    "MAX" => BinaryOperation.Maximum,
                    _ => BinaryOperation.Modulo
                };
                return Pure(new BinaryNode(operation, a, b), call, location, a, b);
            }
            case "ROUND":
            {
                var x = Num(0);
                var digits = Optional(1, 0);
                return Pure(new BinaryNode(BinaryOperation.Round, x, digits), call, location, x, digits);
            }
            case "CLAMP":
            {
                var x = Num(0);
                var low = Num(1);
                var high = Num(2);
                return Pure(new TernaryNode(TernaryOperation.Clamp, x, low, high), call, location, x, low, high);
            }
            case "IF":
            {
                var condition = Num(0);
                var whenTrue = Arg(1);
                var whenFalse = Arg(2);
                if (whenTrue.Kind != whenFalse.Kind &&
                    !(whenTrue.Kind is IndicatorValueKind.Number or IndicatorValueKind.Bool && whenFalse.Kind is IndicatorValueKind.Number or IndicatorValueKind.Bool))
                    throw Error("Les deux valeurs de IF doivent être du même type.", call, location);
                if (whenTrue.Kind is IndicatorValueKind.Ohlc or IndicatorValueKind.Reset)
                    throw Error("IF choisit entre deux nombres, conditions ou côtés.", call, location);
                var kind = whenTrue.Kind == whenFalse.Kind ? whenTrue.Kind : IndicatorValueKind.Number;
                return Pure(new TernaryNode(TernaryOperation.If, condition, whenTrue, whenFalse) { Kind = kind }, call, location,
                    condition, whenTrue, whenFalse);
            }
            case "AND" or "OR":
            {
                var a = Num(0);
                var b = Num(1);
                return Pure(new BinaryNode(name == "AND" ? BinaryOperation.And : BinaryOperation.Or, a, b) { Kind = IndicatorValueKind.Bool },
                    call, location, a, b);
            }
            case "NOT":
            {
                var a = Num(0);
                return Pure(new UnaryNode(UnaryOperation.Not, a) { Kind = IndicatorValueKind.Bool }, call, location, a);
            }
            case "IS_VALID":
            {
                var x = Arg(0);
                return Pure(new UnaryNode(UnaryOperation.IsValid, x) { Kind = IndicatorValueKind.Bool }, call, location, x);
            }
            case "NZ":
            {
                var x = Num(0);
                var fallback = Optional(1, 0);
                return Pure(new BinaryNode(BinaryOperation.ValueOr, x, fallback), call, location, x, fallback);
            }
            case "SAFE_DIVIDE":
            {
                var a = Num(0);
                var b = Num(1);
                var fallback = Optional(2, double.NaN);
                return Pure(new TernaryNode(TernaryOperation.SafeDivide, a, b, fallback), call, location, a, b, fallback);
            }
            case "PREV":
            {
                int periods = Length(1, 0, 1);
                IndicatorNode source;
                _delayDepth++;
                try { source = Arg(0); }
                finally { _delayDepth--; }
                if (source.Kind is IndicatorValueKind.Ohlc or IndicatorValueKind.Reset)
                    throw Error("PREV s'applique à une série numérique, booléenne ou de côtés.", call.Arguments[0], location);
                if (periods == 0) return source;
                return Stateful(new PreviousNode(source, periods), source, $"prev:{periods}", call, location);
            }
            case "SUM" or "HIGHEST" or "LOWEST" or "COUNT" or "VAR" or "MEDIAN" or "WMA":
            {
                var x = name == "COUNT" ? Arg(0) : Num(0);
                int length = Length(1, 1);
                var operation = name switch
                {
                    "SUM" => WindowOperation.Sum,
                    "HIGHEST" => WindowOperation.Highest,
                    "LOWEST" => WindowOperation.Lowest,
                    "COUNT" => WindowOperation.Count,
                    "VAR" => WindowOperation.Variance,
                    "MEDIAN" => WindowOperation.Median,
                    _ => WindowOperation.WeightedMean
                };
                return Stateful(new WindowNode(operation, x, length), x, $"window:{operation}:{length}", call, location);
            }
            case "AVG":
            {
                var x = Num(0);
                int length = Length(1, 1);
                var sum = Stateful(new WindowNode(WindowOperation.Sum, x, length), x, $"window:Sum:{length}", call, location);
                var divisor = Register(new ConstantNode(length));
                return Pure(new BinaryNode(BinaryOperation.Divide, sum, divisor), call, location, sum, divisor);
            }
            case "CUMSUM" or "CUMCOUNT":
            {
                var x = name == "CUMCOUNT" ? Arg(0) : Num(0);
                var frequency = x.Frequency == IndicatorFrequency.Constant ? IndicatorFrequency.Bar : x.Frequency;
                var reset = count > 1 ? Reset(Arg(1), frequency, call.Arguments[1], location) : Register(new ConstantNode(0, IndicatorValueKind.Bool));
                var node = new CumulativeNode(name == "CUMSUM" ? CumulativeOperation.Sum : CumulativeOperation.Count, x, reset);
                Combine(call, location, x, reset);
                node.Frequency = frequency;
                return Intern(node, x, reset);
            }
            case "NEW_PERIOD":
            {
                var period = Arg(0);
                if (period is not ConstantNode { Kind: IndicatorValueKind.Reset })
                    throw Error("NEW_PERIOD attend une période : Session, Rth, Day, Week, Month, Quarter, Year.", call.Arguments[0], location);
                return Intern(new PeriodStartNode((IndicatorResetPeriod)(int)period.Value, IndicatorFrequency.Bar, _calendar));
            }
            case "AGG_FIRST" or "AGG_LAST" or "AGG_MAX" or "AGG_MIN" or "AGG_SUM" or "AGG_COUNT" or "AGG_OHLC":
            {
                var x = name == "AGG_COUNT" || name == "AGG_FIRST" || name == "AGG_LAST" ? Arg(0) : Num(0);
                if (x.Frequency != IndicatorFrequency.Tick)
                    throw Error($"{entry.Name} agrège une série transactionnelle (Price, Size, Side ou une expression qui en dépend).",
                        call.Arguments[0], location);
                if (x.Kind is IndicatorValueKind.Ohlc or IndicatorValueKind.Reset)
                    throw Error($"{entry.Name} attend une série numérique.", call.Arguments[0], location);
                if (name == "AGG_OHLC")
                {
                    var start = count > 1 ? Num(1) : x;
                    if (start.Frequency is not (IndicatorFrequency.Tick or IndicatorFrequency.Constant))
                        throw Error("La valeur d'ouverture de AGG_OHLC doit être une série transactionnelle.", call.Arguments[1], location);
                    return Intern(new OhlcAggregateNode(x, start), x, start);
                }
                var operation = name switch
                {
                    "AGG_FIRST" => AggregateOperation.First,
                    "AGG_LAST" => AggregateOperation.Last,
                    "AGG_MAX" => AggregateOperation.Maximum,
                    "AGG_MIN" => AggregateOperation.Minimum,
                    "AGG_SUM" => AggregateOperation.Sum,
                    _ => AggregateOperation.Count
                };
                return Intern(new AggregateNode(operation, x), x);
            }
            case "PARAM":
            {
                if (call.Arguments[0] is not IndicatorNameAst parameterName)
                    throw Error("param attend un nom de paramètre : param(period, 14).", call.Arguments[0], location);
                if (scope.Preset.Parameters.Any(p => string.Equals(p.Name, parameterName.Name, StringComparison.OrdinalIgnoreCase)))
                    return Parameter(scope, parameterName.Name);
                var fallback = Arg(1);
                if (fallback is not ConstantNode)
                    throw Error("La valeur par défaut de param doit être constante.", call.Arguments[1], location);
                return fallback;
            }
            default:
                throw Error($"Fonction non prise en charge « {entry.Name} ».", call, location);
        }
    }

    private IndicatorNode Reset(IndicatorNode reset, IndicatorFrequency frequency, IndicatorAst at, string location)
    {
        if (reset is ConstantNode { Kind: IndicatorValueKind.Reset } period)
        {
            var value = (IndicatorResetPeriod)(int)period.Value;
            return value == IndicatorResetPeriod.Never
                ? Register(new ConstantNode(0, IndicatorValueKind.Bool))
                : Intern(new PeriodStartNode(value, frequency, _calendar));
        }
        if (reset.Kind is not (IndicatorValueKind.Bool or IndicatorValueKind.Number))
            throw Error("La réinitialisation est une période (Session, Day…) ou une condition.", at, location);
        if (reset.Frequency != IndicatorFrequency.Constant && reset.Frequency != frequency)
            throw Error("La condition de réinitialisation doit avoir la même fréquence que la série cumulée.", at, location);
        return reset;
    }

    // ----- Node registry ----------------------------------------------------------------------

    private T Register<T>(T node) where T : IndicatorNode
    {
        if (!_serials.ContainsKey(node)) _serials[node] = _serials.Count;
        if (node is ConstantNode && node.Key is { } key)
        {
            if (_interned.TryGetValue(key, out var existing)) return (T)existing;
            _interned[key] = node;
        }
        return node;
    }

    private int Serial(IndicatorNode node)
    {
        if (!_serials.TryGetValue(node, out int serial)) _serials[node] = serial = _serials.Count;
        return serial;
    }

    /// <summary>Returns the existing node with the same structure, or registers this one.</summary>
    private IndicatorNode Intern(IndicatorNode node, params IndicatorNode[] inputs)
    {
        string key = node.Key ?? node.GetType().Name + ":" + Describe(node) + "(" +
            string.Join(",", inputs.Select(i => Serial(i).ToString(CultureInfo.InvariantCulture))) + ")";
        node.Key = key;
        if (_interned.TryGetValue(key, out var existing)) return existing;
        _interned[key] = node;
        Serial(node);
        return node;
    }

    private static string Describe(IndicatorNode node) => node.Signature;

    private static IndicatorFrequency Combine(IndicatorAst at, string location, params IndicatorNode[] inputs)
    {
        bool tick = inputs.Any(i => i.Frequency == IndicatorFrequency.Tick);
        bool bar = inputs.Any(i => i.Frequency == IndicatorFrequency.Bar);
        if (tick && bar)
            throw Error("Fréquences incompatibles : une série transactionnelle (Price, Size, Side…) et une série de bougies. " +
                        "Projetez explicitement la série transactionnelle sur les bougies avec AGG_LAST(…) ou une autre agrégation.", at, location);
        return tick ? IndicatorFrequency.Tick : bar ? IndicatorFrequency.Bar : IndicatorFrequency.Constant;
    }

    /// <summary>Stateless node: folded when its inputs are constants, shared when an identical one exists.</summary>
    private IndicatorNode Pure(IndicatorNode node, IndicatorAst at, string location, params IndicatorNode[] inputs)
    {
        node.Frequency = Combine(at, location, inputs);
        if (inputs.All(i => i is ConstantNode))
        {
            node.Evaluate(_foldContext, true);
            return Register(new ConstantNode(node.Value, node.Kind));
        }
        return Intern(node, inputs);
    }

    private IndicatorNode Stateful(IndicatorNode node, IndicatorNode source, string description, IndicatorAst at, string location)
    {
        node.Frequency = source.Frequency == IndicatorFrequency.Constant ? IndicatorFrequency.Bar : source.Frequency;
        node.Key = $"{description}({Serial(source)})";
        if (source is SlotNode) node.Key = null;
        return node.Key == null ? Register(node) : Intern(node, source);
    }

    // ----- Program ----------------------------------------------------------------------------

    private static IndicatorProgram Assemble(IReadOnlyList<IndicatorProgramOutput> outputs)
    {
        // Every node reachable from the outputs, through current and delayed inputs.
        var all = new List<IndicatorNode>();
        var seen = new HashSet<IndicatorNode>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<IndicatorNode>(outputs.SelectMany(o => new[] { o.Node, o.FillTo, o.Condition }).OfType<IndicatorNode>());
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!seen.Add(node)) continue;
            all.Add(node);
            foreach (var input in node.Inputs.Concat(node.DelayedInputs)) stack.Push(input);
        }

        // Frequencies settle once recursive variables are known (their placeholders start as constants).
        bool changed;
        do
        {
            changed = false;
            foreach (var node in all)
            {
                if (node is ConstantNode or FieldNode or PeriodStartNode or AggregateNode) continue;
                var inputs = node.Inputs.Concat(node.DelayedInputs).Select(i => i.Frequency).ToArray();
                bool tick = inputs.Contains(IndicatorFrequency.Tick), bar = inputs.Contains(IndicatorFrequency.Bar);
                if (tick && bar)
                    throw new IndicatorCompileException(
                        "Fréquences incompatibles dans une définition récursive : projetez la série transactionnelle avec AGG_LAST(…).", 0, 0, "script");
                var frequency = tick ? IndicatorFrequency.Tick : bar ? IndicatorFrequency.Bar : IndicatorFrequency.Constant;
                if (frequency == IndicatorFrequency.Constant && !node.IsPure) frequency = IndicatorFrequency.Bar;
                if (frequency > node.Frequency || (node.Frequency == IndicatorFrequency.Constant && frequency != IndicatorFrequency.Constant))
                {
                    node.Frequency = frequency;
                    changed = true;
                }
            }
        }
        while (changed);
        foreach (var node in all.Where(n => n is not ConstantNode && n.Frequency == IndicatorFrequency.Constant))
            node.Frequency = IndicatorFrequency.Bar;

        // Evaluation order: inputs first; delayed inputs are read from the history and may close a cycle.
        var order = new List<IndicatorNode>(all.Count);
        var state = new Dictionary<IndicatorNode, int>(ReferenceEqualityComparer.Instance);
        void Visit(IndicatorNode root)
        {
            var work = new Stack<(IndicatorNode Node, IEnumerator<IndicatorNode> Inputs)>();
            if (state.GetValueOrDefault(root) != 0) return;
            state[root] = 1;
            work.Push((root, root.Inputs.GetEnumerator()));
            while (work.Count > 0)
            {
                var (node, inputs) = work.Peek();
                if (inputs.MoveNext())
                {
                    var input = inputs.Current;
                    int mark = state.GetValueOrDefault(input);
                    if (mark == 1)
                        throw new IndicatorCompileException(
                            "Dépendance circulaire : une valeur dépend d'elle-même sans passer par PREV.", 0, 0, "script");
                    if (mark == 0)
                    {
                        state[input] = 1;
                        work.Push((input, input.Inputs.GetEnumerator()));
                    }
                    continue;
                }
                work.Pop();
                state[node] = 2;
                order.Add(node);
            }
        }
        foreach (var node in all) Visit(node);

        var fields = all.OfType<FieldNode>().Select(f => f.Field).ToHashSet();
        return new IndicatorProgram
        {
            TickNodes = order.Where(n => n is not ConstantNode && n.Frequency == IndicatorFrequency.Tick).ToArray(),
            BarNodes = order.Where(n => n is not ConstantNode && n.Frequency == IndicatorFrequency.Bar).ToArray(),
            Aggregators = order.OfType<AggregateNode>().ToArray(),
            Outputs = outputs,
            ReadsTrades = all.Any(n => n is AggregateNode) || fields.Any(f => f is >= IndicatorField.BuyVolume and <= IndicatorField.PriceSquaredVolume
                or IndicatorField.Price or IndicatorField.Size or IndicatorField.Side),
            ReadsSide = fields.Any(f => f is IndicatorField.Side or IndicatorField.BuyVolume or IndicatorField.SellVolume or IndicatorField.UnknownVolume)
        };
    }
}
