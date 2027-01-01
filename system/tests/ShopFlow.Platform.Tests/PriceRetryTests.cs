extern alias ordering;     // Catalog and Ordering each generate their own classes from the same contract

using System.Net;
using System.Net.Http.Headers;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using ordering::ShopFlow.Contracts.Catalog.V1;
using ShopFlow.Ordering;

namespace ShopFlow.Platform.Tests;

/// <summary>Found on the cluster: every time a pod of Catalog was replaced, one customer got a 503.</summary>
public sealed class PriceRetryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.Internal)]     // "Incomplete message": the connection closed just when the call was sent
    public async Task A_price_is_asked_again_when_a_pod_of_Catalog_leaves(StatusCode first)
    {
        var catalog = new Catalog(first);
        var (lines, _) = await Prices(catalog).QuoteAsync([new("CASE", 1)], Ct);
        lines.ShouldHaveSingleItem().UnitPrice.ShouldBe(250_000);
        catalog.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task A_question_that_is_wrong_is_not_asked_again()
    {
        var catalog = new Catalog(StatusCode.InvalidArgument);
        await Should.ThrowAsync<RpcException>(() => Prices(catalog).QuoteAsync([new("CASE", 1)], Ct));
        catalog.Calls.ShouldBe(1);
    }

    private static PriceClient Prices(HttpMessageHandler catalog) => new(new CatalogPrices.CatalogPricesClient(
        GrpcChannel.ForAddress("http://catalog", new() { HttpHandler = catalog, ServiceConfig = PriceClient.Retries })));

    private sealed class Catalog(StatusCode first) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var failed = ++Calls == 1;
            var answer = new GetPricesResponse { Prices = { new Price { Sku = "CASE", Currency = "VND", Amount = 250_000 } } }.ToByteArray();
            // One message of gRPC: not compressed, the length, the content.
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Version = HttpVersion.Version20,
                RequestMessage = request,
                Content = new ByteArrayContent(failed ? [] : [0, 0, 0, 0, (byte)answer.Length, .. answer]),
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/grpc");
            (failed ? response.Headers : response.TrailingHeaders).Add("grpc-status", failed ? ((int)first).ToString() : "0");
            return Task.FromResult(response);
        }
    }
}
