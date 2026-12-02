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
    public class When_composition_routes_contain_route_tokens : DisposesWebApplicationFactories
    {
        const string WarningFormat = "These composition route templates contain tokens, such as [controller] or [action], that aren't replaced: {Templates}. " +
                                     "The tokens are matched as literal text. Write the route values in the template instead.";

        class ControllerTokenHandler : ICompositionRequestsHandler
        {
            [HttpGet("/api/[controller]/{id}")]
            public Task Handle(HttpRequest request) => Task.CompletedTask;
        }

        [Route("/api/[action]")]
        class ClassRouteTokenHandler : ICompositionRequestsHandler
        {
            [HttpPost]
            public Task Handle(HttpRequest request) => Task.CompletedTask;
        }

        class EscapedBracketsHandler : ICompositionRequestsHandler
        {
            [HttpGet("/escaped/[[literal]]")]
            public Task Handle(HttpRequest request) => Task.CompletedTask;
        }

        class NoTokensHandler : ICompositionRequestsHandler
        {
            [HttpGet("/no-tokens")]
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
                        options.RegisterCompositionHandler<ControllerTokenHandler>();
                        options.RegisterCompositionHandler<ClassRouteTokenHandler>();
                        options.RegisterCompositionHandler<EscapedBracketsHandler>();
                        options.RegisterCompositionHandler<NoTokensHandler>();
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
            var response = await client.GetAsync("/no-tokens");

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
                $"/api/[action] ({nameof(ClassRouteTokenHandler)}), " +
                $"/api/[controller]/{{id}} ({nameof(ControllerTokenHandler)})",
                warning.Properties.Single(p => p.Key == "Templates").Value);
        }
    }
}
