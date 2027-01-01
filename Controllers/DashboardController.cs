using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Services.Interfaces;
using HabitGoalTrackerApp.Services.ML;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace HabitGoalTrackerApp.Controllers
{
    [Authorize]
    public class DashboardController : Controller
    {
        private readonly IHabitService _habitService;
        private readonly IInsightsService _insightsService;
        private readonly IHabitRiskPredictionService _riskPredictionService;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ILogger<DashboardController> _logger;

        public DashboardController(
            IHabitService habitService,
            IInsightsService insightsService,
            IHabitRiskPredictionService riskPredictionService,
            UserManager<ApplicationUser> userManager,
            ILogger<DashboardController> logger)
        {
            _habitService = habitService;
            _insightsService = insightsService;
            _riskPredictionService = riskPredictionService;
            _userManager = userManager;
            _logger = logger;
        }

        [Route("dashboard")]
        public async Task<IActionResult> Index()
        {
            var userId = _userManager.GetUserId(User)!;

            var dashboardData = await _habitService.GetDashboardDataAsync(userId);

            try
            {
                dashboardData.WeeklyInsights = await _insightsService.GetWeeklyInsightsAsync(userId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading weekly insights for user {UserId}", userId);
                dashboardData.WeeklyInsights = null;
            }

            try
            {
                var riskReport = await _riskPredictionService.GetTodayRiskReportAsync(userId);
                dashboardData.MlTelemetry = riskReport.Telemetry;

                var riskLookup = riskReport.Predictions.ToDictionary(p => p.HabitId);
                foreach (var habit in dashboardData.TodaysHabits)
                {
                    if (riskLookup.TryGetValue(habit.Id, out var risk))
                    {
                        habit.SkipRiskPercentage = risk.SkipRiskPercentage;
                        habit.SkipRiskLevel = risk.RiskLevel;
                        habit.SkipRiskReason = risk.TopReason;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error computing ML.NET habit risk predictions for user {UserId}", userId);
            }

            return View(dashboardData);
        }

        [Route("dashboard/refresh-insights")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RefreshInsights()
        {
            var userId = _userManager.GetUserId(User)!;
            await _insightsService.GetWeeklyInsightsAsync(userId, forceRefresh: true);
            return RedirectToAction(nameof(Index));
        }
    }
}
