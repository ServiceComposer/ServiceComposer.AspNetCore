# Composition pipeline

This page describes what happens to a request from the moment it reaches a composition endpoint, mapped with `MapCompositionHandlers()`, to the moment the composed response is written. Each step links to the page that covers it in detail.

## Before the composition endpoint

ServiceComposer plugs into ASP.NET Core [endpoint routing](routing.md): composition handlers' routes become endpoints. The middleware registered between `UseRouting()` and `UseEndpoints()` runs before any composition code, as for any other endpoint. For example:

- [Authentication and authorization](authentication-authorization.md) reject requests that don't meet the route's requirements.
- [Output caching](output-caching.md) serves cached responses: a request served from the cache skips all the steps below.

## The composition request

For each request that reaches a composition endpoint:

1. **Request body buffering.** The request body is buffered, so that more than one composition handler can read it.
2. **Model binding.** The models that the route's components declare with the [declarative model binding](model-binding.md#declarative-model-binding) attributes are bound. If binding fails, the request gets a `400 Bad Request` and none of the following steps run. See [binding errors](model-binding.md#binding-errors).
3. **Endpoint filters.** The route's [endpoint filters](endpoint-filters.md) run, and wrap all the following steps. A filter can short-circuit the request by not calling `next`. If a filter sets an error status code, 400 or above, before calling `next`, composition doesn't run.
4. **Request ID.** The request ID is read from the `composed-request-id` request header, or generated if the header isn't there, and added to the response headers. The composition context is created with it.
5. **View model creation.** The view model is created by the route's [endpoint scoped view model factory](view-model-factory.md#endpoint-scoped-view-model-factories), if any, otherwise by the [global view model factory](view-model-factory.md#global-view-model-factories), if any, otherwise as the default `dynamic` view model. A factory returning `null` falls through to the next one. Factories receive the composition context, but they run before the view model is set on the request: events raised from a factory reach handlers that can't access the view model yet.
6. **Request setup.** The view model and the composition context are set on the request. From here on, `request.GetComposedResponseModel()` and `request.GetCompositionContext()` are available.
7. **Subscriptions.** The route's components are created, and the route's [`ICompositionEventsSubscriber` subscribers](events.md#route-based-subscribers) subscribe to events.
8. **Preview handlers.** All the [view model preview handlers](view-model-preview-handlers.md) run, in parallel. They run for every route.
9. **Composition handlers.** All the route's composition handlers run concurrently, each behind its own [composition request filters](composition-filters.md). A filter that doesn't call `next` skips its handler only.
10. **Cleanup.** The event subscriptions are removed.
11. **Response.** The endpoint filters complete, then the response is written:
    - If a composition handler set an [action result](action-results.md), it's executed. Action results require [output formatters](output-formatters-serialization.md).
    - Otherwise, with output formatters enabled, the view model is written by the formatter that matches the request's `Accept` header.
    - Otherwise, the view model is serialized with `System.Text.Json`, using the [casing](response-serialization-casing.md) the request asks for, or the [custom serialization settings](custom-json-response-serialization-settings.md).

## Events

Preview handlers and composition handlers can [raise events](events.md) through the composition context. `RaiseEvent` runs all the handlers of the event in parallel, and completes when all of them have completed. An event reaches:

- The [`ICompositionEventsHandler<T>` handlers](events.md#generic-event-handlers) of the event type, for any route.
- The route's `ICompositionEventsSubscriber` subscribers that subscribed to the event type.

## Errors

If a composition handler throws, the route's components that implement `ICompositionErrorsHandler` are notified with `OnRequestError`, one at a time. Then the exception is rethrown, and ASP.NET Core handles it as for any other endpoint, e.g. with the exception handler middleware. The event subscriptions are removed anyway.

Binding a model with `request.Bind<T>()` throws when binding fails, unless `FailOnBindingErrors` is `false`. If nothing catches the exception and the response hasn't started, the request gets the same `400 Bad Request` as declarative [binding errors](model-binding.md#binding-errors).

## Composition over controllers

With [composition over controllers](composition-over-controllers.md), the controller action runs first, and composition runs as an endpoint filter right after it:

- The composition handlers' models are bound before the controller action runs.
- If the controller action returns an error result, e.g. `NotFound()`, composition doesn't run.
- If the controller action returns a model, it's the view model, and view model factories don't run.
- The rest of the pipeline, from the request ID to the composition handlers, is the same.

## Thread safety

Preview handlers, composition handlers, and event handlers run concurrently, and all of them write to the same view model. See [thread safety](thread-safety.md).
