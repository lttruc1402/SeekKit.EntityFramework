using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SeekKit.Core;

namespace SeekKit.AspNetCore;

/// <summary>Maps the exceptions that mean "the request is wrong" to a problem description.</summary>
internal static class SeekProblem
{
    /// <summary>Name of the extension member that carries the machine-readable reason.</summary>
    public const string ErrorKey = "error";

    /// <summary>
    /// Returns the problem for <paramref name="exception"/>, or <see langword="null"/> when it
    /// is not one of SeekKit's request errors.
    /// </summary>
    public static ProblemDetails? For(Exception exception)
        => exception switch
        {
            SeekTokenException token => Create("Invalid pagination token", token.Message, token.Error.ToString()),
            SeekSortException sort   => Create("Invalid sort", sort.Message, "InvalidSort"),
            _                        => null,
        };

    private static ProblemDetails Create(string title, string detail, string error)
        => new()
        {
            Type       = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
            Title      = title,
            Detail     = detail,
            Status     = StatusCodes.Status400BadRequest,
            Extensions = { [ErrorKey] = error },
        };
}
