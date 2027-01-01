using HabitGoalTrackerApp.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Pgvector;

namespace HabitGoalTrackerApp.Data
{
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<Habit> Habits { get; set; }
        public DbSet<HabitCompletion> HabitCompletions { get; set; }
        public DbSet<Goal> Goals { get; set; }
        public DbSet<GoalProgress> GoalProgresses { get; set; }
        public DbSet<JournalEntry> JournalEntries { get; set; }
        public DbSet<CoachConversation> CoachConversations { get; set; }
        public DbSet<CoachMessage> CoachMessages { get; set; }
        public DbSet<ApiToken> ApiTokens { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.Entity<Habit>()
                .HasOne(h => h.User)
                .WithMany(u => u.Habits)
                .HasForeignKey(h => h.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<HabitCompletion>()
                .HasOne(hc => hc.Habit)
                .WithMany(h => h.Completions)
                .HasForeignKey(hc => hc.HabitId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<Goal>()
                .HasOne(g => g.User)
                .WithMany(u => u.Goals)
                .HasForeignKey(g => g.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<GoalProgress>()
                .HasOne(gp => gp.Goal)
                .WithMany(g => g.ProgressEntries)
                .HasForeignKey(gp => gp.GoalId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<Goal>()
                .Property(g => g.TargetValue)
                .HasPrecision(18, 2);

            builder.Entity<Goal>()
                .Property(g => g.CurrentValue)
                .HasPrecision(18, 2);

            builder.Entity<GoalProgress>()
                .Property(gp => gp.Value)
                .HasPrecision(18, 2);

            builder.Entity<HabitCompletion>()
                .HasIndex(hc => new { hc.HabitId, hc.CompletedDate })
                .IsUnique();

            builder.Entity<Habit>()
                .Property(h => h.RepeatType)
                .HasConversion<int>();

            builder.Entity<Goal>()
                .Property(g => g.Category)
                .HasConversion<int>();

            builder.Entity<JournalEntry>()
                .Property(j => j.Mood)
                .HasConversion<int>();

            builder.Entity<JournalEntry>()
                .HasOne(j => j.User)
                .WithMany()
                .HasForeignKey(j => j.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<CoachConversation>()
                .HasOne(c => c.User)
                .WithMany()
                .HasForeignKey(c => c.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<CoachMessage>()
                .HasOne(m => m.Conversation)
                .WithMany(c => c.Messages)
                .HasForeignKey(m => m.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<ApiToken>()
                .HasOne(t => t.User)
                .WithMany()
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<ApiToken>()
                .HasIndex(t => t.TokenHash)
                .IsUnique();

            // Dual vector mapping: native pgvector on PostgreSQL, float[] converter on InMemory
            if (Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
            {
                builder.HasPostgresExtension("vector");
                builder.Entity<JournalEntry>()
                    .Property(j => j.Embedding)
                    .HasColumnType("vector(768)");
            }
            else
            {
                var vectorConverter = new ValueConverter<Vector?, string?>(
                    v => v == null ? null : System.Text.Json.JsonSerializer.Serialize(v.ToArray()),
                    json => string.IsNullOrEmpty(json) ? null : new Vector(System.Text.Json.JsonSerializer.Deserialize<float[]>(json)!));

                var vectorComparer = new ValueComparer<Vector?>(
                    (a, b) => ReferenceEquals(a, b) || (a != null && b != null && a.ToArray().SequenceEqual(b.ToArray())),
                    v => v == null ? 0 : v.ToArray().Aggregate(17, (acc, f) => HashCode.Combine(acc, f)),
                    v => v == null ? null : new Vector(v.ToArray()));

                builder.Entity<JournalEntry>()
                    .Property(j => j.Embedding)
                    .HasConversion(vectorConverter)
                    .Metadata.SetValueComparer(vectorComparer);
            }
        }
    }
}
