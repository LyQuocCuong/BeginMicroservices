using System.Net;
using ShopFlow.Identity;

namespace ShopFlow.Ordering;

public enum RefundAnswer { Done, NotAllowed, Unknown }

public sealed record PaymentLine(string OrderId, decimal Amount, string? RefundedBy);

public sealed class PaymentClient(HttpClient http, TokenClient tokens)
{
    /// <summary>For a user: Payment has to see WHO wants the money back, so the token of the user is exchanged.</summary>
    public async Task<RefundAnswer> RefundAsync(string orderId, string userToken, CancellationToken ct)
    {
        var token = await tokens.OnBehalfOfAsync(userToken, audience: "payment", scope: "payments.refund", ct);
        using var response = await SendAsync(HttpMethod.Post, $"/payments/{Uri.EscapeDataString(orderId)}/refund", token, ct);
        if (response.StatusCode == HttpStatusCode.Forbidden) return RefundAnswer.NotAllowed;
        if (response.StatusCode == HttpStatusCode.NotFound) return RefundAnswer.Unknown;
        response.EnsureSuccessStatusCode();
        return RefundAnswer.Done;
    }

    /// <summary>For ourselves: a job that no user has started. The token can read, and nothing else.</summary>
    public async Task<IReadOnlyList<PaymentLine>> AllAsync(CancellationToken ct)
    {
        var token = await tokens.AsMyselfAsync(scope: "payments.read", ct);
        using var response = await SendAsync(HttpMethod.Get, "/payments", token, ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<List<PaymentLine>>(ct))!;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path) { Headers = { Authorization = new("Bearer", token) } };
        return await http.SendAsync(request, ct);
    }
}
