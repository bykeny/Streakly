using FluentAssertions;
using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Models;
using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using Testcontainers.PostgreSql;

namespace HabitGoalTrackerApp.Tests.Integration;

[Trait("Category", "Docker")]
public class PostgresPgvectorIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("pgvector/pgvector:pg17")
        .WithDatabase("streakly_test")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public Task InitializeAsync() => _postgres.StartAsync();
    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    [Fact]
    public async Task MigrationsAndNativePgvectorCosineDistance_WorkEndToEnd()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_postgres.GetConnectionString(), o => o.UseVector())
            .Options;

        await using var db = new ApplicationDbContext(options);
        await db.Database.MigrateAsync();

        var userA = new ApplicationUser { Id = "pg-a", UserName = "pga@test.com", Email = "pga@test.com", EmailConfirmed = true };
        var userB = new ApplicationUser { Id = "pg-b", UserName = "pgb@test.com", Email = "pgb@test.com", EmailConfirmed = true };
        db.Users.AddRange(userA, userB);

        var vecClose = new float[768];
        vecClose[0] = 0.95f;
        vecClose[1] = 0.31f;

        var vecFar = new float[768];
        vecFar[1] = 1.0f;

        var query = new float[768];
        query[0] = 1.0f;

        db.JournalEntries.AddRange(
            new JournalEntry { UserId = userA.Id, Title = "Burnout sprint", Content = "Very tired", Embedding = new Vector(vecClose), CreatedAt = DateTime.UtcNow },
            new JournalEntry { UserId = userA.Id, Title = "Sunny walk", Content = "Great energy", Embedding = new Vector(vecFar), CreatedAt = DateTime.UtcNow },
            new JournalEntry { UserId = userB.Id, Title = "Secret note", Content = "Other tenant", Embedding = new Vector(query), CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var qVec = new Vector(query);
        var results = await db.JournalEntries
            .AsNoTracking()
            .Where(j => j.UserId == userA.Id && j.Embedding != null)
            .OrderBy(j => j.Embedding!.CosineDistance(qVec))
            .ToListAsync();

        results.Should().HaveCount(2);
        results[0].Title.Should().Be("Burnout sprint");
    }
}
