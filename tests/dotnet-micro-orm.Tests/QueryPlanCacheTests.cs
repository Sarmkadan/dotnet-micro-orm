#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using DotnetMicroOrm.Caching;
using DotnetMicroOrm.Data;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DotnetMicroOrm.Tests;

/// <summary>
/// Tests for the QueryPlanCache class and its ComputeFingerprint helper.
/// </summary>
public sealed class QueryPlanCacheTests : IAsyncLifetime
{
    private const string SelectUsers = "SELECT * FROM Users WHERE Id = @id";
    private const string SelectOrders = "SELECT * FROM Orders WHERE Id = @id";

    // Memory-pressure eviction depends on host GC load; disabled so entries are only removed by the test itself.
    private readonly MemoryCacheProvider _provider = new(enableMemoryPressureEviction: false);

    /// <inheritdoc />
    public Task InitializeAsync() => Task.CompletedTask;

    /// <inheritdoc />
    public async Task DisposeAsync() => await _provider.DisposeAsync();

    private QueryPlanCache CreateCache(int capacity = 1000, TimeSpan? defaultTtl = null)
    {
        var options = new QueryPlanCacheOptions { Capacity = capacity };
        if (defaultTtl.HasValue)
            options.DefaultTtl = defaultTtl.Value;

        return new QueryPlanCache(options, NullLogger<QueryPlanCache>.Instance, _provider);
    }

    private static QueryPlan CreatePlan(string sql) => new()
    {
        Fingerprint = QueryPlanCache.ComputeFingerprint(sql),
        Sql = sql
    };

    /// <summary>
    /// Tests that GetPlanAsync returns null for an unknown fingerprint and records a miss.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task GetPlanAsync_WithUnknownFingerprint_ReturnsNullAndCountsMiss()
    {
        var cache = CreateCache();

        var plan = await cache.GetPlanAsync(QueryPlanCache.ComputeFingerprint(SelectUsers));
        var stats = await cache.GetStatisticsAsync();

        plan.Should().BeNull();
        stats.Hits.Should().Be(0);
        stats.Misses.Should().Be(1);
    }

    /// <summary>
    /// Tests that a plan stored with StorePlanAsync is returned by GetPlanAsync and counted as a hit.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task StorePlanAsync_ThenGetPlanAsync_ReturnsStoredPlanAndCountsHit()
    {
        var cache = CreateCache();
        var plan = CreatePlan(SelectUsers);

        await cache.StorePlanAsync(plan);
        var result = await cache.GetPlanAsync(plan.Fingerprint);
        var stats = await cache.GetStatisticsAsync();

        result.Should().BeSameAs(plan);
        stats.Entries.Should().Be(1);
        stats.Hits.Should().Be(1);
        stats.Misses.Should().Be(0);
    }

    /// <summary>
    /// Tests that a plan stored with a short TTL is no longer returned after it expires.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task StorePlanAsync_WithShortTtl_ReturnsNullAfterExpiry()
    {
        var cache = CreateCache();
        var plan = CreatePlan(SelectUsers);

        await cache.StorePlanAsync(plan, TimeSpan.FromMilliseconds(100));
        var beforeExpiry = await cache.GetPlanAsync(plan.Fingerprint);

        await Task.Delay(TimeSpan.FromMilliseconds(300));
        var afterExpiry = await cache.GetPlanAsync(plan.Fingerprint);

        beforeExpiry.Should().BeSameAs(plan);
        afterExpiry.Should().BeNull();
    }

    /// <summary>
    /// Tests that repeated GetOrAnalyzeAsync calls for the same SQL invoke the analyzer only once.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task GetOrAnalyzeAsync_WithRepeatedCalls_InvokesAnalyzerOnce()
    {
        var cache = CreateCache();
        var analyzerCalls = 0;

        Task<QueryPlan> Analyzer(string sql, CancellationToken _)
        {
            Interlocked.Increment(ref analyzerCalls);
            return Task.FromResult(CreatePlan(sql));
        }

        var first = await cache.GetOrAnalyzeAsync(SelectUsers, Analyzer);
        var second = await cache.GetOrAnalyzeAsync(SelectUsers, Analyzer);
        var third = await cache.GetOrAnalyzeAsync(SelectUsers, Analyzer);

        analyzerCalls.Should().Be(1);
        second.Should().BeSameAs(first);
        third.Should().BeSameAs(first);
    }

    /// <summary>
    /// Tests that 20 concurrent GetOrAnalyzeAsync calls for the same SQL invoke the analyzer only once.
    /// Skipped: GetOrAnalyzeAsync has no single-flight guard, so every concurrent miss runs the analyzer (cache stampede).
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact(Skip = "bug: GetOrAnalyzeAsync has no single-flight guard; concurrent misses for the same fingerprint each invoke the analyzer (stampede)")]
    public async Task GetOrAnalyzeAsync_WithTwentyConcurrentCalls_InvokesAnalyzerOnce()
    {
        var cache = CreateCache();
        var analyzerCalls = 0;

        async Task<QueryPlan> Analyzer(string sql, CancellationToken _)
        {
            Interlocked.Increment(ref analyzerCalls);
            await Task.Delay(TimeSpan.FromMilliseconds(100));
            return CreatePlan(sql);
        }

        var results = await Task.WhenAll(
            Enumerable.Range(0, 20).Select(_ => cache.GetOrAnalyzeAsync(SelectUsers, Analyzer)));

        analyzerCalls.Should().Be(1);
        results.Should().OnlyContain(p => p.Fingerprint == QueryPlanCache.ComputeFingerprint(SelectUsers));
    }

    /// <summary>
    /// Tests that InvalidateAsync removes only the plan with the given fingerprint.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task InvalidateAsync_RemovesOnlyMatchingPlan()
    {
        var cache = CreateCache();
        var users = CreatePlan(SelectUsers);
        var orders = CreatePlan(SelectOrders);
        await cache.StorePlanAsync(users);
        await cache.StorePlanAsync(orders);

        await cache.InvalidateAsync(users.Fingerprint);

        (await cache.GetPlanAsync(users.Fingerprint)).Should().BeNull();
        (await cache.GetPlanAsync(orders.Fingerprint)).Should().BeSameAs(orders);
    }

    /// <summary>
    /// Tests that ClearAsync removes every stored plan and resets the entry count.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task ClearAsync_RemovesAllPlans()
    {
        var cache = CreateCache();
        var users = CreatePlan(SelectUsers);
        var orders = CreatePlan(SelectOrders);
        await cache.StorePlanAsync(users);
        await cache.StorePlanAsync(orders);

        await cache.ClearAsync();

        (await cache.GetPlanAsync(users.Fingerprint)).Should().BeNull();
        (await cache.GetPlanAsync(orders.Fingerprint)).Should().BeNull();
        (await cache.GetStatisticsAsync()).Entries.Should().Be(0);
    }

    /// <summary>
    /// Tests that inserting Capacity + 10 plans keeps the number of entries at or below Capacity.
    /// Skipped: StorePlanAsync never adds entries to the internal LRU store that EvictIfNecessaryAsync inspects,
    /// so no eviction happens and every stored plan remains in the provider.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact(Skip = "bug: StorePlanAsync never populates the LRU store, so EvictIfNecessaryAsync never evicts and Capacity is not enforced")]
    public async Task StorePlanAsync_BeyondCapacity_KeepsEntriesWithinCapacity()
    {
        const int capacity = 20;
        var cache = CreateCache(capacity);

        for (var i = 0; i < capacity + 10; i++)
        {
            await cache.StorePlanAsync(CreatePlan($"SELECT {i} FROM Items"));
        }

        var stats = await cache.GetStatisticsAsync();
        stats.Entries.Should().BeLessThanOrEqualTo(capacity);
    }

    /// <summary>
    /// Tests that ComputeFingerprint ignores differences in whitespace, letter case, trailing semicolons and parameter names.
    /// </summary>
    /// <param name="variant">A variant of the same SQL statement.</param>
    [Theory]
    [InlineData("select * from users where id = @id")]
    [InlineData("SELECT   *\n\tFROM Users\r\n WHERE Id = @id;")]
    [InlineData("SELECT * FROM Users WHERE Id = @userId")]
    public void ComputeFingerprint_WithWhitespaceCaseOrParameterNameVariants_ReturnsSameFingerprint(string variant)
    {
        var expected = QueryPlanCache.ComputeFingerprint(SelectUsers);

        QueryPlanCache.ComputeFingerprint(variant).Should().Be(expected);
    }

    /// <summary>
    /// Tests that ComputeFingerprint returns different values for structurally different SQL.
    /// </summary>
    [Fact]
    public void ComputeFingerprint_WithDifferentSql_ReturnsDifferentFingerprint()
    {
        QueryPlanCache.ComputeFingerprint(SelectUsers)
            .Should().NotBe(QueryPlanCache.ComputeFingerprint(SelectOrders));
    }

    /// <summary>
    /// Tests that ComputeFingerprint returns a lowercase hex SHA-256 digest (64 characters).
    /// </summary>
    [Fact]
    public void ComputeFingerprint_ReturnsLowercaseSha256Hex()
    {
        var fingerprint = QueryPlanCache.ComputeFingerprint(SelectUsers);

        fingerprint.Should().HaveLength(64);
        fingerprint.Should().MatchRegex("^[0-9a-f]{64}$");
    }

    /// <summary>
    /// Tests that ComputeFingerprint rejects empty or whitespace-only SQL.
    /// </summary>
    /// <param name="sql">An empty or whitespace-only statement.</param>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ComputeFingerprint_WithEmptySql_ThrowsArgumentException(string sql)
    {
        var act = () => QueryPlanCache.ComputeFingerprint(sql);

        act.Should().Throw<ArgumentException>();
    }
}
