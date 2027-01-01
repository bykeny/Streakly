using System.ComponentModel.DataAnnotations;

namespace HabitGoalTrackerApp.Models;

public class CoachConversation
{
    public int Id { get; set; }

    [Required]
    public string UserId { get; set; } = string.Empty;
    public virtual ApplicationUser User { get; set; } = null!;

    [Required]
    [StringLength(160)]
    public string Title { get; set; } = "New Conversation";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public virtual ICollection<CoachMessage> Messages { get; set; } = new List<CoachMessage>();
}

public class CoachMessage
{
    public int Id { get; set; }

    public int ConversationId { get; set; }
    public virtual CoachConversation Conversation { get; set; } = null!;

    [Required]
    [StringLength(20)]
    public string Role { get; set; } = "user"; // "user" | "assistant"

    [Required]
    public string Content { get; set; } = string.Empty;

    public string? ToolCallsJson { get; set; }
    public string? ProposedActionsJson { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
