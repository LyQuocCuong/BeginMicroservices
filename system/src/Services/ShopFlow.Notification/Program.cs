using ShopFlow.Messaging;
using ShopFlow.Notification;
using ShopFlow.ServiceDefaults;
using ShopFlow.ServiceDefaults.Identity;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddServiceAuthentication("notification");
builder.AddServiceDatabase(NotificationStore.Schema);
builder.AddServiceMessaging("notification", messaging =>
    messaging.SubscribeTo<OrderEventsHandler>("shopflow.orders", queue: "notification.orders", "order.placed", "order.cancelled"));
builder.Services.AddSingleton<NotificationStore>();

var app = builder.Build();
app.UseServiceDefaults();

app.MapGet("/notifications/{orderId:guid}", (Guid orderId, NotificationStore notifications, CancellationToken ct) => notifications.ListAsync(orderId, ct))
    .RequireScope("support.read").RequireUserRole("support");

app.Run();
