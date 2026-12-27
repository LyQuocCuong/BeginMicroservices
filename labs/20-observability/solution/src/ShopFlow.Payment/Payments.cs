using System.Diagnostics;
using ShopFlow.Messaging;

namespace ShopFlow.Payment;

public sealed record Charge(string Reference, string Email, decimal Amount, string Method);
public sealed record BankAnswer(string Status, string? Message = null);

public sealed class PaymentSettings
{
    /// <summary>The bug of ticket SF-4201, kept behind a switch so that the drill can show it.</summary>
    public bool SkipUnknownAnswers { get; set; }
}

public sealed class Bank(HttpClient http)
{
    public async Task<BankAnswer> ChargeAsync(Charge charge, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("charges", charge, ct);
        var answer = await response.Content.ReadFromJsonAsync<BankAnswer>(ct) ?? new("empty");
        // The bank puts the e-mail address of the customer into its messages. We cannot forbid that, so the Collector masks it.
        return response.IsSuccessStatusCode ? answer : throw new HttpRequestException($"The bank answered {(int)response.StatusCode}: {answer.Message}");
    }
}

public sealed class ChargeOrders(KafkaSettings kafka, Bank bank, Producer producer, PaymentSettings settings, ILogger<ChargeOrders> log)
    : Consumer<OrderPlaced>(kafka, Topics.Orders, "payment", readers: Topics.Partitions, log)
{
    protected override async Task HandleAsync(OrderPlaced order, CancellationToken ct)
    {
        var answer = await bank.ChargeAsync(new Charge(order.OrderId, order.Email, order.Total, order.PaymentMethod), ct);
        string result;
        switch (answer.Status)
        {
            case "succeeded": result = "Paid"; break;
            case "declined": result = "Rejected"; break;
            default:
                log.LogWarning("The bank answered {Status}, which we do not know", answer.Status);
                if (settings.SkipUnknownAnswers) return;   // no exception, no message, no HTTP error: the order waits forever
                result = "InReview";                       // somebody looks at it, and the customer knows
                break;
        }
        await producer.SendAsync(Topics.Payments, order.OrderId, new PaymentFinished(order.OrderId, result), Activity.Current?.Id, ct);
        log.LogInformation("Payment is {Result}", result);
    }
}
