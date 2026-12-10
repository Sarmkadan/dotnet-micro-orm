#nullable enable

using DotnetMicroOrm.Constants;
using DotnetMicroOrm.Data;
using DotnetMicroOrm.Domain.Models;
using DotnetMicroOrm.Exceptions;
using FluentAssertions;
using Moq;
using Xunit;

namespace DotnetMicroOrm.Tests;

/// <summary>
/// Unit tests for the BatchUpsertOperation class.
/// </summary>
public sealed class BatchUpsertOperationUnitTests
{
    private readonly Mock<IDatabaseContext> _contextMock = new();
    private readonly BatchUpsertOperation<User> _batchUpsert;

    /// <summary>
    /// Initializes a new instance of the BatchUpsertOperationUnitTests class.
    /// </summary>
    public BatchUpsertOperationUnitTests()
    {
        _batchUpsert = new BatchUpsertOperation<User>(_contextMock.Object);
    }

    /// <summary>
    /// Tests that the constructor throws an ArgumentNullException when the context is null.
    /// </summary>
    [Fact]
    public void Constructor_WithNullContext_ThrowsArgumentNullException()
    {
        var act = () => new BatchUpsertOperation<User>(null!);

        act.Should().Throw<ArgumentNullException>().WithParameterName("context");
    }

    /// <summary>
    /// Tests that the UpsertAsync method throws an ArgumentNullException when the entity is null.
    /// </summary>
    /// <param name="entity">The entity to upsert.</param>
    [Fact]
    public async Task UpsertAsync_WithNullEntity_ThrowsArgumentNullException()
    {
        var act = () => _batchUpsert.UpsertAsync(null!, u => u.Id);

        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("entity");
    }

    /// <summary>
    /// Tests that the UpsertAsync method throws an ArgumentNullException when the key selector is null.
    /// </summary>
    /// <param name="keySelector">The key selector.</param>
    [Fact]
    public async Task UpsertAsync_WithNullKeySelector_ThrowsArgumentNullException()
    {
        var user = new User("test", "test@example.com", "hashedpassword1234567890123456789012");
        var act = () => _batchUpsert.UpsertAsync(user, null!);

        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("keySelector");
    }

    /// <summary>
    /// Tests that the UpsertAsync method throws an EntityValidationException when the entity is invalid.
    /// </summary>
    [Fact]
    public async Task UpsertAsync_WithInvalidEntity_ThrowsEntityValidationException()
    {
        var user = new User { Username = "", Email = "test@example.com", PasswordHash = "hash" };
        var act = () => _batchUpsert.UpsertAsync(user, u => u.Id);

        await act.Should().ThrowAsync<EntityValidationException>();
    }

    /// <summary>
    /// Tests that the UpsertAsync method returns an upsert result when the entity is valid.
    /// </summary>
    /// <returns>The upsert result.</returns>
    [Fact]
    public async Task UpsertAsync_WithValidEntity_ReturnsUpsertResult()
    {
        var user = new User("test", "test@example.com", "hashedpassword1234567890123456789012");

        _contextMock.Setup(c => c.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<Dictionary<string, object>>()))
            .ReturnsAsync(new List<Dictionary<string, object>>
            {
                new() { { "Id", 1 }, { "__action", "INSERT" }, { "__row", 0 } }
            });

        var result = await _batchUpsert.UpsertAsync(user, u => u.Id);

        result.Should().NotBeNull();
        result.Entity.Id.Should().BeGreaterThan(0);
        result.WasInserted.Should().BeTrue();
    }

    /// <summary>
    /// Tests that the UpsertRangeAsync method throws an ArgumentNullException when the entities are null.
    /// </summary>
    /// <param name="entities">The entities to upsert.</param>
    [Fact]
    public async Task UpsertRangeAsync_WithNullEntities_ThrowsArgumentNullException()
    {
        var act = () => _batchUpsert.UpsertRangeAsync(null!, u => u.Id);

        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("entities");
    }

    /// <summary>
    /// Tests that the UpsertRangeAsync method throws an ArgumentNullException when the key selector is null.
    /// </summary>
    /// <param name="keySelector">The key selector.</param>
    [Fact]
    public async Task UpsertRangeAsync_WithNullKeySelector_ThrowsArgumentNullException()
    {
        var users = new List<User> { new User("test", "test@example.com", "hashedpassword1234567890123456789012") };
        var act = () => _batchUpsert.UpsertRangeAsync(users, null!);

        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("keySelector");
    }

    /// <summary>
    /// Tests that the UpsertRangeAsync method throws an ArgumentOutOfRangeException when the batch size is invalid.
    /// </summary>
    [Fact]
    public async Task UpsertRangeAsync_WithInvalidBatchSize_ThrowsArgumentOutOfRangeException()
    {
        var users = new List<User> { new User("test", "test@example.com", "hashedpassword1234567890123456789012") };
        var act = () => _batchUpsert.UpsertRangeAsync(users, u => u.Id, 0);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// Tests that the UpsertRangeAsync method throws an ArgumentOutOfRangeException when the batch size is too large.
    /// </summary>
    [Fact]
    public async Task UpsertRangeAsync_WithTooLargeBatchSize_ThrowsArgumentOutOfRangeException()
    {
        var users = new List<User> { new User("test", "test@example.com", "hashedpassword1234567890123456789012") };
        var act = () => _batchUpsert.UpsertRangeAsync(users, u => u.Id, 10001);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// Tests that the UpsertRangeAsync method returns an empty list when the input list is empty.
    /// </summary>
    /// <returns>The list of upsert results.</returns>
    [Fact]
    public async Task UpsertRangeAsync_WithEmptyList_ReturnsEmptyList()
    {
        var result = await _batchUpsert.UpsertRangeAsync(new List<User>(), u => u.Id);

        result.Should().BeEmpty();
    }

    /// <summary>
    /// Tests that the UpsertRangeAsync method throws an EntityValidationException when the entity is invalid.
    /// </summary>
    [Fact]
    public async Task UpsertRangeAsync_WithInvalidEntity_ThrowsEntityValidationException()
    {
        var users = new List<User> { new User { Username = "", Email = "test@example.com", PasswordHash = "hash" } };
        var act = () => _batchUpsert.UpsertRangeAsync(users, u => u.Id);

        await act.Should().ThrowAsync<EntityValidationException>();
    }

    /// <summary>
    /// Tests that the UpsertRangeAsync method returns multiple upsert results when the entities are valid.
    /// </summary>
    /// <returns>The list of upsert results.</returns>
    [Fact]
    public async Task UpsertRangeAsync_WithValidEntities_ReturnsMultipleResults()
    {
        var users = new List<User>
        {
            new User("user1", "user1@example.com", "hashedpassword1234567890123456789012"),
            new User("user2", "user2@example.com", "hashedpassword1234567890123456789012")
        };

        _contextMock.Setup(c => c.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<Dictionary<string, object>>()))
            .ReturnsAsync(new List<Dictionary<string, object>>
            {
                new() { { "Id", 1 }, { "__action", "INSERT" }, { "__row", 0 } },
                new() { { "Id", 2 }, { "__action", "INSERT" }, { "__row", 1 } }
            });

        var results = await _batchUpsert.UpsertRangeAsync(users, u => u.Id);

        results.Should().HaveCount(2);
        results[0].WasInserted.Should().BeTrue();
        results[1].WasInserted.Should().BeTrue();
    }

    /// <summary>
    /// Tests that the UpsertRangeAsync method returns the correct number of results when the batch size is specified.
    /// </summary>
    /// <param name="batchSize">The batch size.</param>
    /// <returns>The list of upsert results.</returns>
    [Fact]
    public async Task UpsertRangeAsync_WithBatchSize_ReturnsCorrectNumberOfResults()
    {
        var users = new List<User>
        {
            new User("user1", "user1@example.com", "hashedpassword1234567890123456789012"),
            new User("user2", "user2@example.com", "hashedpassword1234567890123456789012"),
            new User("user3", "user3@example.com", "hashedpassword1234567890123456789012")
        };

        // Batches of 2 and 1: each MERGE returns one OUTPUT row per source row
        _contextMock.SetupSequence(c => c.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<Dictionary<string, object>>()))
            .ReturnsAsync(new List<Dictionary<string, object>>
            {
                new() { { "Id", 1 }, { "__action", "INSERT" }, { "__row", 0 } },
                new() { { "Id", 2 }, { "__action", "INSERT" }, { "__row", 1 } }
            })
            .ReturnsAsync(new List<Dictionary<string, object>>
            {
                new() { { "Id", 3 }, { "__action", "INSERT" }, { "__row", 0 } }
            });

        var results = await _batchUpsert.UpsertRangeAsync(users, u => u.Id, batchSize: 2);

        results.Should().HaveCount(3);
    }

    /// <summary>
    /// Tests that the GetTableName method returns the correct table name.
    /// </summary>
    /// <returns>The table name.</returns>
    [Fact]
    public void GetTableName_ReturnsCorrectTableName()
    {
        var tableName = _batchUpsert.GetTableName();

        tableName.Should().Be("Users");
    }

    /// <summary>
    /// Tests that the GetTableSchema method returns the correct schema.
    /// </summary>
    /// <returns>The schema.</returns>
    [Fact]
    public void GetTableSchema_ReturnsCorrectSchema()
    {
        var schema = _batchUpsert.GetTableSchema();

        schema.Should().Be("dbo");
    }

    /// <summary>
    /// Tests that MERGE OUTPUT rows returned in reverse order are mapped to their entities by row index,
    /// so each entity receives its own generated Id and action.
    /// </summary>
    [Fact]
    public async Task UpsertRangeAsync_SqlServerOutputInReverseOrder_MapsIdAndActionByRowIndex()
    {
        var users = new List<User>
        {
            new("user1", "user1@example.com", "hashedpassword1234567890123456789012"),
            new("user2", "user2@example.com", "hashedpassword1234567890123456789012"),
            new("user3", "user3@example.com", "hashedpassword1234567890123456789012")
        };

        // Row 1 matched an existing row (UPDATE); the others were inserted. OUTPUT order is reversed.
        var fake = new FakeSqlServerContext(
        [
            new() { { "__row", 2 }, { "Id", 102 }, { "__action", "INSERT" } },
            new() { { "__row", 1 }, { "Id", 101 }, { "__action", "UPDATE" } },
            new() { { "__row", 0 }, { "Id", 100 }, { "__action", "INSERT" } }
        ]);
        var upsert = new BatchUpsertOperation<User>(fake);

        var results = await upsert.UpsertRangeAsync(users, u => u.Username);

        results.Should().HaveCount(3);
        results[0].Entity.Should().BeSameAs(users[0]);
        results[0].Entity.Id.Should().Be(100);
        results[0].WasInserted.Should().BeTrue();
        results[1].Entity.Should().BeSameAs(users[1]);
        results[1].Entity.Id.Should().Be(101);
        results[1].WasInserted.Should().BeFalse();
        results[2].Entity.Should().BeSameAs(users[2]);
        results[2].Entity.Id.Should().Be(102);
        results[2].WasInserted.Should().BeTrue();
    }

    /// <summary>
    /// Tests that the generated MERGE statement gives every source row a row index and projects it through OUTPUT.
    /// </summary>
    [Fact]
    public async Task UpsertRangeAsync_SqlServer_GeneratedSqlContainsRowIndexColumn()
    {
        var users = new List<User>
        {
            new("user1", "user1@example.com", "hashedpassword1234567890123456789012"),
            new("user2", "user2@example.com", "hashedpassword1234567890123456789012")
        };
        var fake = new FakeSqlServerContext(
        [
            new() { { "__row", 1 }, { "Id", 2 }, { "__action", "INSERT" } },
            new() { { "__row", 0 }, { "Id", 1 }, { "__action", "INSERT" } }
        ]);
        var upsert = new BatchUpsertOperation<User>(fake);

        await upsert.UpsertRangeAsync(users, u => u.Username);

        fake.ExecutedSql.Should().NotBeNull();
        fake.ExecutedSql.Should().Contain("0 AS [__row]");
        fake.ExecutedSql.Should().Contain("1 AS [__row]");
        fake.ExecutedSql.Should().Contain("OUTPUT $action AS [__action], inserted.[Id] AS [Id], src.[__row] AS [__row]");
    }

    /// <summary>
    /// Tests that an OrmException is thrown when the MERGE OUTPUT row count differs from the batch size,
    /// instead of silently defaulting the missing results.
    /// </summary>
    [Fact]
    public async Task UpsertRangeAsync_SqlServerOutputRowCountMismatch_ThrowsOrmException()
    {
        var users = new List<User>
        {
            new("user1", "user1@example.com", "hashedpassword1234567890123456789012"),
            new("user2", "user2@example.com", "hashedpassword1234567890123456789012")
        };
        var fake = new FakeSqlServerContext(
        [
            new() { { "__row", 0 }, { "Id", 1 }, { "__action", "INSERT" } }
        ]);
        var upsert = new BatchUpsertOperation<User>(fake);

        var act = () => upsert.UpsertRangeAsync(users, u => u.Username);

        await act.Should().ThrowAsync<OrmException>();
    }

    /// <summary>
    /// Tests that an OrmException is thrown when an OUTPUT row carries no row index.
    /// </summary>
    [Fact]
    public async Task UpsertRangeAsync_SqlServerOutputMissingRowIndex_ThrowsOrmException()
    {
        var users = new List<User> { new("user1", "user1@example.com", "hashedpassword1234567890123456789012") };
        var fake = new FakeSqlServerContext(
        [
            new() { { "Id", 1 }, { "__action", "INSERT" } }
        ]);
        var upsert = new BatchUpsertOperation<User>(fake);

        var act = () => upsert.UpsertRangeAsync(users, u => u.Username);

        await act.Should().ThrowAsync<OrmException>();
    }

    /// <summary>
    /// In-memory <see cref="IDatabaseContext"/> for SQL Server that records the executed statement
    /// and returns the OUTPUT rows supplied by the test.
    /// </summary>
    private sealed class FakeSqlServerContext : IDatabaseContext
    {
        private readonly List<Dictionary<string, object>> _outputRows;

        public FakeSqlServerContext(List<Dictionary<string, object>> outputRows)
        {
            _outputRows = outputRows;
        }

        /// <summary>Gets the last SQL statement passed to <see cref="ExecuteQueryAsync"/>.</summary>
        public string? ExecutedSql { get; private set; }

        public Task<List<Dictionary<string, object>>> ExecuteQueryAsync(string query, Dictionary<string, object>? parameters = null)
        {
            ExecutedSql = query;
            return Task.FromResult(_outputRows);
        }

        public DatabaseProvider GetDatabaseProvider() => DatabaseProvider.SqlServer;

        public Task<bool> OpenAsync() => Task.FromResult(true);

        public Task<bool> CloseAsync() => Task.FromResult(true);

        public Task<bool> TestConnectionAsync() => Task.FromResult(true);

        public Task<object?> ExecuteScalarAsync(string query, Dictionary<string, object>? parameters = null) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<Dictionary<string, object>> ExecuteStreamAsync(string query, Dictionary<string, object>? parameters = null) =>
            throw new NotSupportedException();

        public Task<int> ExecuteNonQueryAsync(string query, Dictionary<string, object>? parameters = null) =>
            throw new NotSupportedException();

        public Task<bool> BeginTransactionAsync(TransactionIsolationLevel isolationLevel) => Task.FromResult(true);

        public Task<bool> CommitAsync() => Task.FromResult(true);

        public Task<bool> RollbackAsync() => Task.FromResult(true);

        public string GetConnectionString() => string.Empty;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
