using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cogito.MassTransit.Scheduler.QuartzIntegration;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using Quartz;

namespace Cogito.MassTransit.Tests
{

    public class QuartzPeriodicSchedulerTests
    {

        const string TRIGGER_GROUP = "Cogito.MassTransit.Scheduler";

        static readonly JobKey JOB_KEY = new JobKey("PeriodicScheduler", "Cogito.MassTransit.Scheduler");

        /// <summary>
        /// Builds a trigger the way a persistent store returns it: with a key instance of its own.
        /// </summary>
        static ITrigger StoredTrigger(string name)
        {
            return TriggerBuilder.Create()
                .ForJob(JOB_KEY)
                .WithIdentity(new TriggerKey(name, TRIGGER_GROUP))
                .WithSimpleSchedule(x => x.WithInterval(TimeSpan.FromMinutes(5)).RepeatForever())
                .Build();
        }

        /// <summary>
        /// Runs one pass of the service against a scheduler that returns the given triggers of its job.
        /// </summary>
        static Task<IScheduler> RunOnce(params ITrigger[] triggers)
        {
            return RunOnce(TriggerState.Normal, triggers);
        }

        /// <summary>
        /// Runs one pass of the service against a scheduler that returns the given triggers of its job, all in the given
        /// state.
        /// </summary>
        static async Task<IScheduler> RunOnce(TriggerState state, params ITrigger[] triggers)
        {
            var read = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            var scheduler = Substitute.For<IScheduler>();
            scheduler.GetJobDetail(JOB_KEY, Arg.Any<CancellationToken>()).Returns(JobBuilder.Create<PeriodicSchedulerJob>().WithIdentity(JOB_KEY).StoreDurably().Build());
            scheduler.GetTriggerState(Arg.Any<TriggerKey>(), Arg.Any<CancellationToken>()).Returns(state);
            scheduler.GetTriggersOfJob(JOB_KEY, Arg.Any<CancellationToken>()).Returns(_ =>
            {
                read.TrySetResult(true);
                return Task.FromResult<IReadOnlyCollection<ITrigger>>(triggers);
            });

            var factory = Substitute.For<ISchedulerFactory>();
            factory.GetScheduler(Arg.Any<CancellationToken>()).Returns(scheduler);

            var service = new PeriodicScheduler(factory, NullLogger<PeriodicScheduler>.Instance);
            await service.StartAsync(CancellationToken.None);
            await Task.WhenAny(read.Task, Task.Delay(TimeSpan.FromSeconds(30)));
            Assert.True(read.Task.IsCompleted, "The service did not read the triggers of its job.");

            // the pass runs to its end before the service stops, since it waits only once it is done
            await service.StopAsync(CancellationToken.None);

            // the service found its stored job, so it left it alone
            await scheduler.DidNotReceive().AddJob(Arg.Any<IJobDetail>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
            return scheduler;
        }

        [Fact]
        public async Task Keeps_its_trigger_when_the_store_returns_another_instance_of_its_key()
        {
            var scheduler = await RunOnce(StoredTrigger("PeriodicScheduler"));

            await scheduler.DidNotReceive().UnscheduleJob(Arg.Any<TriggerKey>(), Arg.Any<CancellationToken>());
            await scheduler.DidNotReceive().ScheduleJob(Arg.Any<ITrigger>(), Arg.Any<CancellationToken>());
            await scheduler.DidNotReceive().ResetTriggerFromErrorState(Arg.Any<TriggerKey>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task Resets_its_trigger_when_it_is_in_error()
        {
            var scheduler = await RunOnce(TriggerState.Error, StoredTrigger("PeriodicScheduler"));

            await scheduler.Received(1).ResetTriggerFromErrorState(new TriggerKey("PeriodicScheduler", TRIGGER_GROUP), Arg.Any<CancellationToken>());
            await scheduler.DidNotReceive().UnscheduleJob(Arg.Any<TriggerKey>(), Arg.Any<CancellationToken>());
            await scheduler.DidNotReceive().ScheduleJob(Arg.Any<ITrigger>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task Removes_only_the_triggers_that_are_not_its_own()
        {
            var scheduler = await RunOnce(StoredTrigger("Other"), StoredTrigger("PeriodicScheduler"));

            await scheduler.Received(1).UnscheduleJob(new TriggerKey("Other", TRIGGER_GROUP), Arg.Any<CancellationToken>());
            await scheduler.DidNotReceive().UnscheduleJob(new TriggerKey("PeriodicScheduler", TRIGGER_GROUP), Arg.Any<CancellationToken>());
            await scheduler.DidNotReceive().ScheduleJob(Arg.Any<ITrigger>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task Creates_its_trigger_when_there_is_none()
        {
            var scheduler = await RunOnce();

            await scheduler.Received(1).ScheduleJob(
                Arg.Is<ITrigger>(i => i.Key.Equals(new TriggerKey("PeriodicScheduler", TRIGGER_GROUP))),
                Arg.Any<CancellationToken>());
        }

    }

}
