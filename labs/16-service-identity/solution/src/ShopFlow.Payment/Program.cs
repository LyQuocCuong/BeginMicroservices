using ShopFlow.Identity;
using ShopFlow.Payment;

// Money. Three questions before any refund: was this token made for us, may this service ask for it, and may this person?
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceAuthentication();
builder.Services.AddSingleton<PaymentBook>();

var app = builder.Build();
app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => "ok").AllowAnonymous();   // the only door without a lock, and it says so

app.MapGet("/payments", (PaymentBook book) => book.All).RequireScope("payments.read");

app.MapPost("/payments/{orderId}/refund", (string orderId, HttpContext http, PaymentBook book, ILogger<Program> log) =>
{
    var (who, through) = (http.User.Subject(), http.User.CallingService());
    if (book.Refund(orderId, who, through) is not { } payment) return Results.NotFound();
    log.LogInformation("Order {OrderId} refunded for user {User}, asked by {Service}", orderId, who, through);
    return Results.Ok(payment);
}).RequireScope("payments.refund").RequireUserRole("accountant");

app.Run();

public partial class Program;
