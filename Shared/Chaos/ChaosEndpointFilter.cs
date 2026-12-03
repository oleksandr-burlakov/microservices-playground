using Microsoft.AspNetCore.Http;

namespace Shared.Chaos;

public class ChaosEndpointFilter(ChaosMonkey chaos) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.HttpContext.Request;
        var target = $"endpoint {request.Method} {request.Path}";

        if (await chaos.ApplyAsync(target, context.HttpContext.RequestAborted) == ChaosOutcome.Failure)
            return Results.Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Chaos failure");

        return await next(context);
    }
}
