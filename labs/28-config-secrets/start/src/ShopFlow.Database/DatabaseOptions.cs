using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ShopFlow.Database;

/// <param name="Address">Where the database is. This is configuration and may be read by everybody.</param>
/// <param name="AccountFile">Who we are. This is the secret, and it changes while we run.</param>
public sealed record DatabaseOptions(string Address, string AccountFile, string Application)
{
    public TimeSpan CheckEvery { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan KeepOldFor { get; init; } = TimeSpan.FromSeconds(10);
}

public static class DatabaseSetup
{
    public static IServiceCollection AddShopDatabase(this IServiceCollection services, IConfiguration configuration, string application)
    {
        string Setting(string name) => configuration[name] ?? throw new InvalidOperationException($"{name} is missing");
        services.AddSingleton(new DatabaseOptions(Setting("Database:Address"), Setting("Database:AccountFile"), application));
        services.AddSingleton<RotatingDatabase>();
        return services.AddHostedService(p => p.GetRequiredService<RotatingDatabase>());
    }
}
