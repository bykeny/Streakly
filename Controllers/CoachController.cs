using System.Text.Json;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Services.AI;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HabitGoalTrackerApp.Controllers;

[Authorize]
public class CoachController : Controller
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHabitCoachService _coachService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly AiStatusInfo _aiStatus;

    public CoachController(
        IHabitCoachService coachService,
        UserManager<ApplicationUser> userManager,
        AiStatusInfo aiStatus)
    {
        _coachService = coachService;
        _userManager = userManager;
        _aiStatus = aiStatus;
    }

    [Route("coach")]
    [HttpGet]
    public async Task<IActionResult> Index(int? id = null)
    {
        var userId = _userManager.GetUserId(User)!;
        var conversations = await _coachService.GetUserConversationsAsync(userId);
        CoachConversation? active = null;

        if (id.HasValue)
        {
            active = await _coachService.GetConversationAsync(id.Value, userId);
        }

        ViewBag.Conversations = conversations;
        ViewBag.ActiveConversation = active;
        ViewBag.AiStatus = _aiStatus;
        return View();
    }

    public sealed record CoachMessageRequest(int? ConversationId, string Message);

    [Route("coach/stream")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("ai-endpoints")]
    public async Task Stream([FromBody] CoachMessageRequest request, CancellationToken cancellationToken)
    {
        var userId = _userManager.GetUserId(User)!;

        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.Connection = "keep-alive";

        await foreach (var ev in _coachService.StreamReplyAsync(userId, request.ConversationId, request.Message, cancellationToken))
        {
            var payload = JsonSerializer.Serialize(ev.Data, JsonOptions);
            await Response.WriteAsync($"event: {ev.EventType}\ndata: {payload}\n\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);
        }
    }

    [Route("coach/confirm-action")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmAction([FromBody] CoachProposedAction action, CancellationToken cancellationToken)
    {
        var userId = _userManager.GetUserId(User)!;
        var (success, message) = await _coachService.ExecuteConfirmedActionAsync(userId, action, cancellationToken);
        return Json(new { success, message });
    }

    [Route("coach/delete/{id}")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var userId = _userManager.GetUserId(User)!;
        await _coachService.DeleteConversationAsync(id, userId, cancellationToken);
        return RedirectToAction(nameof(Index));
    }
}
