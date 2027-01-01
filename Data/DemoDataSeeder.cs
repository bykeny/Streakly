using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Models.ViewModels;
using HabitGoalTrackerApp.Services.Implementation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HabitGoalTrackerApp.Data;

public class DemoDataSeeder
{
    public const string DemoEmail = "demo@streakly.app";

    private readonly ApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<DemoDataSeeder> _logger;

    public DemoDataSeeder(
        ApplicationDbContext context,
        UserManager<ApplicationUser> userManager,
        TimeProvider timeProvider,
        ILogger<DemoDataSeeder> logger)
    {
        _context = context;
        _userManager = userManager;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<ApplicationUser> EnsureDemoUserSeededAsync(CancellationToken cancellationToken = default)
    {
        var user = await _userManager.FindByEmailAsync(DemoEmail);
        if (user == null)
        {
            user = new ApplicationUser
            {
                UserName = DemoEmail,
                Email = DemoEmail,
                FirstName = "Alex",
                LastName = "Mercer",
                Bio = "Senior .NET engineer building consistent fitness, reading, and deep-work routines.",
                TimeZone = "UTC",
                DateFormat = "yyyy-MM-dd",
                EmailConfirmed = true,
                EmailNotifications = true,
                DailyReminders = true,
                WeeklyReports = true,
                CreatedAt = _timeProvider.GetUtcNow().UtcDateTime.AddDays(-60)
            };

            // Random non-public password; demo access uses the dedicated POST /auth/demo-login flow.
            var randomPassword = $"Demo!{Guid.NewGuid():N}A1";
            var createResult = await _userManager.CreateAsync(user, randomPassword);
            if (!createResult.Succeeded)
            {
                var errors = string.Join("; ", createResult.Errors.Select(e => e.Description));
                throw new InvalidOperationException($"Failed to create demo user: {errors}");
            }
        }

        var alreadySeeded = await _context.Habits.AnyAsync(h => h.UserId == user.Id, cancellationToken);
        if (alreadySeeded)
        {
            return user;
        }

        await SeedDatasetForUserAsync(user.Id, cancellationToken);
        _logger.LogInformation("Seeded 60-day correlated demo dataset for {DemoEmail}", DemoEmail);
        return user;
    }

    private async Task SeedDatasetForUserAsync(string userId, CancellationToken cancellationToken)
    {
        var today = StreakCalculator.GetUserLocalToday(_timeProvider);
        var startDay = today.AddDays(-59);
        var rng = new Random(20260101);

        var habits = new List<Habit>
        {
            new()
            {
                Title = "Morning 5K Run",
                Description = "Outdoor jog before work to boost energy and focus.",
                IconName = "exercise",
                Color = "#10b981",
                RepeatType = RepeatType.Daily,
                UserId = userId,
                CreatedAt = startDay,
                IsActive = true
            },
            new()
            {
                Title = "Deep Work (90 min)",
                Description = "Distraction-free architecture and coding block before noon.",
                IconName = "work",
                Color = "#6366f1",
                RepeatType = RepeatType.Weekdays,
                UserId = userId,
                CreatedAt = startDay,
                IsActive = true
            },
            new()
            {
                Title = "Read 30 Minutes",
                Description = "Technical books or non-fiction before bed.",
                IconName = "reading",
                Color = "#3b82f6",
                RepeatType = RepeatType.Daily,
                UserId = userId,
                CreatedAt = startDay,
                IsActive = true
            },
            new()
            {
                Title = "10-Min Meditation",
                Description = "Mindful breathing reset after lunch.",
                IconName = "meditation",
                Color = "#8b5cf6",
                RepeatType = RepeatType.Daily,
                UserId = userId,
                CreatedAt = startDay,
                IsActive = true
            },
            new()
            {
                Title = "Hydrate 2.5L",
                Description = "Stay consistently hydrated through the workday.",
                IconName = "water",
                Color = "#06b6d4",
                RepeatType = RepeatType.Daily,
                UserId = userId,
                CreatedAt = startDay,
                IsActive = true
            },
            new()
            {
                Title = "Strength Training",
                Description = "Progressive overload session (Mon, Wed, Fri).",
                IconName = "fitness",
                Color = "#f59e0b",
                RepeatType = RepeatType.Custom,
                CustomDays = "[1,3,5]",
                UserId = userId,
                CreatedAt = startDay,
                IsActive = true
            }
        };

        _context.Habits.AddRange(habits);
        await _context.SaveChangesAsync(cancellationToken);

        // Simulate correlated day-level mood (0 = stressed/low, 1 = balanced/high)
        var dailyMood = new Dictionary<DateTime, JournalMood>();
        var completions = new List<HabitCompletion>();

        // 28 realistic journal templates covering work stress, sleep, wins, and recovery
        var lowMoodEntries = new (string Title, string Content, string Tags, JournalMood Mood)[]
        {
            ("Exhausted after late sprint deployment", "Production incident kept the team online until midnight. Skipped my run and felt sluggish during morning standup. Need to protect sleep boundaries this week.", "work, burnout, sleep", JournalMood.Sad),
            ("Back-to-back meetings drained focus", "Five hours of architecture reviews left zero energy for deep work. Felt frustrated watching my streak slip.", "work, focus, stress", JournalMood.Sad),
            ("Rough sleep and rainy weekend", "Woke up tired twice overnight and skipped both running and reading. Taking a quiet reset tonight.", "sleep, recovery", JournalMood.VerySad),
            ("Feeling stretched thin on deadlines", "Juggling two releases and refactoring backlog made it hard to meditate. Going to scale back tomorrow's tasks to stay consistent.", "work, burnout, planning", JournalMood.Sad),
            ("Low energy afternoon slump", "Skipped strength training after a tense code review. Noticed my mood drops fast when I skip movement two days in a row.", "fitness, mood, reflection", JournalMood.Sad),
            ("Overthinking system design trade-offs", "Spent too long second-guessing database partitioning instead of writing a clean prototype. Need shorter feedback loops.", "work, focus, engineering", JournalMood.Neutral),
            ("Travel fatigue throwing off routine", "Airport delays broke my usual hydration and reading rhythm. Tomorrow is a clean slate.", "travel, sleep, routine", JournalMood.Sad),
            ("Heavy workload mid-week", "Pushed hard on API latency fixes and skipped evening reading. Sleep is definitely the lever I need to protect.", "work, burnout, sleep", JournalMood.Sad)
        };

        var highMoodEntries = new (string Title, string Content, string Tags, JournalMood Mood)[]
        {
            ("Crushed a 5K PR before standup", "Cool morning air and solid 8 hours of sleep. Finished deep work early and shipped the caching PR cleanly.", "fitness, focus, gratitude", JournalMood.VeryHappy),
            ("Deep work flow state unlocked", "Muted Slack for 90 minutes and solved the streaming timeout bug on the first pass. Exercise beforehand made a huge difference.", "work, focus, engineering", JournalMood.VeryHappy),
            ("Consistent week paying off", "Hit almost every habit Monday through Thursday. Mood feels steady and energy lasts well into the evening.", "gratitude, momentum, routine", JournalMood.Happy),
            ("Great book chapter on distributed systems", "Read 45 minutes on consensus protocols and sketched clean diagrams for my system design notes goal.", "learning, reading, engineering", JournalMood.VeryHappy),
            ("Calm afternoon after meditation", "Brief breathing session completely reset stress before a tough stakeholder demo. Everything landed smoothly.", "mindfulness, work, calm", JournalMood.Happy),
            ("Solid strength session and early dinner", "Hit a new squat volume record on Wednesday. Feeling motivated to keep the momentum through Friday.", "fitness, health, momentum", JournalMood.Happy),
            ("Mentoring session sparked fresh ideas", "Helped a teammate debug EF Core query plans. Teaching always reinforces my own understanding.", "work, learning, gratitude", JournalMood.Happy),
            ("Restorative Sunday walk and planning", "Reviewed the week's habits, adjusted next week's priorities, and got a head start on Monday's deep work.", "planning, reflection, gratitude", JournalMood.Happy)
        };

        var journalEntries = new List<JournalEntry>();
        var lowIdx = 0;
        var highIdx = 0;

        for (var i = 0; i < 60; i++)
        {
            var day = startDay.AddDays(i);
            var isToday = day == today;
            var isWeekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

            // Create realistic waves of high energy vs. low-mood sprint crunch + weekend drift
            var wave = Math.Sin(i * 0.28) + (isWeekend ? -0.55 : 0.25);
            var moodScore = Math.Clamp(3.2 + wave + (rng.NextDouble() - 0.5) * 1.1, 1.0, 5.0);
            var mood = moodScore switch
            {
                >= 4.1 => JournalMood.VeryHappy,
                >= 3.3 => JournalMood.Happy,
                >= 2.6 => JournalMood.Neutral,
                >= 1.8 => JournalMood.Sad,
                _ => JournalMood.VerySad
            };
            dailyMood[day] = mood;

            if (!isToday)
            {
                foreach (var habit in habits)
                {
                    if (!habit.IsScheduledForDate(day)) continue;

                    var prob = habit.Title switch
                    {
                        "Morning 5K Run" => isWeekend ? 0.30 : (mood <= JournalMood.Sad ? 0.32 : 0.90),
                        "Deep Work (90 min)" => mood <= JournalMood.Sad ? 0.28 : 0.92,
                        "Read 30 Minutes" => isWeekend ? 0.42 : (mood <= JournalMood.Sad ? 0.35 : 0.86),
                        "10-Min Meditation" => mood <= JournalMood.Sad ? 0.30 : 0.88,
                        "Hydrate 2.5L" => mood <= JournalMood.Sad ? 0.55 : 0.94,
                        "Strength Training" => day.DayOfWeek == DayOfWeek.Friday ? 0.32 : (mood <= JournalMood.Sad ? 0.35 : 0.88),
                        _ => 0.75
                    };

                    if (rng.NextDouble() < prob)
                    {
                        completions.Add(new HabitCompletion
                        {
                            HabitId = habit.Id,
                            CompletedDate = day,
                            CreatedAt = day.AddHours(8 + rng.Next(0, 12))
                        });
                    }
                }
            }
            else
            {
                // Keep 2 habits already completed today and leave the rest pending for interactive demo + risk scores
                var hydrate = habits.First(h => h.Title == "Hydrate 2.5L");
                var meditate = habits.First(h => h.Title == "10-Min Meditation");
                completions.Add(new HabitCompletion { HabitId = hydrate.Id, CompletedDate = today, CreatedAt = today.AddHours(8) });
                completions.Add(new HabitCompletion { HabitId = meditate.Id, CompletedDate = today, CreatedAt = today.AddHours(10) });
            }

            // Seed ~28 journal entries across the 60 days (including 1 today)
            if (i % 2 == 0 || isToday)
            {
                var template = mood <= JournalMood.Neutral
                    ? lowMoodEntries[lowIdx++ % lowMoodEntries.Length]
                    : highMoodEntries[highIdx++ % highMoodEntries.Length];

                journalEntries.Add(new JournalEntry
                {
                    UserId = userId,
                    Title = template.Title,
                    Content = template.Content,
                    Tags = template.Tags,
                    Mood = mood,
                    IsFavorite = mood == JournalMood.VeryHappy && rng.NextDouble() < 0.35,
                    CreatedAt = day.AddHours(20),
                    UpdatedAt = day.AddHours(20)
                });
            }
        }

        _context.HabitCompletions.AddRange(completions);
        _context.JournalEntries.AddRange(journalEntries);

        // Goals with rich time-series history for ML.NET SSA forecasting
        var runGoal = new Goal
        {
            Title = "Run 150 km This Quarter",
            Description = "Build aerobic base with consistent 5K runs and weekend tempo sessions.",
            TargetValue = 150,
            CurrentValue = 0,
            Unit = "km",
            Category = GoalCategory.Fitness,
            UserId = userId,
            CreatedAt = today.AddDays(-45),
            TargetDate = today.AddDays(21)
        };

        var bookGoal = new Goal
        {
            Title = "Read 12 Engineering Books",
            Description = "Deepen knowledge in distributed systems, AI engineering, and software architecture.",
            TargetValue = 12,
            CurrentValue = 0,
            Unit = "books",
            Category = GoalCategory.Education,
            UserId = userId,
            CreatedAt = today.AddDays(-45),
            TargetDate = today.AddDays(45)
        };

        var notesGoal = new Goal
        {
            Title = "Write 40 System Design Notes",
            Description = "Document architecture patterns, scaling trade-offs, and AI RAG evaluations.",
            TargetValue = 40,
            CurrentValue = 0,
            Unit = "notes",
            Category = GoalCategory.Career,
            UserId = userId,
            CreatedAt = today.AddDays(-40),
            TargetDate = today.AddDays(14)
        };

        var certGoal = new Goal
        {
            Title = "Complete Cloud Architecture Cert",
            Description = "Finish lab modules, practice exams, and pass certification.",
            TargetValue = 100,
            CurrentValue = 100,
            Unit = "%",
            Category = GoalCategory.Career,
            UserId = userId,
            CreatedAt = today.AddDays(-55),
            TargetDate = today.AddDays(-10),
            CompletedAt = today.AddDays(-12)
        };

        _context.Goals.AddRange(runGoal, bookGoal, notesGoal, certGoal);
        await _context.SaveChangesAsync(cancellationToken);

        var progressEntries = new List<GoalProgress>();

        // Run goal: ~112 km logged smoothly across last 45 days (On Track)
        decimal runTotal = 0;
        for (var d = 44; d >= 1; d -= 2)
        {
            var km = Math.Round((decimal)(4.2 + rng.NextDouble() * 1.8), 1);
            if (runTotal + km > 112) km = 112 - runTotal;
            if (km <= 0) break;
            runTotal += km;
            progressEntries.Add(new GoalProgress
            {
                GoalId = runGoal.Id,
                Value = km,
                Notes = km >= 5.5m ? "Tempo session felt strong." : "Steady morning loop.",
                CreatedAt = today.AddDays(-d).AddHours(7)
            });
        }
        runGoal.CurrentValue = runTotal;

        // Books goal: ~7.5 books logged (On Track)
        decimal bookTotal = 0;
        for (var d = 42; d >= 2; d -= 3)
        {
            var inc = 0.5m;
            if (bookTotal + inc > 7.5m) break;
            bookTotal += inc;
            progressEntries.Add(new GoalProgress
            {
                GoalId = bookGoal.Id,
                Value = inc,
                Notes = "Finished chapter notes and key takeaways.",
                CreatedAt = today.AddDays(-d).AddHours(21)
            });
        }
        bookGoal.CurrentValue = bookTotal;

        // System design notes: ~16 notes logged with slower pace (triggers At Risk / Behind Schedule!)
        decimal notesTotal = 0;
        for (var d = 38; d >= 2; d -= 4)
        {
            var inc = d % 8 == 0 ? 2m : 1m;
            if (notesTotal + inc > 16m) inc = 16m - notesTotal;
            if (inc <= 0) break;
            notesTotal += inc;
            progressEntries.Add(new GoalProgress
            {
                GoalId = notesGoal.Id,
                Value = inc,
                Notes = "Captured trade-off diagram and latency notes.",
                CreatedAt = today.AddDays(-d).AddHours(17)
            });
        }
        notesGoal.CurrentValue = notesTotal;

        // Completed cert goal entries
        progressEntries.Add(new GoalProgress { GoalId = certGoal.Id, Value = 40, Notes = "Completed core compute & networking modules.", CreatedAt = today.AddDays(-40) });
        progressEntries.Add(new GoalProgress { GoalId = certGoal.Id, Value = 35, Notes = "Passed practice exams above 90%.", CreatedAt = today.AddDays(-24) });
        progressEntries.Add(new GoalProgress { GoalId = certGoal.Id, Value = 25, Notes = "Passed certification exam!", CreatedAt = today.AddDays(-12) });

        _context.GoalProgresses.AddRange(progressEntries);
        await _context.SaveChangesAsync(cancellationToken);
    }
}
