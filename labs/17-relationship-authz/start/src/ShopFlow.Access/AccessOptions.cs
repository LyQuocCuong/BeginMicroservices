namespace ShopFlow.Access;

public sealed class AccessOptions
{
    public required string ApiUrl { get; set; }
    public string Store { get; set; } = "shopflow";

    /// <summary>How long an answer may be reused. This is also how long somebody can still look after losing a permission.</summary>
    public TimeSpan CacheFor { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>How long an old answer may help out while OpenFGA does not answer. For looking only.</summary>
    public TimeSpan HelpOutFor { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>A permission check is part of every request, so it must fail fast.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>The server cuts a list off at this number and does not say so (OPENFGA_LIST_OBJECTS_MAX_RESULTS).</summary>
    public int ListLimit { get; set; } = 1000;
}

/// <summary>One relation: "user:ha is manager of warehouse:hanoi", if needed only until a point in time.</summary>
public sealed record Fact(string User, string Relation, string Object, DateTimeOffset? Until = null);

/// <summary>"I do not know" is neither yes nor no. It must never be turned into a 403, and certainly not into a 200.</summary>
public sealed class AccessUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
