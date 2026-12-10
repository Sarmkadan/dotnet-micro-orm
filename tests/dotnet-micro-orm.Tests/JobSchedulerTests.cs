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
/// Tests for interval scheduling in <see cref="JobScheduler"/>.
/// </summary>
public sealed class JobSchedulerTests
{
    /// <summary>
    /// Tests that an interval job whose run outlasts its interval never executes concurrently with itself.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task Interval_WhenRunOutlastsInterval_NeverOverlapsItself()
    {
        var job = new SlowOverlapTrackingJob(runDuration: TimeSpan.FromMilliseconds(300));
        await using var scheduler = new JobScheduler();

        scheduler.Register(job, new JobScheduleConfig
        {
            Interval = TimeSpan.FromMilliseconds(50),
            ExecutionTimeout = TimeSpan.FromSeconds(10),
            MaxRetries = 0
        });

        await scheduler.StartAsync();
        await Task.Delay(TimeSpan.FromSeconds(1));
        job.MaxConcurrentRuns.Should().Be(1);

        // Runs skipped by the overlap guard are never queued, so once the scheduler is stopped
        // at most the run already in flight can still start. Without the guard, ticks queue up
        // behind the execution lock and keep starting runs after the stop.
        await scheduler.StopAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(100));
        var startedAtStop = job.StartedRuns;

        await Task.Delay(TimeSpan.FromSeconds(1));

        job.StartedRuns.Should().BeGreaterThan(0);
        job.StartedRuns.Should().Be(startedAtStop);
    }

    /// <summary>
    /// Fake job that sleeps for a fixed duration and records how many of its runs overlap.
    /// </summary>
    private sealed class SlowOverlapTrackingJob : IBackgroundJob
    {
        private readonly TimeSpan _runDuration;
        private int _activeRuns;
        private int _maxConcurrentRuns;
        private int _startedRuns;

        public SlowOverlapTrackingJob(TimeSpan runDuration)
        {
            _runDuration = runDuration;
        }

        public string JobId => "slow-overlap-tracking";

        public string Name => "Slow overlap tracking";

        public string Description => "Sleeps longer than its interval and records concurrent runs";

        public int StartedRuns => Volatile.Read(ref _startedRuns);

        public int MaxConcurrentRuns => Volatile.Read(ref _maxConcurrentRuns);

        public async Task ExecuteAsync()
        {
            Interlocked.Increment(ref _startedRuns);

            var active = Interlocked.Increment(ref _activeRuns);
            int observed;
            while (active > (observed = Volatile.Read(ref _maxConcurrentRuns)))
            {
                Interlocked.CompareExchange(ref _maxConcurrentRuns, active, observed);
            }

            try
            {
                await Task.Delay(_runDuration);
            }
            finally
            {
                Interlocked.Decrement(ref _activeRuns);
            }
        }

        public bool CanExecute() => true;

        public Task OnFailureAsync(Exception ex) => Task.CompletedTask;
    }
}
