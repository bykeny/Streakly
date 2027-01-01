using System.Security.Cryptography;
using System.Text;
using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Services.Interfaces;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace HabitGoalTrackerApp.Services.Implementation;

public sealed class ApiTokenService : IApiTokenService
{
    public const string TokenPrefix = "stk_";
    private static readonly HashSet<string> AllowedScopes = new(StringComparer.OrdinalIgnoreCase)
    {
        "read",
        "write",
        "mcp"
    };

    private readonly ApplicationDbContext _context;
    private readonly TimeProvider _timeProvider;

    public ApiTokenService(ApplicationDbContext context, TimeProvider timeProvider)
    {
        _context = context;
        _timeProvider = timeProvider;
    }

    public async Task<(ApiToken Token, string PlaintextToken)> CreateTokenAsync(
        string userId,
        string name,
        IEnumerable<string> scopes,
        int? expiresInDays = 90,
        CancellationToken cancellationToken = default)
    {
        var safeName = string.IsNullOrWhiteSpace(name) ? "API Token" : name.Trim();
        if (safeName.Length > 100) safeName = safeName[..100];

        var filteredScopes = scopes
            .Select(s => s.Trim().ToLowerInvariant())
            .Where(s => AllowedScopes.Contains(s))
            .Distinct()
            .OrderBy(s => s)
            .ToList();

        if (filteredScopes.Count == 0)
        {
            filteredScopes.Add("read");
        }

        var rawBytes = RandomNumberGenerator.GetBytes(32);
        var plaintext = $"{TokenPrefix}{WebEncoders.Base64UrlEncode(rawBytes)}";
        var hash = ComputeSha256Hex(plaintext);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var token = new ApiToken
        {
            UserId = userId,
            Name = safeName,
            Prefix = plaintext[..Math.Min(12, plaintext.Length)],
            TokenHash = hash,
            Scopes = string.Join(",", filteredScopes),
            CreatedAt = now,
            ExpiresAt = expiresInDays is > 0 ? now.AddDays(expiresInDays.Value) : null
        };

        _context.ApiTokens.Add(token);
        await _context.SaveChangesAsync(cancellationToken);

        return (token, plaintext);
    }

    public async Task<(ApplicationUser User, string[] Scopes)?> ValidateTokenAsync(
        string plaintextToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(plaintextToken) || !plaintextToken.StartsWith(TokenPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var hash = ComputeSha256Hex(plaintextToken);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var token = await _context.ApiTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);

        if (token == null || !token.IsActive(now))
        {
            return null;
        }

        if (!token.LastUsedAt.HasValue || (now - token.LastUsedAt.Value).TotalMinutes >= 5)
        {
            token.LastUsedAt = now;
            await _context.SaveChangesAsync(cancellationToken);
        }

        return (token.User, token.GetScopes());
    }

    public async Task<List<ApiToken>> GetUserTokensAsync(string userId, CancellationToken cancellationToken = default)
    {
        return await _context.ApiTokens
            .AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> RevokeTokenAsync(int tokenId, string userId, CancellationToken cancellationToken = default)
    {
        var token = await _context.ApiTokens
            .FirstOrDefaultAsync(t => t.Id == tokenId && t.UserId == userId, cancellationToken);

        if (token == null || token.RevokedAt != null)
        {
            return false;
        }

        token.RevokedAt = _timeProvider.GetUtcNow().UtcDateTime;
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public static string ComputeSha256Hex(string input)
    {
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(hashBytes);
    }
}
