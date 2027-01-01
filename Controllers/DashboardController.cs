using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Services.Interfaces;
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
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ILogger<DashboardController> _logger;

        public DashboardController(
            IHabitService habitService,
            IInsightsService insightsService,
            UserManager<ApplicationUser> userManager,
            ILogger<DashboardController> logger)
        {
            _habitService = habitService;
            _insightsService = insightsService;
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

            return View(dashboardData);
        }
    }
}
