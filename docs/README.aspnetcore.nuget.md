# SeekKit.AspNetCore

ASP.NET Core integration for [SeekKit](https://github.com/lttruc1402/SeekKit.EntityFramework)
cursor (keyset) pagination. A pagination token or a sort string comes from the client, so
when it can't be used the right answer is `400 Bad Request`, not `500`. This package does
that mapping.

Use it together with **SeekKit.EntityFramework** or **SeekKit.MongoDB**.

## Minimal APIs

```csharp
app.MapGet("/products", (ISeekService seek, AppDbContext db, [AsParameters] SeekRequest request, string? sort, CancellationToken ct)
        => seek.SeekAsync(db.Products, request, b => b.ApplySort(productSorts, sort), ct))
   .WithSeekErrors();
```

`WithSeekErrors()` also works on a route group, and documents the 400 response in OpenAPI.

## MVC controllers

```csharp
[ApiController, Route("products"), SeekErrors]
public class ProductsController : ControllerBase { ... }
```

Or for every controller: `builder.Services.AddControllers(o => o.Filters.Add<SeekErrorsAttribute>())`.

## The response

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "Invalid pagination token",
  "status": 400,
  "detail": "The pagination token was issued for a different sort order than this request uses. ...",
  "error": "SortMismatch"
}
```

`error` is `SortMismatch`, `ScopeMismatch`, `InvalidValue`, `Malformed`, `Expired`, or
`InvalidSort`. By default a malformed or expired token returns the first page instead of an
error; set `InvalidTokenBehavior = SeekInvalidTokenBehavior.Throw` to have it rejected too.
