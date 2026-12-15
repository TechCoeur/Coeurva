using System.Runtime.CompilerServices;

namespace Coeurva.Api.Tests;

/// <summary>
/// Normalises DB env vars once, before any test runs. CI passes repo secrets straight through, so a missing secret
/// arrives as an empty string (not null) and the "skip when no database" guards would try to connect and crash.
/// Empty → unset (tests skip); a postgres:// URI → the Npgsql keyword format the rest of the code expects.
/// </summary>
internal static class TestEnvironment
{
    [ModuleInitializer]
    internal static void Normalize()
    {
        // Test hosts must not start Hangfire workers / hosted services against the shared database.
        Environment.SetEnvironmentVariable("DISABLE_BACKGROUND_JOBS", "true");
        // The shared test database is already migrated; parallel hosts must not all run MigrateAsync against it.
        Environment.SetEnvironmentVariable("DISABLE_AUTO_MIGRATE", "true");

        foreach (var name in new[] { "DATABASE_URL", "TEST_DATABASE_URL", "CONNECTION_STRING" })
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (value is null) continue;

            if (string.IsNullOrWhiteSpace(value))
            {
                Environment.SetEnvironmentVariable(name, null);
                continue;
            }

            if (Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "postgres" or "postgresql")
            {
                var user = uri.UserInfo.Split(':', 2);
                var port = uri.Port > 0 ? uri.Port : 5432;
                var converted = $"Host={uri.Host};Port={port};Database={uri.AbsolutePath.TrimStart('/')};" +
                                $"Username={Uri.UnescapeDataString(user[0])};Password={(user.Length > 1 ? Uri.UnescapeDataString(user[1]) : "")};" +
                                "SSL Mode=Require;Trust Server Certificate=true";
                Environment.SetEnvironmentVariable(name, converted);
                value = converted;
            }

            // CI reaches the database over the internet (high latency); give connects and commands real headroom
            // and keep each host's pool small so serial hosts don't hold on to idle pooler connections.
            if (value.Contains('=') && value.Contains(';'))
                Environment.SetEnvironmentVariable(name, WithDefaults(value));
        }
    }

    private static string WithDefaults(string connectionString)
    {
        var result = connectionString.TrimEnd(';');
        void AddIfMissing(string key, string value)
        {
            if (!result.Contains(key + "=", StringComparison.OrdinalIgnoreCase))
                result += $";{key}={value}";
        }
        AddIfMissing("Timeout", "60");
        AddIfMissing("Command Timeout", "60");
        AddIfMissing("Maximum Pool Size", "10");
        return result;
    }
}
