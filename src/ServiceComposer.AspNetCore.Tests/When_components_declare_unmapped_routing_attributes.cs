using System.Linq;
using System.Net;
using System.Threading.Tasks;
using MELT;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using ServiceComposer.AspNetCore.Testing;
using Xunit;

namespace ServiceComposer.AspNetCore.Tests
{
    public class When_components_declare_unmapped_routing_attributes : DisposesWebApplicationFactories
    {
        const string WarningFormat = "These routing attributes of composition components aren't mapped, so the components never run for them: {UnmappedAttributes}. " +
                                     "Composition routes are declared with [HttpGet], [HttpPost], [HttpPut], [HttpPatch], or [HttpDelete] attributes with a template, " +
                                     "or without a template and a [Route] attribute on the class.";

        class MethodRouteHandler : ICompositionRequestsHandler
        {
            [Route("/method-route")]
            [HttpGet]
            public Task Handle(HttpRequest request) => Task.CompletedTask;
        }

        class AcceptVerbsHandler : ICompositionRequestsHandler
        {
            [AcceptVerbs("GET", Route = "/accept-verbs")]
            public Task Handle(HttpRequest request) => Task.CompletedTask;
        }

        class HeadHandler : ICompositionRequestsHandler
        {
            [HttpHead("/head")]
            public Task Handle(HttpRequest request) => Task.CompletedTask;
        }

        [Route("/class-route")]
        class ClassRouteHandler : ICompositionRequestsHandler
        {
            [HttpGet]
            public Task Handle(HttpRequest request) => Task.CompletedTask;
        }

        [Fact]
        public async Task A_warning_lists_them()
        {
            // Arrange
            var loggerFactory = TestLoggerFactory.Create();
            var factory = new SelfContainedWebApplicationFactoryWithWebHost<Dummy>
            (
                configureServices: services =>
                {
                    services.AddViewModelComposition(options =>
                    {
                        options.AssemblyScanner.Disable();
                        options.RegisterCompositionHandler<MethodRouteHandler>();
                        options.RegisterCompositionHandler<AcceptVerbsHandler>();
                        options.RegisterCompositionHandler<HeadHandler>();
                        options.RegisterCompositionHandler<ClassRouteHandler>();
                    });
                    services.AddRouting();
                    services.Replace(ServiceDescriptor.Singleton<ILoggerFactory>(loggerFactory));
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers());
                }
            );
            var client = DisposeAfterTest(factory).CreateClient();

            // Act
            var response = await client.GetAsync("/class-route");

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var warning = Assert.Single(loggerFactory.Sink.LogEntries, entry =>
            {
                // Reading the format of request logs throws once the request is disposed
                try { return entry.OriginalFormat == WarningFormat; }
                catch { return false; }
            });
            Assert.Equal(LogLevel.Warning, warning.LogLevel);
            Assert.Equal(
                $"[AcceptVerbs] /accept-verbs ({nameof(AcceptVerbsHandler)}), " +
                $"[HttpGet] without a template ({nameof(MethodRouteHandler)}), " +
                $"[HttpHead] /head ({nameof(HeadHandler)})",
                warning.Properties.Single(p => p.Key == "UnmappedAttributes").Value);
        }
    }
}
