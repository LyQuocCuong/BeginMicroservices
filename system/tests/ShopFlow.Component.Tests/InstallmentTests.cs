using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Fulfilment;
using ShopFlow.Tests;
using Temporalio.Client;

namespace ShopFlow.Component.Tests;

/// <summary>Fulfilment with a real Temporal; Payment and Ordering are pretended (Lab 15). RabbitMQ is not here: AppHost.Tests has it.</summary>
public sealed class InstallmentTests(Stores stores) : IDisposable
{
    private const decimal Total = 20_000_000, DownPayment = 6_000_000;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly PretendedShop _shop = new();
    private readonly Guid _order = Guid.NewGuid();
    private ServiceHost? _host;

    private ServiceHost Host => _host ??= Start();

    public void Dispose() => _host?.Dispose();

    [Fact]
    public async Task No_money_moves_before_somebody_says_yes_and_then_it_moves_once()
    {
        await PlacedAsync();
        await StageBecomesAsync(Stage.WaitingForApproval);
        _shop.Charges.ShouldBeEmpty();
        _shop.LoseTheNextAnswer = true;   // Payment has charged, and nobody hears it

        (await DecideAsync(true, "NV-07")).StatusCode.ShouldBe(HttpStatusCode.OK);

        await StageBecomesAsync(Stage.Paid);
        _shop.Charges.ShouldBe([(_order, DownPayment), (_order, DownPayment)]);   // the same question twice: Payment charges once per order
        _shop.Cancellations.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_second_answer_is_too_late()
    {
        await PlacedAsync();
        _shop.Hold = new();   // the bank is slow: the order is still running when the second answer comes
        await DecideAsync(true, "NV-07");

        await RefusedAsync("NV-07 has already decided");
        _shop.Hold.SetResult();
        await StageBecomesAsync(Stage.Paid);
        await RefusedAsync("finished");

        (await StatusAsync()).DecidedBy.ShouldBe("NV-07");

        async Task RefusedAsync(string why)
        {
            var answer = await DecideAsync(false, "NV-12");
            answer.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await answer.Content.ReadAsStringAsync(Ct)).ShouldContain(why);
        }
    }

    [Fact]
    public async Task A_no_cancels_the_order()
    {
        await PlacedAsync();

        await DecideAsync(false, "NV-07");

        await CancelledAsync("the instalments were not approved");
        _shop.Charges.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_declined_card_cancels_the_order_and_is_not_tried_again()
    {
        _shop.CardWorks = false;
        await PlacedAsync();

        await DecideAsync(true, "NV-07");

        await CancelledAsync("card declined");
        _shop.Charges.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Silence_means_one_reminder_and_then_no()
    {
        _host = Start(("Approval:RemindAfter", "00:00:02"), ("Approval:Deadline", "00:00:04"));
        await PlacedAsync();
        await Eventually.HoldsAsync(async () => (await StatusAsync()).ShouldBe(new(Stage.WaitingForApproval, Reminded: true, null, null)), Ct);

        await CancelledAsync("nobody approved the instalments in time");
        (await DecideAsync(true, "NV-07")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        _shop.Charges.ShouldBeEmpty();
    }

    /// <summary>The new release has other times. The order that waits keeps the promise it was started with.</summary>
    [Fact]
    public async Task An_order_waits_through_a_restart_and_keeps_its_deadline()
    {
        await PlacedAsync();
        await StageBecomesAsync(Stage.WaitingForApproval);
        Host.Dispose();

        _host = Start(("Approval:RemindAfter", "00:00:01"), ("Approval:Deadline", "00:00:02"));
        await Task.Delay(3000, Ct);
        await StageBecomesAsync(Stage.WaitingForApproval);
        (await StatusAsync()).Reminded.ShouldBeFalse();

        await DecideAsync(true, "NV-07");
        await StageBecomesAsync(Stage.Paid);
        _shop.Charges.ShouldBe([(_order, DownPayment)]);
    }

    [Fact]
    public async Task An_operator_can_stop_the_waiting_and_the_order_is_cancelled()
    {
        await PlacedAsync();
        await StageBecomesAsync(Stage.WaitingForApproval);

        await Workflow().CancelAsync();

        await CancelledAsync("stopped by ShopFlow");
    }

    /// <summary>A charge that is cut off in the middle would leave everybody guessing whether money must go back.</summary>
    [Fact]
    public async Task An_operator_cannot_stop_a_charge_that_has_begun()
    {
        _shop.Hold = new();
        await PlacedAsync();
        await DecideAsync(true, "NV-07");
        await Eventually.HoldsAsync(() => { _shop.Charges.Count.ShouldBe(1); return Task.CompletedTask; }, Ct);

        await Workflow().CancelAsync();
        await Task.Delay(500, Ct);
        _shop.Hold.SetResult();

        await StageBecomesAsync(Stage.Paid);
        _shop.Cancellations.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_same_event_again_changes_nothing_not_even_when_all_is_done()
    {
        await PlacedAsync();
        await PlacedAsync();
        await DecideAsync(true, "NV-07");
        await StageBecomesAsync(Stage.Paid);
        await PlacedAsync();

        (await StatusAsync()).Stage.ShouldBe(Stage.Paid);
        _shop.Charges.Count.ShouldBe(1);
    }

    [Fact]
    public async Task An_order_that_is_paid_at_once_never_becomes_a_workflow()
    {
        await PlacedAsync(months: 0);

        (await Host.Client.GetAsync($"/orders/{_order}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await DecideAsync(true, "NV-07")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task While_Temporal_is_frozen_the_answer_is_not_now_and_afterwards_the_order_still_waits()
    {
        await PlacedAsync();
        await StageBecomesAsync(Stage.WaitingForApproval);
        await stores.Temporal.PauseAsync(Ct);
        try
        {
            (await Host.Client.GetAsync($"/orders/{_order}", Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            await Should.ThrowAsync<TemporalAwayException>(() => PlacedAsync());   // Program.cs: back to the queue
        }
        finally { await stores.Temporal.UnpauseAsync(Ct); }

        await StageBecomesAsync(Stage.WaitingForApproval);
        await DecideAsync(true, "NV-07");
        await StageBecomesAsync(Stage.Paid);
    }

    [Fact]
    public async Task A_service_that_starts_before_Temporal_answers_not_now()
    {
        _host = Start(("ConnectionStrings:temporal", "127.0.0.1:1"));

        (await Host.Client.GetAsync($"/orders/{_order}", Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await Host.Client.GetAsync("/health/live", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private ServiceHost Start(params (string, string)[] settings) =>
        ServiceHost.For<FulfilmentDesk>(services => services.ReplaceNetwork(_shop), [("ConnectionStrings:temporal", stores.TemporalAddress), .. settings])
            .SignIn("instalments.decide", "approver");

    private Task PlacedAsync(int months = 12) =>
        ActivatorUtilities.CreateInstance<OrderPlacedHandler>(Host.Services).Handle(new(_order, Total, months), Ct);

    private Task<HttpResponseMessage> DecideAsync(bool approved, string by) =>
        Host.SignIn("instalments.decide", "approver", user: by).Client.PostAsJsonAsync($"/orders/{_order}/decision", new DecisionRequest(approved), Ct);

    private async Task<FulfilmentStatus> StatusAsync()
    {
        var answer = await Host.Client.GetAsync($"/orders/{_order}", Ct);
        answer.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await answer.Content.ReadFromJsonAsync<FulfilmentStatus>(Ct))!;
    }

    private Task StageBecomesAsync(Stage stage) => Eventually.HoldsAsync(async () => (await StatusAsync()).Stage.ShouldBe(stage), Ct);

    private async Task CancelledAsync(string reason)
    {
        await StageBecomesAsync(Stage.Cancelled);
        (await StatusAsync()).Reason.ShouldBe(reason);
        _shop.Cancellations.ShouldBe([(_order, reason)]);
    }

    private WorkflowHandle Workflow() => Host.Services.GetRequiredService<ITemporalClient>().GetWorkflowHandle(FulfilmentDesk.IdOf(_order));

    /// <summary>PUT http://payment/payments/{id} and POST http://ordering/internal/orders/{id}/cancellation.</summary>
    private sealed class PretendedShop : HttpMessageHandler
    {
        private readonly Lock _lock = new();
        public List<(Guid Order, decimal Amount)> Charges { get; } = [];
        public List<(Guid Order, string Reason)> Cancellations { get; } = [];
        public bool CardWorks { get; set; } = true;
        public bool LoseTheNextAnswer { get; set; }
        public TaskCompletionSource? Hold { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            var path = request.RequestUri!.AbsolutePath.Split('/');
            if (request.Method == HttpMethod.Post)
            {
                lock (_lock) Cancellations.Add((Guid.Parse(path[3]), body.GetProperty("reason").GetString()!));
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { }) };
            }
            lock (_lock) Charges.Add((Guid.Parse(path[2]), body.GetProperty("amount").GetDecimal()));
            if (Hold is { } hold) await hold.Task.WaitAsync(ct);
            if (LoseTheNextAnswer)
            {
                LoseTheNextAnswer = false;
                throw new HttpRequestException("connection reset");
            }
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { approved = CardWorks }) };
        }
    }
}
