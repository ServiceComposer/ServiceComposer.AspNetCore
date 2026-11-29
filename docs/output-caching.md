# Output caching

Composition endpoints are regular ASP.NET Core endpoints, so [ASP.NET Core output caching](https://learn.microsoft.com/aspnet/core/performance/caching/output) works with them with no ServiceComposer-specific configuration. A response served from the cache skips composition entirely: none of the composition handlers or subscribers run, and none of the services involved in the composition are called.

## Caching composition responses

Register the output caching services and middleware, and apply a policy to the composition endpoints. The middleware must come after `UseRouting`, so that it can read the endpoint's policy:

<!-- snippet: output-caching-registration -->
<a id='snippet-output-caching-registration'></a>
```cs
var builder = WebApplication.CreateBuilder();
builder.Services.AddViewModelComposition();
builder.Services.AddOutputCache();

var app = builder.Build();
app.UseRouting();
app.UseOutputCache();
app.MapCompositionHandlers()
    .CacheOutput(policy => policy.SetVaryByHeader("Accept-Casing"));
```
<sup><a href='/src/Snippets/OutputCaching/Startup.cs#L12-L22' title='Snippet source file'>snippet source</a> | <a href='#snippet-output-caching-registration' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

`CacheOutput` applies to every composition route. To cache a single route, add the `[OutputCache]` attribute to one of the composition handlers of that route. Like [authorization attributes](authentication-authorization.md), it's merged into the metadata of the composed endpoint, and it applies to the whole composed response, not only to the handler that declares it:

<!-- snippet: output-caching-attribute -->
<a id='snippet-output-caching-attribute'></a>
```cs
public class ProductDetailsHandler : ICompositionRequestsHandler
{
    [OutputCache(VaryByHeaderNames = ["Accept-Casing"])]
    [HttpGet("/products/{id}")]
    public Task Handle(HttpRequest request)
    {
        // Compose the product details
        return Task.CompletedTask;
    }
}
```
<sup><a href='/src/Snippets/OutputCaching/CachedProductHandler.cs#L9-L20' title='Snippet source file'>snippet source</a> | <a href='#snippet-output-caching-attribute' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

> [!IMPORTANT]
> The output cache key doesn't include request headers by default. When clients choose the [response casing](response-serialization-casing.md) with the `Accept-Casing` header, vary the cache by it, as in the examples above, or a client can receive a response cached with another client's casing. When using [output formatters](output-formatters-serialization.md), vary by the `Accept` header too.

### What isn't cached

The default output caching policy only caches `GET` and `HEAD` requests that get a `200` response, and it doesn't cache requests that carry credentials, such as an `Authorization` header or an authenticated user. Composed view models that depend on the user, for example because handlers filter or personalize them, are therefore not cached unless a custom policy opts in. Don't opt in for those views: the cache would serve one user's view model to another.

## Evicting cached responses when data changes

When the data behind a cached view changes, evict the cached responses with a tag. Tag the responses with a policy that reads the route values:

<!-- snippet: output-caching-tag-policy -->
<a id='snippet-output-caching-tag-policy'></a>
```cs
class TagByCartId : IOutputCachePolicy
{
    public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        if (context.HttpContext.GetRouteValue("id") is { } id)
        {
            context.Tags.Add($"cart-{id}");
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation) => ValueTask.CompletedTask;
    public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation) => ValueTask.CompletedTask;
}
```
<sup><a href='/src/Snippets/OutputCaching/TagByCartId.cs#L8-L24' title='Snippet source file'>snippet source</a> | <a href='#snippet-output-caching-tag-policy' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

Add the policy to the composition endpoints:

<!-- snippet: output-caching-tagging-registration -->
<a id='snippet-output-caching-tagging-registration'></a>
```cs
app.MapCompositionHandlers()
    .CacheOutput(policy => policy
        .SetVaryByHeader("Accept-Casing")
        .AddPolicy<TagByCartId>());
```
<sup><a href='/src/Snippets/OutputCaching/Startup.cs#L32-L37' title='Snippet source file'>snippet source</a> | <a href='#snippet-output-caching-tagging-registration' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

Then evict the tag with `IOutputCacheStore`, from the code that learns about the change. The next request for that view is composed again, and later ones are served from the cache.

## Notifying clients of changes

A common way to keep clients up to date is to notify them, for example with SignalR, when an event they're interested in happens, and let them fetch the updated view model from the composition endpoint. When many clients receive the same notification, they all request the same view at about the same time, and each request composes it again, calling every service involved.

With output caching, evict the view's cached response before notifying the clients. The first request composes the view, and the others are served from the cache:

<!-- snippet: output-caching-evict-and-notify -->
<a id='snippet-output-caching-evict-and-notify'></a>
```cs
class CartUpdatedNotifier(IOutputCacheStore cache, IHubContext<CartsHub> hub)
{
    public async Task Handle(CartUpdated message, CancellationToken cancellationToken)
    {
        // Evict first, so clients reacting to the notification
        // don't get the stale cached response
        await cache.EvictByTagAsync($"cart-{message.CartId}", cancellationToken);

        // Only the clients that joined the cart group are notified
        await hub.Clients.Group($"cart-{message.CartId}")
            .SendAsync("CartUpdated", message.CartId, cancellationToken);
    }
}
```
<sup><a href='/src/Snippets/OutputCaching/CartUpdatedNotifier.cs#L12-L26' title='Snippet source file'>snippet source</a> | <a href='#snippet-output-caching-evict-and-notify' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The handler can run wherever the event is handled, for example in an NServiceBus message handler hosted by the same application. Notifying only the clients interested in the view, by adding them to a SignalR group, further reduces the requests.

Sending the composed view model in the notification instead might look more efficient, but it means:

- Composing the view outside of an HTTP request, and without the client's identity, so it only works for views that don't depend on the user.
- Keeping the notification payload within the SignalR message size limit, 32 KB by default.
- Still supporting requests for the view, since clients that reconnect or miss a notification have to request it anyway.

> [!NOTE]
> The default output cache store is in memory, and each application instance has its own. When the application is scaled out, each instance must evict its own cache, for example by handling the event in every instance, or the instances can share a distributed store such as Redis.
