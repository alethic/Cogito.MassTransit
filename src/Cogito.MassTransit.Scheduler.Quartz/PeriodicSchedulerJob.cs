using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Quartz;

namespace Cogito.MassTransit.Scheduler.QuartzIntegration
{

    /// <summary>
    /// Periodically sets up the Periodic jobs.
    /// </summary>
    public class PeriodicSchedulerJob : IJob
    {

        // 3: pulses start on their boundaries; earlier versions, which would re-create them off their boundaries, leave the job alone
        const int VERSION = 3;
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
            var job = JobBuilder.Create<PeriodicJob>()
                .WithIdentity(JOB_KEY)
                .UsingJobData("Version", VERSION.ToString())
                .StoreDurably(true)
                .Build();

            var existing = await QuartzJobs.TryGetJobDetail(context.Scheduler, JOB_KEY, context.CancellationToken);

            // a newer version of the scheduler owns the job, so leave it alone
            if (existing != null && GetVersion(existing) > VERSION)
                return;

            // add the job, or replace one of an earlier version or of another type, such as one stored by an earlier
            // version of this package, in which the job type lived in the Cogito.MassTransit.Scheduler assembly
            if (existing == null || existing.JobType != typeof(PeriodicJob) || GetVersion(existing) < VERSION)
                await context.Scheduler.AddJob(job, true, context.CancellationToken);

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
        static int GetVersion(IJobDetail job)
        {
            return job.JobDataMap.TryGetValue("Version", out var value) && int.TryParse(value as string, out var version) ? version : 0;
        }

        IEnumerable<ITrigger> GetTriggers()
        {
            return PeriodicInterval.All.Select(CreateTrigger);
        }

        /// <summary>
        /// Creates a new periodic trigger, first due at the next boundary of its interval.
        /// </summary>
        /// <remarks>
        /// A pulse has to start in the future. Quartz 3.17 and later move the past start of a repeating simple trigger to
        /// the moment it is scheduled, which fires the trigger at once and takes it off its boundaries.
        /// </remarks>
        /// <param name="interval"></param>
        /// <returns></returns>
        ITrigger CreateTrigger(PeriodicInterval interval)
        {
            return TriggerBuilder.Create()
                .ForJob(JOB_KEY)
                .WithIdentity(new TriggerKey(interval.Name, TRIGGER_GROUP))
                .UsingJobData(PeriodicJob.IntervalKey, interval.Interval.ToString())
                .WithSimpleSchedule(x => x.WithInterval(interval.Interval).RepeatForever().WithMisfireHandlingInstructionNextWithRemainingCount())
                .StartAt(interval.GetScheduledFireTime(SystemTime.UtcNow()) + interval.Interval)
                .Build();
        }

    }

}
