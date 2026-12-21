using System;

using MassTransit;
using MassTransit.Configuration;
using MassTransit.HangfireIntegration;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cogito.MassTransit.Scheduler
{

    public static class HangfireConsumersRegistrationExtensions
    {

        /// <summary>
        /// Adds MassTransit's Hangfire consumers to the bus, which store scheduled messages as Hangfire jobs, as
        /// <c>AddHangfireConsumers</c> does, but without the Hangfire server it starts with the bus. The jobs run on
        /// the application's own server instead, which must process the queue named by
        /// <see cref="HangfireEndpointOptions.DefaultQueueName" />.
        /// </summary>
        /// <param name="configurator"></param>
        /// <param name="configure">Configures the endpoint the consumers receive on.</param>
        public static void AddHangfireConsumersWithoutServer(this IBusRegistrationConfigurator configurator, Action<HangfireEndpointOptions>? configure = null)
        {
            if (configurator == null)
                throw new ArgumentNullException(nameof(configurator));

            var options = configurator.AddOptions<HangfireEndpointOptions>();
            if (configure != null)
                options.Configure(configure);

            configurator.TryAddSingleton<HangfireEndpointDefinition>();
            configurator.AddConsumer<ScheduleMessageConsumer, ScheduleMessageConsumerDefinition>();
            configurator.AddConsumer<ScheduleRecurringMessageConsumer, ScheduleRecurringMessageConsumerDefinition>();
            configurator.AddConsumer<PauseScheduledRecurringMessageConsumer, PauseScheduledRecurringMessageConsumerDefinition>();
            configurator.AddConsumer<ResumeScheduledRecurringMessageConsumer, ResumeScheduledRecurringMessageConsumerDefinition>();
        }

    }

}
