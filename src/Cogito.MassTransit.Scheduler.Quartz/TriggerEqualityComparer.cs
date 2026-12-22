using System;
using System.Collections.Generic;
using System.Linq;

using Quartz;
using Quartz.Impl.Triggers;

namespace Cogito.MassTransit.Scheduler.QuartzIntegration
{

    /// <summary>
    /// Compares triggers by the schedule they describe.
    /// </summary>
    /// <remarks>
    /// A simple trigger that repeats forever is compared by where its start falls within its interval, not by the start
    /// itself: two such triggers fire at the same instants once both have started. A trigger built again later starts
    /// at a later boundary than the stored one it matches, and Quartz 3.17 and later move a past start to the moment
    /// the trigger is scheduled, so comparing starts exactly would never match a stored trigger.
    /// </remarks>
    public class TriggerEqualityComparer :
        IEqualityComparer<ITrigger>
    {

        public bool Equals(ITrigger x, ITrigger y)
        {
            if (x.GetType() != y.GetType())
                return false;

            switch (x)
            {
                case ISimpleTrigger t:
                    return TriggerEquals(t, (ISimpleTrigger)y);
                case ICalendarIntervalTrigger t:
                    return TriggerEquals(t, (ICalendarIntervalTrigger)y);
                case IDailyTimeIntervalTrigger t:
                    return TriggerEquals(t, (IDailyTimeIntervalTrigger)y);
                case ICronTrigger t:
                    return TriggerEquals(t, (ICronTrigger)y);
                default:
                    return false;
            }
        }

        bool Equals<T>(T x, T y, Func<T, object> func)
        {
            return object.Equals(func(x), func(y));
        }

        bool Equals<T>(T x, T y, IEnumerable<Func<T, object>> funcs)
        {
            return funcs.All(i => Equals(x, y, i));
        }

        bool Equals<T>(T x, T y, params Func<T, object>[] funcs)
        {
            return Equals(x, y, funcs.AsEnumerable());
        }

        bool TriggerEquals(ITrigger x, ITrigger y)
        {
            return Equals(x, y,
                i => i.CalendarName,
                i => i.Description,
                i => i.EndTimeUtc,
                i => i.JobKey,
                i => i.Key,
                i => i.MisfireInstruction,
                i => i.Priority);
        }

        bool TriggerEquals(ISimpleTrigger x, ISimpleTrigger y)
        {
            return TriggerEquals((ITrigger)x, (ITrigger)y) && Equals(x, y,
                i => i.RepeatCount,
                i => i.RepeatInterval,
                i => GetStart(i));
        }

        bool TriggerEquals(ICalendarIntervalTrigger x, ICalendarIntervalTrigger y)
        {
            return TriggerEquals((ITrigger)x, (ITrigger)y) && Equals(x, y,
                i => i.PreserveHourOfDayAcrossDaylightSavings,
                i => i.RepeatInterval,
                i => i.RepeatIntervalUnit,
                i => i.SkipDayIfHourDoesNotExist,
                i => i.StartTimeUtc,
                i => i.TimeZone);
        }

        bool TriggerEquals(IDailyTimeIntervalTrigger x, IDailyTimeIntervalTrigger y)
        {
            return TriggerEquals((ITrigger)x, (ITrigger)y) && Equals(x, y,
                i => i.DaysOfWeek,
                i => i.EndTimeOfDay,
                i => i.RepeatCount,
                i => i.RepeatInterval,
                i => i.RepeatIntervalUnit,
                i => i.StartTimeOfDay,
                i => i.StartTimeUtc,
                i => i.TimeZone);
        }

        bool TriggerEquals(ICronTrigger x, ICronTrigger y)
        {
            return TriggerEquals((ITrigger)x, (ITrigger)y) && Equals(x, y,
                i => i.CronExpressionString,
                i => i.StartTimeUtc,
                i => i.TimeZone);
        }

        /// <summary>
        /// Gets the part of a simple trigger's start that decides when it fires.
        /// </summary>
        /// <param name="trigger"></param>
        /// <returns></returns>
        static object GetStart(ISimpleTrigger trigger)
        {
            if (trigger.RepeatCount == SimpleTriggerImpl.RepeatIndefinitely && trigger.RepeatInterval > TimeSpan.Zero)
                return trigger.StartTimeUtc.UtcTicks % trigger.RepeatInterval.Ticks;

            return trigger.StartTimeUtc;
        }

        public int GetHashCode(ITrigger obj)
        {
            throw new NotImplementedException();
        }

    }

}
