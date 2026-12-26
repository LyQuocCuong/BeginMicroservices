using Microsoft.AspNetCore.Authentication;
using ShopFlow.Identity;
using ShopFlow.Ordering;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceAuthentication();
builder.Services.AddTokenClient();
builder.Services.AddHttpClient<PaymentClient>(http =>
{
    http.BaseAddress = new(builder.Configuration["Services:Payment"]!);
    http.Timeout = TimeSpan.FromSeconds(3);
});
builder.Services.AddTransient<RefundReport>();
builder.Services.AddHostedService<RefundReportJob>();

var app = builder.Build();
app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => "ok").AllowAnonymous();

// For Notification: who gets the mail about this order.
app.MapGet("/orders/{id}/contact", (string id) => new { id, customerId = "c-" + id[^4..] }).RequireScope("orders.contact");

// For a person. Ordering does not know who may give money back. Payment decides, and for that it has to see the person.
app.MapPost("/orders/{id}/refund", async (string id, HttpContext http, PaymentClient payment, CancellationToken ct) =>
{
    var userToken = await http.GetTokenAsync("access_token");
    return await payment.RefundAsync(id, userToken!, ct) switch
    {
        RefundAnswer.Done => Results.Ok(new { id, refunded = true }),
        RefundAnswer.NotAllowed => Results.Problem("Payment does not let you do this", statusCode: 403),
        _ => Results.NotFound(),
    };
}).RequireScope("orders.write");

app.Run();

public partial class Program;
