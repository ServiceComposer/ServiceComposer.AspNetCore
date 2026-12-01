using System.Linq;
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
    public class When_templates_differ_only_in_parameter_names : DisposesWebApplicationFactories
    {
        const string WarningFormat = "The {HttpMethods} templates {Templates} differ only in parameter names, so they match the same requests, " +
                                     "and the requests fail with an AmbiguousMatchException. Use the same parameter names in {Components} to compose them into one route.";

        class IdHandler : ICompositionRequestsHandler
        {
            [HttpGet("/orders/{id:int}")]
            public Task Handle(HttpRequest request) => Task.CompletedTask;
        }

        class OrderIdHandler : ICompositionRequestsHandler
        {
            [HttpGet("/orders/{orderId:int}")]
            public Task Handle(HttpRequest request) => Task.CompletedTask;
        }

        class OtherOrderIdHandler : ICompositionRequestsHandler
        {
            [HttpGet("/Orders/{OrderId:int}/")]
            public Task Handle(HttpRequest request) => Task.CompletedTask;
        }

        class DifferentConstraintHandler : ICompositionRequestsHandler
        {
            [HttpGet("/orders/{name:alpha}")]
            public Task Handle(HttpRequest request) => Task.CompletedTask;
        }

        [Fact]
        public async Task A_warning_names_the_templates_and_their_components()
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
                        options.RegisterCompositionHandler<IdHandler>();
                        options.RegisterCompositionHandler<OrderIdHandler>();
                        options.RegisterCompositionHandler<OtherOrderIdHandler>();
                        options.RegisterCompositionHandler<DifferentConstraintHandler>();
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
            await client.GetAsync("/orders/abc");

            // Assert
            var warning = Assert.Single(loggerFactory.Sink.LogEntries, entry =>
            {
                // Reading the format of request logs throws once the request is disposed
                try { return entry.OriginalFormat == WarningFormat; }
                catch { return false; }
            });
            Assert.Equal(LogLevel.Warning, warning.LogLevel);
            Assert.Equal("GET", warning.Properties.Single(p => p.Key == "HttpMethods").Value);
            Assert.Equal("/orders/{id:int}, /orders/{orderId:int}", warning.Properties.Single(p => p.Key == "Templates").Value);
            Assert.Equal($"{nameof(IdHandler)}, {nameof(OrderIdHandler)}, {nameof(OtherOrderIdHandler)}",
                warning.Properties.Single(p => p.Key == "Components").Value);
        }
    }
}
