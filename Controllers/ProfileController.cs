using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Models.ViewModels;
using HabitGoalTrackerApp.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace HabitGoalTrackerApp.Controllers
{
    [Authorize]
    public class ProfileController : Controller
    {
        private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];
        private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly IProfileService _profileService;
        private readonly IApiTokenService _apiTokenService;
        private readonly IWebHostEnvironment _environment;

        public ProfileController(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            IProfileService profileService,
            IApiTokenService apiTokenService,
            IWebHostEnvironment environment)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _profileService = profileService;
            _apiTokenService = apiTokenService;
            _environment = environment;
        }

        // GET: profile
        [Route("profile")]
        public async Task<IActionResult> Index()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound();
            }

            var stats = await _profileService.GetProfileStatsAsync(user.Id);

            var viewModel = new ProfileViewModel
            {
                Id = user.Id,
                FirstName = user.FirstName,
                LastName = user.LastName,
                Email = user.Email!,
                PhoneNumber = user.PhoneNumber,
                Bio = user.Bio,
                TimeZone = user.TimeZone,
                DateFormat = user.DateFormat,
                EmailNotifications = user.EmailNotifications,
                DailyReminders = user.DailyReminders,
                WeeklyReports = user.WeeklyReports,
                ProfileImagePath = user.ProfileImagePath,
                CreatedAt = user.CreatedAt,
                LastLoginAt = user.LastLoginAt,
                TotalHabits = stats.TotalHabits,
                TotalGoals = stats.TotalGoals,
                CompletedGoals = stats.CompletedGoals,
                CurrentStreak = stats.CurrentStreak
            };

            return View(viewModel);
        }

        // GET: profile/edit
        [Route("profile/edit")]
        public async Task<IActionResult> Edit()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound();
            }

            return View(MapToViewModel(user));
        }

        // POST: profile/edit
        [Route("profile/edit")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(ProfileViewModel model)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound();
            }

            // Email is read-only and cannot be modified via this endpoint
            model.Email = user.Email!;
            ModelState.Remove(nameof(ProfileViewModel.Email));

            if (!ModelState.IsValid)
            {
                model.ProfileImagePath = user.ProfileImagePath;
                return View(model);
            }

            var profilesPath = Path.Combine(_environment.WebRootPath, "images", "profiles");

            if (model.DeleteProfileImage && !string.IsNullOrEmpty(user.ProfileImagePath))
            {
                DeleteExistingAvatar(profilesPath, user.ProfileImagePath);
                user.ProfileImagePath = null;
            }
            else if (model.ProfileImageFile != null && model.ProfileImageFile.Length > 0)
            {
                if (model.ProfileImageFile.Length > 2 * 1024 * 1024)
                {
                    ModelState.AddModelError("ProfileImageFile", "File size must be less than 2MB.");
                    model.ProfileImagePath = user.ProfileImagePath;
                    return View(model);
                }

                var detectedExtension = await DetectImageExtensionAsync(model.ProfileImageFile);
                if (detectedExtension == null)
                {
                    ModelState.AddModelError("ProfileImageFile", "Only valid JPEG and PNG image files are allowed.");
                    model.ProfileImagePath = user.ProfileImagePath;
                    return View(model);
                }

                Directory.CreateDirectory(profilesPath);

                if (!string.IsNullOrEmpty(user.ProfileImagePath))
                {
                    DeleteExistingAvatar(profilesPath, user.ProfileImagePath);
                }

                var fileName = $"{user.Id}-{Guid.NewGuid():N}{detectedExtension}";
                var filePath = Path.Combine(profilesPath, fileName);

                await using (var stream = new FileStream(filePath, FileMode.Create))
                {
                    await model.ProfileImageFile.CopyToAsync(stream);
                }

                user.ProfileImagePath = $"/images/profiles/{fileName}";
            }

            user.FirstName = model.FirstName;
            user.LastName = model.LastName;
            user.PhoneNumber = model.PhoneNumber;
            user.Bio = model.Bio;
            user.TimeZone = model.TimeZone;
            user.DateFormat = string.IsNullOrWhiteSpace(model.DateFormat) ? "MM/dd/yyyy" : model.DateFormat;
            user.EmailNotifications = model.EmailNotifications;
            user.DailyReminders = model.DailyReminders;
            user.WeeklyReports = model.WeeklyReports;

            var result = await _userManager.UpdateAsync(user);
            if (result.Succeeded)
            {
                TempData["SuccessMessage"] = "Your profile has been updated successfully.";
                return RedirectToAction(nameof(Index));
            }

            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }

            model.ProfileImagePath = user.ProfileImagePath;
            return View(model);
        }

        // GET: profile/change-password
        [Route("profile/change-password")]
        public IActionResult ChangePassword()
        {
            return View();
        }

        // POST: profile/change-password
        [Route("profile/change-password")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound();
            }

            var result = await _userManager.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
            if (result.Succeeded)
            {
                await _signInManager.RefreshSignInAsync(user);
                TempData["SuccessMessage"] = "Your password has been changed successfully.";
                return RedirectToAction(nameof(Index));
            }

            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }

            return View(model);
        }

        // GET: profile/api-keys
        [Route("profile/api-keys")]
        [HttpGet]
        public async Task<IActionResult> ApiKeys()
        {
            var userId = _userManager.GetUserId(User)!;
            var tokens = await _apiTokenService.GetUserTokensAsync(userId);
            ViewBag.BaseUrl = $"{Request.Scheme}://{Request.Host}";
            return View(tokens);
        }

        // POST: profile/api-keys/create
        [Route("profile/api-keys/create")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateApiKey(string name, string[] scopes, int? expiresInDays = 90)
        {
            var userId = _userManager.GetUserId(User)!;
            var (_, plaintext) = await _apiTokenService.CreateTokenAsync(userId, name, scopes ?? ["read"], expiresInDays);
            TempData["NewApiToken"] = plaintext;
            TempData["SuccessMessage"] = "API token created. Copy it now — it will not be shown again.";
            return RedirectToAction(nameof(ApiKeys));
        }

        // POST: profile/api-keys/revoke/5
        [Route("profile/api-keys/revoke/{id}")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RevokeApiKey(int id)
        {
            var userId = _userManager.GetUserId(User)!;
            var revoked = await _apiTokenService.RevokeTokenAsync(id, userId);
            TempData[revoked ? "SuccessMessage" : "ErrorMessage"] =
                revoked ? "API token revoked." : "Token not found or already revoked.";
            return RedirectToAction(nameof(ApiKeys));
        }

        private static ProfileViewModel MapToViewModel(ApplicationUser user) => new()
        {
            Id = user.Id,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Email = user.Email!,
            PhoneNumber = user.PhoneNumber,
            Bio = user.Bio,
            TimeZone = user.TimeZone,
            DateFormat = user.DateFormat,
            EmailNotifications = user.EmailNotifications,
            DailyReminders = user.DailyReminders,
            WeeklyReports = user.WeeklyReports,
            ProfileImagePath = user.ProfileImagePath
        };

        private static void DeleteExistingAvatar(string profilesPath, string imagePath)
        {
            var fileName = Path.GetFileName(imagePath);
            if (string.IsNullOrEmpty(fileName)) return;

            var fullPath = Path.Combine(profilesPath, fileName);
            if (System.IO.File.Exists(fullPath))
            {
                System.IO.File.Delete(fullPath);
            }
        }

        private static async Task<string?> DetectImageExtensionAsync(IFormFile file)
        {
            var allowedExtensions = new[] { ".jpg", ".jpeg", ".png" };
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!allowedExtensions.Contains(ext))
            {
                return null;
            }

            var header = new byte[8];
            await using var stream = file.OpenReadStream();
            var bytesRead = await stream.ReadAsync(header.AsMemory(0, header.Length));

            if (bytesRead >= JpegSignature.Length &&
                header.AsSpan(0, JpegSignature.Length).SequenceEqual(JpegSignature))
            {
                return ".jpg";
            }

            if (bytesRead >= PngSignature.Length &&
                header.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature))
            {
                return ".png";
            }

            return null;
        }
    }
}
