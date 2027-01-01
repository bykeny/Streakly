using System.Text.Json;
using FluentAssertions;
using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Models.ViewModels;
using HabitGoalTrackerApp.Services.AI;
using HabitGoalTrackerApp.Services.Implementation;
using HabitGoalTrackerApp.Services.ML;
using HabitGoalTrackerApp.Tests.Unit.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Pgvector;

namespace HabitGoalTrackerApp.Tests.Unit.Services;

public class AiServicesTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly string _userA = "user-a";
    private readonly string _userB = "user-b";

    public AiServicesTests()
    {
        _context = DbContextHelper.CreateInMemoryContext();
        _context.Users.AddRange(
            TestDataBuilder.CreateUser(_userA, "a@example.com"),
            TestDataBuilder.CreateUser(_userB, "b@example.com"));
        _context.SaveChanges();
    }

    [Fact]
    public async Task JournalSemanticSearchService_InMemoryVectors_RanksClosestFirstAndIsolatesTenants()
    {
        const int dims = 4;
        var queryVec = new float[] { 1f, 0f, 0f, 0f };
        var burnoutVec = new float[] { 0.96f, 0.28f, 0f, 0f };
        var fitnessVec = new float[] { 0f, 1f, 0f, 0f };

        _context.JournalEntries.AddRange(
            new JournalEntry
            {
                UserId = _userA,
                Title = "Exhausted after late sprint",
                Content = "Zero energy left after deployment incident.",
                Mood = JournalMood.Sad,
                Embedding = new Vector(burnoutVec),
                CreatedAt = DateTime.UtcNow.AddDays(-2)
            },
            new JournalEntry
            {
                UserId = _userA,
                Title = "Morning run PR",
                Content = "Great pace in the park today.",
                Mood = JournalMood.VeryHappy,
                Embedding = new Vector(fitnessVec),
                CreatedAt = DateTime.UtcNow.AddDays(-1)
            },
            new JournalEntry
            {
                UserId = _userB,
                Title = "Other user secret burnout note",
                Content = "Should never leak to user A.",
                Mood = JournalMood.VerySad,
                Embedding = new Vector(queryVec),
                CreatedAt = DateTime.UtcNow
            });
        await _context.SaveChangesAsync();

        var mockEmbedder = new Mock<IEmbeddingGenerator<string, Embedding<float>>>();
        mockEmbedder
            .Setup(e => e.GenerateAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<EmbeddingGenerationOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GeneratedEmbeddings<Embedding<float>>([new Embedding<float>(queryVec)]));

        var sp = new ServiceCollection()
            .AddSingleton(mockEmbedder.Object)
            .BuildServiceProvider();

        var service = new JournalSemanticSearchService(
            _context,
            sp,
            Options.Create(new AiOptions { EmbeddingDimensions = dims }),
            NullLogger<JournalSemanticSearchService>.Instance);

        var results = await service.SearchAsync(_userA, "work burnout", topK: 5);

        results.Should().NotBeEmpty();
        results[0].Title.Should().Be("Exhausted after late sprint");
        results[0].MatchedSemantically.Should().BeTrue();
        results[0].SimilarityScore.Should().BeGreaterThan(0.9);
        results.Should().NotContain(r => r.Title.Contains("Other user secret"));
    }

    [Fact]
    public async Task HabitCoach_ProposeHabitCheckIn_DoesNotMutateDatabaseUntilConfirmed()
    {
        var habit = TestDataBuilder.CreateHabit(_userA, "Morning Meditation");
        _context.Habits.Add(habit);
        await _context.SaveChangesAsync();

        var cache = new MemoryCache(new MemoryCacheOptions());
        var goalService = new GoalService(_context);
        var habitService = new HabitService(_context, goalService, NullLogger<HabitService>.Instance, TimeProvider.System, cache);
        var riskService = new HabitRiskPredictionService(_context, cache, TimeProvider.System, NullLogger<HabitRiskPredictionService>.Instance);
        var forecastService = new GoalForecastService(TimeProvider.System, NullLogger<GoalForecastService>.Instance);
        var searchService = new JournalSemanticSearchService(
            _context, new ServiceCollection().BuildServiceProvider(), Options.Create(new AiOptions()), NullLogger<JournalSemanticSearchService>.Instance);

        var toolFactory = new CoachToolFactory(habitService, goalService, riskService, forecastService, searchService, TimeProvider.System);
        var proposed = new List<CoachProposedAction>();

        var tools = toolFactory.CreateToolsForUser(_userA, onActionProposed: proposed.Add);
        var proposeTool = tools.OfType<AIFunction>().First(t => t.Name == "propose_habit_check_in");

        await proposeTool.InvokeAsync(new AIFunctionArguments(new Dictionary<string, object?> { ["habitId"] = habit.Id }));

        // Proposal emitted, database MUST remain untouched!
        proposed.Should().ContainSingle();
        proposed[0].ActionType.Should().Be("complete_habit");
        (await _context.HabitCompletions.CountAsync(c => c.HabitId == habit.Id)).Should().Be(0);

        // Now confirm explicitly via CoachService
        var coachService = new HabitCoachService(
            _context, toolFactory, habitService, goalService, riskService, forecastService,
            new ServiceCollection().BuildServiceProvider(),
            new AiStatusInfo(false, false, "None", null, null),
            NullLogger<HabitCoachService>.Instance,
            TimeProvider.System);

        var (ok, _) = await coachService.ExecuteConfirmedActionAsync(_userA, proposed[0]);
        ok.Should().BeTrue();
        (await _context.HabitCompletions.CountAsync(c => c.HabitId == habit.Id)).Should().Be(1);
    }

    [Fact]
    public async Task HabitCoach_WhenNoAiProvider_StreamsGroundedFallbackAndPersistsConversation()
    {
        var habit = TestDataBuilder.CreateHabit(_userA, "Hydrate");
        _context.Habits.Add(habit);
        await _context.SaveChangesAsync();

        var cache = new MemoryCache(new MemoryCacheOptions());
        var goalService = new GoalService(_context);
        var habitService = new HabitService(_context, goalService, NullLogger<HabitService>.Instance, TimeProvider.System, cache);
        var riskService = new HabitRiskPredictionService(_context, cache, TimeProvider.System, NullLogger<HabitRiskPredictionService>.Instance);
        var forecastService = new GoalForecastService(TimeProvider.System, NullLogger<GoalForecastService>.Instance);
        var searchService = new JournalSemanticSearchService(
            _context, new ServiceCollection().BuildServiceProvider(), Options.Create(new AiOptions()), NullLogger<JournalSemanticSearchService>.Instance);
        var toolFactory = new CoachToolFactory(habitService, goalService, riskService, forecastService, searchService, TimeProvider.System);

        var coachService = new HabitCoachService(
            _context, toolFactory, habitService, goalService, riskService, forecastService,
            new ServiceCollection().BuildServiceProvider(),
            new AiStatusInfo(false, false, "None", null, null),
            NullLogger<HabitCoachService>.Instance,
            TimeProvider.System);

        var events = new List<CoachStreamEvent>();
        await foreach (var ev in coachService.StreamReplyAsync(_userA, null, "How am I doing today?"))
        {
            events.Add(ev);
        }

        events.Select(e => e.EventType).Should().Contain(["meta", "tool", "token", "done"]);
        var conversations = await coachService.GetUserConversationsAsync(_userA);
        conversations.Should().ContainSingle();
        var loaded = await coachService.GetConversationAsync(conversations[0].Id, _userA);
        loaded!.Messages.Should().HaveCount(2);
    }

    [Fact]
    public async Task InsightsService_WithMockChatClient_ReturnsStructuredAiAndFiltersInvalidCitations()
    {
        var realEntry = new JournalEntry
        {
            UserId = _userA,
            Title = "Solid week of sleep",
            Content = "Sleeping 8 hours transformed my focus.",
            Mood = JournalMood.VeryHappy,
            CreatedAt = DateTime.UtcNow
        };
        var otherEntry = new JournalEntry
        {
            UserId = _userB,
            Title = "Private note",
            Content = "Belongs to user B.",
            Mood = JournalMood.Sad,
            CreatedAt = DateTime.UtcNow
        };
        _context.JournalEntries.AddRange(realEntry, otherEntry);
        await _context.SaveChangesAsync();

        var structuredJson = JsonSerializer.Serialize(new
        {
            summary = "Strong sleep lifted your consistency this week.",
            keyInsights = new[] { "Your focus improved after 8-hour nights." },
            recommendations = new[] { "Keep lights out by 11pm." },
            atRiskHabitAlert = (string?)null,
            citedJournalIds = new[] { realEntry.Id, otherEntry.Id, 999999 },
            encouragement = "Great momentum!"
        });

        var mockChat = new Mock<IChatClient>();
        mockChat
            .Setup(c => c.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, structuredJson)));

        var sp = new ServiceCollection().AddSingleton(mockChat.Object).BuildServiceProvider();
        var cache = new MemoryCache(new MemoryCacheOptions());
        var riskService = new HabitRiskPredictionService(_context, cache, TimeProvider.System, NullLogger<HabitRiskPredictionService>.Instance);
        var forecastService = new GoalForecastService(TimeProvider.System, NullLogger<GoalForecastService>.Instance);

        var insightsService = new InsightsService(
            _context,
            riskService,
            forecastService,
            cache,
            new AiStatusInfo(true, true, "Ollama", "qwen2.5:7b", "nomic-embed-text"),
            sp,
            NullLogger<InsightsService>.Instance,
            TimeProvider.System);

        var result = await insightsService.GetWeeklyInsightsAsync(_userA, forceRefresh: true);

        result.Should().NotBeNull();
        result!.IsAiGenerated.Should().BeTrue();
        result.ModelLabel.Should().Be("qwen2.5:7b");
        result.Summary.Should().Contain("Strong sleep");
        // Only user A's real journal entry should pass citation validation!
        result.CitedJournals.Should().ContainSingle(c => c.Id == realEntry.Id);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }
}
