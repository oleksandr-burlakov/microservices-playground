using System.Text.Json;
using E2E.Tests.Infrastructure;
using Microsoft.Playwright;
using Shared.Contracts.ProductModels;
using Shared.Contracts.SharedModels;
using Xunit.Sdk;
using Xunit.v3;

[assembly: AssemblyFixture(typeof(E2EFixture))]
// Some tests stop containers, so they must not overlap with the others.
[assembly: Parallelization(Mode = ParallelMode.None)]

namespace E2E.Tests.Infrastructure;

/// <summary>
/// Talks to the stack started by <c>docker compose ... up</c> (see compose.e2e.yaml) over its published host ports.
/// </summary>
public sealed class E2EFixture : IAsyncLifetime
{
    // Host ports from compose.yaml. Order.API has 3 replicas published on 5000-5002, but Compose doesn't
    // hand out the ports in a fixed order (it may leave one replica without a port), so probe all three.
    private static readonly string[] OrderUrls = ["http://localhost:5000", "http://localhost:5001", "http://localhost:5002"];
    private const string ProductUrl = "http://localhost:5003";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private IPlaywright? _playwright;

    public IAPIRequestContext Order { get; private set; } = null!;

    public IAPIRequestContext Product { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        if (!E2EEnvironment.Enabled)
            return;

        _playwright = await Playwright.CreateAsync();

        // Longer than the default 30 s: a 503 from Order.API only comes after its retries have run out.
        var orderContexts = new List<IAPIRequestContext>();
        foreach (var url in OrderUrls)
            orderContexts.Add(await _playwright.APIRequest.NewContextAsync(new() { BaseURL = url, Timeout = 60_000 }));
        Product = await _playwright.APIRequest.NewContextAsync(new() { BaseURL = ProductUrl, Timeout = 60_000 });

        var ct = TestContext.Current.CancellationToken;
        IAPIRequestContext? ready = null;
        await Poll.UntilAsync(async () =>
            {
                foreach (var candidate in orderContexts)
                {
                    if (await IsReadyAsync(candidate))
                    {
                        ready = candidate;
                        return true;
                    }
                }

                return false;
            },
            TimeSpan.FromMinutes(2),
            $"one Order.API replica to be ready on {string.Join(" / ", OrderUrls)}",
            ct);
        Order = ready!;

        await WaitUntilReadyAsync(Product, "Product.API", ct);
    }

    public async Task<ProductDto> GetProductByNameAsync(string name)
    {
        var response = await Product.GetAsync("/products");
        Assert.Equal(200, response.Status);

        var products = JsonSerializer.Deserialize<List<ProductDto>>(await response.TextAsync(), Json);
        return Assert.Single(products!, p => p.Name == name);
    }

    public async Task<IAPIResponse> PlaceOrderAsync(Guid productId, int quantity) =>
        await Order.PostAsync("/orders", new() { DataObject = new { productId, quantity } });

    public async Task<CreatedOrder> ReadOrderAsync(IAPIResponse response) =>
        JsonSerializer.Deserialize<CreatedOrder>(await response.TextAsync(), Json)!;

    /// <summary>The order changes status asynchronously, so the tests poll until it reaches the expected one.</summary>
    public async Task<CreatedOrder> WaitForOrderStatusAsync(Guid orderId, string status, CancellationToken cancellationToken)
    {
        CreatedOrder? current = null;
        await Poll.UntilAsync(async () =>
            {
                var response = await Order.GetAsync($"/orders/{orderId}");
                current = await ReadOrderAsync(response);
                return current.Status == status;
            },
            TimeSpan.FromSeconds(60),
            $"order {orderId} to reach status {status} (last seen: {current?.Status})",
            cancellationToken);
        return current!;
    }

    /// <summary>Waits until the service answers /health/ready, so the tests don't race the stack's start-up.</summary>
    public static Task WaitUntilReadyAsync(IAPIRequestContext api, string name, CancellationToken cancellationToken) =>
        Poll.UntilAsync(() => IsReadyAsync(api),
            TimeSpan.FromMinutes(2),
            $"{name} to be ready on /health/ready",
            cancellationToken);

    private static async Task<bool> IsReadyAsync(IAPIRequestContext api)
    {
        try
        {
            return (await api.GetAsync("/health/ready")).Ok;
        }
        catch (PlaywrightException)
        {
            return false; // connection refused while the container is still starting
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_playwright is null)
            return;

        await Order.DisposeAsync();
        await Product.DisposeAsync();
        _playwright.Dispose();
    }
}

/// <summary>The part of Order.API's response the tests look at.</summary>
public sealed record CreatedOrder(Guid Id, Guid ProductId, int Quantity, Money TotalPrice, string Status, string? CancellationReason);
