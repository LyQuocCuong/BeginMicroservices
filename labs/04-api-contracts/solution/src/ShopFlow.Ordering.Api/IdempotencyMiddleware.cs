namespace ShopFlow.Ordering.Api;

/// <summary>Put on an endpoint that must run once per key. v1 clients never heard of the header, so there it is optional.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class IdempotentAttribute(bool required) : Attribute
{
    public bool Required => required;
}

/// <summary>HTTP in, HTTP out: reads the key, stores or replays the response. Who wins is decided by <see cref="IIdempotency"/>.</summary>
public sealed class IdempotencyMiddleware(RequestDelegate next, Telemetry telemetry)
{
    public const string ReplayedHeader = "Idempotent-Replayed";

    public async Task InvokeAsync(HttpContext context, IIdempotency idempotency)
    {
        var rule = context.GetEndpoint()?.Metadata.GetMetadata<IdempotentAttribute>();
        var customer = context.Request.Headers[Customer.Header].ToString();
        if (rule is null || customer.Length == 0) { await next(context); return; }

        var header = context.Request.Headers[IdempotencyKey.Header];
        if (header.Count == 0 && !rule.Required) { await next(context); return; }
        if (header.Count == 0) { await Problems.KeyMissing.ExecuteAsync(context); return; }
        if (!IdempotencyKey.TryParse(header, out var key)) { await Problems.KeyInvalid.ExecuteAsync(context); return; }

        var request = new RequestKey(customer, key, await FingerprintAsync(context.Request));
        var (verdict, response) = await idempotency.RunAsync(request, () => CaptureAsync(context), context.RequestAborted);
        telemetry.Idempotency(verdict);

        switch (verdict)
        {
            case Verdict.Executed:   // status and headers are already on the response, only the body was held back
                await context.Response.Body.WriteAsync(response!.Body);
                break;
            case Verdict.Replayed:
                context.Response.StatusCode = response!.Status;
                context.Response.ContentType = response.ContentType;
                if (response.Location is not null) context.Response.Headers.Location = response.Location;
                context.Response.Headers[ReplayedHeader] = "true";
                await context.Response.Body.WriteAsync(response.Body);
                break;
            case Verdict.KeyReused:
                await Problems.KeyReused.ExecuteAsync(context);
                break;
            case Verdict.StillRunning:
                context.Response.Headers.RetryAfter = "1";
                await Problems.StillRunning.ExecuteAsync(context);
                break;
        }
    }

    /// <summary>Runs the endpoint but keeps its body in memory: nothing may reach the client before the transaction is committed.</summary>
    private async Task<StoredResponse> CaptureAsync(HttpContext context)
    {
        var client = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next(context);
            await context.Response.BodyWriter.FlushAsync();
        }
        finally { context.Response.Body = client; }
        return new StoredResponse(context.Response.StatusCode, context.Response.ContentType, context.Response.Headers.Location, buffer.ToArray());
    }

    private static async Task<byte[]> FingerprintAsync(HttpRequest request)
    {
        request.EnableBuffering();
        using var body = new MemoryStream();
        await request.Body.CopyToAsync(body, request.HttpContext.RequestAborted);
        request.Body.Position = 0;
        return IdempotencyKey.Fingerprint(request.Method, request.Path, body.ToArray());
    }
}

public static class Problems
{
    // A client decides by "type" (or the status code), never by the text. "type" is part of the contract, "title" is not.
    public const string Base = "https://errors.shopflow.example/";

    public static readonly IResult KeyMissing = Create(400, "idempotency-key-missing", "Idempotency-Key is missing",
        "Send a new UUID for every order the customer wants, and the same one again when you retry.");
    public static readonly IResult KeyInvalid = Create(400, "idempotency-key-invalid", "Idempotency-Key is not valid",
        $"Use 1 to {IdempotencyKey.MaxLength} printable ASCII characters, for example a UUID.");
    public static readonly IResult KeyReused = Create(422, "idempotency-key-reused", "Idempotency-Key was used for a different request",
        "A key belongs to one request. Create a new key for a new order.");
    public static readonly IResult StillRunning = Create(409, "request-in-progress", "The first request with this key is still running",
        "Nothing is wrong with your request. Send it again, unchanged, after the time in Retry-After.");
    public static readonly IResult CursorInvalid = Create(400, "cursor-invalid", "The cursor is not valid",
        "Use nextCursor from the previous page, or leave it out to start again.");
    public static IResult UnknownSku(string sku) => Create(422, "unknown-sku", "The product does not exist", $"There is no product '{sku}'.");

    private static IResult Create(int status, string type, string title, string detail) =>
        Results.Problem(statusCode: status, type: Base + type, title: title, detail: detail);
}
