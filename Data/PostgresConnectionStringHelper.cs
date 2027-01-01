using Npgsql;

namespace HabitGoalTrackerApp.Data;

public static class PostgresConnectionStringHelper
{
    /// <summary>
    /// Normalizes either a standard Npgsql key-value connection string or a
    /// postgres:// / postgresql:// URI into an Npgsql connection string.
    /// </summary>
    public static string Normalize(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ArgumentException("Connection string cannot be empty.", nameof(connectionString));
        }

        var trimmed = connectionString.Trim();
        if (!trimmed.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        var uri = new Uri(trimmed);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort || uri.Port <= 0 ? 5432 : uri.Port,
            Database = uri.AbsolutePath.TrimStart('/')
        };

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            var userInfoParts = uri.UserInfo.Split(':', 2);
            builder.Username = Uri.UnescapeDataString(userInfoParts[0]);
            if (userInfoParts.Length > 1)
            {
                builder.Password = Uri.UnescapeDataString(userInfoParts[1]);
            }
        }

        if (!string.IsNullOrEmpty(uri.Query))
        {
            var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
            foreach (var pair in query)
            {
                var kv = pair.Split('=', 2);
                var key = Uri.UnescapeDataString(kv[0]).ToLowerInvariant();
                var value = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : string.Empty;

                switch (key)
                {
                    case "sslmode" when Enum.TryParse<SslMode>(value, ignoreCase: true, out var sslMode):
                        builder.SslMode = sslMode;
                        break;
                    case "channel_binding":
                    case "channelbinding":
                        if (Enum.TryParse<ChannelBinding>(value, ignoreCase: true, out var cb))
                        {
                            builder.ChannelBinding = cb;
                        }
                        break;
                }
            }
        }

        return builder.ConnectionString;
    }
}
