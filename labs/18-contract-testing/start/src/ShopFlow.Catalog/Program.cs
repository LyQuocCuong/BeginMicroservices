using Microsoft.AspNetCore.Http.HttpResults;
using ShopFlow.Catalog;
using ShopFlow.Changes;

var builder = WebApplication.CreateBuilder(args);
var change = builder.Configuration["Catalog:Change"];   // lab device, see Change.cs
builder.Services.ConfigureHttpJsonOptions(o => Change.Apply(o.SerializerOptions, change));
builder.Services.AddSingleton<Shelf>().AddOpenApi();

var app = builder.Build();
app.MapOpenApi();
app.MapGet("/products/{sku}", Results<Ok<Product>, NotFound> (string sku, Shelf shelf) => shelf.Find(sku) switch
{
    null => TypedResults.NotFound(),
    var p when change == "thousands" => TypedResults.Ok(p with { Price = p.Price / 1000 }),
    var p when change == "rename" => TypedResults.Ok(p with { Status = p.Status == "ForSale" ? "Active" : "Retired" }),
    var p => TypedResults.Ok(p)
});
app.Run();

namespace ShopFlow.Catalog { public sealed class CatalogApp; }
