using System.ComponentModel.DataAnnotations;

namespace HabitGoalTrackerApp.Models;

public class ApiToken
{
    public int Id { get; set; }

    [Required]
    public string UserId { get; set; } = string.Empty;
    public virtual ApplicationUser User { get; set; } = null!;

    [Required]
    [StringLength(100)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [StringLength(16)]
    public string Prefix { get; set; } = string.Empty;

    [Required]
    [StringLength(64)]
    public string TokenHash { get; set; } = string.Empty;

    [Required]
    [StringLength(100)]
    public string Scopes { get; set; } = "read";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastUsedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }

    public bool IsActive(DateTime utcNow) =>
        RevokedAt == null && (!ExpiresAt.HasValue || ExpiresAt.Value > utcNow);

    public string[] GetScopes() =>
        Scopes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
