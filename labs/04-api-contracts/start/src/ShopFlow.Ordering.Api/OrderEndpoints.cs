using System.ComponentModel;
using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace ShopFlow.Ordering.Api;

public static class Customer
{
    /// <summary>Stands in for the subject of an access token (Lab 16). Never trust such a header from the internet.</summary>
    public const string Header = "X-Customer-Id";
}

public static class OrderEndpoints
{
    private const int MaxPage = 100;

    public static void MapOrders(this IEndpointRouteBuilder app)
    {
        var orders = app.NewVersionedApi("Orders");
        MapV1(orders.MapGroup("/v{version:apiVersion}/orders").HasDeprecatedApiVersion(new ApiVersion(1.0)));
        MapV2(orders.MapGroup("/v{version:apiVersion}/orders").HasApiVersion(new ApiVersion(2.0)));
    }

    // ---------------------------------------------------------------- v1: same behaviour as the day the old app was released

    private static void MapV1(RouteGroupBuilder v1)
    {
        v1.MapPost("/", [Idempotent(required: false)] async Task<Results<Created<OrderV1>, BadRequest<ErrorV1>>> (
            PlaceOrder request, [FromHeader(Name = Customer.Header)] string customerId,
            [FromHeader(Name = IdempotencyKey.Header)] string? idempotencyKey, OrderStore store, CancellationToken ct) =>
        {
            if (request.Quantity is < 1 or > 99) return TypedResults.BadRequest(new ErrorV1("Quantity must be between 1 and 99"));
            return await store.PlaceAsync(customerId, request, ct) is { } order
                ? TypedResults.Created($"/v1/orders/{order.Id}", OrderV1.From(order))
                : TypedResults.BadRequest(new ErrorV1("Unknown SKU"));
        }).DisableValidation();   // the validation of v2 answers in a format v1 clients do not know

        v1.MapGet("/{id:guid}", async Task<Results<Ok<OrderV1>, NotFound>> (
            Guid id, [FromHeader(Name = Customer.Header)] string customerId, OrderStore store, CancellationToken ct) =>
            await store.GetAsync(customerId, id, ct) is { } order ? TypedResults.Ok(OrderV1.From(order)) : TypedResults.NotFound());

        v1.MapGet("/", async Task<Ok<List<OrderV1>>> (
            [FromHeader(Name = Customer.Header)] string customerId, OrderStore store, CancellationToken ct, int page = 1, int size = 20) =>
        {
            var rows = await store.PageByNumberAsync(customerId, Math.Max(page, 1), Math.Clamp(size, 1, MaxPage), ct);
            return TypedResults.Ok(rows.Select(OrderV1.From).ToList());
        });
    }

    // ---------------------------------------------------------------- v2

    private static void MapV2(RouteGroupBuilder v2)
    {
        v2.MapPost("/", [Idempotent(required: true)] async Task<IResult> (
            PlaceOrder request, [FromHeader(Name = Customer.Header)] string customerId,
            [FromHeader(Name = IdempotencyKey.Header), Description("A new UUID per order. Send the same one again when you retry. Kept for 24 hours.")]
            string idempotencyKey, OrderStore store, CancellationToken ct) =>
            await store.PlaceAsync(customerId, request, ct) is { } order
                ? TypedResults.Created($"/v2/orders/{order.Id}", OrderV2.From(order))
                : Problems.UnknownSku(request.Sku))
            .Produces<OrderV2>(201)
            .ProducesValidationProblem()
            .ProducesProblem(409)
            .ProducesProblem(422);

        v2.MapGet("/{id:guid}", async Task<Results<Ok<OrderV2>, NotFound>> (
            Guid id, [FromHeader(Name = Customer.Header)] string customerId, OrderStore store, CancellationToken ct) =>
            await store.GetAsync(customerId, id, ct) is { } order ? TypedResults.Ok(OrderV2.From(order)) : TypedResults.NotFound());

        v2.MapGet("/", async Task<IResult> (
            [FromHeader(Name = Customer.Header)] string customerId, OrderStore store, CancellationToken ct, string? cursor = null, int limit = 20) =>
        {
            Cursor? after = null;
            if (cursor is not null && !Cursor.TryDecode(cursor, out after)) return Problems.CursorInvalid;

            // One row more than asked for: that tells whether there is a next page, without counting anything.
            limit = Math.Clamp(limit, 1, MaxPage);
            var rows = await store.PageAfterAsync(customerId, after, limit + 1, ct);
            var items = rows.Take(limit).ToList();
            var next = rows.Count > limit ? new Cursor(items[^1].CreatedAt, items[^1].Id).Encode() : null;
            return TypedResults.Ok(new OrderPage(items.Select(OrderV2.From).ToList(), next));
        })
            .Produces<OrderPage>()
            .ProducesProblem(400);
    }
}
