#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Linq.Expressions;
using DotnetMicroOrm.Data;
using DotnetMicroOrm.Domain.Models;
using DotnetMicroOrm.Exceptions;
using FluentAssertions;
using Moq;
using Xunit;

namespace DotnetMicroOrm.Tests;

/// <summary>
/// Contains unit tests for the <see cref="BatchUpsertOperation{TEntity}"/> class.
/// Tests cover various scenarios including empty collections, new entity insertion,
/// existing entity updates, batch size validation, entity validation, and
/// multiple batch execution.
/// </summary>
public sealed class BatchUpsertOperationTests
{
	/// <summary>
	/// Builds a mock <see cref="IDatabaseContext"/> for testing purposes.
	/// </summary>
	/// <param name="queryResult">Optional query result to return from ExecuteQueryAsync.</param>
	/// <returns>A mocked <see cref="IDatabaseContext"/> configured for testing.</returns>
	private static Mock<IDatabaseContext> BuildContextMock(
		List<Dictionary<string, object>>? queryResult = null)
	{
		var mock = new Mock<IDatabaseContext>();
		mock.Setup(c => c.GetDatabaseProvider()).Returns(Constants.DatabaseProvider.SqlServer);
		mock.Setup(c => c.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<Dictionary<string, object>>()))
			.ReturnsAsync(queryResult ?? [new Dictionary<string, object> { ["__action"] = "INSERT", ["__row"] = 0 }]);
		return mock;
	}

	/// <summary>
	/// Tests that calling UpsertRangeAsync with an empty list returns an empty results collection
	/// without executing any database queries.
	/// </summary>
	[Fact]
	public async Task UpsertRangeAsync_EmptyList_ReturnsEmptyResults()
	{
		var contextMock = BuildContextMock();
		var upsert = new BatchUpsertOperation<Product>(contextMock.Object);

		var results = await upsert.UpsertRangeAsync([], p => p.Sku);

		results.Should().BeEmpty();
		contextMock.Verify(c => c.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<Dictionary<string, object>>()), Times.Never);
	}

	/// <summary>
	/// Builds OUTPUT rows of INSERT actions, indexed 0..<paramref name="count"/>-1 as the MERGE would return them.
	/// </summary>
	/// <param name="count">Number of rows to return.</param>
	/// <returns>The OUTPUT rows.</returns>
	private static List<Dictionary<string, object>> InsertRows(int count) =>
		Enumerable.Range(0, count)
			.Select(i => new Dictionary<string, object> { ["__action"] = "INSERT", ["__row"] = i })
			.ToList();

	/// <summary>
	/// Tests that calling UpsertAsync with a new entity returns a result indicating the entity was inserted.
	/// </summary>
	[Fact]
	public async Task UpsertAsync_NewEntity_ReturnsInsertedResult()
	{
		var row = new Dictionary<string, object> { ["__action"] = "INSERT", ["__row"] = 0 };
		var contextMock = BuildContextMock([row]);
		var upsert = new BatchUpsertOperation<Product>(contextMock.Object);

		var product = new Product("SKU001", "Widget A", 9.99m, 1);
		var result = await upsert.UpsertAsync(product, p => p.Sku);

		result.WasInserted.Should().BeTrue();
		result.Entity.Should().Be(product);
	}

	/// <summary>
	/// Tests that calling UpsertAsync with an existing entity returns a result indicating the entity was updated.
	/// </summary>
	[Fact]
	public async Task UpsertAsync_ExistingEntity_ReturnsUpdatedResult()
	{
		var row = new Dictionary<string, object> { ["__action"] = "UPDATE", ["__row"] = 0 };
		var contextMock = BuildContextMock([row]);
		var upsert = new BatchUpsertOperation<Product>(contextMock.Object);

		var product = new Product("SKU001", "Widget A Updated", 12.99m, 1);
		var result = await upsert.UpsertAsync(product, p => p.Sku);

		result.WasInserted.Should().BeFalse();
		result.Entity.Should().Be(product);
	}

	/// <summary>
	/// Tests that calling UpsertRangeAsync with an invalid batch size throws ArgumentOutOfRangeException.
	/// </summary>
	[Fact]
	public async Task UpsertRangeAsync_InvalidBatchSize_ThrowsArgumentOutOfRange()
	{
		var contextMock = BuildContextMock();
		var upsert = new BatchUpsertOperation<Product>(contextMock.Object);
		var product = new Product("SKU001", "Widget A", 9.99m, 1);

		var act = () => upsert.UpsertRangeAsync([product], p => p.Sku, batchSize: 0);

		await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
	}

	/// <summary>
	/// Tests that calling UpsertRangeAsync with an invalid entity throws EntityValidationException.
	/// </summary>
	[Fact]
	public async Task UpsertRangeAsync_InvalidEntity_ThrowsEntityValidationException()
	{
		var contextMock = BuildContextMock();
		var upsert = new BatchUpsertOperation<Product>(contextMock.Object);

		// Price <= 0 is invalid per Product.Validate
		var invalidProduct = new Product("SK", "X", -1m, 0);

		var act = () => upsert.UpsertRangeAsync([invalidProduct], p => p.Sku);

		await act.Should().ThrowAsync<EntityValidationException>();
	}

	/// <summary>
	/// Tests that calling UpsertRangeAsync with multiple entities and a small batch size executes multiple database queries.
	/// </summary>
	[Fact]
	public async Task UpsertRangeAsync_MultipleBatches_ExecutesMultipleQueries()
	{
		var contextMock = new Mock<IDatabaseContext>();
		contextMock.Setup(c => c.GetDatabaseProvider()).Returns(Constants.DatabaseProvider.SqlServer);
		// Batches of 2, 2, 1: each MERGE returns one OUTPUT row per source row
		contextMock.SetupSequence(c => c.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<Dictionary<string, object>>()))
			.ReturnsAsync(InsertRows(2))
			.ReturnsAsync(InsertRows(2))
			.ReturnsAsync(InsertRows(1));
		var upsert = new BatchUpsertOperation<Product>(contextMock.Object);

		var products = Enumerable.Range(1, 5)
			.Select(i => new Product($"SKU{i:D3}", $"Widget {i}", 10m * i, 1))
			.ToList();

		// Use batchSize=2 → should trigger 3 MERGE calls
		await upsert.UpsertRangeAsync(products, p => p.Sku, batchSize: 2);

		contextMock.Verify(c => c.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<Dictionary<string, object>>()), Times.Exactly(3));
	}

	/// <summary>
	/// Opens an in-memory SQLite context with an empty Products table whose Sku column has a UNIQUE constraint,
	/// as the ON CONFLICT upsert requires.
	/// </summary>
	/// <returns>An open <see cref="DatabaseContext"/> the caller must dispose.</returns>
	private static async Task<DatabaseContext> CreateSqliteContextAsync()
	{
		var context = new DatabaseContext("Data Source=:memory:", Constants.DatabaseProvider.Sqlite);
		await context.OpenAsync();
		await context.ExecuteNonQueryAsync(
			"""
			CREATE TABLE Products (
				Id INTEGER PRIMARY KEY AUTOINCREMENT,
				Sku TEXT NOT NULL UNIQUE,
				Name TEXT NOT NULL,
				Description TEXT NULL,
				Price NUMERIC NOT NULL,
				CostPrice NUMERIC NULL,
				CategoryId INTEGER NOT NULL,
				StockQuantity INTEGER NOT NULL,
				IsActive INTEGER NOT NULL,
				CreatedDate TEXT NOT NULL,
				ModifiedDate TEXT NULL
			)
			""");
		return context;
	}

	/// <summary>
	/// Inserts a product row directly, bypassing the upsert under test, to set up an existing key.
	/// </summary>
	/// <param name="context">Open SQLite context.</param>
	/// <param name="sku">SKU to insert.</param>
	/// <param name="name">Product name to insert.</param>
	private static Task SeedProductAsync(DatabaseContext context, string sku, string name) =>
		context.ExecuteNonQueryAsync(
			$"INSERT INTO Products (Sku, Name, Price, CategoryId, StockQuantity, IsActive, CreatedDate) " +
			$"VALUES ('{sku}', '{name}', 5, 1, 0, 1, '2026-01-01 00:00:00')");

	/// <summary>
	/// Builds a valid product with the given SKU and name.
	/// </summary>
	private static Product NewProduct(string sku, string name) => new(sku, name, 10m, 1);

	/// <summary>
	/// Tests that on SQLite a mixed batch reports WasInserted per row in input order, updates the existing
	/// row in place, and assigns generated IDs to every entity.
	/// </summary>
	[Fact]
	public async Task UpsertRangeAsync_SqliteMixedBatch_ReportsInsertOrUpdatePerRow()
	{
		await using var context = await CreateSqliteContextAsync();
		await SeedProductAsync(context, "SKU-A", "Old A");
		var existingId = Convert.ToInt32(await context.ExecuteScalarAsync("SELECT Id FROM Products WHERE Sku = 'SKU-A'"));
		var upsert = new BatchUpsertOperation<Product>(context);

		var products = new List<Product> { NewProduct("SKU-B", "New B"), NewProduct("SKU-A", "Updated A"), NewProduct("SKU-C", "New C") };
		var results = await upsert.UpsertRangeAsync(products, p => p.Sku);

		results.Select(r => r.WasInserted).Should().Equal(true, false, true);
		results[1].Entity.Should().BeSameAs(products[1]);
		products[1].Id.Should().Be(existingId);
		products[0].Id.Should().BeGreaterThan(0);
		products[2].Id.Should().BeGreaterThan(0);
		products[0].Id.Should().NotBe(products[2].Id);

		var stored = await context.ExecuteQueryAsync("SELECT Sku, Name FROM Products ORDER BY Sku");
		stored.Should().HaveCount(3);
		stored.Select(r => (string)r["Name"]).Should().Equal("Updated A", "New B", "New C");
	}

	/// <summary>
	/// Tests that repeating an upsert on SQLite reports every row as updated, keeps the same IDs,
	/// and does not create duplicate rows.
	/// </summary>
	[Fact]
	public async Task UpsertRangeAsync_SqliteRepeatedBatch_UpdatesWithoutDuplicates()
	{
		await using var context = await CreateSqliteContextAsync();
		var upsert = new BatchUpsertOperation<Product>(context);
		var first = await upsert.UpsertRangeAsync([NewProduct("SKU-X", "Widget X"), NewProduct("SKU-Y", "Widget Y")], p => p.Sku);
		var firstIds = first.Select(r => r.Entity.Id).ToList();

		var second = await upsert.UpsertRangeAsync([NewProduct("SKU-X", "Widget X2"), NewProduct("SKU-Y", "Widget Y2")], p => p.Sku);

		first.Select(r => r.WasInserted).Should().Equal(true, true);
		second.Select(r => r.WasInserted).Should().Equal(false, false);
		second.Select(r => r.Entity.Id).Should().Equal(firstIds);
		var count = Convert.ToInt32(await context.ExecuteScalarAsync("SELECT COUNT(*) FROM Products"));
		count.Should().Be(2);
	}

	/// <summary>
	/// Tests that on SQLite, when a large input is split into batches, existing keys are detected per batch
	/// and rows keep their input order.
	/// </summary>
	[Fact]
	public async Task UpsertRangeAsync_SqliteChunkedMixedBatches_ReportsCorrectlyAcrossBatches()
	{
		await using var context = await CreateSqliteContextAsync();
		await SeedProductAsync(context, "SKU-001", "Old 1");
		await SeedProductAsync(context, "SKU-004", "Old 4");
		var seededIds = (await context.ExecuteQueryAsync("SELECT Sku, Id FROM Products ORDER BY Sku"))
			.ToDictionary(r => (string)r["Sku"], r => Convert.ToInt32(r["Id"]));
		var upsert = new BatchUpsertOperation<Product>(context);

		var products = Enumerable.Range(1, 5)
			.Select(i => NewProduct($"SKU-{i:D3}", $"Name {i}"))
			.ToList();
		// Batches: [001, 002], [003, 004], [005]
		var results = await upsert.UpsertRangeAsync(products, p => p.Sku, batchSize: 2);

		results.Select(r => r.WasInserted).Should().Equal(false, true, true, false, true);
		products[0].Id.Should().Be(seededIds["SKU-001"]);
		products[3].Id.Should().Be(seededIds["SKU-004"]);
		products.Select(p => p.Id).Should().OnlyHaveUniqueItems().And.OnlyContain(id => id > 0);
		var count = Convert.ToInt32(await context.ExecuteScalarAsync("SELECT COUNT(*) FROM Products"));
		count.Should().Be(5);
	}
}