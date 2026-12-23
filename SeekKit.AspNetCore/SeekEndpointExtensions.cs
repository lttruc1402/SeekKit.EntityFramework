using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using SeekKit.AspNetCore;
using SeekKit.Core;

// In the framework's own namespace, like every other endpoint extension, so it shows up
// after MapGet(...) without another using.
namespace Microsoft.AspNetCore.Builder;

/// <summary>SeekKit extensions for Minimal API endpoints.</summary>
public static class SeekEndpointExtensions
{
    /// <summary>
    /// Answers with <c>400 Bad Request</c> and a <see cref="ProblemDetails"/> body when the
    /// endpoint throws <see cref="SeekTokenException"/> (a pagination token that can't be
    /// used) or <see cref="SeekSortException"/> (a sort string naming an unknown field), and
    /// documents that response in OpenAPI.
    /// </summary>
    /// <remarks>
    /// The body's <c>error</c> member is the <see cref="SeekTokenError"/> name, or
    /// <c>InvalidSort</c>. For MVC controllers use <see cref="SeekErrorsAttribute"/>.
    /// </remarks>
    /// <param name="builder">An endpoint, or a route group to cover all of its endpoints.</param>
    public static TBuilder WithSeekErrors<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AddEndpointFilter<TBuilder, SeekErrorsFilter>();
        return builder.WithMetadata(new ProducesProblem());
    }

    private sealed class SeekErrorsFilter : IEndpointFilter
    {
        public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            try
            {
                return await next(context);
            }
            catch (Exception exception) when (SeekProblem.For(exception) is not null)
            {
                return Results.Problem(SeekProblem.For(exception)!);
            }
        }
    }

    private sealed class ProducesProblem : IProducesResponseTypeMetadata
    {
        public Type? Type => typeof(ProblemDetails);

        public int StatusCode => StatusCodes.Status400BadRequest;

        public IEnumerable<string> ContentTypes { get; } = ["application/problem+json"];
    }
}
