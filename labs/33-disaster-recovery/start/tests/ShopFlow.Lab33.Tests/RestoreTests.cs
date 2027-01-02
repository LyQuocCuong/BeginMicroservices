using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Testcontainers.Kafka;
using Testcontainers.PostgreSql;

namespace ShopFlow.Lab33.Tests;

public sealed class Servers : IAsyncLifetime
{
    public PostgreSqlContainer Postgres { get; } = new PostgreSqlBuilder("postgres:18.7-alpine").Build();
    public KafkaContainer Kafka { get; } = new KafkaBuilder("apache/kafka:4.4.0").Build();
    public async ValueTask InitializeAsync() => await Task.WhenAll(Postgres.StartAsync(), Kafka.StartAsync());
    public async ValueTask DisposeAsync() { await Postgres.DisposeAsync(); await Kafka.DisposeAsync(); }
}

/// <summary>A restore in two seconds: PostgreSQL copies a database with CREATE DATABASE ... TEMPLATE, and later we go back to the copy.</summary>
public sealed class RestoreTests(Servers servers) : IClassFixture<Servers>, IAsyncLifetime
{
    private static readonly DateTimeOffset Today = DateTimeOffset.UtcNow;
    private static CancellationToken Stop => TestContext.Current.CancellationToken;
    private WebApplicationFactory<Program>? inventory;

    // One test after the other, and every one of them begins with an empty topic and an empty database.
    public async ValueTask InitializeAsync()
    {
        using var admin = Admin();
        if (admin.GetMetadata(TimeSpan.FromSeconds(10)).Topics.Any(t => t.Topic == "orders"))
        {
            await admin.DeleteTopicsAsync(["orders"]);
            for (var n = 0; n < 50 && admin.GetMetadata(TimeSpan.FromSeconds(10)).Topics.Any(t => t.Topic == "orders"); n++) await Task.Delay(100, Stop);
            try { await admin.DeleteGroupsAsync(["inventory"]); } catch (DeleteGroupsException) { }
        }
        await admin.CreateTopicsAsync([new TopicSpecification { Name = "orders", NumPartitions = 3, ReplicationFactor = 1 }]);
        foreach (var database in new[] { "live", "backup" }) await ServerAsync($"DROP DATABASE IF EXISTS {database} WITH (FORCE)");
        await ServerAsync("CREATE DATABASE live");
    }

    public async ValueTask DisposeAsync() { if (inventory is not null) await inventory.DisposeAsync(); }

    private IAdminClient Admin() => new AdminClientBuilder(new AdminClientConfig { BootstrapServers = servers.Kafka.GetBootstrapAddress() }).Build();
    private string Connection(string database) => new NpgsqlConnectionStringBuilder(servers.Postgres.GetConnectionString()) { Database = database, Pooling = false }.ConnectionString;

    private async Task ServerAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(Connection("postgres"));
        await connection.OpenAsync(Stop);
        await new NpgsqlCommand(sql, connection).ExecuteNonQueryAsync(Stop);
    }

    private async Task<T> AskAsync<T>(string sql, string database = "live")
    {
        await using var connection = new NpgsqlConnection(Connection(database));
        await connection.OpenAsync(Stop);
        return (T)(await new NpgsqlCommand(sql, connection).ExecuteScalarAsync(Stop))!;
    }

    private HttpClient Start()
    {
        inventory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("ConnectionStrings:inventory", Connection("live"));
            host.UseSetting("Kafka", servers.Kafka.GetBootstrapAddress());
        });
        return inventory.CreateClient();
    }

    private async Task StopAsync() { await inventory!.DisposeAsync(); inventory = null; }

    private async Task SellAsync(int from, int count, string product = "p1")
    {
        using var producer = new ProducerBuilder<string, string>(new ProducerConfig { BootstrapServers = servers.Kafka.GetBootstrapAddress() }).Build();
        await Task.WhenAll(Enumerable.Range(from, count).Select(n =>
        {
            var id = new Guid(n, 0, 0, new byte[8]);
            return producer.ProduceAsync("orders", new() { Key = id.ToString(), Value = JsonSerializer.Serialize(new { id, product, quantity = 1, amount = 10, orderedAt = Today }, JsonSerializerOptions.Web) });
        }));
    }

    private async Task<long> ReservedAsync(long expected)
    {
        var count = -1L;
        for (var n = 0; n < 100 && count != expected; n++)
        {
            try { count = await AskAsync<long>("SELECT count(*) FROM reservations"); } catch (PostgresException) { }        // the tables are not there yet
            if (count != expected) await Task.Delay(100, Stop);
        }
        return count;
    }

    [Fact]
    public async Task A_restored_database_reads_by_itself_what_it_has_missed()
    {
        Start();
        await ReservedAsync(0);
        await SellAsync(1, 10);
        (await ReservedAsync(10)).ShouldBe(10);
        await StopAsync();
        await ServerAsync("CREATE DATABASE backup TEMPLATE live");                   // 10:14

        Start();
        await SellAsync(11, 15);
        (await ReservedAsync(25)).ShouldBe(25);
        await StopAsync();
        await ServerAsync("DROP DATABASE live WITH (FORCE)");                        // 10:52
        await ServerAsync("CREATE DATABASE live TEMPLATE backup");

        Start();
        await SellAsync(26, 1);                                                      // and the shop goes on
        (await ReservedAsync(26)).ShouldBe(26, "Kafka still has all the events, but somebody has to ask for them");
        (await AskAsync<long>("SELECT on_hand FROM products WHERE id = 'p1'")).ShouldBe(1_000_000 - 26);
    }

    [Fact]
    public async Task The_same_event_twice_takes_one_piece()
    {
        Start();
        await ReservedAsync(0);
        await SellAsync(1, 5);
        await SellAsync(1, 5);
        await SellAsync(6, 1);
        (await ReservedAsync(6)).ShouldBe(6);
        await Task.Delay(500, Stop);
        (await AskAsync<long>("SELECT on_hand FROM products WHERE id = 'p1'")).ShouldBe(1_000_000 - 6);
    }

    [Fact]
    public async Task A_hole_in_Kafka_is_never_skipped_in_silence()
    {
        var http = Start();
        await ReservedAsync(0);
        await SellAsync(1, 30);
        (await ReservedAsync(30)).ShouldBe(30);
        await StopAsync();
        await SellAsync(31, 30);
        using (var admin = Admin())                                                  // the retention time is over, before we have read the events
        {
            var ends = Enumerable.Range(0, 3).Select(p => new TopicPartitionOffset("orders", p, Offset.End)).ToList();
            await admin.DeleteRecordsAsync(ends);
        }

        http = Start();
        await SellAsync(61, 30);
        await Task.Delay(4000, Stop);
        (await AskAsync<long>("SELECT count(*) FROM reservations")).ShouldBe(30, "30 events are gone. Going on without a word would hide that for ever.");
        (await http.GetFromJsonAsync<JsonElement>("/lag", Stop)).GetProperty("problem").GetString().ShouldNotBeNull();

        using var refused = await http.PostAsJsonAsync("/corrections/skip-lost-events", new { }, Stop);
        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var skipped = await http.PostAsJsonAsync("/corrections/skip-lost-events", new { ticket = "SF-4331", approvedBy = "khoa" }, Stop);
        (await skipped.Content.ReadFromJsonAsync<JsonElement>(Stop)).GetProperty("skipped").GetInt64().ShouldBe(30);
        (await ReservedAsync(60)).ShouldBe(60);
    }

    [Fact]
    public async Task A_correction_has_a_ticket_and_a_name_and_leaves_a_trace()
    {
        var http = Start();
        await ReservedAsync(0);
        object Correction(string? ticket, string? approvedBy) => new { id = new Guid(7, 0, 0, new byte[8]), product = "p2", quantity = 3, orderedAt = Today, ticket, approvedBy };

        (await http.PostAsJsonAsync("/corrections", Correction("SF-4331", null), Stop)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await http.PostAsJsonAsync("/corrections", Correction(null, "khoa"), Stop)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await AskAsync<long>("SELECT count(*) FROM reservations")).ShouldBe(0);

        for (var n = 0; n < 2; n++) (await http.PostAsJsonAsync("/corrections", Correction("SF-4331", "khoa"), Stop)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await AskAsync<long>("SELECT on_hand FROM products WHERE id = 'p2'")).ShouldBe(1_000_000 - 3);
        (await AskAsync<string>("SELECT string_agg(ticket || ' ' || approved_by || ' ' || before || ' ' || after, ',') FROM corrections")).ShouldBe("SF-4331 khoa p2: 1000000 p2: 999997");
        await Should.ThrowAsync<PostgresException>(() => AskAsync<long>("WITH d AS (DELETE FROM corrections RETURNING 1) SELECT count(*) FROM d"));
    }

    [Fact]
    public async Task A_delivery_that_is_entered_twice_arrives_once()
    {
        var http = Start();
        await ReservedAsync(0);
        var id = Guid.NewGuid();
        for (var n = 0; n < 2; n++) (await http.PutAsJsonAsync($"/receipts/{id}", new { product = "p3", quantity = 500, by = "lan" }, Stop)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await AskAsync<long>("SELECT on_hand FROM products WHERE id = 'p3'")).ShouldBe(1_000_500);
    }
}
