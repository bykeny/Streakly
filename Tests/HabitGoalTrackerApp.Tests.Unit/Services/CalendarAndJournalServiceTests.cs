using FluentAssertions;
using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Services.Implementation;
using HabitGoalTrackerApp.Tests.Unit.Helpers;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

namespace HabitGoalTrackerApp.Tests.Unit.Services;

public class CalendarAndJournalServiceTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly CalendarService _calendarService;
    private readonly JournalService _journalService;
    private readonly InsightsService _insightsService;
    private readonly string _userId = "test-user-id";

    public CalendarAndJournalServiceTests()
    {
        _context = DbContextHelper.CreateInMemoryContext();
        _calendarService = new CalendarService(_context, TimeProvider.System);
        _journalService = new JournalService(_context, TimeProvider.System, new MemoryCache(new MemoryCacheOptions()));
        _insightsService = new InsightsService(_context, NullLogger<InsightsService>.Instance, TimeProvider.System);

        _context.Users.Add(TestDataBuilder.CreateUser(_userId));
        _context.SaveChanges();
    }

    [Fact]
    public async Task GetHeatmapDataAsync_ClampsExcessiveDateRangeTo366Days()
    {
        var end = DateTime.UtcNow.Date;
        var start = end.AddYears(-10);

        var data = await _calendarService.GetHeatmapDataAsync(_userId, start, end);

        data.Count.Should().Be(367); // 366 days diff inclusive
    }

    [Fact]
    public async Task GetUserJournalEntriesAsync_TagFilterMatchesExactTagNotSubstring()
    {
        _context.JournalEntries.AddRange(
            new JournalEntry { Title = "Heart Health", Content = "Cardio", Tags = "heart, fitness", UserId = _userId, CreatedAt = DateTime.UtcNow },
            new JournalEntry { Title = "Painting", Content = "Watercolor", Tags = "art, hobby", UserId = _userId, CreatedAt = DateTime.UtcNow }
        );
        await _context.SaveChangesAsync();

        var results = (await _journalService.GetUserJournalEntriesAsync(_userId, tag: "art")).ToList();

        results.Should().ContainSingle();
        results[0].Title.Should().Be("Painting");
    }

    [Fact]
    public async Task GetWeeklyInsightsAsync_IncludesJournalEntriesCreatedToday()
    {
        _context.JournalEntries.Add(new JournalEntry
        {
            Title = "Today reflection",
            Content = "Great progress today",
            Mood = JournalMood.VeryHappy,
            UserId = _userId,
            CreatedAt = DateTime.UtcNow // later than 00:00:00 today!
        });
        await _context.SaveChangesAsync();

        var insights = await _insightsService.GetWeeklyInsightsAsync(_userId);

        insights.Should().NotBeNull();
        insights!.HasData.Should().BeTrue();
        insights.Summary.Should().Contain("1 journal entries");
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }
}
