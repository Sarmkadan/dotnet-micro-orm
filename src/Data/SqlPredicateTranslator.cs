#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

namespace DotnetMicroOrm.Data;

using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using DotnetMicroOrm.Domain.Models;

/// <summary>
/// Translates a subset of a predicate expression tree into a parameterized SQL WHERE clause.
/// Supports comparisons between a <see cref="ColumnAttribute"/>-mapped property and a constant or
/// captured value, <c>&amp;&amp;</c>, <c>||</c>, <c>!</c>, and <c>string.Contains/StartsWith/EndsWith</c>.
/// Every value is bound as a parameter; nothing from the predicate is inlined into the SQL text.
/// </summary>
internal sealed class SqlPredicateTranslator : ExpressionVisitor
{
    private const char LIKE_ESCAPE = '\\';

    private readonly Dictionary<string, object> _parameters = [];
    private readonly Stack<string> _fragments = new();
    private bool _supported = true;

    private SqlPredicateTranslator()
    {
    }

    /// <summary>
    /// Attempts to translate a predicate into a WHERE clause without the leading <c>WHERE</c> keyword.
    /// Returns false, without throwing, when any node falls outside the supported subset; callers should
    /// then filter in memory. On success, <paramref name="parameters"/> holds every bound value keyed by
    /// name without the <c>@</c> prefix. Null comparisons with <c>==</c>/<c>!=</c> become IS NULL / IS NOT NULL
    /// and never produce parameters.
    /// </summary>
    /// <param name="predicate">The predicate to translate.</param>
    /// <param name="whereClause">The parameterized SQL condition, or an empty string when translation fails.</param>
    /// <param name="parameters">The bound parameter values, or an empty dictionary when translation fails.</param>
    /// <returns>True when the whole predicate was translated; otherwise false.</returns>
    public static bool TryTranslate(LambdaExpression predicate, out string whereClause, out Dictionary<string, object> parameters)
    {
        var translator = new SqlPredicateTranslator();
        translator.Visit(predicate.Body);

        if (!translator._supported || translator._fragments.Count != 1)
        {
            whereClause = string.Empty;
            parameters = [];
            return false;
        }

        whereClause = translator._fragments.Pop();
        parameters = translator._parameters;
        return true;
    }

    public override Expression? Visit(Expression? node)
    {
        if (!_supported)
            return node;

        if (node is null || !IsSupportedNode(node))
        {
            _supported = false;
            return node;
        }

        return base.Visit(node);
    }

    protected override Expression VisitBinary(BinaryExpression node)
    {
        if (node.NodeType is ExpressionType.AndAlso or ExpressionType.OrElse)
        {
            Visit(node.Left);
            Visit(node.Right);
            if (!_supported)
                return node;

            var right = _fragments.Pop();
            var left = _fragments.Pop();
            var connector = node.NodeType == ExpressionType.AndAlso ? "AND" : "OR";
            _fragments.Push($"({left} {connector} {right})");
            return node;
        }

        TranslateComparison(node);
        return node;
    }

    protected override Expression VisitUnary(UnaryExpression node)
    {
        Visit(node.Operand);
        if (!_supported)
            return node;

        var operand = _fragments.Pop();
        _fragments.Push($"(NOT {operand})");
        return node;
    }

    protected override Expression VisitMethodCall(MethodCallExpression node)
    {
        if (!TryGetStringPatternCall(node, out var column, out var pattern))
        {
            _supported = false;
            return node;
        }

        _fragments.Push($"{QuoteIdentifier(column)} LIKE {Bind(pattern)} ESCAPE '{LIKE_ESCAPE}'");
        return node;
    }

    private static bool IsSupportedNode(Expression node) => node switch
    {
        BinaryExpression binary => binary.NodeType is
            ExpressionType.AndAlso or ExpressionType.OrElse or
            ExpressionType.Equal or ExpressionType.NotEqual or
            ExpressionType.LessThan or ExpressionType.LessThanOrEqual or
            ExpressionType.GreaterThan or ExpressionType.GreaterThanOrEqual,
        UnaryExpression unary => unary.NodeType == ExpressionType.Not && unary.Type == typeof(bool),
        MethodCallExpression => true,
        _ => false
    };

    private void TranslateComparison(BinaryExpression node)
    {
        if (TryGetColumn(node.Left, out var column) && TryGetClosureValue(node.Right, out var value))
        {
            AppendComparison(column, node.NodeType, value);
        }
        else if (TryGetColumn(node.Right, out column) && TryGetClosureValue(node.Left, out value))
        {
            // Constant on the left (e.g. 5 < e.Quantity): mirror the operator so the column stays on the left.
            AppendComparison(column, Mirror(node.NodeType), value);
        }
        else
        {
            _supported = false;
        }
    }

    private void AppendComparison(string column, ExpressionType nodeType, object? value)
    {
        var quoted = QuoteIdentifier(column);

        if (value is null)
        {
            // Only equality has a SQL meaning against NULL; ordering against null is left to the in-memory path.
            switch (nodeType)
            {
                case ExpressionType.Equal:
                    _fragments.Push($"{quoted} IS NULL");
                    return;
                case ExpressionType.NotEqual:
                    _fragments.Push($"{quoted} IS NOT NULL");
                    return;
                default:
                    _supported = false;
                    return;
            }
        }

        var parameter = Bind(value);
        switch (nodeType)
        {
            case ExpressionType.Equal:
                _fragments.Push($"{quoted} = {parameter}");
                break;
            // C# != keeps rows whose column is NULL, while SQL <> drops them, so NULL is added back explicitly.
            case ExpressionType.NotEqual:
                _fragments.Push($"({quoted} <> {parameter} OR {quoted} IS NULL)");
                break;
            case ExpressionType.LessThan:
                _fragments.Push($"{quoted} < {parameter}");
                break;
            case ExpressionType.LessThanOrEqual:
                _fragments.Push($"{quoted} <= {parameter}");
                break;
            case ExpressionType.GreaterThan:
                _fragments.Push($"{quoted} > {parameter}");
                break;
            case ExpressionType.GreaterThanOrEqual:
                _fragments.Push($"{quoted} >= {parameter}");
                break;
            default:
                _supported = false;
                break;
        }
    }

    private static bool TryGetStringPatternCall(MethodCallExpression node, out string column, out string pattern)
    {
        column = string.Empty;
        pattern = string.Empty;

        if (node.Object is null
            || node.Method.DeclaringType != typeof(string)
            || node.Arguments.Count != 1
            || node.Method.GetParameters()[0].ParameterType != typeof(string)
            || !TryGetColumn(node.Object, out column)
            || !TryGetClosureValue(node.Arguments[0], out var value)
            || value is not string text)
        {
            return false;
        }

        var escaped = EscapeLikeLiteral(text);
        switch (node.Method.Name)
        {
            case nameof(string.Contains):
                pattern = $"%{escaped}%";
                return true;
            case nameof(string.StartsWith):
                pattern = $"{escaped}%";
                return true;
            case nameof(string.EndsWith):
                pattern = $"%{escaped}";
                return true;
            default:
                return false;
        }
    }

    private string Bind(object value)
    {
        var name = $"p{_parameters.Count}";
        _parameters.Add(name, value);
        return $"@{name}";
    }

    // Matches a member of the predicate's own parameter that is mapped to a column.
    private static bool TryGetColumn(Expression expression, out string column)
    {
        column = string.Empty;

        var unwrapped = StripLiftingConversion(expression);
        if (unwrapped is not MemberExpression { Expression: ParameterExpression, Member: PropertyInfo property })
            return false;

        if (property.GetCustomAttribute<NotMappedAttribute>() is not null)
            return false;

        var columnAttribute = property.GetCustomAttribute<ColumnAttribute>();
        if (columnAttribute is null)
            return false;

        column = columnAttribute.Name;
        return true;
    }

    // Accepts constants and members reachable from constants or statics (captured closure variables).
    private static bool TryGetClosureValue(Expression expression, out object? value)
    {
        value = null;
        if (!IsClosureConstant(expression))
            return false;

        value = Expression.Lambda<Func<object?>>(Expression.Convert(expression, typeof(object)))
            .Compile(preferInterpretation: true)();

        return value is null || IsBindable(value);
    }

    private static bool IsClosureConstant(Expression expression) => expression switch
    {
        ConstantExpression => true,
        MemberExpression member => member.Expression is null || IsClosureConstant(member.Expression),
        UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert
            => IsClosureConstant(convert.Operand),
        _ => false
    };

    // Only types that ADO.NET binds natively; enums and other custom types stay on the in-memory path.
    private static bool IsBindable(object value)
    {
        var type = value.GetType();
        if (type.IsEnum)
            return false;

        return type.IsPrimitive || value is string or decimal or DateTime or DateTimeOffset or Guid;
    }

    // Removes Convert nodes that only add or remove a Nullable<> wrapper, e.g. (int?)e.Id.
    private static Expression StripLiftingConversion(Expression expression)
    {
        while (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert
            && (Nullable.GetUnderlyingType(convert.Type) ?? convert.Type) == (Nullable.GetUnderlyingType(convert.Operand.Type) ?? convert.Operand.Type))
        {
            expression = convert.Operand;
        }

        return expression;
    }

    private static ExpressionType Mirror(ExpressionType nodeType) => nodeType switch
    {
        ExpressionType.LessThan => ExpressionType.GreaterThan,
        ExpressionType.LessThanOrEqual => ExpressionType.GreaterThanOrEqual,
        ExpressionType.GreaterThan => ExpressionType.LessThan,
        ExpressionType.GreaterThanOrEqual => ExpressionType.LessThanOrEqual,
        _ => nodeType
    };

    // Escapes LIKE wildcards and the escape character itself; '[' is escaped because SQL Server treats it as a wildcard.
    private static string EscapeLikeLiteral(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is LIKE_ESCAPE or '%' or '_' or '[')
                builder.Append(LIKE_ESCAPE);
            builder.Append(c);
        }

        return builder.ToString();
    }

    private static string QuoteIdentifier(string name) => $"[{name.Replace("]", "]]", StringComparison.Ordinal)}]";
}
