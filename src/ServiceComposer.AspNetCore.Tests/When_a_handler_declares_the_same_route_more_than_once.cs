using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ServiceComposer.AspNetCore.Testing;
using Xunit;

namespace ServiceComposer.AspNetCore.Tests
{
    // Tests in the same class don't run in parallel: they can share the counter
    public class When_a_handler_declares_the_same_route_more_than_once
    {
        static int invocations;

        class SameRouteTwiceHandler : ICompositionRequestsHandler
        {
            // "/orders" and "orders" are the same route
            [HttpGet("/same-route-twice")]
            [HttpGet("same-route-twice")]
            public Task Handle(HttpRequest request)
            {
                Interlocked.Increment(ref invocations);
                request.GetComposedResponseModel().Invoked = true;
                return Task.CompletedTask;
            }
        }

        [Route("/prefixed-route-twice")]
        class PrefixedRouteTwiceHandler : ICompositionRequestsHandler
        {
            // Both are "/prefixed-route-twice", once combined with the class route prefix
            [HttpGet]
            [HttpGet("/prefixed-route-twice")]
            public Task Handle(HttpRequest request)
            {
                Interlocked.Increment(ref invocations);
                request.GetComposedResponseModel().Invoked = true;
                return Task.CompletedTask;
            }
        }

        [Fact]
        public Task The_handler_is_invoked_once_per_request() =>
            AssertInvokedOnce<SameRouteTwiceHandler>("/same-route-twice");

        [Fact]
        public Task The_handler_is_invoked_once_per_request_when_the_routes_are_the_same_once_prefixed() =>
            AssertInvokedOnce<PrefixedRouteTwiceHandler>("/prefixed-route-twice");

        static async Task AssertInvokedOnce<THandler>(string url)
            where THandler : ICompositionRequestsHandler
        {
            // Arrange
            await using var factory = new SelfContainedWebApplicationFactoryWithWebHost<Dummy>
            (
                configureServices: services =>
                {
                    services.AddViewModelComposition(options =>
                    {
                        options.AssemblyScanner.Disable();
                        options.RegisterCompositionHandler<THandler>();
                    });
                    services.AddRouting();
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers());
                }
            );
            var client = factory.CreateClient();
            invocations = 0;

            // Act
            var response = await client.GetAsync(url);

            // Assert
            Assert.True(response.IsSuccessStatusCode);
            Assert.Equal(1, invocations);
        }
    }
}
