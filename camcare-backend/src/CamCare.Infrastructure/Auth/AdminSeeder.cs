using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using CamCare.Application.Abstractions;
using CamCare.Domain.Auth;

namespace CamCare.Infrastructure.Auth;

/// <summary>
/// Creates the first admin account on startup, only if Seed:AdminEmail and Seed:AdminPassword are set and that account does not exist.
/// Remove both settings once the account exists. The admin then sets up an authenticator before any admin action is allowed.
/// </summary>
internal sealed class AdminSeeder(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<AdminSeeder> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var email = configuration["Seed:AdminEmail"]?.Trim().ToLowerInvariant();
        var password = configuration["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            return;
        }

        var problem = PasswordPolicy.Check(password, email);
        if (problem is not null)
        {
            throw new InvalidOperationException($"Seed:AdminPassword is not acceptable. {problem} Change SEED_ADMIN_PASSWORD in .env, then run 'docker compose up' again.");
        }

        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        if (await users.FindByEmailAsync(email, cancellationToken) is not null)
        {
            return;
        }

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var clock = scope.ServiceProvider.GetRequiredService<IClock>();
        await users.AddAsync(User.RegisterAdmin(email, hasher.Hash(password), "Admin", clock.UtcNow), cancellationToken);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
        SeederLog.AdminCreated(logger, email);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>Log messages compiled ahead of time (no work when the level is off).</summary>
internal static partial class SeederLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Created the first admin account {Email}. Remove Seed:AdminPassword from the settings now.")]
    public static partial void AdminCreated(ILogger logger, string? email);
}
