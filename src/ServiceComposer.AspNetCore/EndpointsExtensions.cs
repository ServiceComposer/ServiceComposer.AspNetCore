using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ServiceComposer.AspNetCore
{
    public static partial class EndpointsExtensions
    {
        public static CompositionEndpointConventionBuilder MapCompositionHandlers(this IEndpointRouteBuilder endpoints)
        {
            if (endpoints == null)
            {
                throw new ArgumentNullException(nameof(endpoints));
            }

            var options = endpoints.ServiceProvider.GetRequiredService<ViewModelCompositionOptions>();
            options.ResponseSerialization.ValidateConfiguration(endpoints.ServiceProvider
                .GetRequiredService<ILogger<ResponseSerializationOptions>>());
            if (options.ResponseSerialization.UseOutputFormatters)
            {
                OutputFormattersServices.EnsureRegistered(endpoints.ServiceProvider,
                    $"{nameof(ViewModelCompositionOptions.ResponseSerialization)}.{nameof(ResponseSerializationOptions.UseOutputFormatters)}");
            }

            var compositionMetadataRegistry =
                endpoints.ServiceProvider.GetRequiredService<CompositionMetadataRegistry>();

            var logger = endpoints.ServiceProvider.GetService<ILoggerFactory>()?.CreateLogger(typeof(EndpointsExtensions)) ?? NullLogger.Instance;
            var applicationServices = endpoints.ServiceProvider;

            logger.LogDebug("{ComponentCount} composition component(s) registered.", compositionMetadataRegistry.Components.Count);

            var dataSource = endpoints.DataSources.OfType<CompositionEndpointDataSource>().FirstOrDefault();
            if (dataSource == null)
            {
                dataSource = new CompositionEndpointDataSource();
                endpoints.DataSources.Add(dataSource);
            }

            endpoints.ServiceProvider.GetService<CompositionEndpointDataSources>()?.Add(dataSource);

            var dataSources = endpoints.DataSources;
            var compositionOverControllersRoutes =
                endpoints.ServiceProvider.GetRequiredService<CompositionOverControllersRoutes>();
            dataSource.AddDeferredMapping(() =>
            {
                // Finding the controller endpoints that opted in to composition over
                // controllers builds them: it must happen after all conventions are added
                var compositionOverControllersOptions =
                    ResolveCompositionOverControllersOptions(dataSources);

                // Composed routes are per application: a static registry would be
                // shared by every host in the process, e.g. tests running in parallel
                var compositionOverControllerGetComponents = new Dictionary<string, (Type ComponentType, IList<object> Metadata)[]>();
                var compositionOverControllerPostComponents = new Dictionary<string, (Type ComponentType, IList<object> Metadata)[]>();
                if (compositionOverControllersOptions.IsEnabled)
                {
                    compositionOverControllersRoutes.Initialize(compositionOverControllersOptions.UseCaseInsensitiveRouteMatching);
                    compositionOverControllersRoutes.AddComponentsSource("get", compositionOverControllerGetComponents);
                    compositionOverControllersRoutes.AddComponentsSource("post", compositionOverControllerPostComponents);
                }

                WarnAboutUnmappedRoutingAttributes(compositionMetadataRegistry, logger);
                WarnAboutRouteTokens(compositionMetadataRegistry, logger);

                MapGetComponents(
                    compositionMetadataRegistry,
                    dataSources,
                    dataSource,
                    compositionOverControllerGetComponents,
                    compositionOverControllersOptions,
                    options.ResponseSerialization.ExplicitResponseCasing,
                    options.ResponseSerialization.UseOutputFormatters,
                    logger,
                    applicationServices);
                if (options.IsWriteSupportEnabled)
                {
                    MapPostComponents(
                        compositionMetadataRegistry,
                        dataSources,
                        dataSource,
                        compositionOverControllerPostComponents,
                        compositionOverControllersOptions,
                        options.ResponseSerialization.ExplicitResponseCasing,
                        options.ResponseSerialization.UseOutputFormatters,
                        logger,
                        applicationServices);
                    MapPutComponents(
                        compositionMetadataRegistry,
                        dataSource,
                        compositionOverControllersOptions,
                        options.ResponseSerialization.ExplicitResponseCasing,
                        options.ResponseSerialization.UseOutputFormatters,
                        logger,
                        applicationServices);
                    MapPatchComponents(
                        compositionMetadataRegistry,
                        dataSource,
                        compositionOverControllersOptions,
                        options.ResponseSerialization.ExplicitResponseCasing,
                        options.ResponseSerialization.UseOutputFormatters,
                        logger,
                        applicationServices);
                    MapDeleteComponents(
                        compositionMetadataRegistry,
                        dataSource,
                        compositionOverControllersOptions,
                        options.ResponseSerialization.ExplicitResponseCasing,
                        options.ResponseSerialization.UseOutputFormatters,
                        logger,
                        applicationServices);
                }
                else
                {
                    WarnAboutUnmappedWriteRoutes(compositionMetadataRegistry, logger);
                }
            });

            return new CompositionEndpointConventionBuilder(dataSource);
        }

        // Only [HttpGet], [HttpPost], [HttpPut], [HttpPatch], and [HttpDelete] attributes with a template,
        // possibly from a class [Route] attribute, are mapped: without this, components declaring
        // other routing attributes, e.g. [HttpHead] or a method [Route], silently never run for them.
        static void WarnAboutUnmappedRoutingAttributes(CompositionMetadataRegistry compositionMetadataRegistry, ILogger logger)
        {
            var unmappedAttributes = compositionMetadataRegistry.Components
                .SelectMany(component => component.Value
                    .OfType<IActionHttpMethodProvider>()
                    .Where(attribute => attribute is not (HttpGetAttribute or HttpPostAttribute or HttpPutAttribute or HttpPatchAttribute or HttpDeleteAttribute)
                                        || ((IRouteTemplateProvider)attribute).Template == null)
                    .Select(attribute => $"[{attribute.GetType().Name.Replace("Attribute", "")}] " +
                                         $"{(attribute is IRouteTemplateProvider { Template: { } template } ? "/" + RouteTemplates.Normalize(template) : "without a template")} " +
                                         $"({component.Key.Name})"))
                .Distinct()
                .OrderBy(attribute => attribute, StringComparer.Ordinal)
                .ToArray();

            if (unmappedAttributes.Length == 0)
            {
                return;
            }

            logger.LogWarning("These routing attributes of composition components aren't mapped, so the components never run for them: {UnmappedAttributes}. " +
                              "Composition routes are declared with [HttpGet], [HttpPost], [HttpPut], [HttpPatch], or [HttpDelete] attributes with a template, " +
                              "or without a template and a [Route] attribute on the class.",
                string.Join(", ", unmappedAttributes));
        }

        // Route tokens, e.g. [controller] or [action], are replaced only for MVC controllers:
        // in composition routes they stay literal text, so the route matches only requests containing it.
        // "[[" and "]]" are the escaped brackets, and aren't tokens.
        static readonly Regex RouteToken = new(@"(?<!\[)\[(?!\[)[^\[\]]+\](?!\])", RegexOptions.CultureInvariant);

        static void WarnAboutRouteTokens(CompositionMetadataRegistry compositionMetadataRegistry, ILogger logger)
        {
            var templatesWithTokens = compositionMetadataRegistry.Components
                .SelectMany(component => component.Value
                    .OfType<HttpMethodAttribute>()
                    .Select(attribute => RouteTemplates.Normalize(attribute.Template))
                    .Where(template => template != null && RouteToken.IsMatch(template))
                    .Select(template => $"/{template} ({component.Key.Name})"))
                .Distinct()
                .OrderBy(template => template, StringComparer.Ordinal)
                .ToArray();

            if (templatesWithTokens.Length == 0)
            {
                return;
            }

            logger.LogWarning("These composition route templates contain tokens, such as [controller] or [action], that aren't replaced: {Templates}. " +
                              "The tokens are matched as literal text. Write the route values in the template instead.",
                string.Join(", ", templatesWithTokens));
        }

        // Write support is enabled by default, so components declaring write routes while it's
        // disabled are most likely a configuration mistake: without this, their routes silently
        // get a 404, or a 405 if a GET composition handler shares the path.
        static void WarnAboutUnmappedWriteRoutes(CompositionMetadataRegistry compositionMetadataRegistry, ILogger logger)
        {
            var writeComponents = compositionMetadataRegistry.Components
                .Select(component => (Type: component.Key, Attributes: component.Value
                    .OfType<HttpMethodAttribute>()
                    .Where(attribute => attribute is HttpPostAttribute or HttpPutAttribute or HttpPatchAttribute or HttpDeleteAttribute)
                    .ToArray()))
                .Where(component => component.Attributes.Length > 0)
                .ToArray();

            if (writeComponents.Length == 0)
            {
                return;
            }

            var unmappedWriteRoutes = writeComponents
                .SelectMany(component => component.Attributes.SelectMany(attribute => attribute.HttpMethods.Select(method =>
                    $"{method} /{RouteTemplates.Normalize(attribute.Template)} ({component.Type.Name})")))
                .Distinct()
                .OrderBy(route => route, StringComparer.Ordinal);

            logger.LogWarning("Write support is disabled, so the write routes of {ComponentCount} composition component(s) aren't mapped, " +
                              "and requests to them get a 404, or a 405 if a GET composition handler shares the path: {UnmappedWriteRoutes}. " +
                              "Remove options.DisableWriteSupport(), or the components declaring them.",
                writeComponents.Length,
                string.Join(", ", unmappedWriteRoutes));
        }

        static void MapGetComponents(CompositionMetadataRegistry compositionMetadataRegistry,
            ICollection<EndpointDataSource> dataSources,
            CompositionEndpointDataSource compositionDataSource,
            Dictionary<string, (Type ComponentType, IList<object> Metadata)[]> compositionOverControllerGetComponents,
            CompositionOverControllersOptions compositionOverControllersOptions, ResponseCasing? defaultCasing,
            bool useOutputFormatters,
            ILogger logger,
            IServiceProvider applicationServices)
        {
            var componentsGroupedByTemplate = SelectComponentsGroupedByTemplate<HttpGetAttribute>(
                compositionMetadataRegistry, compositionOverControllersOptions.UseCaseInsensitiveRouteMatching, logger);

            foreach (var componentsGroup in componentsGroupedByTemplate)
            {
                if (compositionOverControllersOptions.IsEnabled && ThereIsAlreadyAnEndpointForTheSameRoute(
                    componentsGroup, HttpMethods.Get, dataSources,
                    compositionOverControllersOptions.UseCaseInsensitiveRouteMatching, out var existingEndpoint)
                    && CompositionOverControllersOptions.CanComposeOver(existingEndpoint))
                {
                    EnsureComponentsMetadataIsApplied(componentsGroup, HttpMethods.Get, existingEndpoint);
                    logger.LogDebug("{ComponentCount} composition component(s) registered to compose over the controller at GET {Template}.",
                        componentsGroup.Count(), componentsGroup.Key);
                    compositionOverControllerGetComponents[componentsGroup.Key] = ExtractComponentsWithMetadata(componentsGroup);
                }
                else
                {
                    var builder = CreateCompositionEndpointBuilder(componentsGroup,
                        new HttpMethodMetadata(new[] {HttpMethods.Get}), defaultCasing, useOutputFormatters, logger, applicationServices);
                    compositionDataSource.AddEndpointBuilder(builder);
                }
            }
        }

        static void MapPostComponents(CompositionMetadataRegistry compositionMetadataRegistry,
            ICollection<EndpointDataSource> dataSources,
            CompositionEndpointDataSource compositionDataSource,
            Dictionary<string, (Type ComponentType, IList<object> Metadata)[]> compositionOverControllerPostComponents,
            CompositionOverControllersOptions compositionOverControllersOptions, ResponseCasing? defaultCasing,
            bool useOutputFormatters,
            ILogger logger,
            IServiceProvider applicationServices)
        {
            var componentsGroupedByTemplate = SelectComponentsGroupedByTemplate<HttpPostAttribute>(
                compositionMetadataRegistry, compositionOverControllersOptions.UseCaseInsensitiveRouteMatching, logger);

            foreach (var componentsGroup in componentsGroupedByTemplate)
            {
                if (compositionOverControllersOptions.IsEnabled && ThereIsAlreadyAnEndpointForTheSameRoute(
                    componentsGroup, HttpMethods.Post, dataSources,
                    compositionOverControllersOptions.UseCaseInsensitiveRouteMatching, out var existingEndpoint)
                    && CompositionOverControllersOptions.CanComposeOver(existingEndpoint))
                {
                    EnsureComponentsMetadataIsApplied(componentsGroup, HttpMethods.Post, existingEndpoint);
                    logger.LogDebug("{ComponentCount} composition component(s) registered to compose over the controller at POST {Template}.",
                        componentsGroup.Count(), componentsGroup.Key);
                    compositionOverControllerPostComponents[componentsGroup.Key] = ExtractComponentsWithMetadata(componentsGroup);
                }
                else
                {
                    var builder = CreateCompositionEndpointBuilder(componentsGroup,
                        new HttpMethodMetadata(new[] {HttpMethods.Post}), defaultCasing, useOutputFormatters, logger, applicationServices);
                    compositionDataSource.AddEndpointBuilder(builder);
                }
            }
        }

        static void MapPatchComponents(CompositionMetadataRegistry compositionMetadataRegistry,
            CompositionEndpointDataSource compositionDataSource,
            CompositionOverControllersOptions compositionOverControllersOptions, ResponseCasing? defaultCasing,
            bool useOutputFormatters,
            ILogger logger,
            IServiceProvider applicationServices)
        {
            var componentsGroupedByTemplate = SelectComponentsGroupedByTemplate<HttpPatchAttribute>(
                compositionMetadataRegistry, compositionOverControllersOptions.UseCaseInsensitiveRouteMatching, logger);

            foreach (var componentsGroup in componentsGroupedByTemplate)
            {
                var builder = CreateCompositionEndpointBuilder(componentsGroup,
                    new HttpMethodMetadata(new[] {HttpMethods.Patch}), defaultCasing, useOutputFormatters, logger, applicationServices);

                compositionDataSource.AddEndpointBuilder(builder);
            }
        }

        static void MapPutComponents(CompositionMetadataRegistry compositionMetadataRegistry,
            CompositionEndpointDataSource compositionDataSource,
            CompositionOverControllersOptions compositionOverControllersOptions, ResponseCasing? defaultCasing,
            bool useOutputFormatters,
            ILogger logger,
            IServiceProvider applicationServices)
        {
            var componentsGroupedByTemplate = SelectComponentsGroupedByTemplate<HttpPutAttribute>(
                compositionMetadataRegistry, compositionOverControllersOptions.UseCaseInsensitiveRouteMatching, logger);

            foreach (var componentsGroup in componentsGroupedByTemplate)
            {
                var builder = CreateCompositionEndpointBuilder(componentsGroup,
                    new HttpMethodMetadata(new[] {HttpMethods.Put}), defaultCasing, useOutputFormatters, logger, applicationServices);

                compositionDataSource.AddEndpointBuilder(builder);
            }
        }

        static void MapDeleteComponents(CompositionMetadataRegistry compositionMetadataRegistry,
            CompositionEndpointDataSource compositionDataSource,
            CompositionOverControllersOptions compositionOverControllersOptions, ResponseCasing? defaultCasing,
            bool useOutputFormatters,
            ILogger logger,
            IServiceProvider applicationServices)
        {
            var componentsGroupedByTemplate = SelectComponentsGroupedByTemplate<HttpDeleteAttribute>(
                compositionMetadataRegistry, compositionOverControllersOptions.UseCaseInsensitiveRouteMatching, logger);

            foreach (var componentsGroup in componentsGroupedByTemplate)
            {
                var builder = CreateCompositionEndpointBuilder(componentsGroup,
                    new HttpMethodMetadata(new[] {HttpMethods.Delete}), defaultCasing, useOutputFormatters, logger, applicationServices);

                compositionDataSource.AddEndpointBuilder(builder);
            }
        }

        // Finds the endpoint, e.g. a controller action, already mapped for the same template and
        // HTTP method, in any endpoint data source but the composition ones.
        static bool ThereIsAlreadyAnEndpointForTheSameRoute(
            IGrouping<string, (Type ComponentType, IReadOnlyList<object> Metadata, string Template)> componentsGroup,
            string httpMethod,
            ICollection<EndpointDataSource> dataSources,
            bool useCaseInsensitiveRouteMatching, [NotNullWhen(true)] out Endpoint? endpoint)
        {
            endpoint = dataSources
                .Where(dataSource => dataSource is not CompositionEndpointDataSource)
                .SelectMany(dataSource => dataSource.Endpoints)
                .OfType<RouteEndpoint>()
                .FirstOrDefault(e =>
                {
                    if (!TemplateMatches(e.RoutePattern, componentsGroup.Key, useCaseInsensitiveRouteMatching))
                    {
                        return false;
                    }

                    // Endpoints without HTTP method metadata accept any method
                    var methods = e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
                    return methods == null || methods.Count == 0
                        || methods.Contains(httpMethod, StringComparer.OrdinalIgnoreCase);
                });

            return endpoint != null;
        }

        static bool TemplateMatches(RoutePattern routePattern, string template, bool useCaseInsensitiveRouteMatching)
        {
            var rawTemplate = useCaseInsensitiveRouteMatching
                ? routePattern.RawText?.ToLowerInvariant()
                : routePattern.RawText;
            return rawTemplate == template;
        }

        // WithCompositionOverControllers() adds the components' metadata to the controller endpoint
        // when it's built. If it didn't, e.g. because the templates were matched differently, the
        // components' authorization requirements wouldn't be enforced: fail instead.
        static void EnsureComponentsMetadataIsApplied(
            IGrouping<string, (Type ComponentType, IReadOnlyList<object> Metadata, string Template)> componentsGroup,
            string httpMethod,
            Endpoint controllerEndpoint)
        {
            var appliedComponents = controllerEndpoint.Metadata
                .OfType<CompositionEndpointComponents>()
                .SelectMany(components => components.Components)
                .Select(component => component.ComponentType)
                .ToHashSet();
            var missingComponents = componentsGroup
                .Select(component => component.ComponentType)
                .Where(componentType => !appliedComponents.Contains(componentType))
                .Select(componentType => componentType.Name)
                .ToArray();
            if (missingComponents.Length > 0)
            {
                throw new InvalidOperationException(
                    $"The metadata of {string.Join(", ", missingComponents)}, composing over the controller endpoint " +
                    $"{controllerEndpoint.DisplayName} at {httpMethod} /{componentsGroup.Key}, couldn't be applied to the controller endpoint, " +
                    "so their authorization requirements wouldn't be enforced.");
            }
        }

        static (Type ComponentType, IList<object> Metadata)[] ExtractComponentsWithMetadata(
            IGrouping<string, (Type ComponentType, IReadOnlyList<object> Metadata, string Template)> componentsGroup)
        {
            return componentsGroup
                .Select(c => (c.ComponentType, (IList<object>)c.Metadata.ToArray()))
                .ToArray();
        }

        static CompositionEndpointBuilder CreateCompositionEndpointBuilder(
            IGrouping<string, (Type ComponentType, IReadOnlyList<object> Metadata, string Template)> componentsGroup,
            HttpMethodMetadata methodMetadata,
            ResponseCasing? defaultCasing,
            bool useOutputFormatters,
            ILogger logger,
            IServiceProvider applicationServices)
        {
            var builder = new CompositionEndpointBuilder(
                RoutePatternFactory.Parse(componentsGroup.Key),
                componentsGroup.Select(component => component.ComponentType).ToArray(),
                0,
                defaultCasing,
                useOutputFormatters)
            {
                DisplayName = componentsGroup.Key,
                ApplicationServices = applicationServices,
            };
            builder.Metadata.Add(methodMetadata);

            builder.Metadata.Add(new CompositionEndpointComponents(
                componentsGroup.Select(component => CompositionComponent.From(component.ComponentType)).ToArray()));

            // builds a list of metadata for each component in this endpoint
            foreach (var component in componentsGroup)
            {
                builder.ComponentsMetadata.Add((component.ComponentType, component.Metadata.ToArray()));
            }
            
            // Authorization skips the whole endpoint if it has any IAllowAnonymous metadata, so a
            // component allowing anonymous requests would disable the others' authorization. The most
            // restrictive requirements apply instead: IAllowAnonymous is left out if any component
            // requires authorization.
            var componentsRequiringAuthorization = builder.ComponentsMetadata
                .Where(cm => cm.Metadata.OfType<IAuthorizeData>().Any() && !cm.Metadata.OfType<IAllowAnonymous>().Any())
                .Select(cm => cm.ComponentType.Name)
                .ToArray();
            var anyComponentRequiresAuthorization = componentsRequiringAuthorization.Length > 0;
            if (anyComponentRequiresAuthorization)
            {
                var componentsAllowingAnonymous = builder.ComponentsMetadata
                    .Where(cm => cm.Metadata.OfType<IAllowAnonymous>().Any())
                    .Select(cm => cm.ComponentType.Name)
                    .ToArray();
                if (componentsAllowingAnonymous.Length > 0)
                {
                    logger.LogWarning("[AllowAnonymous] on {ComponentsAllowingAnonymous} is ignored for {HttpMethods} {Template}, " +
                                       "since authorization is required by {ComponentsRequiringAuthorization}: the most restrictive requirements apply to the route.",
                        string.Join(", ", componentsAllowingAnonymous),
                        string.Join(", ", methodMetadata.HttpMethods),
                        componentsGroup.Key,
                        string.Join(", ", componentsRequiringAuthorization));
                }
            }

            // flattens the metadata
            foreach (var metadata in builder.ComponentsMetadata.SelectMany(cm=>cm.Metadata))
            {
                if (anyComponentRequiresAuthorization && metadata is IAllowAnonymous)
                {
                    continue;
                }

                builder.Metadata.Add(metadata);
            }

            return builder;
        }

        static IEnumerable<IGrouping<string, (Type ComponentType, IReadOnlyList<object> Metadata, string Template)>>
            SelectComponentsGroupedByTemplate<TAttribute>(
                CompositionMetadataRegistry compositionMetadataRegistry, bool useCaseInsensitiveRouteMatching, ILogger logger)
            where TAttribute : HttpMethodAttribute
        {
            var getComponentsGroupedByTemplate = compositionMetadataRegistry.Components
                .SelectMany<KeyValuePair<Type, IReadOnlyList<object>>, (Type ComponentType, IReadOnlyList<object> Metadata, string Template)>(component =>
                {
                    var componentsAndTemplate = component.Value.OfType<TAttribute>()
                        .Select(a =>
                        {
                            var template = RouteTemplates.Normalize(a.Template);
                            return (component.Key, component.Value, Template: useCaseInsensitiveRouteMatching
                                ? template?.ToLowerInvariant()
                                : template);
                        })
                        .Where(c => c.Template != null)
                        .Select(c => (c.Key, c.Value, c.Template!))
                        // A component with more than one attribute for the same route,
                        // e.g. [HttpGet("/orders")] and [HttpGet("orders")], is added to the route once:
                        // otherwise it would be invoked once per attribute
                        .DistinctBy(c => c.Item3, RouteTemplates.SameRoute)
                        .ToArray();

                    return componentsAndTemplate;
                })
                // Templates matching the same requests are one route, see RouteTemplates.SameRoute.
                // Each would otherwise be an endpoint, and requests would fail with an AmbiguousMatchException
                .GroupBy(component => component.Template, RouteTemplates.SameRoute)
                .Where(componentsGroup => HasCompositionHandlers<TAttribute>(componentsGroup, logger))
                .ToArray();

            WarnAboutTemplatesDifferingOnlyInParameterNames<TAttribute>(getComponentsGroupedByTemplate, logger);

            return getComponentsGroupedByTemplate;
        }

        // Templates differing only in parameter names match the same requests, but each becomes its own
        // endpoint: requests matching them fail with an AmbiguousMatchException.
        static void WarnAboutTemplatesDifferingOnlyInParameterNames<TAttribute>(
            IGrouping<string, (Type ComponentType, IReadOnlyList<object> Metadata, string Template)>[] componentsGroups,
            ILogger logger)
            where TAttribute : HttpMethodAttribute
        {
            var groupsMatchingTheSameRequests = componentsGroups
                .GroupBy(componentsGroup => componentsGroup.Key, RouteTemplates.SameRouteIgnoringParameterNames)
                .Where(groups => groups.Count() > 1);
            foreach (var groups in groupsMatchingTheSameRequests)
            {
                var httpMethods = groups.First().First().Metadata.OfType<TAttribute>().First().HttpMethods;
                logger.LogWarning("The {HttpMethods} templates {Templates} differ only in parameter names, so they match the same requests, " +
                                  "and the requests fail with an AmbiguousMatchException. Use the same parameter names in {Components} to compose them into one route.",
                    string.Join(", ", httpMethods),
                    string.Join(", ", groups.Select(componentsGroup => "/" + componentsGroup.Key)),
                    string.Join(", ", groups.SelectMany(componentsGroup => componentsGroup.Select(component => component.ComponentType.Name)).Distinct()));
            }
        }

        // A route whose components are only event subscribers or view model factories has nothing
        // to compose: mapping it would make its requests run the composition only to return a 404,
        // and, when composing over a controller, replace the controller response with a 404.
        static bool HasCompositionHandlers<TAttribute>(
            IGrouping<string, (Type ComponentType, IReadOnlyList<object> Metadata, string Template)> componentsGroup,
            ILogger logger)
            where TAttribute : HttpMethodAttribute
        {
            if (componentsGroup.Any(component => typeof(ICompositionRequestsHandler).IsAssignableFrom(component.ComponentType)))
            {
                return true;
            }

            var httpMethods = componentsGroup.First().Metadata.OfType<TAttribute>().First().HttpMethods;
            logger.LogWarning("No composition handler is registered for {HttpMethods} /{Template}, so the route isn't mapped, " +
                               "and these components never run for it: {Components}. Check the template for typos, or add a composition handler for the route.",
                string.Join(", ", httpMethods),
                componentsGroup.Key,
                string.Join(", ", componentsGroup.Select(component => component.ComponentType.Name).Distinct()));

            return false;
        }
    }
}