using System.Net;

namespace Shared.Chaos;

public class ChaosHttpHandler(ChaosMonkey chaos) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var target = $"HTTP call {request.Method} {request.RequestUri}";

        // The server is not called on a failure.
        if (await chaos.ApplyAsync(target, cancellationToken) == ChaosOutcome.Failure)
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { RequestMessage = request };

        return await base.SendAsync(request, cancellationToken);
    }
}
