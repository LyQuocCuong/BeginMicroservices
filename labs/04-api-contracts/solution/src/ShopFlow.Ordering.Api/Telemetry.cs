using System.Diagnostics.Metrics;
using Asp.Versioning;

namespace ShopFlow.Ordering.Api;

public sealed class Telemetry
{
    public const string MeterName = "ShopFlow.Ordering";

    private readonly Counter<long> _requests;
    private readonly Counter<long> _idempotency;

    public Telemetry(IMeterFactory meters)
    {
        var meter = meters.Create(MeterName);
        _requests = meter.CreateCounter<long>("shopflow.api.requests", description: "Requests per API version. v1 may be switched off when it stays at 0.");
        _idempotency = meter.CreateCounter<long>("shopflow.idempotency.requests", description: "Requests with an Idempotency-Key, by outcome.");
    }

    public void Request(ApiVersion? version) => _requests.Add(1, new KeyValuePair<string, object?>("api.version", version is null ? "none" : $"v{version.MajorVersion}"));
    public void Idempotency(Verdict verdict) => _idempotency.Add(1, new KeyValuePair<string, object?>("outcome", verdict.ToString()));
}
