using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ShopFlow.Database;

public sealed record Account(string Username, string Password)
{
    /// <summary>Null while the file is missing or makes no sense. That is no reason to stop working with the account we have.</summary>
    public static Account? Read(string file)
    {
        try { return JsonSerializer.Deserialize<Account>(File.ReadAllText(file), JsonSerializerOptions.Web) is { Username.Length: > 0, Password.Length: > 0 } account ? account : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public override string ToString() => Username;          // the password must not end up in a log
}

/// <summary>
/// A database whose account changes while customers are ordering. Every account has a pool of its own: a connection keeps the user it was opened with.
/// </summary>
public sealed class RotatingDatabase(DatabaseOptions options, ILogger<RotatingDatabase> logger) : BackgroundService
{
    private volatile Pool _current = new(options, Account.Read(options.AccountFile) ?? throw new InvalidOperationException($"No account in {options.AccountFile}"));

    /// <summary>Ask for it for every piece of work, and do not keep it.</summary>
    public NpgsqlDataSource Current => _current.Source;
    public string Username => _current.Account.Username;

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        // Looks at the content. Kubernetes replaces a symbolic link two folders up, and file watchers are known to miss that.
        using var timer = new PeriodicTimer(options.CheckEvery);
        while (await timer.WaitForNextTickAsync(stopping))
        {
            try { await Refresh(stopping); }
            catch (Exception e) when (e is not OperationCanceledException) { logger.LogWarning("The new account does not work yet, so {Username} stays: {Reason}", Username, e.Message); }
        }
    }

    // TODO Lab 28 (1): the file has a new account. Try it, and let new work use it from now on. If it does not work, stay with the old one.
    // TODO Lab 28 (2): what happens to the old pool? Somebody may be using it at this moment, and it must not stay open for ever.
    public Task<bool> Refresh(CancellationToken ct) => Task.FromResult(false);

    public override void Dispose()
    {
        base.Dispose();
        _current.Source.Dispose();
    }

    private sealed record Pool(Account Account, NpgsqlDataSource Source)
    {
        public Pool(DatabaseOptions options, Account account) : this(account, new NpgsqlDataSourceBuilder(options.Address)
        {
            ConnectionStringBuilder = { Username = account.Username, Password = account.Password, ApplicationName = options.Application }
        }.Build()) { }
    }
}
