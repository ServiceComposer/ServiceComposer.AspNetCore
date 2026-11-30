# ASP.NET Core on .NET

ServiceComposer leverages the Endpoints support to plug into the request handling pipeline. ServiceComposer can be added to existing or new ASP.NET Core projects or hosted in .NET console applications.

## Supported .NET versions

Starting with version 5.0, ServiceComposer targets .NET 10 only.

## Getting started

New to ServiceComposer and ViewModel Composition? Start with the [getting started guide](getting-started.md).

## ViewModel Composition

> [!NOTE]
> If resources are shared across more than one handler, they must be [thread-safe](thread-safety.md).

### Composition pipeline

The steps a composition request goes through, from model binding to the response, and where each extension point runs, are described in the [composition pipeline](composition-pipeline.md) section.

### Composition handlers

#### Routing

Composition handlers declare the routes they contribute to with the ASP.NET Core HTTP method attributes. For more information, including how routes are matched ignoring case, refer to the [routing](routing.md) section.

#### Contract-less composition handlers

Contract-less composition handlers allow writing composition handlers without implementing a specific interface, using a syntax similar to ASP.NET controller actions. For more information, refer to the [contract-less composition handlers](contract-less-composition-requests-handlers.md) section.

#### Composition over controllers

ServiceComposer can enhance existing MVC web applications by adding composition support to Controllers. For more information, refer to the [composition over controllers](composition-over-controllers.md) section.

### Single item and list composition

Composing a single item only needs composition handlers, while composing a list also needs events. For more information, refer to the [single item and list composition](single-item-and-list-composition.md) section.

### Events handling

When handling composition requests, there are scenarios in which request handlers need to offload some composition concerns to other handlers. That can be done by [publishing events](events.md).

### Strongly typed view models

By default, ServiceComposer uses C# `dynamic` object instances to serve view models to request handlers. It's possible to use [strongly typed view models](view-model-factory.md) by defining view model factories.

### View model preview handlers

View model preview handlers run for every composition request, before the composition handlers, to work on the view model of all the routes. For more information, refer to the [view model preview handlers](view-model-preview-handlers.md) section.

### ASP.Net Model Binding

When handling composition requests, it is possible to leverage ASP.NET Model Binding to bind incoming form data, request bodies, query string parameters, or route data to strongly typed C# models. For more information on model binding, refer to the [Model Binding](model-binding.md) section.

### Custom HTTP status codes

The response status code can be set in composition handlers. For more information, refer to the [custom HTTP status codes](custom-http-status-codes.md) section.

### ASP.Net MVC Action results

MVC Action results support allows composition handlers to set custom response results for specific scenarios, like, for example, handling bad requests or validation errors. For more information on action results, refer to the [MVC Action results](action-results.md) section.

### Serialization

By default, ServiceComposer serializes responses using `System.Text.Json`. The built-in serialization support can be configured to serialize responses using a camel case or pascal case approach on a per-request basis by adding to the request an `Accept-Casing` custom HTTP header. For more information, refer to the [response serialization casing](response-serialization-casing.md) section. Or it's possible to take full control over the [response serialization settings on a case-by-case](custom-json-response-serialization-settings.md) by supplying at configuration time a customization function.

Starting with version 1.9.0, regular MVC Output Formatters can be used to serialize the response model and honor the `Accept` HTTP header set by clients. When using output formatters, the serialization casing is controlled by the formatter configuration and not by ServiceComposer. For more information on using output formatters refers to the [output formatters serialization section](output-formatters-serialization.md).

To write the composed view model in other formats, e.g., rendering a PDF document from it, refer to the [other response formats](response-formats.md) section.

### Authentication and Authorization

By leveraging ASP.NET Core Endpoints, ServiceComposer automatically supports authentication and authorization metadata attributes to express authentication and authorization requirements for routes. For more information, refer to the [Authentication and Authorization](authentication-authorization.md) section.

### Endpoint filters

Endpoint filters allow intercepting all incoming HTTP requests before they reach the composition stage. For more information, refer to the [endpoint filters documentation](endpoint-filters.md).

### Output caching

Composition endpoints support ASP.NET Core output caching, so that responses served from the cache skip composition. For more information, including how to evict cached responses when data changes and notify clients, refer to the [output caching](output-caching.md) section.

### Composition requests filters

Composition request filters allow intercepting the invocation of specific composition handlers. For more information, refer to the [Composition requests filters documentation](composition-filters.md).

### Customizing ViewModel Composition options from dependent assemblies

It's possible to access and [customize ViewModel Composition options](options-customizations.md) at application startup by defining types that implement the `IViewModelCompositionOptionsCustomization` interface.

### Registering composition components

By default, composition components are discovered through assembly scanning. As an alternative, the host can register with a single call the [components providers](registering-components.md) that ServiceComposer generates at compile time for each referenced assembly containing composition components.

## Scatter/Gather

ServiceComposer natively supports scatter/gather scenarios through a fanout approach. For more information, refer to the [Scatter/Gather](scatter-gather.md) section.

## OpenTelemetry

ServiceComposer emits OpenTelemetry traces for ViewModel Composition and Scatter/Gather. For more information, refer to the [OpenTelemetry](open-telemetry.md) section.

## Upgrade guides

[Upgrade guides](upgrade-guides) are available to ease the migration from one version to another.
