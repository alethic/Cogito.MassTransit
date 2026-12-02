using System;
using System.Threading.Tasks;

using Cogito.MassTransit.Scheduler;

using Hangfire;

using MassTransit;
using MassTransit.HangfireIntegration;
using MassTransit.Scheduling;
using MassTransit.Testing;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cogito.MassTransit.Tests
{

    public class HangfireConsumersRegistrationTests
    {

        public class Reminder
        {

            public string? Text { get; set; }

        }

        public class ReminderConsumer : IConsumer<Reminder>
        {

            public Task Consume(ConsumeContext<Reminder> context) => Task.CompletedTask;

        }

        static ServiceProvider BuildProvider()
        {
            return new ServiceCollection()
                .AddHangfire(c => c.UseInMemoryStorage())
                .AddHangfireServer(o =>
                {
                    o.Queues = new[] { HangfireEndpointOptions.DefaultQueueName, "default" };
                    o.SchedulePollingInterval = TimeSpan.FromSeconds(1);
                })
                .AddMassTransitTestHarness(x =>
                {
                    x.AddHangfireConsumersWithoutServer(o => o.QueueName = "scheduler");
                    x.AddMessageScheduler(new Uri("queue:scheduler"));
                    x.AddConsumer<ReminderConsumer>().Endpoint(e => e.Name = "reminder");
                })
                .BuildServiceProvider(true);
        }

        [Fact]
        public async Task Registers_every_consumer_of_AddHangfireConsumers()
        {
            await using var provider = BuildProvider();

            Assert.NotNull(provider.GetRequiredService<IConsumerTestHarness<ScheduleMessageConsumer>>());
            Assert.NotNull(provider.GetRequiredService<IConsumerTestHarness<ScheduleRecurringMessageConsumer>>());
            Assert.NotNull(provider.GetRequiredService<IConsumerTestHarness<PauseScheduledRecurringMessageConsumer>>());
            Assert.NotNull(provider.GetRequiredService<IConsumerTestHarness<ResumeScheduledRecurringMessageConsumer>>());
        }

        [Fact]
        public async Task Delivers_a_scheduled_message_from_the_application_server_and_starts_none_of_its_own()
        {
            await using var provider = BuildProvider();
            var harness = provider.GetRequiredService<ITestHarness>();

            // starts the hosted services with the bus, the application's Hangfire server among them
            await harness.Start();

            using var scope = provider.CreateScope();
            var scheduler = scope.ServiceProvider.GetRequiredService<IMessageScheduler>();
            await scheduler.ScheduleSend(new Uri("queue:reminder"), DateTime.UtcNow.AddSeconds(1), new Reminder() { Text = "due" });

            Assert.True(await harness.GetConsumerHarness<ScheduleMessageConsumer>().Consumed.Any<ScheduleMessage>());
            Assert.True(await harness.GetConsumerHarness<ReminderConsumer>().Consumed.Any<Reminder>(m => m.Context.Message.Text == "due"));

            var server = Assert.Single(provider.GetRequiredService<JobStorage>().GetMonitoringApi().Servers());
            Assert.Equal(new[] { HangfireEndpointOptions.DefaultQueueName, "default" }, server.Queues);
        }

    }

}
