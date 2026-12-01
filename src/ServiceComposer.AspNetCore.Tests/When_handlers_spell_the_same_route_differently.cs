using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using ServiceComposer.AspNetCore.Testing;
using Xunit;

namespace ServiceComposer.AspNetCore.Tests
{
    public class When_handlers_spell_the_same_route_differently
    {
        class LowerCaseHandler : ICompositionRequestsHandler
        {
            [HttpGet("/casing/{id}")]
            public Task Handle(HttpRequest request)
            {
                request.GetComposedResponseModel().First = request.RouteValues["id"];
                return Task.CompletedTask;
            }
        }

        class UpperCaseHandler : ICompositionRequestsHandler
        {
            [HttpGet("/Casing/{ID}")]
            public Task Handle(HttpRequest request)
            {
                request.GetComposedResponseModel().Second = request.RouteValues["ID"];
                return Task.CompletedTask;
            }
        }

        class WithoutTrailingSlashHandler : ICompositionRequestsHandler
        {
            [HttpGet("/trailing-slash/{id}")]
            public Task Handle(HttpRequest request)
            {
                request.GetComposedResponseModel().First = request.RouteValues["id"];
                return Task.CompletedTask;
            }
        }

        class WithTrailingSlashHandler : ICompositionRequestsHandler
        {
            [HttpGet("/trailing-slash/{id}/")]
            public Task Handle(HttpRequest request)
            {
                request.GetComposedResponseModel().Second = request.RouteValues["id"];
                return Task.CompletedTask;
            }
        }

        [Route("/class-route")]
        class ClassRouteHandler : ICompositionRequestsHandler
        {
            [HttpGet]
            public Task Handle(HttpRequest request)
            {
                request.GetComposedResponseModel().First = "class-route";
                return Task.CompletedTask;
            }
        }

        [Route("/Class-Route/")]
        class ClassRouteWithTrailingSlashHandler : ICompositionRequestsHandler
        {
            [HttpGet("")]
            public Task Handle(HttpRequest request)
            {
                request.GetComposedResponseModel().Second = "class-route";
                return Task.CompletedTask;
            }
        }

        [Route("/Prefixed/")]
        class ClassPrefixHandler : ICompositionRequestsHandler
        {
            // /Prefixed/{ID}
            [HttpGet("{ID}")]
            public Task Handle(HttpRequest request)
            {
                request.GetComposedResponseModel().First = request.RouteValues["ID"];
                return Task.CompletedTask;
            }
        }

        class AbsoluteTemplateHandler : ICompositionRequestsHandler
        {
            [HttpGet("/prefixed/{id}")]
            public Task Handle(HttpRequest request)
            {
                request.GetComposedResponseModel().Second = request.RouteValues["id"];
                return Task.CompletedTask;
            }
        }

        [Fact]
        public Task Handlers_differing_in_casing_compose_the_same_route() =>
            AssertComposed<LowerCaseHandler, UpperCaseHandler>("/casing/1", "1");

        [Fact]
        public Task Handlers_differing_in_a_trailing_slash_compose_the_same_route() =>
            AssertComposed<WithoutTrailingSlashHandler, WithTrailingSlashHandler>("/trailing-slash/1", "1");

        [Fact]
        public Task Handlers_with_class_routes_differing_in_casing_and_a_trailing_slash_compose_the_same_route() =>
            AssertComposed<ClassRouteHandler, ClassRouteWithTrailingSlashHandler>("/class-route", "class-route");

        [Fact]
        public Task A_handler_with_a_class_prefix_and_a_handler_with_an_absolute_template_differing_in_casing_compose_the_same_route() =>
            AssertComposed<ClassPrefixHandler, AbsoluteTemplateHandler>("/prefixed/1", "1");

        static async Task AssertComposed<THandler1, THandler2>(string url, string expectedValue)
            where THandler1 : ICompositionRequestsHandler
            where THandler2 : ICompositionRequestsHandler
        {
            // Arrange
            await using var factory = new SelfContainedWebApplicationFactoryWithWebHost<Dummy>
            (
                configureServices: services =>
                {
                    services.AddViewModelComposition(options =>
                    {
                        options.AssemblyScanner.Disable();
                        options.RegisterCompositionHandler<THandler1>();
                        options.RegisterCompositionHandler<THandler2>();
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

            // Act
            var response = await client.GetAsync(url);

            // Assert
            Assert.True(response.IsSuccessStatusCode);

            var responseObj = JObject.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(expectedValue, responseObj.SelectToken("first")?.Value<string>());
            Assert.Equal(expectedValue, responseObj.SelectToken("second")?.Value<string>());
        }
    }
}
