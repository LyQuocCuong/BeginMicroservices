using System.Text.RegularExpressions;
using Npgsql;

namespace ShopFlow.Staff;

/// <param name="Until">For somebody who stands in: the last moment. Only for staff.</param>
public sealed partial record Assignment(string Person, string Job, string Place, DateTimeOffset? Until = null)
{
    internal string? Mistake =>
        !Name().IsMatch(Person) ? "A person is letters, digits and '-'"
        : !PlaceName().IsMatch(Place) ? "A place looks like warehouse:hanoi"
        : (Place.Split(':')[0], Job) is not (("region", "director") or ("warehouse", "manager" or "staff") or ("dealer", "admin" or "member")) ? $"Nobody can be {Job} of {Place}"
        : Until is not null && Job != "staff" ? "Only staff can stand in for a while"
        : null;

    [GeneratedRegex("^[a-z0-9-]{1,50}$")] private static partial Regex Name();
    [GeneratedRegex("^(region|warehouse|dealer):[a-z0-9-]{1,50}$")] private static partial Regex PlaceName();
}

public sealed class StaffBook(NpgsqlDataSource database)
{
    public async Task CreateAsync()
    {
        await using var create = database.CreateCommand("""
            select pg_advisory_lock(17);
            create table if not exists places (place text primary key, parent text not null);
            create table if not exists assignments (person text, job text, place text, until timestamptz, primary key (person, job, place));
            create table if not exists outbox (id bigserial primary key, action text not null, subject text not null, relation text not null, object text not null,
                until timestamptz, at timestamptz not null default now(), sent_at timestamptz, problem text);
            create index if not exists outbox_waiting on outbox (id) where sent_at is null;

            with new_places as (
                insert into places select * from (values ('region:north', 'region:vietnam'), ('region:central', 'region:vietnam'), ('region:south', 'region:vietnam'),
                    ('warehouse:hanoi', 'region:north'), ('warehouse:haiphong', 'region:north'), ('warehouse:danang', 'region:central'),
                    ('warehouse:saigon', 'region:south'), ('warehouse:cantho', 'region:south')) seed where not exists (select from places) returning place, parent),
            new_people as (
                insert into assignments select * from (values ('quan', 'director', 'region:vietnam'), ('phuong', 'director', 'region:north'), ('ha', 'manager', 'warehouse:hanoi'),
                    ('minh', 'staff', 'warehouse:hanoi'), ('son', 'manager', 'warehouse:saigon'), ('thu', 'admin', 'dealer:thanhcong'), ('dai', 'member', 'dealer:thanhcong')) seed
                  where not exists (select from assignments) returning person, job, place)
            insert into outbox (action, subject, relation, object)
                select 'grant', parent, case when place like 'region:%' then 'parent' else 'region' end, place from new_places
                union all select 'grant', 'user:' || person, job, place from new_people;
            select pg_advisory_unlock(17);
            """);
        await create.ExecuteNonQueryAsync();
    }

    public Task<bool> GrantAsync(Assignment a, CancellationToken ct) =>
        ChangeAsync("insert into assignments (person, job, place, until) values ($1, $2, $3, $4) on conflict do nothing", "grant", a, ct);

    public Task<bool> RevokeAsync(Assignment a, CancellationToken ct) =>
        ChangeAsync("delete from assignments where person = $1 and job = $2 and place = $3 and $4::timestamptz is null", "revoke", a, ct);

    // One transaction for the change and for the news about it (Lab 08). The change comes first: it locks the row, so two changes
    // of the same assignment get their outbox numbers in the order in which they really happened.
    private async Task<bool> ChangeAsync(string change, string action, Assignment a, CancellationToken ct)
    {
        await using var connection = await database.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var first = Command(change, a.Person);
        if (await first.ExecuteNonQueryAsync(ct) == 0) return false;
        await using var second = Command($"insert into outbox (action, subject, relation, object, until) values ('{action}', $1, $2, $3, $4)", $"user:{a.Person}");
        await second.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        return true;

        NpgsqlCommand Command(string sql, string who) => new(sql, connection, transaction)
        {
            Parameters = { new() { Value = who }, new() { Value = a.Job }, new() { Value = a.Place }, new() { Value = (object?)a.Until?.ToUniversalTime() ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.TimestampTz } },
        };
    }
}
