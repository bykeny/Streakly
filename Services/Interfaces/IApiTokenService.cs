using HabitGoalTrackerApp.Models;

namespace HabitGoalTrackerApp.Services.Interfaces;

public interface IApiTokenService
{
    Task<(ApiToken Token, string PlaintextToken)> CreateTokenAsync(
        string userId,
        string name,
        IEnumerable<string> scopes,
        int? expiresInDays = 90,
        CancellationToken cancellationToken = default);

    Task<(ApplicationUser User, string[] Scopes)?> ValidateTokenAsync(
        string plaintextToken,
        CancellationToken cancellationToken = default);

    Task<List<ApiToken>> GetUserTokensAsync(string userId, CancellationToken cancellationToken = default);
    Task<bool> RevokeTokenAsync(int tokenId, string userId, CancellationToken cancellationToken = default);
}
