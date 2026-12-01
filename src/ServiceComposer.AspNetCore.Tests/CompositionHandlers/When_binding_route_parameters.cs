using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using ServiceComposer.AspNetCore.Testing;
using Xunit;

namespace ServiceComposer.AspNetCore.Tests.CompositionHandlers
{
    public class When_binding_route_parameters
    {
        [CompositionHandler]
        public class OptionalHandler(IHttpContextAccessor httpContextAccessor)
        {
            [HttpGet("/optional-route-parameters/{ID:int?}")]
            public Task Get(int id)
            {
                httpContextAccessor.HttpContext!.Request.GetComposedResponseModel().Id = id;
                return Task.CompletedTask;
            }
        }

        [CompositionHandler]
        public class CatchAllHandler(IHttpContextAccessor httpContextAccessor)
        {
            [HttpGet("/catch-all-route-parameters/{**path}")]
            public Task Get(string path)
            {
                httpContextAccessor.HttpContext!.Request.GetComposedResponseModel().Path = path;
                return Task.CompletedTask;
            }
        }

        static SelfContainedWebApplicationFactoryWithWebHost<Dummy> CreateFactory() => new
        (
            configureServices: services =>
            {
                services.AddViewModelComposition(options =>
                {
                    options.AssemblyScanner.Disable();
                    options.RegisterCompositionHandler<OptionalHandler>();
                    options.RegisterCompositionHandler<Generated.When_binding_route_parameters_OptionalHandler_Get_int_id>();
                    options.RegisterCompositionHandler<CatchAllHandler>();
                    options.RegisterCompositionHandler<Generated.When_binding_route_parameters_CatchAllHandler_Get_string_path>();
                });
                services.AddRouting();
                services.AddControllers();
                services.AddHttpContextAccessor();
            },
            configure: app =>
            {
                app.UseRouting();
                app.UseEndpoints(builder => builder.MapCompositionHandlers());
            }
        );

        [Fact]
        public async Task Optional_route_parameters_are_bound_from_the_route()
        {
            await using var factory = CreateFactory();
            var client = factory.CreateClient();

            var response = await client.GetStringAsync("/optional-route-parameters/42");

            Assert.Equal(42, JObject.Parse(response).Value<int>("id"));
        }

        [Fact]
        public async Task Catch_all_route_parameters_are_bound_from_the_route()
        {
            await using var factory = CreateFactory();
            var client = factory.CreateClient();

            var response = await client.GetStringAsync("/catch-all-route-parameters/a/b/c");

            Assert.Equal("a/b/c", JObject.Parse(response).Value<string>("path"));
        }
    }
}
