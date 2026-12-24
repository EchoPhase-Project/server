// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Reflection;
using EchoPhase.Configuration.Runner;
using EchoPhase.DAL.Postgres;
using EchoPhase.DAL.Postgres.Models;
using EchoPhase.DAL.Postgres.Repositories;
using EchoPhase.Runners.Blocks.Handlers;
using EchoPhase.Runners.Blocks.Runs;
using EchoPhase.Runners.Blocks.Validation;
using EchoPhase.Server.Services.Blocks;
using EchoPhase.Server.Services.Workflows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace EchoPhase.Server.Tests
{
    /// <summary>WorkflowScheduler ticks on Postgres and ScyllaDB in memory.</summary>
    public class WorkflowSchedulerTests : IDisposable
    {
        private static readonly BlockTypeRegistry Types = new(typeof(BlockTypeAttribute).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<BlockTypeAttribute>() is not null));

        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
        private readonly ScyllaTestDb _scylla;
        private readonly ServiceProvider _services;
        private readonly string _postgres = Guid.NewGuid().ToString();

        public WorkflowSchedulerTests()
        {
            _scylla = new ScyllaTestDb(_time);
            var options = Options.Create(new RunnerOptions());
            var queue = new BlockRunQueue(options);
            var registry = new BlockRunRegistry();
            _services = new ServiceCollection()
                .AddScoped(_ => Postgres())
                .AddScoped<WorkflowRepository>()
                .AddScoped(_ => new BlockRunService(_scylla.Context(), queue, registry, options, _time,
                    new BlockProgramValidator(Types), new WorkflowVersionTests.NoWorkflows()))
                .BuildServiceProvider();
        }

        public void Dispose()
        {
            _services.Dispose();
            _scylla.Dispose();
        }

        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        private PostgresContext Postgres() => new(new DbContextOptionsBuilder<PostgresContext>()
            .UseInMemoryDatabase(_postgres)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

        private WorkflowScheduler Scheduler() => new(_services.GetRequiredService<IServiceScopeFactory>(), _time,
            NullLogger<WorkflowScheduler>.Instance);

        private static Workflow Scheduled(User owner, WorkflowPackage package, string definition, DateTime due)
        {
            var workflow = new Workflow { UserId = owner.Id, PackageId = package.Id, Definition = definition, Active = true };
            workflow.Schedules.Add(new WorkflowSchedule { BlockId = 1, Cron = "* * * * *", NextRunAt = due });
            return workflow;
        }

        [Fact]
        public async Task AScheduleThatFails_DoesNotStopTheOthers_AndNoScheduleRunsTwice()
        {
            var now = _time.GetUtcNow().UtcDateTime;
            using (var db = Postgres())
            {
                var owner = new User("Ann") { UserName = "ann" };
                var package = new WorkflowPackage { OwnerId = owner.Id, Name = "p" };
                db.Users.Add(owner);
                db.WorkflowPackages.Add(package);
                db.Workflows.Add(Scheduled(owner, package, """
                    { "blocks": [ { "id": 1, "type": "ScheduleTrigger", "params": { "cron": "* * * * *" } },
                                  { "id": 2, "type": "Print", "params": { "text": "hi" } } ],
                      "connections": [ { "from": 1, "to": 2 } ] }
                    """, now.AddMinutes(-2)));
                // A block type removed since it was saved, for example.
                db.Workflows.Add(Scheduled(owner, package, """{ "blocks": [ { "id": 1, "type": "NoSuchBlock" } ] }""",
                    now.AddMinutes(-1)));
                await db.SaveChangesAsync(Ct);
            }

            Assert.Equal(1, await Scheduler().TickAsync(Ct));
            // Both moved to their next time: the same moment starts nothing again.
            Assert.Equal(0, await Scheduler().TickAsync(Ct));
        }
    }
}
