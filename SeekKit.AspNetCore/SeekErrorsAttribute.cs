using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SeekKit.Core;

namespace SeekKit.AspNetCore;

/// <summary>
/// Answers with <c>400 Bad Request</c> and a <see cref="ProblemDetails"/> body when an MVC
/// action throws <see cref="SeekTokenException"/> or <see cref="SeekSortException"/>. Put it on
/// an action or a controller, or add it to <c>MvcOptions.Filters</c> to cover all of them.
/// </summary>
/// <remarks>
/// The body's <c>error</c> member is the <see cref="SeekTokenError"/> name, or
/// <c>InvalidSort</c>. For Minimal APIs use <c>WithSeekErrors()</c>.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SeekErrorsAttribute : ExceptionFilterAttribute
{
    /// <inheritdoc />
    public override void OnException(ExceptionContext context)
    {
        if (SeekProblem.For(context.Exception) is not { } problem)
            return;

        context.Result = new ObjectResult(problem) { StatusCode = problem.Status };
        context.ExceptionHandled = true;
    }
}
