using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Models.ViewModels;
using HabitGoalTrackerApp.Services.AI;
using HabitGoalTrackerApp.Services.Interfaces;
using HabitGoalTrackerApp.Services.ML;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace HabitGoalTrackerApp.Services.Implementation
{
    public class JournalService : IJournalService
    {
        private readonly ApplicationDbContext _context;
        private readonly TimeProvider _timeProvider;
        private readonly IMemoryCache _cache;
        private readonly IJournalEmbeddingQueue _embeddingQueue;

        public JournalService(
            ApplicationDbContext context,
            TimeProvider timeProvider,
            IMemoryCache cache,
            IJournalEmbeddingQueue embeddingQueue)
        {
            _context = context;
            _timeProvider = timeProvider;
            _cache = cache;
            _embeddingQueue = embeddingQueue;
        }

        public async Task<IEnumerable<JournalEntryListViewModel>> GetUserJournalEntriesAsync(
            string userId, int page = 1, int pageSize = 10, string? searchTerm = null, string? tag = null)
        {
            if (page < 1) page = 1;
            if (pageSize < 1) pageSize = 10;

            var query = _context.JournalEntries
                .Where(j => j.UserId == userId);

            if (!string.IsNullOrWhiteSpace(searchTerm))
            {
                var term = searchTerm.Trim();
                query = query.Where(j => j.Title.Contains(term) || j.Content.Contains(term));
            }

            List<JournalEntry> entries;
            if (!string.IsNullOrWhiteSpace(tag))
            {
                var normalizedTag = tag.Trim();
                // Load candidate entries containing the token, then match exact comma-delimited tag (case-insensitive)
                // so searching for "art" never matches "heart".
                var candidates = await query
                    .Where(j => j.Tags != null && j.Tags.Contains(normalizedTag))
                    .OrderByDescending(j => j.CreatedAt)
                    .ToListAsync();

                entries = candidates
                    .Where(j => j.GetTags().Any(t => string.Equals(t, normalizedTag, StringComparison.OrdinalIgnoreCase)))
                    .Skip((page - 1) * pageSize)
                    .Take(pageSize)
                    .ToList();
            }
            else
            {
                entries = await query
                    .OrderByDescending(j => j.CreatedAt)
                    .Skip((page - 1) * pageSize)
                    .Take(pageSize)
                    .ToListAsync();
            }

            return entries.Select(j => new JournalEntryListViewModel
            {
                Id = j.Id,
                Title = j.Title,
                ContentPreview = GetContentPreview(j.Content, 150),
                CreatedAt = j.CreatedAt,
                UpdatedAt = j.UpdatedAt,
                Mood = j.Mood,
                MoodEmoji = j.GetMoodEmoji(),
                MoodColor = j.GetMoodColor(),
                Tags = j.GetTags(),
                IsFavorite = j.IsFavorite,
                WordCount = CountWords(j.Content)
            });
        }

        public async Task<JournalEntryDetailsViewModel?> GetJournalEntryByIdAsync(int id, string userId)
        {
            var entry = await _context.JournalEntries
                .FirstOrDefaultAsync(j => j.Id == id && j.UserId == userId);

            if (entry == null) return null;

            return new JournalEntryDetailsViewModel
            {
                Id = entry.Id,
                Title = entry.Title,
                Content = entry.Content,
                CreatedAt = entry.CreatedAt,
                UpdatedAt = entry.UpdatedAt,
                Mood = entry.Mood,
                MoodEmoji = entry.GetMoodEmoji(),
                MoodColor = entry.GetMoodColor(),
                Tags = entry.GetTags(),
                IsFavorite = entry.IsFavorite,
                WordCount = CountWords(entry.Content),
                CharacterCount = entry.Content.Length
            };
        }

        public async Task<JournalEntry> CreateJournalEntryAsync(CreateJournalEntryViewModel model, string userId)
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var entry = new JournalEntry
            {
                Title = model.Title,
                Content = model.Content,
                Mood = model.Mood,
                IsFavorite = model.IsFavorite,
                UserId = userId,
                CreatedAt = now,
                UpdatedAt = now
            };

            if (!string.IsNullOrEmpty(model.TagsInput))
            {
                var tags = model.TagsInput.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(t => t.Trim())
                    .Where(t => !string.IsNullOrEmpty(t))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                entry.SetTags(tags);
            }

            _context.JournalEntries.Add(entry);
            await _context.SaveChangesAsync();
            _cache.Remove(MlCacheKeys.HabitRisk(userId, StreakCalculator.GetUserLocalToday(_timeProvider)));
            await _embeddingQueue.EnqueueAsync(entry.Id);
            return entry;
        }

        public async Task<bool> UpdateJournalEntryAsync(int id, EditJournalEntryViewModel model, string userId)
        {
            var entry = await _context.JournalEntries
                .FirstOrDefaultAsync(j => j.Id == id && j.UserId == userId);

            if (entry == null) return false;

            entry.Title = model.Title;
            entry.Content = model.Content;
            entry.Mood = model.Mood;
            entry.IsFavorite = model.IsFavorite;
            entry.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;

            if (!string.IsNullOrEmpty(model.TagsInput))
            {
                var tags = model.TagsInput.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(t => t.Trim())
                    .Where(t => !string.IsNullOrEmpty(t))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                entry.SetTags(tags);
            }
            else
            {
                entry.Tags = null;
            }

            await _context.SaveChangesAsync();
            await _embeddingQueue.EnqueueAsync(entry.Id);
            return true;
        }

        public async Task<bool> DeleteJournalEntryAsync(int id, string userId)
        {
            var entry = await _context.JournalEntries
                .FirstOrDefaultAsync(j => j.Id == id && j.UserId == userId);

            if (entry == null) return false;

            _context.JournalEntries.Remove(entry);
            await _context.SaveChangesAsync();
            return true;
        }

        public async Task<bool> ToggleFavoriteAsync(int id, string userId)
        {
            var entry = await _context.JournalEntries
                .FirstOrDefaultAsync(j => j.Id == id && j.UserId == userId);

            if (entry == null) return false;

            entry.IsFavorite = !entry.IsFavorite;
            entry.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;

            await _context.SaveChangesAsync();
            return true;
        }

        public async Task<JournalStatsViewModel> GetJournalStatsAsync(string userId)
        {
            var entries = await _context.JournalEntries
                .Where(j => j.UserId == userId)
                .ToListAsync();

            var today = StreakCalculator.GetUserLocalToday(_timeProvider);
            var thisMonth = today.Month;
            var thisYear = today.Year;

            var stats = new JournalStatsViewModel
            {
                TotalEntries = entries.Count,
                EntriesThisMonth = entries.Count(e => e.CreatedAt.Month == thisMonth && e.CreatedAt.Year == thisYear),
                FavoriteEntries = entries.Count(e => e.IsFavorite),
                TotalWords = entries.Sum(e => CountWords(e.Content)),
                LastEntryDate = entries.OrderByDescending(e => e.CreatedAt).FirstOrDefault()?.CreatedAt
            };

            stats.AverageWordsPerEntry = stats.TotalEntries > 0 ? (double)stats.TotalWords / stats.TotalEntries : 0;

            stats.MoodDistribution = entries
                .GroupBy(e => e.Mood)
                .ToDictionary(g => g.Key, g => g.Count());

            var streaks = CalculateStreaks(entries, today);
            stats.CurrentStreak = streaks.currentStreak;
            stats.LongestStreak = streaks.longestStreak;

            stats.PopularTags = entries
                .SelectMany(e => e.GetTags())
                .GroupBy(tag => tag, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .Take(10)
                .Select(g => g.Key)
                .ToList();

            return stats;
        }

        public async Task<List<string>> GetUserTagsAsync(string userId)
        {
            var entries = await _context.JournalEntries
                .Where(j => j.UserId == userId && j.Tags != null)
                .Select(j => j.Tags)
                .ToListAsync();

            return entries
                .SelectMany(tags => tags!.Split(',', StringSplitOptions.RemoveEmptyEntries))
                .Select(tag => tag.Trim())
                .Where(tag => !string.IsNullOrEmpty(tag))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(tag => tag)
                .ToList();
        }

        private static string GetContentPreview(string content, int maxLength)
        {
            if (string.IsNullOrEmpty(content)) return string.Empty;
            if (content.Length <= maxLength) return content;
            return content.Substring(0, maxLength) + "...";
        }

        private static int CountWords(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            return text.Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Length;
        }

        private static (int currentStreak, int longestStreak) CalculateStreaks(List<JournalEntry> entries, DateTime today)
        {
            if (entries.Count == 0) return (0, 0);

            var entriesByDate = entries
                .Select(e => e.CreatedAt.Date)
                .Distinct()
                .OrderBy(d => d)
                .ToList();

            var dateSet = entriesByDate.ToHashSet();
            var currentStreak = 0;
            var checkDate = dateSet.Contains(today.Date) ? today.Date : today.Date.AddDays(-1);

            while (dateSet.Contains(checkDate))
            {
                currentStreak++;
                checkDate = checkDate.AddDays(-1);
            }

            var longestStreak = 0;
            var tempStreak = 0;
            DateTime? previousDate = null;

            foreach (var date in entriesByDate)
            {
                if (previousDate == null || date == previousDate.Value.AddDays(1))
                {
                    tempStreak++;
                    longestStreak = Math.Max(longestStreak, tempStreak);
                }
                else
                {
                    tempStreak = 1;
                }
                previousDate = date;
            }

            return (currentStreak, longestStreak);
        }
    }
}
