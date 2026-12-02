# Routing

Composition components declare the routes they contribute to with attributes, as MVC controller actions do.

## Attribute routing

Composition handlers, event subscribers, and endpoint scoped view model factories declare their routes with the ASP.NET Core HTTP method attributes, from the `Microsoft.AspNetCore.Mvc` namespace: `[HttpGet]`, `[HttpPost]`, `[HttpPut]`, `[HttpPatch]`, and `[HttpDelete]`. The attribute decorates the component's method, and its template uses the [ASP.NET Core route template syntax](https://learn.microsoft.com/aspnet/core/fundamentals/routing#route-templates), including route parameters and constraints:

<!-- snippet: routing-attribute -->
<a id='snippet-routing-attribute'></a>
```cs
public class ProductDetailsHandler : ICompositionRequestsHandler
{
    [HttpGet("/product/{id:int}")]
    public Task Handle(HttpRequest request)
    {
        var vm = request.GetComposedResponseModel();
        vm.ProductId = request.RouteValues["id"];
        return Task.CompletedTask;
    }
}
```
<sup><a href='/src/Snippets/Routing/RoutingSnippets.cs#L10-L21' title='Snippet source file'>snippet source</a> | <a href='#snippet-routing-attribute' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

A method can have more than one attribute, to contribute to several routes:

<!-- snippet: routing-multiple-attributes -->
<a id='snippet-routing-multiple-attributes'></a>
```cs
public class ProductPriceHandler : ICompositionRequestsHandler
{
    [HttpGet("/product/{id:int}")]
    [HttpGet("/checkout/product/{id:int}")]
    public Task Handle(HttpRequest request)
    {
        var vm = request.GetComposedResponseModel();
        vm.ProductPrice = 100;
        return Task.CompletedTask;
    }
}
```
<sup><a href='/src/Snippets/Routing/RoutingSnippets.cs#L23-L35' title='Snippet source file'>snippet source</a> | <a href='#snippet-routing-multiple-attributes' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The same attributes declare the routes of [contract-less composition handlers](contract-less-composition-requests-handlers.md).

Only `[HttpGet]`, `[HttpPost]`, `[HttpPut]`, `[HttpPatch]`, and `[HttpDelete]` declare composition routes, with a template or with a [route prefix](#route-prefixes). Other routing attributes, e.g. `[HttpHead]`, `[HttpOptions]`, `[AcceptVerbs]`, or `[Route]` on the method, aren't mapped. Starting with v6.1.2, a warning listing them is logged when the endpoints are built.

### How components are composed

All the components declaring the same HTTP method and the same route template are composed into a single endpoint. Templates are compared once combined with the class [route prefix](#route-prefixes), if any, ignoring casing, a leading `/` or `~/`, and a trailing `/`, since they match the same requests: without a route prefix, `/product/{id:int}`, `Product/{ID:int}/`, and `~/product/{id:int}` are the same route. With a route prefix, a leading `/` or `~/` matters: it makes the template absolute, so it isn't prefixed. In the previous snippets, both handlers contribute to `GET /product/{id:int}`, and `ProductPriceHandler` is also the only handler of `GET /checkout/product/{id:int}`.

> [!WARNING]
> Templates that differ in parameter names, e.g., `/product/{id}` and `/product/{productId}`, aren't composed together. They become two endpoints matching the same requests, and the requests fail with an `AmbiguousMatchException`. Components meant to be composed together must use the same template. Starting with v6.1.2, a warning listing these templates and their components is logged when the endpoints are built.

Templates that differ in parameter constraints, defaults, or optional markers, e.g., `/product/{id:int}` and `/product/{id}`, aren't composed together either. They become two endpoints, and routing picks the more specific one for each request: a `GET /product/1` request runs only the components declaring `/product/{id:int}`, and a `GET /product/abc` request only the components declaring `/product/{id}`. Components meant to be composed together must use the same constraints.

`POST`, `PUT`, `PATCH`, and `DELETE` routes are mapped unless write support is disabled with `options.DisableWriteSupport()`. With write support disabled, requests to write routes get a `404 Not Found`, or a `405 Method Not Allowed` if a `GET` composition handler shares the path. Starting with v6.0.0, a warning listing the write routes that aren't mapped, and the components declaring them, is logged when the endpoints are built: write support is enabled by default, so components declaring write routes while it's disabled are most likely a configuration mistake.

### Route prefixes

_Available starting with v6.0.0_

A `[Route]` attribute on the component class prefixes the templates of its method, following the same rules as [MVC controllers](https://learn.microsoft.com/aspnet/core/mvc/controllers/routing#combining-attribute-routes):

<!-- snippet: routing-class-prefix -->
<a id='snippet-routing-class-prefix'></a>
```cs
[Route("/api/products")]
public class ProductsHandler : ICompositionRequestsHandler
{
    // GET /api/products/{id}
    [HttpGet("{id:int}")]
    // GET /api/products
    [HttpGet]
    // GET /catalog/{id}: absolute, not prefixed
    [HttpGet("/catalog/{id:int}")]
    public Task Handle(HttpRequest request)
    {
        return Task.CompletedTask;
    }
}
```
<sup><a href='/src/Snippets/Routing/RoutingSnippets.cs#L54-L69' title='Snippet source file'>snippet source</a> | <a href='#snippet-routing-class-prefix' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

- A method template starting with `/` or `~/` is absolute: it isn't prefixed.
- An `[Http*]` attribute without a template uses the class template.
- With more than one `[Route]` attribute, each one prefixes each method template.

The combined template is the one components are composed by: in the previous snippet, a handler declaring `[HttpGet("/api/products/{id:int}")]` is composed with `ProductsHandler`. Route prefixes work the same way for contract-less composition handlers, event subscribers, and endpoint scoped view model factories. Tokens such as `[controller]` and `[action]` aren't supported: they're matched as literal text, and a warning listing the templates containing them is logged when the endpoints are built.

## Case sensitivity

Composition endpoints are regular ASP.NET Core endpoints, so requests are matched ignoring case, as for any other endpoint: a `GET /Product/1` request matches the `/product/{id:int}` template.

Components are composed into endpoints the same way: `/Product/{id}` and `/product/{id}` are composed together. Before v6.1.2, templates were compared case-sensitively, and requests to templates differing only in casing failed with an `AmbiguousMatchException`.

### Composition over controllers

With [composition over controllers](composition-over-controllers.md), composition handlers' templates are matched to the controllers' route templates ignoring case by default. To match them case-sensitively, pass `useCaseInsensitiveRouteMatching: false` to `WithCompositionOverControllers()`:

<!-- snippet: routing-case-sensitive-composition-over-controllers -->
<a id='snippet-routing-case-sensitive-composition-over-controllers'></a>
```cs
app.MapControllers()
    .WithCompositionOverControllers(useCaseInsensitiveRouteMatching: false);
app.MapCompositionHandlers();
```
<sup><a href='/src/Snippets/Routing/RoutingSnippets.cs#L46-L50' title='Snippet source file'>snippet source</a> | <a href='#snippet-routing-case-sensitive-composition-over-controllers' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

All the controller endpoints must use the same setting.
