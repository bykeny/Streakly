using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Services.Implementation;
using HabitGoalTrackerApp.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace HabitGoalTrackerApp.Controllers
{
    [Authorize]
    public class CalendarController : Controller
    {
        private const int MaxHeatmapDays = 366;
        private readonly ICalendarService _calendarService;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly TimeProvider _timeProvider;

        public CalendarController(
            ICalendarService calendarService,
            UserManager<ApplicationUser> userManager,
            TimeProvider timeProvider)
        {
            _calendarService = calendarService;
            _userManager = userManager;
            _timeProvider = timeProvider;
        }

        // GET: calendar
        [Route("calendar")]
        public async Task<IActionResult> Index(int? year, int? month)
        {
            var currentDate = StreakCalculator.GetUserLocalToday(_timeProvider);
            var targetYear = year is >= 1970 and <= 2100 ? year.Value : currentDate.Year;
            var targetMonth = month is >= 1 and <= 12 ? month.Value : currentDate.Month;

            var userId = _userManager.GetUserId(User)!;
            var calendarData = await _calendarService.GetCalendarDataAsync(userId, targetYear, targetMonth);

            return View(calendarData);
        }

        // GET: calendar/heatmap
        [Route("calendar/heatmap")]
        public async Task<IActionResult> Heatmap(DateTime? startDate, DateTime? endDate)
        {
            var userId = _userManager.GetUserId(User)!;
            var today = StreakCalculator.GetUserLocalToday(_timeProvider);

            var end = endDate.HasValue ? StreakCalculator.NormalizeUtcDate(endDate.Value) : today;
            var start = startDate.HasValue ? StreakCalculator.NormalizeUtcDate(startDate.Value) : end.AddDays(-365);

            if (end < start)
            {
                (start, end) = (end, start);
            }

            if ((end - start).TotalDays > MaxHeatmapDays)
            {
                start = end.AddDays(-MaxHeatmapDays);
            }

            var heatmapData = await _calendarService.GetHeatmapDataAsync(userId, start, end);

            ViewBag.StartDate = start;
            ViewBag.EndDate = end;

            return View(heatmapData);
        }

        // API endpoint for AJAX requests
        [Route("calendar/get-calendar-data")]
        [HttpGet]
        public async Task<IActionResult> GetCalendarData(int year, int month)
        {
            if (year is < 1970 or > 2100 || month is < 1 or > 12)
            {
                return BadRequest(new { error = "Invalid year or month." });
            }

            var userId = _userManager.GetUserId(User)!;
            var calendarData = await _calendarService.GetCalendarDataAsync(userId, year, month);

            return Json(calendarData);
        }

        // API endpoint for heatmap data
        [Route("calendar/get-heat-map-data")]
        [HttpGet]
        public async Task<IActionResult> GetHeatMapData(DateTime startDate, DateTime endDate)
        {
            var start = StreakCalculator.NormalizeUtcDate(startDate);
            var end = StreakCalculator.NormalizeUtcDate(endDate);

            if (end < start)
            {
                return BadRequest(new { error = "endDate must be on or after startDate." });
            }

            if ((end - start).TotalDays > MaxHeatmapDays)
            {
                return BadRequest(new { error = $"Date range cannot exceed {MaxHeatmapDays} days." });
            }

            var userId = _userManager.GetUserId(User)!;
            var heatmapData = await _calendarService.GetHeatmapDataAsync(userId, start, end);

            return Json(heatmapData);
        }
    }
}
