using System.Text;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.Analysis;
using Elastic.Clients.Elasticsearch.Core.Bulk;
using Elastic.Clients.Elasticsearch.IndexManagement;
using Elastic.Clients.Elasticsearch.Mapping;
using Elastic.Clients.Elasticsearch.QueryDsl;

namespace ShopFlow.ReadModels;

/// <summary>What support sees in the result list. Fields that nobody searches or shows stay out of the index.</summary>
public sealed record SupportHit(
    string OrderId, int Version, string? CustomerId, string? CustomerName, string? Phone, string? PhoneLast4, string? Status, DateTime? PlacedAt, decimal Amount);

/// <summary>One generation of the Elasticsearch read model. Support searches through the alias, never through an index name.</summary>
public sealed class SupportIndex(ElasticsearchClient client, string alias, Generation generation)
{
    private const string NameAnalyzer = "customer_name";

    public string Name => $"{alias}-{generation.Name}";

    public async Task CreateAsync(CancellationToken ct = default)
    {
        if ((await client.Indices.ExistsAsync(Name, ct)).Exists) return;
        var response = await client.Indices.CreateAsync(new CreateIndexRequest(Name)
        {
            Settings = new IndexSettings
            {
                NumberOfShards = 1,
                NumberOfReplicas = 0,       // one node in this lab
                Analysis = new IndexSettingsAnalysis
                {
                    Analyzers = new Analyzers
                    {
                        // TODO Lab 12 (3): support types "nguyen" and expects "Nguyễn". Elasticsearch has a token filter that removes accents.
                        // Add it, but only when generation.FoldAccents is true: v1 is live and must stay what it is.
                        { NameAnalyzer, new CustomAnalyzer { Tokenizer = "standard", Filter = ["lowercase"] } },
                    },
                },
            },
            Mappings = new TypeMapping
            {
                Dynamic = DynamicMapping.Strict,
                Properties = new Properties
                {
                    { "orderId", new KeywordProperty() },
                    { "version", new IntegerNumberProperty() },
                    { "customerId", new KeywordProperty() },
                    { "customerName", new TextProperty { Analyzer = NameAnalyzer, Fields = new Properties { { "exact", new TextProperty { Analyzer = "standard" } } } } },
                    { "phone", new KeywordProperty() },
                    { "phoneLast4", new KeywordProperty() },
                    { "status", new KeywordProperty() },
                    { "placedAt", new DateProperty() },
                    { "amount", new ScaledFloatNumberProperty { ScalingFactor = 100 } },
                },
            },
        }, ct);
        if (!response.IsValidResponse) throw new InvalidOperationException($"Cannot create {Name}: {response.ElasticsearchServerError?.Error}");
    }

    /// <summary>Writes whole documents.</summary>
    public async Task SaveAsync(IEnumerable<OrderView> views, CancellationToken ct = default)
    {
        BulkOperationsCollection operations = [.. views.Where(v => v.Version > 0).Select(v => new BulkIndexOperation<SupportHit>(ToHit(v))
        {
            Id = v.OrderId,
            // TODO Lab 12 (4): a slow consumer can write an OLD document after a new one. Elasticsearch can refuse that by itself when it gets a
            // number that only grows with each write of the document (external versioning). Writing the same document twice must stay allowed.
        })];
        if (operations.Count == 0) return;

        var response = await client.BulkAsync(new BulkRequest(Name) { Operations = operations }, ct);
        // HTTP 200 does not mean that every document was written. 409 = this revision or a newer one is already there: fine.
        var failed = response.ItemsWithErrors.FirstOrDefault(i => i.Status != 409);
        if (failed is not null || response.ApiCallDetails is not { HasSuccessfulStatusCode: true })
            throw new InvalidOperationException($"Bulk write to {Name} failed: {failed?.Error?.Reason ?? response.DebugInformation}");
    }

    /// <param name="throughAlias">False only to look at a generation that is not live yet.</param>
    public async Task<IReadOnlyList<SupportHit>> SearchAsync(string text, int take = 20, bool throughAlias = true, CancellationToken ct = default)
    {
        // TODO Lab 12 (3): some devices send "ễ" as an e with two separate accents. Bring the text into ONE Unicode form first (see ToHit).
        text = text.Trim();
        var phone = PhoneNumber.Normalize(text);
        Query query = phone switch
        {
            { Length: 4 } => new TermQuery("phoneLast4", phone),
            { Length: > 4 } => new TermQuery("phone", phone),
            // Every word must match. A name typed WITH the right accents comes first.
            _ => new MultiMatchQuery { Query = text, Fields = new[] { "customerName", "customerName.exact^2" }, Operator = Operator.And },
        };
        var response = await client.SearchAsync<SupportHit>(new SearchRequest(throughAlias ? alias : Name)
        {
            Query = query,
            Size = take,
            Sort = [new SortOptions { Score = new ScoreSort { Order = SortOrder.Desc } }, new SortOptions { Field = new FieldSort("placedAt") { Order = SortOrder.Desc } }],
        }, ct);
        return response.IsValidResponse ? [.. response.Documents] : throw new InvalidOperationException($"Search failed: {response.DebugInformation}");
    }

    /// <summary>Elasticsearch shows new documents after a refresh, once a second by default. Tests and drills do not want to wait.</summary>
    public Task RefreshAsync(CancellationToken ct = default) => client.Indices.RefreshAsync(Name, ct);

    private static SupportHit ToHit(OrderView v)
    {
        var phone = PhoneNumber.Normalize(v.Phone);
        return new SupportHit(v.OrderId, v.Version, v.CustomerId, v.CustomerName?.Normalize(NormalizationForm.FormC), phone, phone?[^4..], v.Status.ToString(), v.PlacedAt, v.Amount);
    }
}

public static class PhoneNumber
{
    /// <summary>"+84 900-001.234", "0084900001234" and "0900 001 234" are one number: 0900001234. Null when it is not a number.</summary>
    public static string? Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Any(c => !char.IsAsciiDigit(c) && !" +-.()".Contains(c))) return null;
        var digits = string.Concat(text.Where(char.IsAsciiDigit));
        if (digits.StartsWith("0084", StringComparison.Ordinal)) digits = "0" + digits[4..];
        else if (digits.StartsWith("84", StringComparison.Ordinal) && digits.Length == 11) digits = "0" + digits[2..];
        return digits.Length >= 4 ? digits : null;
    }
}
