using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using OpenTelemetry.Trace;
using ShopFlow.Catalog;
using ShopFlow.Catalog.Promotions;

var builder = WebApplication.CreateSlimBuilder(args);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, CatalogJson.Default));
builder.Services.AddHealthChecks();
builder.Services.AddHttpClient("reviews").AddStandardResilienceHandler();
builder.Services.AddOpenTelemetry().WithTracing(t => t.AddAspNetCoreInstrumentation());

builder.Services.AddSingleton(PromotionPicker.Pick(builder.Configuration["Promotion"]));
builder.Services.AddSingleton<ProductPages>();

var app = builder.Build();
var startedInMs = 0L;
app.Lifetime.ApplicationStarted.Register(() =>
{
    using var me = Process.GetCurrentProcess();
    startedInMs = (long)(DateTime.Now - me.StartTime).TotalMilliseconds;
});

app.MapHealthChecks("/health");
app.MapGet("/products/{sku}", (string sku, ProductPages pages) =>
    pages.Find(sku) is { } page ? Results.Ok(page) : Results.NotFound());
app.MapGet("/about", () => new About(
    RuntimeInformation.OSDescription, Environment.UserName, RuntimeFeature.IsDynamicCodeCompiled, startedInMs, Environment.WorkingSet >> 20));

app.Run();

public partial class Program;
