using ShopFlow.Host;
using ShopFlow.Shop;

// dotnet run --project src/ShopFlow.Host -- --Role Monolith --urls http://localhost:5100
var builder = WebApplication.CreateBuilder(args);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

var role = builder.Configuration.GetValue("Role", Role.Monolith);
var stock = builder.Configuration.GetValue("Stock", 1_000_000_000);

if (role is Role.Monolith or Role.Catalog) builder.Services.AddSingleton<ICatalog, InMemoryCatalog>();
if (role is Role.Monolith or Role.Inventory) builder.Services.AddSingleton<IInventory>(new InMemoryInventory(stock));
if (role is Role.Monolith or Role.Payment) builder.Services.AddSingleton<IPayments, InMemoryPayments>();

if (role is Role.Checkout)
{
    // The only difference between the two architectures: these three lines instead of the three above.
    builder.Services.AddHttpClient<ICatalog, HttpCatalog>(c => c.BaseAddress = Address("Catalog", 5101));
    builder.Services.AddHttpClient<IInventory, HttpInventory>(c => c.BaseAddress = Address("Inventory", 5102));
    builder.Services.AddHttpClient<IPayments, HttpPayments>(c => c.BaseAddress = Address("Payment", 5103));
}
if (role is Role.Monolith or Role.Checkout) builder.Services.AddTransient<Checkout>();

var app = builder.Build();
app.MapGet("/health", () => Results.Text(role.ToString()));

if (role is Role.Monolith or Role.Checkout) app.MapCheckout();
if (role is Role.Catalog) app.MapCatalog();
if (role is Role.Monolith or Role.Inventory) app.MapInventory();
if (role is Role.Payment) app.MapPayment();

app.Run();

Uri Address(string service, int defaultPort) =>
    new(builder.Configuration[$"Services:{service}"] ?? $"http://localhost:{defaultPort}");

public enum Role { Monolith, Catalog, Inventory, Payment, Checkout }

public partial class Program;
