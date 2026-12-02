# Cogito.MassTransit.Scheduler.Hangfire

Keeps the schedule of Cogito.MassTransit.Scheduler's periodic messages as Hangfire recurring jobs,
and runs MassTransit's scheduled messages on the same Hangfire server.

## Install

```shell
dotnet add package Cogito.MassTransit.Scheduler.Hangfire
```

## Use

Configure Hangfire, and select it for the periodic job scheduler:

```csharp
services.AddHangfire(c => ...);
services.AddHangfireServer();
services.AddPeriodicJobScheduler(c => c.UseHangfire());
```

On starting, each node adds or updates a recurring job per interval, with an ID such as
`Cogito.MassTransit.Scheduler.Periodic.PT5M` and a cron expression in UTC. Recurring jobs are
identified by ID, so each is stored once, and fires once across the nodes. A Hangfire server must
run on at least one node.

Hangfire does not report when a recurring job was due. The time a message was scheduled for is
taken as the start of the interval in which Hangfire created its job, which is exact because every
interval is aligned to midnight UTC. A failed job is not retried, since its message would be stale
by then.

## MassTransit's scheduled messages on the same server

MassTransit.Hangfire's `AddHangfireConsumers` stores the messages a bus schedules as Hangfire jobs,
and starts a Hangfire server of its own with the bus to run them, on the queue
`HangfireEndpointOptions.DefaultQueueName` alone. Beside the server the periodic jobs need, an
application then runs two. `AddHangfireConsumersWithoutServer` adds the same consumers, with the
same options, but no server: their jobs run on the application's, which processes that queue too.

```csharp
services.AddHangfire(c => ...);
services.AddPeriodicJobScheduler(c => c.UseHangfire());
services.AddMassTransit(x =>
{
    x.AddHangfireConsumersWithoutServer(o => o.QueueName = "scheduler");
    ...
});
services.AddHangfireServer(o => o.Queues = new[] { HangfireEndpointOptions.DefaultQueueName, "default" });
```

MassTransit's server started once the bus had. The application's starts with the host instead, in
the order hosted services are registered, so it is registered after the bus; a job that runs before
the bus can send its message fails and is retried by Hangfire.

## License

MIT.
