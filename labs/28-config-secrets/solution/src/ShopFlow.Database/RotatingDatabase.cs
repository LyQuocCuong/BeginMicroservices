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

    public async Task<bool> Refresh(CancellationToken ct)
    {
        if (Account.Read(options.AccountFile) is not { } account || account == _current.Account) return false;

        // Try it before the customers do.
        var next = new Pool(options, account);
        try { await using var connection = await next.Source.OpenConnectionAsync(ct); }
        catch { await next.Source.DisposeAsync(); throw; }

        var old = _current;
        _current = next;
        logger.LogInformation("The database account is now {Username}", account.Username);
        _ = Retire(old);
        return true;
    }

    /// <summary>Somebody may have asked for the old pool a moment ago. After the pause its connections close: idle ones at once, busy ones when their work is done.</summary>
    private async Task Retire(Pool old)
    {
        await Task.Delay(options.KeepOldFor);
        await old.Source.DisposeAsync();
    }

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
