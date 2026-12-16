using BacktestApp.Controls;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BacktestApp.IndicatorPresets;

/// <summary>Node of a parsed indicator expression; <see cref="Start"/> and <see cref="End"/> locate it in the text.</summary>
internal abstract record IndicatorAst(int Start, int End);

internal sealed record IndicatorNumberAst(double Value, int Start, int End) : IndicatorAst(Start, End);

/// <summary>An identifier, or a <c>[quoted name]</c> (presets with spaces).</summary>
internal sealed record IndicatorNameAst(string Name, int Start, int End) : IndicatorAst(Start, End);

internal sealed record IndicatorCallAst(string Name, IReadOnlyList<IndicatorAst> Arguments, int Start, int End, int NameEnd)
    : IndicatorAst(Start, End);

/// <summary><c>target.Member</c>: an output of a preset or a component of an OHLC series.</summary>
internal sealed record IndicatorMemberAst(IndicatorAst Target, string Member, int Start, int End) : IndicatorAst(Start, End);

internal sealed record IndicatorUnaryAst(string Operator, IndicatorAst Operand, int Start, int End) : IndicatorAst(Start, End);

internal sealed record IndicatorBinaryAst(string Operator, IndicatorAst Left, IndicatorAst Right, int Start, int End)
    : IndicatorAst(Start, End);

/// <summary>One line of a script: <c>name = expression</c>.</summary>
internal sealed record IndicatorStatement(string Name, IndicatorAst Expression, int NameStart, int NameEnd);

internal sealed record IndicatorScriptParse(IReadOnlyList<IndicatorStatement> Statements, PatternExpressionDiagnostic? Diagnostic)
{
    internal bool Succeeded => Diagnostic == null;
}

internal sealed record IndicatorExpressionParse(IndicatorAst? Expression, PatternExpressionDiagnostic? Diagnostic)
{
    internal bool Succeeded => Expression != null && Diagnostic == null;
}

/// <summary>What a name designates, for highlighting and completion.</summary>
internal enum IndicatorNameKind { Unknown, Function, Data, Constant, Preset, Parameter, Variable }

/// <summary>
/// Text layer of the Indicator Presets. It shares the token, diagnostic and completion types of the Math
/// Preset syntax (<see cref="PatternExpressionSyntax"/>) so both are edited by the same
/// <see cref="Views.ExpressionTextEditor"/>, and it keeps the Math Preset writing conventions: <c>30%</c>,
/// <c>[any name]</c>, <c>+ - * / × ÷</c>, <c>abs sign min max avg param</c>. A script is a list of
/// <c>name = expression</c> lines; an expression may continue on the next lines inside parentheses.
/// Comments start with <c>//</c> or <c>#</c>.
/// </summary>
internal sealed class IndicatorSyntax : IExpressionLanguage
{
    private static readonly string[] Keywords = ["and", "or", "not"];
    private readonly Func<string, IndicatorNameKind> _classify;
    private readonly Func<IEnumerable<(string Name, IndicatorNameKind Kind, string Detail)>> _names;

    internal IndicatorSyntax(Func<string, IndicatorNameKind> classify,
        Func<IEnumerable<(string Name, IndicatorNameKind Kind, string Detail)>> names)
    {
        _classify = classify;
        _names = names;
    }

    // ----- Lexing -----------------------------------------------------------------------------

    private enum Lex { Number, Percent, Name, Quoted, Operator, Open, Close, Comma, Dot, Assign, Newline, Comment, Error }

    private readonly record struct Token(Lex Kind, int Start, int End, string Text);

    private static List<Token> Scan(string text)
    {
        var tokens = new List<Token>();
        int i = 0, depth = 0;
        while (i < text.Length)
        {
            char c = text[i];
            int start = i;
            if (c == '\n')
            {
                i++;
                if (depth == 0) tokens.Add(new(Lex.Newline, start, i, "\n"));
                continue;
            }
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }
            if (c == '#' || (c == '/' && i + 1 < text.Length && text[i + 1] == '/'))
            {
                while (i < text.Length && text[i] != '\n') i++;
                tokens.Add(new(Lex.Comment, start, i, text[start..i]));
                continue;
            }
            if (char.IsDigit(c) || (c == '.' && i + 1 < text.Length && char.IsDigit(text[i + 1]) &&
                                    (tokens.Count == 0 || tokens[^1].Kind is not (Lex.Name or Lex.Quoted or Lex.Close))))
            {
                while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '.')) i++;
                if (i < text.Length && text[i] == '%')
                    tokens.Add(new(Lex.Percent, start, ++i, text[start..i]));
                else
                    tokens.Add(new(Lex.Number, start, i, text[start..i]));
                continue;
            }
            if (c == '[')
            {
                i++;
                while (i < text.Length && text[i] != '\n' && !(text[i] == ']' && (i + 1 >= text.Length || text[i + 1] != ']')))
                    i += text[i] == ']' ? 2 : 1;
                bool closed = i < text.Length && text[i] == ']';
                if (closed) i++;
                tokens.Add(new(closed ? Lex.Quoted : Lex.Error, start, i, text[start..i]));
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                tokens.Add(new(Lex.Name, start, i, text[start..i]));
                continue;
            }
            string two = i + 1 < text.Length ? text.Substring(i, 2) : "";
            if (two is "==" or "!=" or "<=" or ">=" or "&&" or "||")
            {
                i += 2;
                tokens.Add(new(Lex.Operator, start, i, two));
                continue;
            }
            i++;
            switch (c)
            {
                case '(':
                    depth++;
                    tokens.Add(new(Lex.Open, start, i, "("));
                    break;
                case ')':
                    depth = Math.Max(0, depth - 1);
                    tokens.Add(new(Lex.Close, start, i, ")"));
                    break;
                case ',' or ';':
                    tokens.Add(new(Lex.Comma, start, i, ","));
                    break;
                case '.':
                    tokens.Add(new(Lex.Dot, start, i, "."));
                    break;
                case '=':
                    tokens.Add(new(Lex.Assign, start, i, "="));
                    break;
                case '+' or '-' or '*' or '/' or '%' or '<' or '>' or '!' or '×' or '÷' or '−':
                    tokens.Add(new(Lex.Operator, start, i, c switch { '×' => "*", '÷' => "/", '−' => "-", _ => c.ToString() }));
                    break;
                default:
                    tokens.Add(new(Lex.Error, start, i, c.ToString()));
                    break;
            }
        }
        return tokens;
    }

    /// <summary>Names assigned at the start of a line (<c>name =</c>), declared variables of the script.</summary>
    internal static IReadOnlyList<string> AssignedNames(string text)
    {
        var tokens = Scan(text ?? "").Where(t => t.Kind != Lex.Comment).ToList();
        var names = new List<string>();
        bool lineStart = true;
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Kind == Lex.Newline)
            {
                lineStart = true;
                continue;
            }
            if (lineStart && tokens[i].Kind == Lex.Name && i + 1 < tokens.Count && tokens[i + 1].Kind == Lex.Assign)
                names.Add(tokens[i].Text);
            lineStart = false;
        }
        return names;
    }

    /// <summary>Tokens for highlighting, in the shared token kinds of the expression editor.</summary>
    public IReadOnlyList<PatternExpressionToken> Tokenize(string text)
    {
        text ??= "";
        var raw = Scan(text);
        var variables = new HashSet<string>(AssignedNames(text), StringComparer.OrdinalIgnoreCase);
        var result = new List<PatternExpressionToken>(raw.Count);
        for (int i = 0; i < raw.Count; i++)
        {
            var token = raw[i];
            bool call = i + 1 < raw.Count && raw[i + 1].Kind == Lex.Open;
            var kind = token.Kind switch
            {
                Lex.Number => PatternExpressionTokenKind.Number,
                Lex.Percent => PatternExpressionTokenKind.Percent,
                Lex.Operator or Lex.Assign or Lex.Dot => PatternExpressionTokenKind.Operator,
                Lex.Open => PatternExpressionTokenKind.OpenParen,
                Lex.Close => PatternExpressionTokenKind.CloseParen,
                Lex.Comma => PatternExpressionTokenKind.Comma,
                Lex.Comment => PatternExpressionTokenKind.Comment,
                Lex.Error => PatternExpressionTokenKind.Error,
                Lex.Quoted => _classify(Unquote(token.Text)) == IndicatorNameKind.Preset
                    ? PatternExpressionTokenKind.Preset : PatternExpressionTokenKind.Unknown,
                Lex.Name when i > 0 && raw[i - 1].Kind == Lex.Dot => PatternExpressionTokenKind.Variable,
                Lex.Name when Keywords.Contains(token.Text, StringComparer.OrdinalIgnoreCase) => PatternExpressionTokenKind.Keyword,
                Lex.Name when variables.Contains(token.Text) => PatternExpressionTokenKind.Variable,
                Lex.Name => Classify(token.Text, call),
                _ => PatternExpressionTokenKind.Unknown
            };
            if (token.Kind == Lex.Newline) continue;
            result.Add(new(kind, token.Start, token.End - token.Start, token.Text));
        }
        return result;
    }

    private PatternExpressionTokenKind Classify(string name, bool call) => _classify(name) switch
    {
        IndicatorNameKind.Function => call ? PatternExpressionTokenKind.Function : PatternExpressionTokenKind.Unknown,
        IndicatorNameKind.Data => PatternExpressionTokenKind.Price,
        IndicatorNameKind.Constant => PatternExpressionTokenKind.Keyword,
        IndicatorNameKind.Preset => PatternExpressionTokenKind.Preset,
        IndicatorNameKind.Parameter => PatternExpressionTokenKind.Parameter,
        IndicatorNameKind.Variable => PatternExpressionTokenKind.Variable,
        _ => PatternExpressionTokenKind.Unknown
    };

    internal static string Unquote(string text) =>
        text.StartsWith('[') && text.EndsWith(']') ? text[1..^1].Replace("]]", "]") : text;

    /// <summary>Writes a name as an identifier when possible, otherwise between brackets (Math Preset convention).</summary>
    internal static string Quote(string name) =>
        name.Length > 0 && (char.IsLetter(name[0]) || name[0] == '_') && name.All(c => char.IsLetterOrDigit(c) || c == '_')
            ? name : "[" + name.Replace("]", "]]") + "]";

    internal static bool IsIdentifier(string name) => Quote(name) == name;

    // ----- Parsing ----------------------------------------------------------------------------

    private sealed class ParseException(PatternExpressionDiagnostic diagnostic) : Exception(diagnostic.Message)
    {
        internal PatternExpressionDiagnostic Diagnostic { get; } = diagnostic;
    }

    private sealed class Parser(string text, List<Token> tokens)
    {
        private int _index;

        internal bool AtEnd => _index >= tokens.Count;
        internal Token? Peek => _index < tokens.Count ? tokens[_index] : null;

        internal PatternExpressionDiagnostic At(Token token, string message) =>
            new(message, token.Start, Math.Max(1, token.End - token.Start));

        internal PatternExpressionDiagnostic AtEnd_(string message) => new(message, text.TrimEnd().Length, 0);

        internal Token Next() => tokens[_index++];

        internal void SkipNewlines()
        {
            while (Peek is { Kind: Lex.Newline }) _index++;
        }

        private bool IsOperator(params string[] symbols) =>
            Peek is { } t && ((t.Kind == Lex.Operator && symbols.Contains(t.Text)) ||
                              (t.Kind == Lex.Name && symbols.Contains(t.Text.ToLowerInvariant())));

        private Token Expect(Lex kind, string message)
        {
            if (Peek is { } token && token.Kind == kind)
            {
                _index++;
                return token;
            }
            throw new ParseException(Peek is { } found ? At(found, message) : AtEnd_(message));
        }

        internal IndicatorAst Expression() => Or();

        private IndicatorAst Or()
        {
            var left = And();
            while (IsOperator("||", "or"))
            {
                Next();
                var right = And();
                left = new IndicatorBinaryAst("or", left, right, left.Start, right.End);
            }
            return left;
        }

        private IndicatorAst And()
        {
            var left = Not();
            while (IsOperator("&&", "and"))
            {
                Next();
                var right = Not();
                left = new IndicatorBinaryAst("and", left, right, left.Start, right.End);
            }
            return left;
        }

        private IndicatorAst Not()
        {
            if (IsOperator("!", "not") && !(Peek is { Kind: Lex.Name } && _index + 1 < tokens.Count && tokens[_index + 1].Kind == Lex.Open))
            {
                var token = Next();
                var operand = Not();
                return new IndicatorUnaryAst("not", operand, token.Start, operand.End);
            }
            return Comparison();
        }

        private IndicatorAst Comparison()
        {
            var left = Additive();
            if (Peek is { Kind: Lex.Assign } assign)
                throw new ParseException(At(assign, "Utilisez == pour comparer ; = déclare une variable en début de ligne."));
            if (IsOperator("==", "!=", "<", ">", "<=", ">="))
            {
                string op = Next().Text;
                var right = Additive();
                left = new IndicatorBinaryAst(op, left, right, left.Start, right.End);
                if (IsOperator("==", "!=", "<", ">", "<=", ">="))
                    throw new ParseException(At(Peek!.Value, "Combinez plusieurs comparaisons avec and / or."));
            }
            return left;
        }

        private IndicatorAst Additive()
        {
            var left = Multiplicative();
            while (IsOperator("+", "-"))
            {
                string op = Next().Text;
                var right = Multiplicative();
                left = new IndicatorBinaryAst(op, left, right, left.Start, right.End);
            }
            return left;
        }

        private IndicatorAst Multiplicative()
        {
            var left = Unary();
            while (IsOperator("*", "/", "%"))
            {
                string op = Next().Text;
                var right = Unary();
                left = new IndicatorBinaryAst(op, left, right, left.Start, right.End);
            }
            return left;
        }

        private IndicatorAst Unary()
        {
            if (IsOperator("-", "+"))
            {
                var token = Next();
                var operand = Unary();
                return token.Text == "+" ? operand : operand is IndicatorNumberAst number
                    ? number with { Value = -number.Value, Start = token.Start }
                    : new IndicatorUnaryAst("-", operand, token.Start, operand.End);
            }
            return Postfix();
        }

        private IndicatorAst Postfix()
        {
            var target = Primary();
            while (Peek is { Kind: Lex.Dot })
            {
                Next();
                var member = Peek is { Kind: Lex.Name } name ? Next()
                    : throw new ParseException(Peek is { } p ? At(p, "Nom de sortie ou de composante attendu après le point.")
                        : AtEnd_("Nom de sortie ou de composante attendu après le point."));
                target = new IndicatorMemberAst(target, member.Text, target.Start, member.End);
            }
            return target;
        }

        private IndicatorAst Primary()
        {
            var token = Peek ?? throw new ParseException(AtEnd_("Expression incomplète : opérande attendu."));
            switch (token.Kind)
            {
                case Lex.Number:
                case Lex.Percent:
                    Next();
                    string digits = token.Text.TrimEnd('%');
                    if (!double.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value))
                        throw new ParseException(At(token, $"Nombre invalide « {digits} »."));
                    return new IndicatorNumberAst(token.Kind == Lex.Percent ? value / 100 : value, token.Start, token.End);
                case Lex.Open:
                    Next();
                    if (Peek is { Kind: Lex.Close } empty) throw new ParseException(At(empty, "Parenthèses vides."));
                    var inner = Expression();
                    Expect(Lex.Close, "Parenthèse fermante manquante.");
                    return inner;
                case Lex.Name:
                case Lex.Quoted:
                    Next();
                    string name = token.Kind == Lex.Quoted ? Unquote(token.Text) : token.Text;
                    if (Peek is not { Kind: Lex.Open }) return new IndicatorNameAst(name, token.Start, token.End);
                    Next();
                    var arguments = new List<IndicatorAst>();
                    if (Peek is not { Kind: Lex.Close })
                    {
                        arguments.Add(Expression());
                        while (Peek is { Kind: Lex.Comma })
                        {
                            Next();
                            arguments.Add(Expression());
                        }
                    }
                    var close = Expect(Lex.Close, "Parenthèse fermante ou virgule attendue.");
                    return new IndicatorCallAst(name, arguments, token.Start, close.End, token.End);
                case Lex.Operator:
                    throw new ParseException(At(token, $"Opérande attendu avant « {token.Text} »."));
                case Lex.Close:
                    throw new ParseException(At(token, "Parenthèse fermante sans ouverture."));
                case Lex.Newline:
                    throw new ParseException(At(token, "Expression incomplète en fin de ligne."));
                case Lex.Error when token.Text.StartsWith('['):
                    throw new ParseException(At(token, "Crochet fermant manquant."));
                default:
                    throw new ParseException(At(token, $"Symbole non pris en charge « {token.Text} »."));
            }
        }
    }

    /// <summary>Reads a script: one <c>name = expression</c> declaration per line; the first problem is reported.</summary>
    internal IndicatorScriptParse ParseScript(string text)
    {
        text ??= "";
        var tokens = Scan(text).Where(t => t.Kind != Lex.Comment).ToList();
        var parser = new Parser(text, tokens);
        var statements = new List<IndicatorStatement>();
        try
        {
            parser.SkipNewlines();
            while (!parser.AtEnd)
            {
                var name = parser.Next();
                if (name.Kind != Lex.Name || parser.Peek is not { Kind: Lex.Assign })
                    throw new ParseException(parser.At(name, "Chaque ligne déclare une variable : nom = expression."));
                parser.Next();
                var expression = parser.Expression();
                if (parser.Peek is { } extra && extra.Kind != Lex.Newline)
                    throw new ParseException(parser.At(extra, extra.Kind == Lex.Close
                        ? "Parenthèse fermante sans ouverture." : $"Opérateur attendu avant « {extra.Text} »."));
                statements.Add(new IndicatorStatement(name.Text, expression, name.Start, name.End));
                parser.SkipNewlines();
            }
            var duplicate = statements.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null)
            {
                var second = duplicate.Skip(1).First();
                return new(statements, new($"La variable « {second.Name} » est déjà déclarée.", second.NameStart, second.NameEnd - second.NameStart));
            }
            return new(statements, null);
        }
        catch (ParseException exception)
        {
            return new(statements, exception.Diagnostic);
        }
    }

    /// <summary>Reads one expression (an output source, a series parameter, a default value).</summary>
    internal IndicatorExpressionParse ParseExpression(string text)
    {
        text ??= "";
        var tokens = Scan(text).Where(t => t.Kind is not (Lex.Comment or Lex.Newline)).ToList();
        if (tokens.Count == 0) return new(null, new("Saisissez une expression.", 0, 0));
        var parser = new Parser(text, tokens);
        try
        {
            var expression = parser.Expression();
            if (parser.Peek is { } extra)
                throw new ParseException(parser.At(extra, extra.Kind == Lex.Close
                    ? "Parenthèse fermante sans ouverture." : $"Opérateur attendu avant « {extra.Text} »."));
            return new(expression, null);
        }
        catch (ParseException exception)
        {
            return new(null, exception.Diagnostic);
        }
    }

    /// <summary>Names used in a text, unquoted, with the position of each use (calls and references).</summary>
    internal static IEnumerable<(string Name, int Start, int End, bool IsCall)> References(string text)
    {
        var tokens = Scan(text ?? "");
        for (int i = 0; i < tokens.Count; i++)
        {
            // Output names after a dot (RSI(Close).K) and keywords are not references.
            if (tokens[i].Kind is not (Lex.Name or Lex.Quoted) || (i > 0 && tokens[i - 1].Kind == Lex.Dot)) continue;
            if (tokens[i].Kind == Lex.Name && Keywords.Contains(tokens[i].Text, StringComparer.OrdinalIgnoreCase)) continue;
            bool isCall = i + 1 < tokens.Count && tokens[i + 1].Kind == Lex.Open;
            yield return (Unquote(tokens[i].Text), tokens[i].Start, tokens[i].End, isCall);
        }
    }

    /// <summary>Rewrites the references to a renamed preset; other names and the layout are kept.</summary>
    internal static string RenameReferences(string text, string oldName, string newName)
    {
        text ??= "";
        var tokens = Scan(text);
        var result = new System.Text.StringBuilder(text);
        for (int i = tokens.Count - 1; i >= 0; i--)
        {
            var token = tokens[i];
            if (token.Kind is not (Lex.Name or Lex.Quoted) || (i > 0 && tokens[i - 1].Kind == Lex.Dot)) continue;
            if (!string.Equals(Unquote(token.Text), oldName, StringComparison.OrdinalIgnoreCase)) continue;
            result.Remove(token.Start, token.End - token.Start).Insert(token.Start, Quote(newName));
        }
        return result.ToString();
    }

    // ----- Completion -------------------------------------------------------------------------

    /// <summary>Suggestions for the word before <paramref name="caret"/>: functions, data, presets, parameters, variables.</summary>
    public IReadOnlyList<PatternExpressionCompletion> Complete(string text, int caret)
    {
        text ??= "";
        caret = Math.Clamp(caret, 0, text.Length);
        int start = caret;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_')) start--;
        string prefix = text[start..caret];
        if (prefix.Length == 0 || (start > 0 && text[start - 1] == '.') || char.IsDigit(prefix[0])) return [];
        var variables = AssignedNames(text).Select(v => (Name: v, Kind: IndicatorNameKind.Variable, Detail: "Variable"));
        bool Matches(string candidate) => candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                                          !string.Equals(candidate, prefix, StringComparison.Ordinal);
        return variables.Concat(_names())
            .Where(item => Matches(item.Name))
            .DistinctBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(item => item.Kind)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(item => item.Kind == IndicatorNameKind.Function
                ? new PatternExpressionCompletion(item.Name + "( )", item.Name + "(", start, prefix.Length, item.Detail)
                : new PatternExpressionCompletion(item.Name, Quote(item.Name), start, prefix.Length, item.Detail))
            .ToArray();
    }
}
