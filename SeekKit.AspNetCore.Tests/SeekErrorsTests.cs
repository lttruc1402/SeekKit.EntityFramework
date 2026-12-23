using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SeekKit.Core;
using SeekKit.Core.Models;
using Xunit;

namespace SeekKit.AspNetCore.Tests;

[ApiController, Route("mvc"), SeekErrors]
public sealed class FailingController : ControllerBase
{
    [HttpGet("{kind}")]
    public string Get(string kind) => throw Failures.Create(kind);
}

internal static class Failures
{
    public static Exception Create(string kind) => kind switch
    {
        "token" => new SeekTokenException(SeekTokenError.ScopeMismatch, "wrong scope"),
        "sort"  => SortError(),
        _       => new InvalidOperationException("a bug"),
    };

    private static Exception SortError()
    {
        try
        {
            new SeekSortMap<string>().Add("length", s => s.Length).Default("length").Resolve("nope");
        }
        catch (SeekSortException ex)
        {
            return ex;
        }
        throw new InvalidOperationException("expected a SeekSortException");
    }
}

/// <summary>Against a real Kestrel on a free local port.</summary>
public sealed class SeekErrorsTests : IAsyncLifetime
{
    private readonly WebApplication _app;
    private readonly HttpClient _http = new();

    public SeekErrorsTests()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddControllers().AddApplicationPart(typeof(FailingController).Assembly);

        _app = builder.Build();
        _app.MapControllers();
        _app.MapGet("/minimal/{kind}", string (string kind) => throw Failures.Create(kind)).WithSeekErrors();
        _app.MapGroup("/group").WithSeekErrors().MapGet("/{kind}", string (string kind) => throw Failures.Create(kind));
        _app.MapGet("/ok", ([AsParameters] SeekRequest request) => $"{request.PageSize}|{request.Token}").WithSeekErrors();
    }

    public async Task InitializeAsync()
    {
        await _app.StartAsync();
        _http.BaseAddress = new Uri(_app.Urls.First());
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
    }

    [Theory]
    [InlineData("minimal/token", "ScopeMismatch", "Invalid pagination token")]
    [InlineData("group/token", "ScopeMismatch", "Invalid pagination token")]
    [InlineData("mvc/token", "ScopeMismatch", "Invalid pagination token")]
    [InlineData("minimal/sort", "InvalidSort", "Invalid sort")]
    [InlineData("mvc/sort", "InvalidSort", "Invalid sort")]
    public async Task RequestErrors_BecomeAProblem(string path, string error, string title)
    {
        using var response = await _http.GetAsync(path);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(error, body.GetProperty("error").GetString());
        Assert.Equal(title, body.GetProperty("title").GetString());
        Assert.Equal(400, body.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("detail").GetString()));
    }

    [Theory, InlineData("minimal/bug"), InlineData("group/bug"), InlineData("mvc/bug")]
    public async Task OtherExceptions_StayServerErrors(string path)
    {
        using var response = await _http.GetAsync(path);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    [Fact]
    public async Task SeekRequest_BindsFromTheQueryString()
        => Assert.Equal("7|abc", await _http.GetStringAsync("ok?pageSize=7&token=abc"));

    [Fact]
    public void The400Response_IsDocumented()
    {
        var endpoint = _app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>().Single(e => e.RoutePattern.RawText == "/ok");

        Assert.Contains(endpoint.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>(),
            m => m.StatusCode == 400 && m.Type == typeof(ProblemDetails));
    }
}
