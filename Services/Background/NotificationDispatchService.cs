using System.Text;
using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Services.Interfaces;
using HabitGoalTrackerApp.Services.ML;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.EntityFrameworkCore;

namespace HabitGoalTrackerApp.Services.Background;

public sealed class NotificationDispatchService : INotificationDispatchService
{
    private readonly ApplicationDbContext _context;
    private readonly IEmailSender _emailSender;
    private readonly IHabitRiskPredictionService _riskService;
    private readonly IInsightsService _insightsService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NotificationDispatchService> _logger;

    public NotificationDispatchService(
        ApplicationDbContext context,
        IEmailSender emailSender,
        IHabitRiskPredictionService riskService,
        IInsightsService insightsService,
        TimeProvider timeProvider,
        ILogger<NotificationDispatchService> logger)
    {
        _context = context;
        _emailSender = emailSender;
        _riskService = riskService;
        _insightsService = insightsService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<int> ProcessDueNotificationsAsync(CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var users = await _context.Users
            .Where(u => u.EmailConfirmed &&
                        u.EmailNotifications &&
                        u.Email != null &&
                        u.Email != DemoDataSeeder.DemoEmail &&
                        (u.DailyReminders || u.WeeklyReports))
            .ToListAsync(cancellationToken);

        var emailsSent = 0;

        foreach (var user in users)
        {
            var tz = ResolveTimeZone(user.TimeZone);
            var localNow = TimeZoneInfo.ConvertTimeFromUtc(utcNow, tz);

            // Daily Reminder at/after 18:00 local time, at most once per local day
            if (user.DailyReminders && localNow.Hour >= 18)
            {
                var lastSentLocalDate = user.LastDailyReminderSentUtc.HasValue
                    ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(user.LastDailyReminderSentUtc.Value, DateTimeKind.Utc), tz).Date
                    : (DateTime?)null;

                if (!lastSentLocalDate.HasValue || lastSentLocalDate.Value < localNow.Date)
                {
                    if (await TrySendDailyReminderAsync(user.Id, user.Email!, user.FirstName, localNow.Date, cancellationToken))
                    {
                        user.LastDailyReminderSentUtc = utcNow;
                        emailsSent++;
                    }
                }
            }

            // Weekly AI Digest on Sunday at/after 09:00 local time, at most once per 6 days
            if (user.WeeklyReports && localNow.DayOfWeek == DayOfWeek.Sunday && localNow.Hour >= 9)
            {
                var dueForWeekly = !user.LastWeeklyReportSentUtc.HasValue ||
                                   (utcNow - user.LastWeeklyReportSentUtc.Value).TotalDays >= 6;

                if (dueForWeekly && await TrySendWeeklyDigestAsync(user.Id, user.Email!, user.FirstName))
                {
                    user.LastWeeklyReportSentUtc = utcNow;
                    emailsSent++;
                }
            }
        }

        if (emailsSent > 0)
        {
            await _context.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Dispatched {Count} scheduled notification email(s).", emailsSent);
        }

        return emailsSent;
    }

    private async Task<bool> TrySendDailyReminderAsync(
        string userId,
        string email,
        string firstName,
        DateTime localDate,
        CancellationToken cancellationToken)
    {
        var habits = await _context.Habits
            .AsNoTracking()
            .Where(h => h.UserId == userId && h.IsActive)
            .Include(h => h.Completions)
            .ToListAsync(cancellationToken);

        var remaining = habits
            .Where(h => h.IsScheduledForDate(localDate) && !h.Completions.Any(c => c.CompletedDate.Date == localDate.Date))
            .ToList();

        if (remaining.Count == 0)
        {
            return false;
        }

        var riskReport = await _riskService.GetTodayRiskReportAsync(userId, cancellationToken);
        var highestRisk = riskReport.Predictions
            .Where(p => remaining.Any(r => r.Id == p.HabitId))
            .OrderByDescending(p => p.SkipRiskPercentage)
            .FirstOrDefault();

        var sb = new StringBuilder();
        sb.AppendLine($"<h2>Hi {System.Net.WebUtility.HtmlEncode(firstName)}, keep your Streakly momentum going!</h2>");
        sb.AppendLine($"<p>You still have <strong>{remaining.Count}</strong> habit(s) left for today:</p><ul>");
        foreach (var h in remaining)
        {
            sb.AppendLine($"<li>{System.Net.WebUtility.HtmlEncode(h.Title)}</li>");
        }
        sb.AppendLine("</ul>");

        if (highestRisk != null)
        {
            sb.AppendLine($"<p><strong>ML.NET Focus Tip:</strong> {System.Net.WebUtility.HtmlEncode(highestRisk.HabitTitle)} has a {highestRisk.SkipRiskPercentage}% skip risk today ({System.Net.WebUtility.HtmlEncode(highestRisk.TopReason)}).</p>");
        }

        try
        {
            await _emailSender.SendEmailAsync(email, "Daily Habit Reminder - Streakly", sb.ToString());
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send daily reminder to user {UserId}", userId);
            return false;
        }
    }

    private async Task<bool> TrySendWeeklyDigestAsync(string userId, string email, string firstName)
    {
        var insights = await _insightsService.GetWeeklyInsightsAsync(userId);
        if (insights == null || !insights.HasData)
        {
            return false;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"<h2>Your Weekly Streakly Digest, {System.Net.WebUtility.HtmlEncode(firstName)}</h2>");
        sb.AppendLine($"<p>{System.Net.WebUtility.HtmlEncode(insights.Summary)}</p>");

        if (insights.KeyInsights.Count > 0)
        {
            sb.AppendLine("<h3>Key Insights</h3><ul>");
            foreach (var item in insights.KeyInsights)
            {
                sb.AppendLine($"<li>{System.Net.WebUtility.HtmlEncode(item)}</li>");
            }
            sb.AppendLine("</ul>");
        }

        if (!string.IsNullOrEmpty(insights.AtRiskHabitAlert))
        {
            sb.AppendLine($"<p><strong>Watch Out:</strong> {System.Net.WebUtility.HtmlEncode(insights.AtRiskHabitAlert)}</p>");
        }

        try
        {
            await _emailSender.SendEmailAsync(email, "Your Weekly AI Digest - Streakly", sb.ToString());
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send weekly digest to user {UserId}", userId);
            return false;
        }
    }

    private static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return TimeZoneInfo.Utc;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }
}
