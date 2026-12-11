#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Linq.Expressions;
using DotnetMicroOrm.Data;
using DotnetMicroOrm.Domain.Models;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Moq;
using Xunit;

namespace DotnetMicroOrm.Tests;

/// <summary>
/// Verifies the SQL and bound parameters produced by <see cref="SqlPredicateTranslator"/>,
/// including the fallback path for predicates outside the supported subset.
/// </summary>
public sealed class SqlPredicateTranslatorTests
{
    private const string Quote = "'";

    [Theory]
    [InlineData(ExpressionType.LessThan, "<")]
    [InlineData(ExpressionType.LessThanOrEqual, "<=")]
    [InlineData(ExpressionType.GreaterThan, ">")]
    [InlineData(ExpressionType.GreaterThanOrEqual, ">=")]
    [InlineData(ExpressionType.Equal, "=")]
    [InlineData(ExpressionType.NotEqual, "<>")]
    public void Comparison_ColumnAndConstant_BindsValueAsParameter(ExpressionType op, string sqlOperator)
    {
        var predicate = BuildQuantityComparison(op, 5);

        var (sql, parameters) = Translate(predicate);

        if (op == ExpressionType.NotEqual)
            sql.Should().Be("([quantity] <> @p0 OR [quantity] IS NULL)");
        else
            sql.Should().Be($"[quantity] {sqlOperator} @p0");
        parameters.Should().BeEquivalentTo(new Dictionary<string, object> { ["p0"] = 5 });
    }

    [Fact]
    public void Equality_StringColumn_UsesColumnAttributeName()
    {
        var (sql, parameters) = Translate(w => w.Name == "Widget");

        sql.Should().Be("[widget_name] = @p0");
        parameters.Should().BeEquivalentTo(new Dictionary<string, object> { ["p0"] = "Widget" });
    }

    [Fact]
    public void NotEqual_NonNullValue_KeepsNullRowsLikeInMemoryFilter()
    {
        var (sql, parameters) = Translate(w => w.Name != "Widget");

        sql.Should().Be("([widget_name] <> @p0 OR [widget_name] IS NULL)");
        parameters.Should().BeEquivalentTo(new Dictionary<string, object> { ["p0"] = "Widget" });
    }

    [Fact]
    public void Equality_NullConstant_TranslatesToIsNull()
    {
        var (sql, parameters) = Translate(w => w.Description == null);

        sql.Should().Be("[description] IS NULL");
        parameters.Should().BeEmpty();
    }

    [Fact]
    public void Inequality_NullConstant_TranslatesToIsNotNull()
    {
        var (sql, parameters) = Translate(w => w.Description != null);

        sql.Should().Be("[description] IS NOT NULL");
        parameters.Should().BeEmpty();
    }

    [Fact]
    public void Equality_NullOnLeftSide_TranslatesToIsNull()
    {
        var (sql, parameters) = Translate(w => null == w.Description);

        sql.Should().Be("[description] IS NULL");
        parameters.Should().BeEmpty();
    }

    [Fact]
    public void Comparison_ConstantOnLeftSide_MirrorsOperator()
    {
        var (sql, parameters) = Translate(w => 5 < w.Quantity);

        sql.Should().Be("[quantity] > @p0");
        parameters.Should().BeEquivalentTo(new Dictionary<string, object> { ["p0"] = 5 });
    }

    [Fact]
    public void Comparison_NullableColumnWithValue_UnwrapsLiftedConversion()
    {
        var (sql, parameters) = Translate(w => w.Cost == 5m);

        sql.Should().Be("[cost] = @p0");
        parameters.Should().BeEquivalentTo(new Dictionary<string, object> { ["p0"] = 5m });
    }

    [Fact]
    public void Comparison_CapturedLocalVariable_BindsCurrentValue()
    {
        var minimum = 10;
        var (sql, parameters) = Translate(w => w.Quantity >= minimum);

        sql.Should().Be("[quantity] >= @p0");
        parameters.Should().BeEquivalentTo(new Dictionary<string, object> { ["p0"] = 10 });
    }

    [Fact]
    public void Comparison_CapturedObjectMember_BindsMemberValue()
    {
        var filter = new Filter { Name = "Gadget" };
        var (sql, parameters) = Translate(w => w.Name == filter.Name);

        sql.Should().Be("[widget_name] = @p0");
        parameters.Should().BeEquivalentTo(new Dictionary<string, object> { ["p0"] = "Gadget" });
    }

    [Fact]
    public void AndAlso_OrElse_AndNot_ComposeWithParenthesizedFragments()
    {
        var (sql, parameters) = Translate(w => (w.Name == "a" && w.Quantity > 1) || !(w.Price == 2m));

        sql.Should().Be("(([widget_name] = @p0 AND [quantity] > @p1) OR (NOT [price] = @p2))");
        parameters.Should().BeEquivalentTo(new Dictionary<string, object>
        {
            ["p0"] = "a",
            ["p1"] = 1,
            ["p2"] = 2m
        });
    }

    [Fact]
    public void Contains_StringConstant_BecomesLikeWithEscapeClause()
    {
        var term = "ab";
        var (sql, parameters) = Translate(w => w.Name.Contains(term));

        sql.Should().Be(@"[widget_name] LIKE @p0 ESCAPE '\'");
        parameters.Should().BeEquivalentTo(new Dictionary<string, object> { ["p0"] = "%ab%" });
    }

    [Fact]
    public void StartsWith_StringConstant_AppendsTrailingWildcardOnly()
    {
        var (sql, parameters) = Translate(w => w.Name.StartsWith("ab"));

        sql.Should().Be(@"[widget_name] LIKE @p0 ESCAPE '\'");
        parameters.Should().BeEquivalentTo(new Dictionary<string, object> { ["p0"] = "ab%" });
    }

    [Fact]
    public void EndsWith_StringConstant_AppendsLeadingWildcardOnly()
    {
        var (sql, parameters) = Translate(w => w.Name.EndsWith("ab"));

        sql.Should().Be(@"[widget_name] LIKE @p0 ESCAPE '\'");
        parameters.Should().BeEquivalentTo(new Dictionary<string, object> { ["p0"] = "%ab" });
    }

    [Fact]
    public void Like_WildcardsAndEscapeCharacterInValue_AreEscaped()
    {
        var term = @"50%_[x]\";
        var (sql, parameters) = Translate(w => w.Name.Contains(term));

        sql.Should().Be(@"[widget_name] LIKE @p0 ESCAPE '\'");
        parameters.Should().BeEquivalentTo(new Dictionary<string, object> { ["p0"] = @"%50\%\_\[x]\\%" });
    }

    [Fact]
    public void Equality_StringContainingQuote_PassesQuoteAsParameter()
    {
        var (sql, parameters) = Translate(w => w.Name == "O'Brien");

        sql.Should().Be("[widget_name] = @p0");
        sql.Should().NotContain(Quote);
        parameters.Should().BeEquivalentTo(new Dictionary<string, object> { ["p0"] = "O'Brien" });
    }

    [Fact]
    public void Contains_StringContainingQuote_PassesQuoteAsParameter()
    {
        var (sql, parameters) = Translate(w => w.Name.Contains("O'Brien"));

        sql.Should().NotContain("O'Brien");
        parameters.Should().BeEquivalentTo(new Dictionary<string, object> { ["p0"] = "%O'Brien%" });
    }

    [Fact]
    public void InjectionAttempt_InCapturedValue_StaysInParameter()
    {
        var input = "x'; DROP TABLE widgets; --";
        var (sql, parameters) = Translate(w => w.Name == input);

        sql.Should().Be("[widget_name] = @p0");
        sql.Should().NotContain("DROP");
        parameters.Should().BeEquivalentTo(new Dictionary<string, object> { ["p0"] = input });
    }

    [Theory]
    [MemberData(nameof(UnsupportedPredicates))]
    public void UnsupportedNode_ReturnsFalseWithoutSql(Expression<Func<Widget, bool>> predicate)
    {
        var translated = SqlPredicateTranslator.TryTranslate(predicate, out var sql, out var parameters);

        translated.Should().BeFalse();
        sql.Should().BeEmpty();
        parameters.Should().BeEmpty();
    }

    public static TheoryData<Expression<Func<Widget, bool>>> UnsupportedPredicates => new()
    {
        w => w.Name.ToUpper() == "A",
        w => w.Name.Contains("a", StringComparison.OrdinalIgnoreCase),
        w => w.Name.Contains('a'),
        w => w.Name.Contains(NullString()),
        w => w.Name.Length > 3,
        w => w.Unmapped == 1,
        w => w.Scratch == "x",
        w => w.Quantity + 1 > 2,
        w => w.Active,
        w => IsPositive(w.Quantity),
        w => w.Quantity > w.Price,
        w => w.Day == DayOfWeek.Monday,
        w => w.Name == "a" && w.Quantity + 1 > 2
    };

    [Fact]
    public void OrderingAgainstNullConstant_FallsBack()
    {
        // Ordering against null is always false in C#; SQL would drop rows differently, so keep it in memory.
        var widget = Expression.Parameter(typeof(Widget), "w");
        var body = Expression.GreaterThan(
            Expression.Property(widget, nameof(Widget.Cost)),
            Expression.Constant(null, typeof(decimal?)));
        var predicate = Expression.Lambda<Func<Widget, bool>>(body, widget);

        var translated = SqlPredicateTranslator.TryTranslate(predicate, out var sql, out var parameters);

        translated.Should().BeFalse();
        sql.Should().BeEmpty();
        parameters.Should().BeEmpty();
    }

    [Fact]
    public async Task Repository_GetAsync_TranslatablePredicate_QueriesDatabaseWithWhereClause()
    {
        var context = new Mock<IDatabaseContext>();
        Dictionary<string, object>? capturedParameters = null;
        string? capturedQuery = null;
        context.Setup(c => c.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<Dictionary<string, object>>()))
            .Callback<string, Dictionary<string, object>?>((query, parameters) =>
            {
                capturedQuery = query;
                capturedParameters = parameters;
            })
            .ReturnsAsync(new List<Dictionary<string, object>>());
        var repository = new Repository<Product>(context.Object);

        var result = await repository.GetAsync(p => p.Name == "O'Brien");

        result.Should().BeEmpty();
        capturedQuery.Should().EndWith("WHERE [Name] = @p0");
        capturedQuery.Should().NotContain("O'Brien");
        capturedParameters.Should().BeEquivalentTo(new Dictionary<string, object> { ["p0"] = "O'Brien" });
    }

    [Fact]
    public async Task Repository_GetAsync_UnsupportedPredicate_LoadsTableAndFiltersInMemory()
    {
        var context = new Mock<IDatabaseContext>();
        string? capturedQuery = null;
        context.Setup(c => c.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<Dictionary<string, object>>()))
            .Callback<string, Dictionary<string, object>?>((query, _) => capturedQuery = query)
            .ReturnsAsync(new List<Dictionary<string, object>>
            {
                new() { { "Id", 1 }, { "Name", "Ab" } },
                new() { { "Id", 2 }, { "Name", "Widget" } }
            });
        var repository = new Repository<Product>(context.Object);

        var result = await repository.GetAsync(p => p.Name.Length > 3);

        capturedQuery.Should().NotContain("WHERE");
        result.Should().ContainSingle().Which.Name.Should().Be("Widget");
    }

    [Theory]
    [MemberData(nameof(SqliteComparablePredicates))]
    public void Translation_OnSqlite_ReturnsSameRowsAsInMemoryFilter(Expression<Func<Widget, bool>> predicate)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var create = connection.CreateCommand())
        {
            create.CommandText = "CREATE TABLE widgets (widget_id INTEGER PRIMARY KEY, widget_name TEXT, description TEXT, quantity INTEGER)";
            create.ExecuteNonQuery();
        }
        var seed = SeedWidgets();
        foreach (var widget in seed)
        {
            using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO widgets (widget_id, widget_name, description, quantity) VALUES (@id, @name, @description, @quantity)";
            insert.Parameters.AddWithValue("@id", widget.Id);
            insert.Parameters.AddWithValue("@name", widget.Name);
            insert.Parameters.AddWithValue("@description", (object?)widget.Description ?? DBNull.Value);
            insert.Parameters.AddWithValue("@quantity", widget.Quantity);
            insert.ExecuteNonQuery();
        }

        var translated = SqlPredicateTranslator.TryTranslate(predicate, out var whereClause, out var parameters);
        translated.Should().BeTrue();

        using var select = connection.CreateCommand();
        select.CommandText = $"SELECT [widget_id] FROM [widgets] WHERE {whereClause}";
        foreach (var (name, value) in parameters)
            select.Parameters.AddWithValue($"@{name}", value);

        var sqlIds = new List<int>();
        using (var reader = select.ExecuteReader())
        {
            while (reader.Read())
                sqlIds.Add(reader.GetInt32(0));
        }

        var expectedIds = seed.AsQueryable().Where(predicate).Select(w => w.Id).ToList();
        sqlIds.Should().BeEquivalentTo(expectedIds);
    }

    public static TheoryData<Expression<Func<Widget, bool>>> SqliteComparablePredicates => new()
    {
        w => w.Name == "O'Brien",
        w => w.Name != "Widget",
        w => w.Name.Contains("%"),
        w => w.Name.StartsWith("_"),
        w => w.Name.EndsWith("\\"),
        w => w.Name.Contains("[x]"),
        w => w.Description == null,
        w => w.Description != null,
        w => w.Description != "desc",
        w => 2 < w.Quantity,
        w => w.Quantity >= 5 && w.Name.Contains("a") || !(w.Quantity == 3)
    };

    // Includes NULL descriptions and LIKE wildcard/escape characters so both engines are exercised on tricky values.
    private static List<Widget> SeedWidgets() =>
    [
        new() { Id = 1, Name = "O'Brien", Description = null, Quantity = 1 },
        new() { Id = 2, Name = "50%_off", Description = "desc", Quantity = 5 },
        new() { Id = 3, Name = "Widget", Description = "desc", Quantity = 3 },
        new() { Id = 4, Name = "a[x]\\", Description = null, Quantity = 7 },
        new() { Id = 5, Name = "_under", Description = "other", Quantity = 2 }
    ];

    private static Expression<Func<Widget, bool>> BuildQuantityComparison(ExpressionType op, int value)
    {
        var widget = Expression.Parameter(typeof(Widget), "w");
        var body = Expression.MakeBinary(op, Expression.Property(widget, nameof(Widget.Quantity)), Expression.Constant(value));
        return Expression.Lambda<Func<Widget, bool>>(body, widget);
    }

    private static (string Sql, Dictionary<string, object> Parameters) Translate(Expression<Func<Widget, bool>> predicate)
    {
        var translated = SqlPredicateTranslator.TryTranslate(predicate, out var sql, out var parameters);
        translated.Should().BeTrue("the predicate is within the supported subset");
        return (sql, parameters);
    }

    private static bool IsPositive(int value) => value > 0;

    private static string NullString() => null!;

    public sealed class Filter
    {
        public string Name { get; set; } = string.Empty;
    }

    public sealed class Widget : BaseEntity
    {
        [Column("widget_id", IsPrimaryKey = true)]
        public int Id { get; set; }

        [Column("widget_name")]
        public string Name { get; set; } = string.Empty;

        [Column("description")]
        public string? Description { get; set; }

        [Column("quantity")]
        public int Quantity { get; set; }

        [Column("price")]
        public decimal Price { get; set; }

        [Column("cost")]
        public decimal? Cost { get; set; }

        [Column("active")]
        public bool Active { get; set; }

        [Column("day")]
        public DayOfWeek Day { get; set; }

        [NotMapped]
        public string Scratch { get; set; } = string.Empty;

        public int Unmapped { get; set; }
    }
}
