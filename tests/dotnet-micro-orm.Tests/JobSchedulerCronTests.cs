#nullable enable

// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using DotnetMicroOrm.BackgroundJobs;
using FluentAssertions;
using Xunit;

namespace DotnetMicroOrm.Tests;

/// <summary>
/// Tests for cron parsing in <see cref="JobScheduler.GetNextOccurrence"/> and for execution history
/// recorded by <see cref="JobScheduler.ExecuteJobAsync"/>.
/// </summary>
public sealed class JobSchedulerCronTests
{
    [Fact]
    public void GetNextOccurrence_EveryFifteenMinutes_FromSevenPastTen_ReturnsTenFifteen()
    {
        var result = JobScheduler.GetNextOccurrence("*/15 * * * *", Utc(2026, 12, 11, 10, 7, 0));

        result.Should().Be(Utc(2026, 12, 11, 10, 15, 0));
    }

    [Fact]
    public void GetNextOccurrence_EveryFifteenMinutes_FromExactMatch_ReturnsNextSlot()
    {
        // The result must be strictly after the reference instant, so an exact match is skipped.
        var result = JobScheduler.GetNextOccurrence("*/15 * * * *", Utc(2026, 12, 11, 10, 15, 0));

        result.Should().Be(Utc(2026, 12, 11, 10, 30, 0));
    }

    [Fact]
    public void GetNextOccurrence_Midnight_FromTwentyThreeFiftyNineThirty_ReturnsNextDayMidnight()
    {
        var result = JobScheduler.GetNextOccurrence("0 0 * * *", Utc(2026, 12, 11, 23, 59, 30));

        result.Should().Be(Utc(2026, 12, 12, 0, 0, 0));
    }

    [Fact]
    public void GetNextOccurrence_DayOfWeekMonday_FromSunday_ReturnsMondayMorning()
    {
        // 2026-12-13 is a Sunday.
        var sunday = Utc(2026, 12, 13, 10, 0, 0);
        sunday.DayOfWeek.Should().Be(DayOfWeek.Sunday);

        var result = JobScheduler.GetNextOccurrence("0 9 * * 1", sunday);

        result.Should().Be(Utc(2026, 12, 14, 9, 0, 0));
        result!.Value.DayOfWeek.Should().Be(DayOfWeek.Monday);
    }

    [Fact]
    public void GetNextOccurrence_OnDecember31_RollsOverIntoNewYear()
    {
        var result = JobScheduler.GetNextOccurrence("0 0 * * *", Utc(2026, 12, 31, 12, 0, 0));

        result.Should().Be(Utc(2027, 1, 1, 0, 0, 0));
    }

    [Fact]
    public void GetNextOccurrence_January1stYearly_FromLateDecember_ReturnsNextYear()
    {
        var result = JobScheduler.GetNextOccurrence("0 0 1 1 *", Utc(2026, 12, 31, 23, 59, 0));

        result.Should().Be(Utc(2027, 1, 1, 0, 0, 0));
    }

    [Fact]
    public void GetNextOccurrence_Feb29_FromNonLeapYear_ReturnsNextLeapDay()
    {
        // 2027 is not a leap year; the search continues to 2028-02-29 (inside the four-year window).
        var result = JobScheduler.GetNextOccurrence("0 0 29 2 *", Utc(2027, 3, 1, 0, 0, 0));

        result.Should().Be(Utc(2028, 2, 29, 0, 0, 0));
    }

    [Fact]
    public void GetNextOccurrence_NeverMatchingDate_ReturnsNull()
    {
        // February never has a 30th day, so no occurrence exists in the search window.
        var result = JobScheduler.GetNextOccurrence("0 0 30 2 *", Utc(2026, 12, 11, 0, 0, 0));

        result.Should().BeNull();
    }

    [Theory]
    [InlineData("61 * * * *")]
    [InlineData("* 24 * * *")]
    [InlineData("* * 0 * *")]
    [InlineData("* * * 13 *")]
    [InlineData("* * * * 7")]
    [InlineData("abc")]
    [InlineData("* * * *")]
    [InlineData("* * * * * *")]
    [InlineData("*/0 * * * *")]
    [InlineData("10-5 * * * *")]
    [InlineData("1-2-3 * * * *")]
    [InlineData("x/5 * * * *")]
    [InlineData("")]
    [InlineData("   ")]
    public void GetNextOccurrence_InvalidExpression_ReturnsNull(string expression)
    {
        var result = JobScheduler.GetNextOccurrence(expression, Utc(2026, 12, 11, 10, 7, 0));

        result.Should().BeNull();
    }

    [Fact]
    public void GetNextOccurrence_ResultIsAlwaysStrictlyAfterFromWithZeroSeconds()
    {
        string[] expressions =
        [
            "*/15 * * * *",
            "0 0 * * *",
            "0 9 * * 1",
            "0 0 29 2 *",
            "5,10-12 */2 * * 1-5",
            "30 2 */3 * *",
        ];

        DateTime[] references =
        [
            Utc(2026, 12, 11, 10, 7, 33),
            Utc(2026, 12, 31, 23, 59, 59),
            Utc(2027, 3, 1, 0, 0, 0),
            Utc(2028, 2, 29, 0, 0, 0),
            Utc(2026, 3, 29, 2, 30, 0),
        ];

        foreach (var expression in expressions)
        {
            foreach (var reference in references)
            {
                var result = JobScheduler.GetNextOccurrence(expression, reference);

                result.Should().NotBeNull($"'{expression}' should match after {reference:O}");
                result!.Value.Should().BeAfter(reference, $"'{expression}' after {reference:O}");
                result.Value.Second.Should().Be(0, $"'{expression}' after {reference:O}");
                result.Value.Millisecond.Should().Be(0, $"'{expression}' after {reference:O}");
            }
        }
    }

    /// <summary>
    /// Standard cron matches a date when either the day-of-month or the day-of-week field matches
    /// if both are restricted. This implementation requires both, so the expected date below is
    /// the first run under standard semantics (Monday 2026-12-14 09:00), not the code's result.
    /// </summary>
    [Fact(Skip = "Known divergence: GetNextOccurrence ANDs day-of-month and day-of-week when both are restricted; standard cron ORs them (here it would return 2027-02-01 09:00 instead of 2026-12-14 09:00).")]
    public void GetNextOccurrence_BothDayFieldsRestricted_MatchesEitherField()
    {
        var result = JobScheduler.GetNextOccurrence("0 9 1 * 1", Utc(2026, 12, 11, 0, 0, 0));

        result.Should().Be(Utc(2026, 12, 14, 9, 0, 0));
    }

    [Fact(Skip = "Known divergence: day-of-week 7 (Sunday alias used by many cron implementations) is rejected by ParseField, so the expression is treated as invalid and returns null.")]
    public void GetNextOccurrence_DayOfWeekSevenMeansSunday_ReturnsSunday()
    {
        var result = JobScheduler.GetNextOccurrence("0 9 * * 7", Utc(2026, 12, 11, 10, 0, 0));

        result.Should().Be(Utc(2026, 12, 13, 9, 0, 0));
    }

    [Fact]
    public async Task ExecuteJobAsync_WhenJobThrows_RecordsFailedHistoryEntryWithErrorMessage()
    {
        const string errorMessage = "simulated failure";
        var job = new ThrowingJob(new InvalidOperationException(errorMessage));
        var scheduler = new JobScheduler();
        var config = new JobScheduleConfig { MaxRetries = 0 };

        var result = await scheduler.ExecuteJobAsync(job, config);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be(errorMessage);

        var history = scheduler.GetExecutionHistory(job.JobId).ToList();
        history.Should().ContainSingle();
        history[0].Success.Should().BeFalse();
        history[0].ErrorMessage.Should().Be(errorMessage);
    }

    private static DateTime Utc(int year, int month, int day, int hour, int minute, int second) =>
        new(year, month, day, hour, minute, second, DateTimeKind.Utc);

    /// <summary>
    /// Fake job whose execution always fails with the supplied exception.
    /// </summary>
    private sealed class ThrowingJob : IBackgroundJob
    {
        private readonly Exception _exception;

        public ThrowingJob(Exception exception)
        {
            _exception = exception;
        }

        public string JobId => "throwing-job";

        public string Name => "Throwing job";

        public string Description => "Always throws from ExecuteAsync";

        public Task ExecuteAsync() => Task.FromException(_exception);

        public bool CanExecute() => true;

        public Task OnFailureAsync(Exception ex) => Task.CompletedTask;
    }
}
