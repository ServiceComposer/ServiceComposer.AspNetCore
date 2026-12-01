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
    public enum DefaultValuesSort
    {
        Name,
        Date
    }

    public class When_binding_parameters_with_default_values
    {
        [CompositionHandler]
        public class TestCompositionHandler(IHttpContextAccessor httpContextAccessor)
        {
            [HttpGet("/default-values/{id?}")]
            public Task Get(int id = 7, int page = 3, [FromQuery(Name = "q")] string filter = "all", string? category = "none",
                DefaultValuesSort sort = DefaultValuesSort.Date, int? size = 10, decimal ratio = 1.5m)
            {
                var vm = httpContextAccessor.HttpContext!.Request.GetComposedResponseModel();
                vm.Id = id;
                vm.Page = page;
                vm.Filter = filter;
                vm.Category = category;
                vm.Sort = sort.ToString();
                vm.Size = size;
                vm.Ratio = ratio;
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
                    options.RegisterCompositionHandler<TestCompositionHandler>();
                    options.RegisterCompositionHandler<Generated.When_binding_parameters_with_default_values_TestCompositionHandler_Get_int_id_int_page_string_filter_string_category_ServiceComposer_AspNetCore_Tests_CompositionHandlers_DefaultValuesSort_sort_int__size_decimal_ratio>();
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
        public async Task Parameters_get_their_default_value_when_nothing_is_bound()
        {
            await using var factory = CreateFactory();
            var client = factory.CreateClient();

            var response = JObject.Parse(await client.GetStringAsync("/default-values"));

            Assert.Equal(7, response.Value<int>("id"));
            Assert.Equal(3, response.Value<int>("page"));
            Assert.Equal("all", response.Value<string>("filter"));
            Assert.Equal("none", response.Value<string>("category"));
            Assert.Equal("Date", response.Value<string>("sort"));
            Assert.Equal(10, response.Value<int?>("size"));
            Assert.Equal(1.5m, response.Value<decimal>("ratio"));
        }

        [Fact]
        public async Task Nullable_parameters_bound_to_an_empty_value_get_their_default_value()
        {
            await using var factory = CreateFactory();
            var client = factory.CreateClient();

            var response = JObject.Parse(await client.GetStringAsync("/default-values?size="));

            Assert.Equal(10, response.Value<int?>("size"));
        }

        [Fact]
        public async Task Bound_values_take_precedence_over_default_values()
        {
            await using var factory = CreateFactory();
            var client = factory.CreateClient();

            var response = JObject.Parse(await client.GetStringAsync("/default-values/42?page=5&q=x&category=books&sort=Name&size=20&ratio=2.5"));

            Assert.Equal(42, response.Value<int>("id"));
            Assert.Equal(5, response.Value<int>("page"));
            Assert.Equal("x", response.Value<string>("filter"));
            Assert.Equal("books", response.Value<string>("category"));
            Assert.Equal("Name", response.Value<string>("sort"));
            Assert.Equal(20, response.Value<int?>("size"));
            Assert.Equal(2.5m, response.Value<decimal>("ratio"));
        }
    }
}
