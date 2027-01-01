using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Models.ViewModels;
using HabitGoalTrackerApp.Services.Implementation;
using HabitGoalTrackerApp.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace HabitGoalTrackerApp.Controllers
{
    [Authorize]
    public class HabitsController : Controller
    {
        private readonly IHabitService _habitService;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ILogger<HabitsController> _logger;
        private readonly TimeProvider _timeProvider;

        public HabitsController(
            IHabitService habitService,
            UserManager<ApplicationUser> userManager,
            ILogger<HabitsController> logger,
            TimeProvider timeProvider)
        {
            _habitService = habitService;
            _userManager = userManager;
            _logger = logger;
            _timeProvider = timeProvider;
        }

        // GET: habits
        [Route("habits")]
        public async Task<IActionResult> Index()
        {
            var userId = _userManager.GetUserId(User)!;
            var today = StreakCalculator.GetUserLocalToday(_timeProvider);
            var habits = await _habitService.GetUserHabitsAsync(userId);

            var viewModel = new List<HabitListViewModel>();

            foreach (var habit in habits)
            {
                var completedDates = habit.Completions
                    .Select(c => c.CompletedDate.Date)
                    .ToHashSet();

                var isScheduledToday = habit.IsScheduledForDate(today);
                var isCompletedToday = completedDates.Contains(today);
                var streak = StreakCalculator.CalculateHabitStreak(habit, today);

                var last7Days = new List<bool>(7);
                for (int i = 6; i >= 0; i--)
                {
                    var date = today.AddDays(-i);
                    last7Days.Add(completedDates.Contains(date));
                }

                viewModel.Add(new HabitListViewModel
                {
                    Id = habit.Id,
                    Title = habit.Title,
                    Description = habit.Description,
                    IconName = habit.IconName,
                    Color = habit.Color,
                    IsActive = habit.IsActive,
                    CreatedAt = habit.CreatedAt,
                    CurrentStreak = streak,
                    IsCompletedToday = isCompletedToday,
                    IsScheduledToday = isScheduledToday,
                    RepeatScheduleDisplay = habit.GetRepeatScheduleDisplay(),
                    Last7Days = last7Days
                });
            }

            return View(viewModel);
        }

        // GET: habits/details/5
        [Route("habits/details/{id}")]
        public async Task<IActionResult> Details(int id)
        {
            var userId = _userManager.GetUserId(User)!;
            var habit = await _habitService.GetHabitByIdAsync(id, userId);

            if (habit == null)
            {
                return NotFound();
            }

            var today = StreakCalculator.GetUserLocalToday(_timeProvider);
            var completedDates = habit.Completions
                .Select(c => c.CompletedDate.Date)
                .ToHashSet();

            var isCompletedToday = completedDates.Contains(today);
            var isScheduledToday = habit.IsScheduledForDate(today);
            var currentStreak = StreakCalculator.CalculateHabitStreak(habit, today);
            var longestStreak = StreakCalculator.CalculateLongestHabitStreak(habit);

            var completionHistory = new List<HabitCompletionDay>(30);
            for (int i = 29; i >= 0; i--)
            {
                var date = today.AddDays(-i);
                completionHistory.Add(new HabitCompletionDay
                {
                    Date = date,
                    IsCompleted = completedDates.Contains(date)
                });
            }

            var viewModel = new HabitDetailsViewModel
            {
                Id = habit.Id,
                Title = habit.Title,
                Description = habit.Description,
                IconName = habit.IconName,
                Color = habit.Color,
                IsActive = habit.IsActive,
                CreatedAt = habit.CreatedAt,
                CurrentStreak = currentStreak,
                LongestStreak = longestStreak,
                TotalCompletions = habit.Completions.Count,
                IsCompletedToday = isCompletedToday,
                IsScheduledToday = isScheduledToday,
                RepeatScheduleDisplay = habit.GetRepeatScheduleDisplay(),
                CompletionHistory = completionHistory
            };

            return View(viewModel);
        }

        // GET: habits/create
        [Route("habits/create")]
        public IActionResult Create()
        {
            return View();
        }

        // POST: habits/create
        [Route("habits/create")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(CreateHabitViewModel model)
        {
            if (ModelState.IsValid)
            {
                var userId = _userManager.GetUserId(User)!;
                await _habitService.CreateHabitAsync(model, userId);
                TempData["SuccessMessage"] = "Habit created successfully!";
                return RedirectToAction(nameof(Index));
            }

            return View(model);
        }

        // GET: habits/edit/5
        [Route("habits/edit/{id}")]
        public async Task<IActionResult> Edit(int id)
        {
            var userId = _userManager.GetUserId(User)!;
            var habit = await _habitService.GetHabitByIdAsync(id, userId);

            if (habit == null)
            {
                return NotFound();
            }

            var customDays = new List<int>();
            if (habit.RepeatType == RepeatType.Custom && !string.IsNullOrEmpty(habit.CustomDays))
            {
                try
                {
                    var parsedDays = System.Text.Json.JsonSerializer.Deserialize<int[]>(habit.CustomDays);
                    if (parsedDays != null)
                    {
                        customDays = parsedDays.ToList();
                    }
                }
                catch (System.Text.Json.JsonException ex)
                {
                    _logger.LogWarning(ex, "Invalid CustomDays JSON for habit {HabitId}", habit.Id);
                }
            }

            var viewModel = new EditHabitViewModel
            {
                Id = habit.Id,
                Title = habit.Title,
                Description = habit.Description,
                IconName = habit.IconName,
                Color = habit.Color,
                IsActive = habit.IsActive,
                RepeatType = habit.RepeatType,
                CustomDays = customDays
            };

            return View(viewModel);
        }

        // POST: habits/edit/5
        [Route("habits/edit/{id}")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, EditHabitViewModel model)
        {
            if (id != model.Id)
            {
                return NotFound();
            }

            if (ModelState.IsValid)
            {
                var userId = _userManager.GetUserId(User)!;
                var success = await _habitService.UpdateHabitAsync(id, model, userId);
                if (success)
                {
                    TempData["SuccessMessage"] = "Habit updated successfully!";
                    return RedirectToAction(nameof(Index));
                }

                ModelState.AddModelError("", "An error occurred while updating the habit.");
            }

            return View(model);
        }

        // GET: habits/delete/5
        [Route("habits/delete/{id}")]
        public async Task<IActionResult> Delete(int id)
        {
            var userId = _userManager.GetUserId(User)!;
            var habit = await _habitService.GetHabitByIdAsync(id, userId);

            if (habit == null)
            {
                return NotFound();
            }

            return View(habit);
        }

        // POST: habits/delete/5
        [Route("habits/delete/{id}")]
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var userId = _userManager.GetUserId(User)!;
            var success = await _habitService.DeleteHabitAsync(id, userId);

            if (success)
            {
                TempData["SuccessMessage"] = "Habit deleted successfully!";
            }
            else
            {
                TempData["ErrorMessage"] = "Habit not found or could not be deleted.";
            }

            return RedirectToAction(nameof(Index));
        }

        [Route("habits/toggle-completion")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleCompletion(int id, DateTime? date = null)
        {
            var userId = _userManager.GetUserId(User)!;
            var habit = await _habitService.GetHabitByIdAsync(id, userId);
            if (habit == null)
            {
                return Json(new { success = false, message = "Habit not found" });
            }

            var targetDate = date.HasValue
                ? StreakCalculator.NormalizeUtcDate(date.Value)
                : StreakCalculator.GetUserLocalToday(_timeProvider);

            var isCompleted = habit.Completions.Any(c => c.CompletedDate.Date == targetDate.Date);

            bool success = isCompleted
                ? await _habitService.UnmarkHabitCompleteAsync(id, userId, targetDate)
                : await _habitService.MarkHabitCompleteAsync(id, userId, targetDate);

            if (success)
            {
                return Json(new { success = true, completed = !isCompleted });
            }

            return Json(new { success = false });
        }

        [Route("habits/toggle-status/{id}")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleStatus(int id, bool isActive)
        {
            var userId = _userManager.GetUserId(User)!;
            var success = await _habitService.ToggleHabitStatusAsync(id, isActive, userId);

            if (success)
            {
                var statusText = isActive ? "resumed" : "paused";
                return Json(new { success = true, message = $"Habit {statusText} successfully", isActive });
            }

            return Json(new { success = false, message = "Habit not found or failed to update status" });
        }
    }
}
