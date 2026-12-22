using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cogito.MassTransit.Scheduler;
using Cogito.MassTransit.Scheduler.QuartzIntegration;

using NSubstitute;

using Quartz;
using Quartz.Impl;
using Quartz.Listener;
using Quartz.Spi;

namespace Cogito.MassTransit.Tests
{

    [Collection(QuartzClockCollection.Name)]
    public class QuartzPeriodicSchedulerJobTests : IAsyncLifetime
    {

        const string TRIGGER_GROUP = "Cogito.MassTransit.Scheduler.Periodic";

        static readonly JobKey JOB_KEY = new JobKey("Periodic", "Cogito.MassTransit.Scheduler");

        // a day after the real one, so a start taken from the real clock today is in the past
        static readonly DateTimeOffset DAY = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(1), TimeSpan.Zero);
        static readonly DateTimeOffset NOW = DAY.AddHours(10).AddMinutes(7).AddSeconds(30).AddMilliseconds(250);

        IScheduler _scheduler = null!;

        public async Task InitializeAsync()
        {
            // left in standby, so nothing fires and each test reads what the job stored
            _scheduler = await new StdSchedulerFactory(new NameValueCollection
            {
                ["quartz.scheduler.instanceName"] = Guid.NewGuid().ToString("N"),
                ["quartz.threadPool.threadCount"] = "1",
            }).GetScheduler();
        }

        public async Task DisposeAsync()
        {
            SystemTime.UtcNow = () => DateTimeOffset.UtcNow;
            await _scheduler.Shutdown();
        }

        async Task RunAt(DateTimeOffset now)
        {
            SystemTime.UtcNow = () => now;

            var context = Substitute.For<IJobExecutionContext>();
            context.Scheduler.Returns(_scheduler);
            await new PeriodicSchedulerJob().Execute(context);
        }

        async Task<Dictionary<string, ISimpleTrigger>> GetPulses()
        {
            var triggers = await _scheduler.GetTriggersOfJob(JOB_KEY);
            return triggers.Cast<ISimpleTrigger>().ToDictionary(i => i.Key.Name);
        }

        async Task<TriggerState[]> GetStates()
        {
            var triggers = await _scheduler.GetTriggersOfJob(JOB_KEY);
            return await Task.WhenAll(triggers.Select(i => _scheduler.GetTriggerState(i.Key)));
        }

        /// <summary>
        /// Moves Quartz's clock the first time a trigger is unscheduled, as if a boundary passed during the store work.
        /// </summary>
        class MoveClockOnUnschedule : SchedulerListenerSupport
        {

            DateTimeOffset? _to;

            public MoveClockOnUnschedule(DateTimeOffset to)
            {
                _to = to;
            }

            public override Task JobUnscheduled(TriggerKey triggerKey, CancellationToken cancellationToken = default)
            {
                if (_to is DateTimeOffset to)
                {
                    SystemTime.UtcNow = () => to;
                    _to = null;
                }

                return Task.CompletedTask;
            }

        }

        /// <summary>
        /// Fails to build any job, which makes Quartz put every trigger of the job in error.
        /// </summary>
        class FailingJobFactory : IJobFactory
        {

            public IJob NewJob(TriggerFiredBundle bundle, IScheduler scheduler)
            {
                throw new InvalidOperationException("The job cannot be built.");
            }

            public void ReturnJob(IJob job)
            {

            }

        }

        [Fact]
        public async Task Pulses_are_first_due_at_their_next_boundary()
        {
            await RunAt(NOW);

            var pulses = await GetPulses();
            Assert.Equal(DAY.AddHours(10).AddMinutes(8), pulses["PT1M"].StartTimeUtc);
            Assert.Equal(DAY.AddHours(10).AddMinutes(10), pulses["PT5M"].StartTimeUtc);
            Assert.Equal(DAY.AddHours(10).AddMinutes(15), pulses["PT15M"].StartTimeUtc);
            Assert.Equal(DAY.AddHours(10).AddMinutes(30), pulses["PT30M"].StartTimeUtc);
            Assert.Equal(DAY.AddHours(11), pulses["PT1H"].StartTimeUtc);
            Assert.Equal(DAY.AddHours(12), pulses["PT2H"].StartTimeUtc);
            Assert.Equal(DAY.AddHours(12), pulses["PT6H"].StartTimeUtc);
            Assert.Equal(DAY.AddHours(12), pulses["PT12H"].StartTimeUtc);
            Assert.Equal(DAY.AddDays(1), pulses["P1D"].StartTimeUtc);
            Assert.All(pulses.Values, i => Assert.Equal(i.StartTimeUtc, i.GetNextFireTimeUtc()));
        }

        [Fact]
        public async Task Running_again_later_keeps_the_stored_pulses()
        {
            await RunAt(NOW);
            var before = (await GetPulses()).ToDictionary(i => i.Key, i => i.Value.StartTimeUtc);

            // past several boundaries of the shorter pulses
            await RunAt(NOW.AddMinutes(10).AddSeconds(5));
            var after = (await GetPulses()).ToDictionary(i => i.Key, i => i.Value.StartTimeUtc);

            Assert.Equal(before, after);
        }

        [Fact]
        public async Task Pulses_stored_off_their_boundaries_are_replaced()
        {
            // what earlier versions leave on Quartz 3.17 and later: every start moved to the moment it was scheduled
            SystemTime.UtcNow = () => NOW;
            var job = JobBuilder.Create<PeriodicJob>()
                .WithIdentity(JOB_KEY)
                .UsingJobData("Version", "2")
                .StoreDurably(true)
                .Build();
            var stored = PeriodicInterval.All
                .Select(i => TriggerBuilder.Create()
                    .ForJob(JOB_KEY)
                    .WithIdentity(new TriggerKey(i.Name, TRIGGER_GROUP))
                    .UsingJobData(PeriodicJob.IntervalKey, i.Interval.ToString())
                    .WithSimpleSchedule(x => x.WithInterval(i.Interval).RepeatForever().WithMisfireHandlingInstructionNextWithRemainingCount())
                    .StartAt(DAY)
                    .Build())
                .ToList();
            await _scheduler.ScheduleJob(job, stored, true);
            Assert.All((await GetPulses()).Values, i => Assert.Equal(NOW, i.StartTimeUtc));

            var later = NOW.AddMinutes(5);
            await RunAt(later);

            Assert.All((await GetPulses()).Values, i =>
            {
                Assert.Equal(0, i.StartTimeUtc.UtcTicks % i.RepeatInterval.Ticks);
                Assert.True(i.StartTimeUtc > later);
                Assert.Equal(i.StartTimeUtc, i.GetNextFireTimeUtc());
            });
        }

        [Fact]
        public async Task Takes_the_job_over_from_earlier_versions()
        {
            // the job as 3.1.1 and earlier store it
            await _scheduler.AddJob(JobBuilder.Create<PeriodicJob>()
                .WithIdentity(JOB_KEY)
                .UsingJobData("Version", "2")
                .StoreDurably(true)
                .Build(), false);

            await RunAt(NOW);

            // a version above their own makes earlier versions leave the job and its pulses alone
            var job = await _scheduler.GetJobDetail(JOB_KEY);
            Assert.Equal(typeof(PeriodicJob), job!.JobType);
            Assert.Equal("3", job.JobDataMap["Version"]);
            Assert.Equal(PeriodicInterval.All.Count, (await GetPulses()).Count);
        }

        [Fact]
        public async Task Leaves_a_job_of_a_later_version_alone()
        {
            await _scheduler.AddJob(JobBuilder.Create<PeriodicJob>()
                .WithIdentity(JOB_KEY)
                .UsingJobData("Version", "4")
                .StoreDurably(true)
                .Build(), false);

            await RunAt(NOW);

            Assert.Equal("4", (await _scheduler.GetJobDetail(JOB_KEY))!.JobDataMap["Version"]);
            Assert.Empty(await GetPulses());
        }

        [Fact]
        public async Task Replacements_start_after_a_boundary_that_passes_while_the_pulses_are_replaced()
        {
            await RunAt(NOW);

            // one pulse missing, so the next pass replaces them all
            await _scheduler.UnscheduleJob(new TriggerKey("P1D", TRIGGER_GROUP));

            // the boundary passes once the pass starts removing the stored pulses
            var boundary = DAY.AddHours(10).AddMinutes(10);
            var moved = boundary.AddMilliseconds(100);
            _scheduler.ListenerManager.AddSchedulerListener(new MoveClockOnUnschedule(moved));
            await RunAt(boundary.AddMilliseconds(-1));
            Assert.Equal(moved, SystemTime.UtcNow());

            var pulses = await GetPulses();
            Assert.Equal(PeriodicInterval.All.Count, pulses.Count);
            Assert.All(pulses.Values, i =>
            {
                Assert.Equal(0, i.StartTimeUtc.UtcTicks % i.RepeatInterval.Ticks);
                Assert.True(i.StartTimeUtc > moved);
            });
        }

        [Fact]
        public async Task Pulses_in_error_are_reset()
        {
            await RunAt(NOW);

            // fire the job once with a factory that cannot build it
            _scheduler.JobFactory = new FailingJobFactory();
            await _scheduler.Start();
            await _scheduler.TriggerJob(JOB_KEY);
            var pt1m = new TriggerKey("PT1M", TRIGGER_GROUP);
            for (var i = 0; i < 100 && await _scheduler.GetTriggerState(pt1m) != TriggerState.Error; i++)
                await Task.Delay(100);
            await _scheduler.Standby();

            // drop the trigger that carried the failed fire, so the pass finds only the pulses it stored
            foreach (var t in await _scheduler.GetTriggersOfJob(JOB_KEY))
                if (t.Key.Group != TRIGGER_GROUP)
                    await _scheduler.UnscheduleJob(t.Key);
            var before = await GetStates();
            Assert.Equal(PeriodicInterval.All.Count, before.Length);
            Assert.All(before, i => Assert.Equal(TriggerState.Error, i));

            await RunAt(NOW.AddMinutes(5));

            var after = await GetStates();
            Assert.Equal(PeriodicInterval.All.Count, after.Length);
            Assert.All(after, i => Assert.Equal(TriggerState.Normal, i));
        }

    }

}
