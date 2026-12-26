using OpenFga.Sdk.Client;
using OpenFga.Sdk.Client.Model;

namespace ShopFlow.Access;

public static class Stores
{
    public static async Task<OpenFgaClient> OpenAsync(HttpClient http, string apiUrl, string store, CancellationToken ct = default)
    {
        var client = await FindAsync(http, apiUrl, store, ct) ?? throw new AccessUnavailableException($"There is no store '{store}' yet: publish the model first");
        client.AuthorizationModelId = (await client.ReadLatestAuthorizationModel(cancellationToken: ct))?.AuthorizationModel?.Id
            ?? throw new AccessUnavailableException($"The store '{store}' has no model yet");
        return client;
    }

    /// <summary>A step of the deployment, not of the start of a service. Models are never changed: every call adds a version.</summary>
    public static async Task<OpenFgaClient> PublishAsync(HttpClient http, string apiUrl, string store, string modelJson, CancellationToken ct = default)
    {
        var client = await FindAsync(http, apiUrl, store, ct)
            ?? Client(http, apiUrl, (await Client(http, apiUrl).CreateStore(new ClientCreateStoreRequest { Name = store }, cancellationToken: ct)).Id);
        var model = System.Text.Json.JsonSerializer.Deserialize<ClientWriteAuthorizationModelRequest>(modelJson)!;
        client.AuthorizationModelId = (await client.WriteAuthorizationModel(model, cancellationToken: ct)).AuthorizationModelId;
        return client;
    }

    private static async Task<OpenFgaClient?> FindAsync(HttpClient http, string apiUrl, string store, CancellationToken ct) =>
        (await Client(http, apiUrl).ListStores(new ClientListStoresRequest { Name = store }, cancellationToken: ct)).Stores.FirstOrDefault() is { } found
            ? Client(http, apiUrl, found.Id) : null;

    // One retry, soon. The caller has a user waiting, and a second service that retries on top would multiply the load.
    private static OpenFgaClient Client(HttpClient http, string apiUrl, string? store = null) => new(new ClientConfiguration
    {
        ApiUrl = apiUrl, StoreId = store, MaxRetry = 1, MinWaitInMs = 50,
    }, http);
}
