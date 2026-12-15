namespace Order.API.UnitTests.Communication.Product;

/// <summary>Returns a canned response (or throws a canned exception) and records the requests it saw.</summary>
internal sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<Uri?> RequestUris { get; } = [];

    public static FakeHttpMessageHandler Returning(HttpResponseMessage response) => new(_ => response);

    public static FakeHttpMessageHandler Throwing(Exception exception) => new(_ => throw exception);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        RequestUris.Add(request.RequestUri);
        return Task.FromResult(respond(request));
    }
}
