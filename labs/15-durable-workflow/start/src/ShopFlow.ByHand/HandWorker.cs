using ShopFlow.Fulfilment;

namespace ShopFlow.ByHand;

/// <summary>
/// The process as a state machine: one method call = one step, then the next step is written to the table. To read what happens to
/// an order you have to follow the arrows between the cases.
/// </summary>
public sealed class HandWorker(HandStore store, ShopClient shop)
{
    private static readonly TimeSpan Now = TimeSpan.Zero;

    public async Task RunAsync(int loops, CancellationToken ct) => await Task.WhenAll(Enumerable.Range(0, loops).Select(async _ =>
    {
        while (!ct.IsCancellationRequested)
            if (!await WorkOnceAsync()) await Task.Delay(50, ct).ContinueWith(_ => { }, TaskScheduler.Default);
    }));

    /// <returns>False: nothing is due.</returns>
    public async Task<bool> WorkOnceAsync()
    {
        if (await store.ClaimAsync() is not { } row) return false;
        try
        {
            var (next, delay) = await StepAsync(row);
            await store.SaveAsync(next with { Attempts = 0 }, delay);
        }
        catch (HttpRequestException)
        {
            // No answer: the same step again, later and later. The step must therefore be repeatable.
            await store.SaveAsync(row, TimeSpan.FromMilliseconds(Math.Min(200 * Math.Pow(2, row.Attempts - 1), 30_000)));
        }
        return true;
    }

    private async Task<(Row, TimeSpan)> StepAsync(Row row)
    {
        var (order, id) = (row.Order, row.Order.OrderId);
        switch (row.Step)
        {
            case Step.Reserve:
                if (!await shop.ReserveAsync(id, order.Sku, order.Quantity)) return Stop(Step.UndoStock, "Out of stock");
                return Go(order.NeedsApproval ? Step.AskApproval : Step.CheckFraud);

            case Step.AskApproval:
                await Mail("please-approve");
                return (row with { Step = Step.WaitApproval, Deadline = DateTimeOffset.UtcNow + order.Policy.Deadline }, order.Policy.RemindAfter);

            case Step.WaitApproval:
                if (row.Cancelled is not null) return Stop(Step.UndoStock, $"Cancelled: {row.Cancelled}");
                if (row.Approved == true) return Go(Step.CheckFraud);
                if (row.Approved == false) return Stop(Step.UndoStock, $"Refused by {row.DecidedBy}");
                var left = row.Deadline!.Value - DateTimeOffset.UtcNow;
                if (left <= TimeSpan.Zero) return Stop(Step.UndoStock, "Nobody approved in time");
                if (!row.Reminded) await Mail("reminder");
                return (row with { Reminded = true }, left);

            case Step.CheckFraud:
                return await shop.IsHonestAsync(id) ? Go(Step.WaitBank) : Stop(Step.UndoStock, "Fraud suspected");

            case Step.WaitBank:
                if (row.Cancelled is not null) return Stop(Step.UndoStock, $"Cancelled: {row.Cancelled}");
                var opensIn = (order.Policy.ChargeNotBefore ?? DateTimeOffset.MinValue) - DateTimeOffset.UtcNow;
                return opensIn > TimeSpan.Zero ? (row, opensIn) : Go(Step.Charge);

            case Step.Charge:
                if (!await shop.ChargeAsync(id, order.DownPayment, $"{id}/down-payment")) return Stop(Step.UndoCharge, "Card declined");
                return Go(Step.Book);

            case Step.Book:
                if (row.Cancelled is not null) return Stop(Step.UndoCharge, $"Cancelled: {row.Cancelled}");
                await shop.BookAsync(id);
                return Go(Step.WaitCarrier);

            case Step.WaitCarrier:
                var shipment = await shop.ShipmentAsync(id);
                if (shipment.Status == "Refused") return Stop(Step.UndoShipment, "Carrier refused the address");
                return shipment.Tracking is { } tracking ? (row with { Step = Step.MailShipped, Tracking = tracking }, Now) : (row, TimeSpan.FromMilliseconds(250));

            case Step.MailShipped: await Mail("shipped"); return Go(Step.Done);

            case Step.UndoShipment: await shop.CancelShipmentAsync(id); return Go(Step.UndoCharge);
            case Step.UndoCharge: await shop.RefundAsync(id); return Go(Step.UndoStock);
            case Step.UndoStock: await shop.ReleaseAsync(id); return Go(Step.MailRefused);
            case Step.MailRefused: await Mail("refused"); return Go(Step.Refused);
            default: throw new InvalidOperationException($"No work for {row.Step}");
        }

        (Row, TimeSpan) Go(Step step) => (row with { Step = step }, Now);
        (Row, TimeSpan) Stop(Step undoFrom, string reason) => (row with { Step = undoFrom, Reason = reason }, Now);
        Task Mail(string template) => shop.MailAsync($"{id}/{template}", id, template);
    }
}
