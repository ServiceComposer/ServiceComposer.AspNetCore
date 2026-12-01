#nullable enable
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
    public class When_binding_string_parameters
    {
        [CompositionHandler]
        public class TestCompositionHandler(IHttpContextAccessor httpContextAccessor)
        {
            [HttpGet("/string-parameters")]
            public Task Get(string category, string? tag)
            {
                var vm = httpContextAccessor.HttpContext!.Request.GetComposedResponseModel();
                vm.Category = category;
                vm.Tag = tag;
                return Task.CompletedTask;
            }
        }

        [Fact]
        public async Task Strings_without_attributes_are_bound_from_the_query_string()
        {
            await using var factory = new SelfContainedWebApplicationFactoryWithWebHost<Dummy>
            (
                configureServices: services =>
                {
                    services.AddViewModelComposition(options =>
                    {
                        options.AssemblyScanner.Disable();
                        options.RegisterCompositionHandler<TestCompositionHandler>();
                        options.RegisterCompositionHandler<Generated.When_binding_string_parameters_TestCompositionHandler_Get_string_category_string_tag>();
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
            var client = factory.CreateClient();

            var response = JObject.Parse(await client.GetStringAsync("/string-parameters?category=books&tag=new"));

            Assert.Equal("books", response.Value<string>("category"));
            Assert.Equal("new", response.Value<string>("tag"));
        }
    }
}
