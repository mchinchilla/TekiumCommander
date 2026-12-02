using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Tekium.Commander.Core.Localization;

/// <summary>
/// The <c>Plural-Forms</c> rule of a gettext catalog: <c>nplurals=N; plural=EXPR;</c>, where EXPR is the C expression
/// Poedit writes from CLDR data. Parsed once at load into a small tree; selecting a form never allocates.
/// One mechanism covers every language (2, 3, 4 or 6 forms) without plural tables in code (CLAUDE.md invariant 9).
/// </summary>
internal sealed class PluralRule
{
    private readonly Node _expression;

    private PluralRule(int formCount, Node expression)
    {
        FormCount = formCount;
        _expression = expression;
    }

    /// <summary>English, Spanish, German...: one form for 1, another for everything else.</summary>
    public static PluralRule Germanic { get; } = new(2, new Binary(BinaryOp.NotEqual, new Variable(), new Constant(1)));

    public int FormCount { get; }

    /// <summary>Form index for <paramref name="n"/>, clamped to [0, FormCount).</summary>
    public int Select(long n)
    {
        long form = _expression.Evaluate(n);
        return form < 0 ? 0 : (int)Math.Min(form, FormCount - 1);
    }

    public static bool TryParse(string header, [NotNullWhen(true)] out PluralRule? rule)
    {
        rule = null;
        if (string.IsNullOrEmpty(header))
        {
            return false;
        }

        int countAt = header.IndexOf("nplurals=", StringComparison.Ordinal);
        int pluralAt = header.IndexOf("plural=", countAt < 0 ? 0 : countAt + 9, StringComparison.Ordinal);
        if (countAt < 0 || pluralAt < 0)
        {
            return false;
        }

        int countEnd = IndexOf(header, ';', countAt);
        if (countEnd < 0
            || !int.TryParse(header.AsSpan(countAt + 9, countEnd - countAt - 9).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int count)
            || count < 1)
        {
            return false;
        }

        int expressionEnd = IndexOf(header, ';', pluralAt);
        string expression = expressionEnd < 0 ? header[(pluralAt + 7)..] : header[(pluralAt + 7)..expressionEnd];
        var parser = new Parser(expression);
        if (!parser.TryParse(out Node? node))
        {
            return false;
        }

        rule = new PluralRule(count, node);
        return true;
    }

    private static int IndexOf(string text, char value, int start)
    {
        int relative = text.AsSpan(start).IndexOf(value);
        return relative < 0 ? -1 : start + relative;
    }

    private enum BinaryOp
    {
        Or, And, Equal, NotEqual, Less, Greater, LessOrEqual, GreaterOrEqual, Add, Subtract, Multiply, Divide, Modulo,
    }

    private abstract class Node
    {
        public abstract long Evaluate(long n);
    }

    private sealed class Variable : Node
    {
        public override long Evaluate(long n) => n;
    }

    private sealed class Constant(long value) : Node
    {
        public long Value => value;

        public override long Evaluate(long n) => value;
    }

    private sealed class Not(Node operand) : Node
    {
        public override long Evaluate(long n) => operand.Evaluate(n) == 0 ? 1 : 0;
    }

    private sealed class Negate(Node operand) : Node
    {
        public override long Evaluate(long n) => -operand.Evaluate(n);
    }

    private sealed class Conditional(Node condition, Node whenTrue, Node whenFalse) : Node
    {
        public override long Evaluate(long n) => condition.Evaluate(n) != 0 ? whenTrue.Evaluate(n) : whenFalse.Evaluate(n);
    }

    private sealed class Binary(BinaryOp op, Node left, Node right) : Node
    {
        public override long Evaluate(long n)
        {
            long a = left.Evaluate(n);
            switch (op)
            {
                case BinaryOp.Or:
                    return a != 0 || right.Evaluate(n) != 0 ? 1 : 0;
                case BinaryOp.And:
                    return a != 0 && right.Evaluate(n) != 0 ? 1 : 0;
                default:
                    break;
            }

            long b = right.Evaluate(n);
            return op switch
            {
                BinaryOp.Equal => a == b ? 1 : 0,
                BinaryOp.NotEqual => a != b ? 1 : 0,
                BinaryOp.Less => a < b ? 1 : 0,
                BinaryOp.Greater => a > b ? 1 : 0,
                BinaryOp.LessOrEqual => a <= b ? 1 : 0,
                BinaryOp.GreaterOrEqual => a >= b ? 1 : 0,
                BinaryOp.Add => a + b,
                BinaryOp.Subtract => a - b,
                BinaryOp.Multiply => a * b,
                // A zero divisor computed at runtime is a broken catalog, not a crash: select form 0.
                BinaryOp.Divide => b == 0 ? 0 : a / b,
                BinaryOp.Modulo => b == 0 ? 0 : a % b,
                _ => 0,
            };
        }
    }

    /// <summary>Recursive descent over the C operator precedence that gettext uses.</summary>
    private sealed class Parser(string text)
    {
        private int _position;

        public bool TryParse([NotNullWhen(true)] out Node? node)
        {
            node = Conditional();
            SkipSpaces();
            return node is not null && _position == text.Length;
        }

        private Node? Conditional()
        {
            Node? condition = Or();
            if (condition is null || !Accept("?"))
            {
                return condition;
            }

            Node? whenTrue = Conditional();
            if (whenTrue is null || !Accept(":"))
            {
                return null;
            }

            Node? whenFalse = Conditional();
            return whenFalse is null ? null : new Conditional(condition, whenTrue, whenFalse);
        }

        private Node? Or() => LeftAssociative(And, ("||", BinaryOp.Or));

        private Node? And() => LeftAssociative(Equality, ("&&", BinaryOp.And));

        private Node? Equality() => LeftAssociative(Relational, ("==", BinaryOp.Equal), ("!=", BinaryOp.NotEqual));

        private Node? Relational() => LeftAssociative(
            Additive, ("<=", BinaryOp.LessOrEqual), (">=", BinaryOp.GreaterOrEqual), ("<", BinaryOp.Less), (">", BinaryOp.Greater));

        private Node? Additive() => LeftAssociative(Multiplicative, ("+", BinaryOp.Add), ("-", BinaryOp.Subtract));

        private Node? Multiplicative() => LeftAssociative(Unary, ("*", BinaryOp.Multiply), ("/", BinaryOp.Divide), ("%", BinaryOp.Modulo));

        private Node? LeftAssociative(Func<Node?> operand, params (string Token, BinaryOp Op)[] operators)
        {
            Node? left = operand();
            while (left is not null)
            {
                BinaryOp? matched = null;
                foreach ((string token, BinaryOp op) in operators)
                {
                    if (Accept(token))
                    {
                        matched = op;
                        break;
                    }
                }

                if (matched is not BinaryOp found)
                {
                    return left;
                }

                Node? right = operand();
                if (right is null || (found is BinaryOp.Divide or BinaryOp.Modulo && right is Constant { Value: 0 }))
                {
                    return null;
                }

                left = new Binary(found, left, right);
            }

            return null;
        }

        private Node? Unary()
        {
            if (Accept("!"))
            {
                return Unary() is { } operand ? new Not(operand) : null;
            }

            if (Accept("-"))
            {
                return Unary() is { } operand ? new Negate(operand) : null;
            }

            return Primary();
        }

        private Node? Primary()
        {
            SkipSpaces();
            if (_position >= text.Length)
            {
                return null;
            }

            char c = text[_position];
            if (c == 'n')
            {
                _position++;
                return new Variable();
            }

            if (c == '(')
            {
                _position++;
                Node? inner = Conditional();
                return inner is not null && Accept(")") ? inner : null;
            }

            int start = _position;
            while (_position < text.Length && char.IsAsciiDigit(text[_position]))
            {
                _position++;
            }

            return _position > start && long.TryParse(text.AsSpan(start, _position - start), NumberStyles.None, CultureInfo.InvariantCulture, out long value)
                ? new Constant(value)
                : null;
        }

        private bool Accept(string token)
        {
            SkipSpaces();
            if (string.CompareOrdinal(text, _position, token, 0, token.Length) != 0)
            {
                return false;
            }

            // "<" must not swallow the first half of "<=", and "!" must not swallow "!=".
            if (token.Length == 1 && _position + 1 < text.Length && text[_position + 1] == '=' && token is "<" or ">" or "!")
            {
                return false;
            }

            _position += token.Length;
            return true;
        }

        private void SkipSpaces()
        {
            while (_position < text.Length && char.IsWhiteSpace(text[_position]))
            {
                _position++;
            }
        }
    }
}
