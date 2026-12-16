using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using static BacktestApp.Controls.PatternTermKind;

namespace BacktestApp.Controls;

internal enum PatternExpressionTokenKind
{
    Number, Percent, Operator, OpenParen, CloseParen, Comma, Function, Anchor, Price, Preset,
    Parameter, Tracking, Unknown, Error,
    // Used by the Indicator Preset scripts only.
    Variable, Keyword, Comment
}

/// <summary>
/// Text services of an expression language, as needed by the shared editor field
/// (<see cref="Views.ExpressionTextEditor"/>): highlighting tokens and input suggestions.
/// </summary>
internal interface IExpressionLanguage
{
    IReadOnlyList<PatternExpressionToken> Tokenize(string text);

    IReadOnlyList<PatternExpressionCompletion> Complete(string text, int caret);
}

/// <summary>One lexical unit of an expression, with its span in the text.</summary>
internal readonly record struct PatternExpressionToken(PatternExpressionTokenKind Kind, int Start, int Length, string Text)
{
    internal int End => Start + Length;
}

/// <summary>A non-blocking problem found in an expression, located in the text.</summary>
internal sealed record PatternExpressionDiagnostic(string Message, int Start, int Length);

/// <summary>Result of reading an expression: the term, or the first diagnostic.</summary>
internal sealed record PatternExpressionParseResult(PatternTerm? Term, PatternExpressionDiagnostic? Diagnostic)
{
    internal bool Succeeded => Term != null;
}

/// <summary>An input suggestion replacing <see cref="Length"/> characters from <see cref="Start"/>.</summary>
internal sealed record PatternExpressionCompletion(string Label, string Insert, int Start, int Length, string Detail);

/// <summary>
/// Editing layer between the text of an expression and the existing <see cref="PatternTerm"/> tree.
/// It only formats and reads the structure: values are always computed by
/// <see cref="PatternPreviewEvaluator"/>. <see cref="Format"/> followed by <see cref="Parse"/> returns
/// the same tree, including explicit <see cref="Group"/> nodes, so an unchanged text never alters a preset.
/// </summary>
/// <remarks>
/// Syntax: <c>N.High</c>, <c>N-2.Body</c> (anchored at N), <c>E-1.Low</c> (anchored at the input candle,
/// <c>Low</c> alone for E), presets by name or <c>[any name]</c>, <c>+ - * /</c>, <c>30%</c>, unary
/// minus, <c>abs sign min max avg</c> and <c>param(name, default)</c>.
/// </remarks>
internal sealed class PatternExpressionSyntax : IExpressionLanguage
{
    internal static readonly PatternTermKind[] PriceKinds = [Open, High, Low, Close];
    internal static readonly string[] Functions = ["abs", "sign", "min", "max", "avg", "param"];
    private static readonly PatternTermKind[] TrackingKinds =
        Enum.GetValues<PatternTermKind>().Where(k => k >= RectangleTop).ToArray();

    private readonly Func<Guid, string?> _nameOf;
    private readonly Func<string, Guid?> _idOf;
    private readonly Func<IEnumerable<string>> _names;

    internal PatternExpressionSyntax(PatternPresetLibrary library)
        : this(id => library.Items.FirstOrDefault(p => p.Id == id)?.Name,
            name => library.Items.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))?.Id,
            () => library.Items.Select(p => p.Name))
    {
    }

    internal PatternExpressionSyntax(Func<Guid, string?> nameOf, Func<string, Guid?> idOf, Func<IEnumerable<string>> names)
    {
        _nameOf = nameOf;
        _idOf = idOf;
        _names = names;
    }

    // ----- Formatting -------------------------------------------------------------------------

    private enum Side { Top, Left, Right, Negate }

    private static int Precedence(PatternTerm term) => term.Kind switch
    {
        Add or Subtract => 1,
        Multiply or Divide => 2,
        Negate => 3,
        Constant when term.Value < 0 => 3,
        Percent when term.Value < 0 => 3,
        _ => 4
    };

    // True when the text needs parentheses around this child to keep exactly this tree.
    private static bool Needs(PatternTerm? parent, Side side, PatternTerm child) => side switch
    {
        Side.Negate => Precedence(child) < 3 || child.Kind is Constant or Percent,
        Side.Left => Precedence(child) < Precedence(parent!),
        Side.Right => Precedence(child) <= Precedence(parent!),
        _ => false
    };

    internal string Format(PatternTerm term) => Write(term, null, Side.Top);

    private string Write(PatternTerm term, PatternTerm? parent, Side side)
    {
        int groups = 0;
        var core = term;
        while (core.Kind == Group && core.Left != null)
        {
            groups++;
            core = core.Left;
        }
        int layers = groups + (Needs(parent, side, core) ? 1 : 0);
        return new string('(', layers) + Body(core) + new string(')', layers);
    }

    private string Body(PatternTerm term)
    {
        string Child(PatternTerm child, Side position) => Write(child, term, position);
        return term.Kind switch
        {
            Open or High or Low or Close => Prefix(term) + term.Kind,
            Preset => Prefix(term) + Name(term.Reference),
            Constant => Number(term.Value),
            Percent => Number(term.Value) + "%",
            Parameter => $"param({Quote(term.ParameterName)}, {Number(term.Value)})",
            Negate => "-" + Child(term.Left!, Side.Negate),
            Add => $"{Child(term.Left!, Side.Left)} + {Child(term.Right!, Side.Right)}",
            Subtract => $"{Child(term.Left!, Side.Left)} - {Child(term.Right!, Side.Right)}",
            Multiply => $"{Child(term.Left!, Side.Left)} * {Child(term.Right!, Side.Right)}",
            Divide => $"{Child(term.Left!, Side.Left)} / {Child(term.Right!, Side.Right)}",
            Absolute => $"abs({Format(term.Left!)})",
            Sign => $"sign({Format(term.Left!)})",
            Minimum => $"min({Format(term.Left!)}, {Format(term.Right!)})",
            Maximum => $"max({Format(term.Left!)}, {Format(term.Right!)})",
            Average => $"avg({Format(term.Left!)}, {Format(term.Right!)})",
            >= RectangleTop => term.Kind.ToString(),
            _ => throw new InvalidOperationException("Opération inconnue.")
        };
    }

    /// <summary>Reference prefix such as <c>N-2.</c>; empty for the input candle itself.</summary>
    internal static string Prefix(bool fromN, int offset) =>
        !fromN && offset == 0 ? "" : (fromN ? "N" : "E") + (offset == 0 ? "" : $"-{offset}") + ".";

    private static string Prefix(PatternTerm term) => Prefix(term.FromN, term.Offset);

    private string Name(Guid? id) =>
        Quote(id is Guid value ? _nameOf(value) ?? throw new InvalidOperationException("Preset référencé introuvable.")
            : throw new InvalidOperationException("Choisissez un preset."));

    /// <summary>Writes a name as a bare identifier when possible, otherwise between brackets.</summary>
    internal static string Quote(string name) =>
        IsIdentifier(name) && !IsReserved(name) ? name : "[" + name.Replace("]", "]]") + "]";

    internal static string Number(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static bool IsIdentifier(string text) =>
        text.Length > 0 && (char.IsLetter(text[0]) || text[0] == '_') && text.All(c => char.IsLetterOrDigit(c) || c == '_');

    private static bool IsReserved(string name) =>
        // Function names stay usable: a function is only recognised before an opening parenthesis.
        name.Equals("N", StringComparison.OrdinalIgnoreCase) || name.Equals("E", StringComparison.OrdinalIgnoreCase) ||
        PriceKinds.Concat(TrackingKinds).Any(k => k.ToString().Equals(name, StringComparison.OrdinalIgnoreCase));

    // ----- Lexing -----------------------------------------------------------------------------

    /// <summary>Splits the text into tokens; unknown characters produce <see cref="PatternExpressionTokenKind.Error"/>.</summary>
    internal IReadOnlyList<PatternExpressionToken> Tokenize(string text)
    {
        var tokens = new List<PatternExpressionToken>();
        int i = 0;
        void Add(PatternExpressionTokenKind kind, int start, int end) =>
            tokens.Add(new(kind, start, end - start, text[start..end]));
        while (i < text.Length)
        {
            char c = text[i];
            int start = i;
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }
            if (char.IsDigit(c) || (c == '.' && i + 1 < text.Length && char.IsDigit(text[i + 1])))
            {
                while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '.')) i++;
                if (i < text.Length && text[i] == '%')
                    Add(PatternExpressionTokenKind.Percent, start, ++i);
                else
                    Add(PatternExpressionTokenKind.Number, start, i);
                continue;
            }
            if (c == '[')
            {
                i++;
                while (i < text.Length && !(text[i] == ']' && (i + 1 >= text.Length || text[i + 1] != ']')))
                    i += text[i] == ']' ? 2 : 1;
                bool closed = i < text.Length;
                if (closed) i++;
                Add(closed ? PatternExpressionTokenKind.Preset : PatternExpressionTokenKind.Error, start, i);
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                string word = text[start..i];
                if ((word is "N" or "E" or "n" or "e") && TryAnchorEnd(text, i, out int end))
                {
                    i = end;
                    Add(PatternExpressionTokenKind.Anchor, start, i);
                    continue;
                }
                bool parameter = tokens.Count >= 2 && tokens[^1].Kind == PatternExpressionTokenKind.OpenParen &&
                    tokens[^2] is { Kind: PatternExpressionTokenKind.Function } call &&
                    call.Text.Equals("param", StringComparison.OrdinalIgnoreCase);
                Add(parameter ? PatternExpressionTokenKind.Parameter : Classify(word, NextNonSpace(text, i) == '('), start, i);
                continue;
            }
            i++;
            var kind = c switch
            {
                '+' or '-' or '*' or '/' or '×' or '÷' or '−' => PatternExpressionTokenKind.Operator,
                '(' => PatternExpressionTokenKind.OpenParen,
                ')' => PatternExpressionTokenKind.CloseParen,
                ',' or ';' => PatternExpressionTokenKind.Comma,
                _ => PatternExpressionTokenKind.Error
            };
            Add(kind, start, i);
        }
        return tokens;
    }

    private static char NextNonSpace(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
        return index < text.Length ? text[index] : '\0';
    }

    // N. / N-12. are anchors only when written without spaces, so "N - 1" never becomes a reference.
    private static bool TryAnchorEnd(string text, int index, out int end)
    {
        end = index;
        if (index < text.Length && text[index] == '-')
        {
            int digits = index + 1;
            while (digits < text.Length && char.IsDigit(text[digits])) digits++;
            if (digits == index + 1 || digits >= text.Length || text[digits] != '.') return false;
            end = digits + 1;
            return true;
        }
        if (index < text.Length && text[index] == '.')
        {
            end = index + 1;
            return true;
        }
        return false;
    }

    private PatternExpressionTokenKind Classify(string word, bool call)
    {
        if (call && Functions.Contains(word, StringComparer.OrdinalIgnoreCase)) return PatternExpressionTokenKind.Function;
        if (PriceKinds.Any(k => k.ToString().Equals(word, StringComparison.OrdinalIgnoreCase)))
            return PatternExpressionTokenKind.Price;
        if (TrackingKinds.Any(k => k.ToString().Equals(word, StringComparison.OrdinalIgnoreCase)))
            return PatternExpressionTokenKind.Tracking;
        return _idOf(word) != null ? PatternExpressionTokenKind.Preset : PatternExpressionTokenKind.Unknown;
    }

    // ----- Parsing ----------------------------------------------------------------------------

    private sealed class ParseException(PatternExpressionDiagnostic diagnostic) : Exception(diagnostic.Message)
    {
        internal PatternExpressionDiagnostic Diagnostic { get; } = diagnostic;
    }

    // Parenthesised text keeps its own marker until its parent is known.
    private sealed record Node(PatternTerm Term, int Parens);

    /// <summary>Reads a text into the existing term structure, or reports the first problem.</summary>
    internal PatternExpressionParseResult Parse(string text)
    {
        text ??= "";
        var tokens = Tokenize(text);
        int index = 0;

        PatternExpressionDiagnostic At(PatternExpressionToken token, string message) => new(message, token.Start, Math.Max(1, token.Length));
        PatternExpressionDiagnostic AtEnd(string message) => new(message, text.TrimEnd().Length, 0);
        PatternExpressionToken? Peek() => index < tokens.Count ? tokens[index] : null;
        bool IsOperator(string symbols) => Peek() is { Kind: PatternExpressionTokenKind.Operator } t && symbols.Contains(t.Text);
        PatternExpressionToken Expect(PatternExpressionTokenKind kind, string message)
        {
            if (Peek() is { } token && token.Kind == kind)
            {
                index++;
                return token;
            }
            throw new ParseException(Peek() is { } found ? At(found, message) : AtEnd(message));
        }

        Node Additive()
        {
            var left = Multiplicative();
            while (IsOperator("+-−"))
            {
                var kind = tokens[index++].Text == "+" ? Add : Subtract;
                left = Binary(kind, left, Multiplicative());
            }
            return left;
        }

        Node Multiplicative()
        {
            var left = Unary();
            while (IsOperator("*/×÷"))
            {
                var kind = tokens[index++].Text is "*" or "×" ? Multiply : Divide;
                left = Binary(kind, left, Unary());
            }
            return left;
        }

        Node Unary()
        {
            if (!IsOperator("-−")) return Primary();
            index++;
            if (Peek() is { Kind: PatternExpressionTokenKind.Number or PatternExpressionTokenKind.Percent } literal)
            {
                index++;
                return new(Literal(literal, -1), 0);
            }
            var operand = Unary();
            return new(new PatternTerm(Negate, Resolve(operand, null, Side.Negate)), 0);
        }

        Node Primary()
        {
            var token = Peek() ?? throw new ParseException(AtEnd("Expression incomplète : opérande attendu."));
            index++;
            switch (token.Kind)
            {
                case PatternExpressionTokenKind.Number:
                case PatternExpressionTokenKind.Percent:
                    return new(Literal(token, 1), 0);
                case PatternExpressionTokenKind.OpenParen:
                    if (Peek() is { Kind: PatternExpressionTokenKind.CloseParen } empty)
                        throw new ParseException(At(empty, "Parenthèses vides."));
                    var inner = Additive();
                    Expect(PatternExpressionTokenKind.CloseParen, "Parenthèse fermante manquante.");
                    return inner with { Parens = inner.Parens + 1 };
                case PatternExpressionTokenKind.Function:
                    return new(Call(token), 0);
                case PatternExpressionTokenKind.Anchor:
                    return new(Reference(token, Peek() ?? throw new ParseException(
                        AtEnd($"Caractéristique attendue après {token.Text}")), anchored: true), 0);
                case PatternExpressionTokenKind.Price:
                case PatternExpressionTokenKind.Preset:
                case PatternExpressionTokenKind.Tracking:
                case PatternExpressionTokenKind.Unknown:
                    index--;
                    return new(Reference(null, token, anchored: false), 0);
                case PatternExpressionTokenKind.Operator:
                    throw new ParseException(At(token, $"Opérande attendu avant « {token.Text} »."));
                case PatternExpressionTokenKind.CloseParen:
                    throw new ParseException(At(token, "Parenthèse fermante sans ouverture."));
                default:
                    throw new ParseException(At(token, $"Symbole non pris en charge « {token.Text} »."));
            }
        }

        PatternTerm Reference(PatternExpressionToken? anchor, PatternExpressionToken name, bool anchored)
        {
            index++;
            bool fromN = anchor is { } a && char.ToUpperInvariant(a.Text[0]) == 'N';
            int offset = 0;
            if (anchor is { } prefix && prefix.Text.Length > 2 &&
                !int.TryParse(prefix.Text[2..^1], NumberStyles.None, CultureInfo.InvariantCulture, out offset))
                throw new ParseException(At(prefix, "Décalage de bougie trop grand."));
            switch (name.Kind)
            {
                case PatternExpressionTokenKind.Price:
                    return new(PriceKinds.Single(k => k.ToString().Equals(name.Text, StringComparison.OrdinalIgnoreCase)),
                        FromN: fromN, Offset: offset);
                case PatternExpressionTokenKind.Preset:
                    string presetName = name.Text.StartsWith('[') ? name.Text[1..^1].Replace("]]", "]") : name.Text;
                    var id = _idOf(presetName) ?? throw new ParseException(At(name, $"Preset inexistant « {presetName} »."));
                    return new(Preset, Reference: id, FromN: fromN, Offset: offset);
                case PatternExpressionTokenKind.Tracking when !anchored:
                    return new(TrackingKinds.Single(k => k.ToString().Equals(name.Text, StringComparison.OrdinalIgnoreCase)));
                case PatternExpressionTokenKind.Tracking:
                    throw new ParseException(At(name, "Un niveau de rectangle ne se décale pas."));
                case PatternExpressionTokenKind.Unknown:
                    throw new ParseException(At(name, $"Référence inconnue « {name.Text} »."));
                default:
                    throw new ParseException(At(name, anchored
                        ? $"Caractéristique attendue après {anchor!.Value.Text}"
                        : $"Opérande attendu à la place de « {name.Text} »."));
            }
        }

        PatternTerm Call(PatternExpressionToken function)
        {
            string name = function.Text.ToLowerInvariant();
            Expect(PatternExpressionTokenKind.OpenParen, $"Parenthèse ouvrante attendue après {name}.");
            if (name == "param")
            {
                var label = Peek() is { Kind: not (PatternExpressionTokenKind.Comma or PatternExpressionTokenKind.CloseParen) } t
                    ? t : throw new ParseException(Peek() is { } p ? At(p, "Nom de paramètre attendu.") : AtEnd("Nom de paramètre attendu."));
                index++;
                string parameter = label.Text.StartsWith('[') ? label.Text[1..^1].Replace("]]", "]") : label.Text;
                if (!label.Text.StartsWith('[') && !IsIdentifier(parameter))
                    throw new ParseException(At(label, "Nom de paramètre invalide."));
                Expect(PatternExpressionTokenKind.Comma, "Valeur par défaut attendue : param(nom, valeur).");
                bool negative = IsOperator("-−");
                if (negative) index++;
                var value = Expect(PatternExpressionTokenKind.Number, "Valeur numérique attendue.");
                Expect(PatternExpressionTokenKind.CloseParen, "Parenthèse fermante manquante.");
                return new(Parameter, Value: ReadNumber(value) * (negative ? -1 : 1), ParameterName: parameter);
            }
            var arguments = new List<PatternTerm> { Resolve(Additive(), null, Side.Top) };
            while (Peek() is { Kind: PatternExpressionTokenKind.Comma })
            {
                index++;
                arguments.Add(Resolve(Additive(), null, Side.Top));
            }
            var close = Expect(PatternExpressionTokenKind.CloseParen, "Parenthèse fermante manquante.");
            var kind = name switch
            {
                "abs" => Absolute,
                "sign" => Sign,
                "min" => Minimum,
                "max" => Maximum,
                _ => Average
            };
            int arity = PatternTerm.Arity(kind);
            if (arguments.Count != arity)
                throw new ParseException(new($"{name} attend {arity} argument{(arity > 1 ? "s" : "")}.",
                    function.Start, close.End - function.Start));
            return new(kind, arguments[0], arity == 2 ? arguments[1] : null);
        }

        PatternTerm Literal(PatternExpressionToken token, int sign)
        {
            bool percent = token.Kind == PatternExpressionTokenKind.Percent;
            decimal value = ReadNumber(percent ? token with { Text = token.Text[..^1] } : token) * sign;
            return percent ? new(Percent, Value: value) : new(Constant, Value: value);
        }

        decimal ReadNumber(PatternExpressionToken token)
        {
            string digits = token.Text.TrimEnd('%');
            return decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value)
                ? value : throw new ParseException(At(token, $"Nombre invalide « {digits} »."));
        }

        Node Binary(PatternTermKind kind, Node left, Node right)
        {
            var parent = new PatternTerm(kind, new(Constant), new(Constant));
            return new(new PatternTerm(kind, Resolve(left, parent, Side.Left), Resolve(right, parent, Side.Right)), 0);
        }

        // Inverse of Write: parentheses required by the position are implicit, the others are Groups.
        PatternTerm Resolve(Node node, PatternTerm? parent, Side side)
        {
            var term = node.Term;
            int groups = node.Parens;
            if (groups > 0 && Needs(parent, side, term))
                groups--;
            for (int g = 0; g < groups; g++) term = new PatternTerm(Group, term);
            return term;
        }

        try
        {
            if (tokens.Count == 0) return new(null, new("Saisissez une expression.", 0, 0));
            if (tokens.FirstOrDefault(t => t.Kind == PatternExpressionTokenKind.Error) is { Length: > 0 } invalid)
                throw new ParseException(At(invalid, invalid.Text.StartsWith('[')
                    ? "Crochet fermant manquant." : $"Symbole non pris en charge « {invalid.Text} »."));
            var root = Additive();
            if (Peek() is { } extra)
                throw new ParseException(At(extra, extra.Kind == PatternExpressionTokenKind.CloseParen
                    ? "Parenthèse fermante sans ouverture." : $"Opérateur attendu avant « {extra.Text} »."));
            return new(Resolve(root, null, Side.Top), null);
        }
        catch (ParseException exception)
        {
            return new(null, exception.Diagnostic);
        }
    }

    // ----- Completion -------------------------------------------------------------------------

    /// <summary>
    /// Suggestions for the word at <paramref name="caret"/>: after <c>N-1.</c> the candle characteristics
    /// (prices and presets of the library), otherwise presets, prices and functions.
    /// </summary>
    internal IReadOnlyList<PatternExpressionCompletion> Complete(string text, int caret)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        int start = caret;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_')) start--;
        string prefix = text[start..caret];
        bool afterAnchor = false;
        if (start > 0 && text[start - 1] == '.')
        {
            int anchorStart = start - 1;
            while (anchorStart > 0 && (char.IsDigit(text[anchorStart - 1]) || text[anchorStart - 1] == '-')) anchorStart--;
            if (anchorStart > 0 && "NnEe".Contains(text[anchorStart - 1]) &&
                (anchorStart == 1 || !char.IsLetterOrDigit(text[anchorStart - 2])) &&
                TryAnchorEnd(text, anchorStart, out int end) && end == start)
                afterAnchor = true;
        }
        if (!afterAnchor && prefix.Length == 0) return [];
        if (!afterAnchor && start > 0 && text[start - 1] == '.') return [];

        var items = new List<PatternExpressionCompletion>();
        bool Matches(string candidate) => candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(candidate, prefix, StringComparison.Ordinal);
        foreach (var kind in PriceKinds.Where(k => Matches(k.ToString())))
            items.Add(new(kind.ToString(), kind.ToString(), start, prefix.Length, "Prix de la bougie"));
        foreach (var name in _names().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Where(Matches))
            items.Add(new(name, Quote(name), start, prefix.Length, "Preset"));
        if (!afterAnchor)
        {
            foreach (var function in Functions.Where(Matches))
                items.Add(new(function + "( )", function + "(", start, prefix.Length, "Fonction"));
        }
        return items;
    }

    /// <summary>Text of a reference on a candle, e.g. <c>N-1.Low</c>; <paramref name="token"/> comes from <see cref="Token"/>.</summary>
    internal static string Reference(bool fromN, int offset, string token) => Prefix(fromN, offset) + token;

    /// <summary>Name as written in an expression: a price as is, a preset quoted when needed.</summary>
    internal static string Token(PatternTermKind kind, string name) =>
        PriceKinds.Contains(kind) ? kind.ToString() : Quote(name);

    IReadOnlyList<PatternExpressionToken> IExpressionLanguage.Tokenize(string text) => Tokenize(text);

    IReadOnlyList<PatternExpressionCompletion> IExpressionLanguage.Complete(string text, int caret) => Complete(text, caret);
}
