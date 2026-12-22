using System;

using Cogito.MassTransit.Scheduler.QuartzIntegration;

using Quartz;

namespace Cogito.MassTransit.Tests
{

    public class TriggerEqualityComparerTests
    {

        static readonly DateTimeOffset BOUNDARY = new DateTimeOffset(2026, 3, 1, 10, 5, 0, TimeSpan.Zero);

        static ITrigger Build(DateTimeOffset start, Action<SimpleScheduleBuilder> repeat)
        {
            return TriggerBuilder.Create()
                .ForJob("Job", "Group")
                .WithIdentity("Trigger", "Group")
                .WithSimpleSchedule(x =>
                {
                    x.WithInterval(TimeSpan.FromMinutes(5));
                    repeat(x);
                })
                .StartAt(start)
                .Build();
        }

        [Fact]
        public void Forever_triggers_starting_on_the_same_point_of_their_interval_are_equal()
        {
            var a = Build(BOUNDARY, x => x.RepeatForever());
            var b = Build(BOUNDARY.AddMinutes(95), x => x.RepeatForever());

            Assert.True(new TriggerEqualityComparer().Equals(a, b));
        }

        [Fact]
        public void Forever_triggers_starting_on_different_points_of_their_interval_differ()
        {
            var a = Build(BOUNDARY, x => x.RepeatForever());
            var b = Build(BOUNDARY.AddSeconds(30), x => x.RepeatForever());

            Assert.False(new TriggerEqualityComparer().Equals(a, b));
        }

        [Fact]
        public void Triggers_that_stop_repeating_compare_their_starts_exactly()
        {
            var a = Build(BOUNDARY, x => x.WithRepeatCount(3));
            var b = Build(BOUNDARY.AddMinutes(95), x => x.WithRepeatCount(3));

            Assert.False(new TriggerEqualityComparer().Equals(a, b));
        }

    }

}
