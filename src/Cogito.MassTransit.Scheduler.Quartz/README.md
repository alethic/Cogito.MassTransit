# Cogito.MassTransit.Scheduler.Quartz

Keeps the schedule of Cogito.MassTransit.Scheduler's periodic messages in Quartz.

## Install

```shell
dotnet add package Cogito.MassTransit.Scheduler.Quartz
```

## Use

Configure Quartz, and select it for the periodic job scheduler:

```csharp
services.AddQuartz(q => ...);
services.AddQuartzHostedService();
services.AddPeriodicJobScheduler(c => c.UseQuartz());
```

Quartz's job store decides where the schedule lives. With a clustered persistent store, each periodic
message is published once across the nodes.

Each node keeps the schedule in step every five minutes. It stores a `Periodic` job, in the
`Cogito.MassTransit.Scheduler` group, with a trigger per interval that starts on the interval's next
boundary, and resets any trigger in error.

The package depends on Quartz 3, the version MassTransit.Quartz 8 uses.

## Upgrading from Cogito.MassTransit.Scheduler 2.x

The Quartz jobs moved into this package, so a persistent job store holds them under their old type
names. On starting, the scheduler replaces any stored job of another type, or one the store cannot
load. Upgrade every node in a cluster together: a node still on 2.x cannot run the replaced jobs.

## Upgrading from 3.1.1 or earlier

Earlier versions started each trigger in the past, and Quartz 3.17 and later fire such a trigger at once,
so every periodic message was published about every five minutes. The first node on this version
replaces those triggers, once, with triggers that start on their next boundary. It stores the job at a
higher version, so nodes still on an earlier version then leave the triggers alone, and a rolling
upgrade is safe. After a rollback, the earlier nodes keep leaving the job alone: the messages are still
published on their boundaries, but a trigger that goes missing or into error is not repaired until a
node on this version runs again.

## License

MIT.
