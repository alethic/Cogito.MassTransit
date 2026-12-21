using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Cogito.DependencyInjection;
using Cogito.MassTransit.Scheduler.Util;

using Quartz;

namespace Cogito.MassTransit.Scheduler
{

    /// <summary>
    /// Periodically sets up the Periodic jobs.
    /// </summary>
    [AddScopedService<PeriodicSchedulerJob>()]
    public class PeriodicSchedulerJob : IJob
    {

        const int VERSION = 2;
        const string JOB_GROUP = "Cogito.MassTransit.Scheduler";
        const string JOB_NAME = "Periodic";
        const string TRIGGER_GROUP = "Cogito.MassTransit.Scheduler.Periodic";

        static readonly JobKey JOB_KEY = new JobKey(JOB_NAME, JOB_GROUP);

        /// <summary>
        /// Initializes a new instance.
        /// </summary>
        public PeriodicSchedulerJob()
        {

        }

        /// <summary>
        /// Periodically refreshes the configured pulse schedules.
        /// </summary>
        /// <param name="context"></param>
        /// <returns></returns>
        public async Task Execute(IJobExecutionContext context)
        {
            await InitializeSchedules(context);
        }

        /// <summary>
        /// Configures the various static schedules.
        /// </summary>
        /// <returns></returns>
        async Task InitializeSchedules(IJobExecutionContext context)
        {
            // find or create job
            var job = await context.Scheduler.GetJobDetail(JOB_KEY) ??
                JobBuilder.Create<PeriodicJob>()
                    .WithIdentity(JOB_KEY)
                    .UsingJobData("Version", VERSION.ToString())
                    .StoreDurably(true)
                    .Build();

            // ensure job is added
            if (await context.Scheduler.CheckExists(JOB_KEY) == false)
                await context.Scheduler.AddJob(job, false);

            // if the job version is unknown, simply ignore
            // downstream scheduler versions ignore
            if (int.Parse((string)job.JobDataMap["Version"] ?? "0") > VERSION)
                return;

            // replace existing job if upgrading
            if (int.Parse((string)job.JobDataMap["Version"] ?? "0") < VERSION)
                await context.Scheduler.AddJob(job, true);

            // schedule job only if triggers do not match
            var o = (await context.Scheduler.GetTriggersOfJob(JOB_KEY)).OrderBy(i => i.Key).ToList();
            if (Enumerable.SequenceEqual(GetTriggers().OrderBy(i => i.Key), o, new TriggerEqualityComparer()) == false)
            {
                // reschedule job, with the triggers built only after the store work, so that a boundary passing
                // during that work cannot leave a start in the past when Quartz checks it
                await context.Scheduler.UnscheduleJobs(o.Select(i => i.Key).ToList());
                await context.Scheduler.ScheduleJob(job, GetTriggers().ToList(), true);
            }
            else
            {
                // reset any errored triggers: resuming leaves a trigger in error as it is
                foreach (var t in o)
                    if (await context.Scheduler.GetTriggerState(t.Key) == TriggerState.Error)
                        await context.Scheduler.ResetTriggerFromErrorState(t.Key);
            }
        }

        /// <summary>
        /// Gets the various pulse triggers to be scheduled.
        /// </summary>
        /// <returns></returns>
        IEnumerable<ITrigger> GetTriggers()
        {
            yield return CreateTrigger("PT1M", TimeSpan.FromMinutes(1));
            yield return CreateTrigger("PT5M", TimeSpan.FromMinutes(5));
            yield return CreateTrigger("PT15M", TimeSpan.FromMinutes(15));
            yield return CreateTrigger("PT30M", TimeSpan.FromMinutes(30));
            yield return CreateTrigger("PT1H", TimeSpan.FromHours(1));
            yield return CreateTrigger("PT2H", TimeSpan.FromHours(2));
            yield return CreateTrigger("PT6H", TimeSpan.FromHours(6));
            yield return CreateTrigger("PT12H", TimeSpan.FromHours(12));
            yield return CreateTrigger("P1D", TimeSpan.FromDays(1));
        }

        /// <summary>
        /// Creates a new periodic trigger.
        /// </summary>
        /// <param name="key"></param>
        /// <param name="interval"></param>
        /// <returns></returns>
        ITrigger CreateTrigger(string key, TimeSpan interval)
        {
            return TriggerBuilder.Create()
                .ForJob(JOB_KEY)
                .WithIdentity(new TriggerKey(key, TRIGGER_GROUP))
                .UsingJobData("Interval", interval.ToString())
                .WithSimpleSchedule(x => x.WithInterval(interval).RepeatForever().WithMisfireHandlingInstructionNextWithRemainingCount())
                .StartAt(GetNextBoundary(SystemTime.UtcNow(), interval))
                .Build();
        }

        /// <summary>
        /// Gets the first boundary of the interval after the given time. The boundaries are the whole multiples of the
        /// interval, so every interval that divides a day has one at 00:00 UTC.
        /// </summary>
        /// <remarks>
        /// A pulse has to start in the future. Quartz 3.17 and later move the past start of a repeating simple trigger to
        /// the moment it is scheduled, which fires the trigger at once and takes it off its boundaries.
        /// </remarks>
        /// <param name="now"></param>
        /// <param name="interval"></param>
        /// <returns></returns>
        static DateTimeOffset GetNextBoundary(DateTimeOffset now, TimeSpan interval)
        {
            var ticks = now.UtcTicks;
            return new DateTimeOffset(ticks - ticks % interval.Ticks + interval.Ticks, TimeSpan.Zero);
        }

    }

}
