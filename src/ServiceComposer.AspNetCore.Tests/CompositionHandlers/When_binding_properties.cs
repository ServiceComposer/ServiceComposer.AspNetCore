using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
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
    public class BoundPropertiesOrder
    {
        public int Quantity { get; set; }
    }

    public interface IBoundPropertiesGreeter
    {
        string Greet(string name);
    }

    class BoundPropertiesGreeter : IBoundPropertiesGreeter
    {
        public string Greet(string name) => $"Hello {name}";
    }

    public abstract class TenantCompositionHandlerBase
    {
        [FromRoute(Name = "tenant")]
        public string Tenant { get; set; } = "";
    }

    public class When_binding_properties : DisposesWebApplicationFactories
    {
        [CompositionHandler]
        public class TestCompositionHandler(IHttpContextAccessor httpContextAccessor) : TenantCompositionHandlerBase
        {
            [FromQuery(Name = "page")]
            public int Page { get; set; }

            [FromServices]
            public IBoundPropertiesGreeter Greeter { get; set; } = null!;

            [HttpGet("/{tenant}/orders")]
            public Task List()
            {
                var vm = httpContextAccessor.HttpContext!.Request.GetComposedResponseModel();
                vm.Tenant = Tenant;
                vm.Page = Page;
                vm.Greeting = Greeter.Greet(Tenant);
                return Task.CompletedTask;
            }

            // The page parameter shares the binding with the Page property
            [HttpGet("/{tenant}/orders/{id}")]
            public Task Get(int id, [FromQuery(Name = "page")] int page)
            {
                var vm = httpContextAccessor.HttpContext!.Request.GetComposedResponseModel();
                vm.Tenant = Tenant;
                vm.Id = id;
                vm.Page = Page;
                vm.PageParameter = page;
                return Task.CompletedTask;
            }
        }

        [CompositionHandler]
        public class BodyCompositionHandler(IHttpContextAccessor httpContextAccessor)
        {
            [FromBody]
            public BoundPropertiesOrder Order { get; set; } = null!;

            [HttpPost("/{tenant}/orders")]
            public Task Post()
            {
                var vm = httpContextAccessor.HttpContext!.Request.GetComposedResponseModel();
                vm.Quantity = Order.Quantity;
                return Task.CompletedTask;
            }
        }

        HttpClient CreateClient() =>
            DisposeAfterTest(new SelfContainedWebApplicationFactoryWithWebHost<Dummy>
            (
                configureServices: services =>
                {
                    services.AddViewModelComposition(options =>
                    {
                        options.AssemblyScanner.Disable();
                        options.ResponseSerialization.DefaultResponseCasing = ResponseCasing.PascalCase;
                        options.RegisterCompositionHandler<TestCompositionHandler>();
                        options.RegisterCompositionHandler<Generated.When_binding_properties_TestCompositionHandler_List>();
                        options.RegisterCompositionHandler<Generated.When_binding_properties_TestCompositionHandler_Get_int_id_int_page>();
                        options.RegisterCompositionHandler<BodyCompositionHandler>();
                        options.RegisterCompositionHandler<Generated.When_binding_properties_BodyCompositionHandler_Post>();
                    });
                    services.AddSingleton<IBoundPropertiesGreeter, BoundPropertiesGreeter>();
                    services.AddRouting();
                    services.AddControllers();
                    services.AddHttpContextAccessor();
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers());
                }
            )).CreateClient();

        [Fact]
        public async Task Properties_are_bound_for_every_handler_method()
        {
            var client = CreateClient();

            // Act
            var listResponse = await client.GetAsync("/acme/orders?page=2");
            var getResponse = await client.GetAsync("/acme/orders/7?page=3");

            // Assert
            Assert.True(listResponse.IsSuccessStatusCode, await listResponse.Content.ReadAsStringAsync());
            var list = JObject.Parse(await listResponse.Content.ReadAsStringAsync());
            Assert.Equal("acme", list.Value<string>("Tenant"));
            Assert.Equal(2, list.Value<int>("Page"));
            Assert.Equal("Hello acme", list.Value<string>("Greeting"));

            Assert.True(getResponse.IsSuccessStatusCode, await getResponse.Content.ReadAsStringAsync());
            var get = JObject.Parse(await getResponse.Content.ReadAsStringAsync());
            Assert.Equal("acme", get.Value<string>("Tenant"));
            Assert.Equal(7, get.Value<int>("Id"));
            Assert.Equal(3, get.Value<int>("Page"));
            Assert.Equal(3, get.Value<int>("PageParameter"));
        }

        [Fact]
        public async Task Properties_are_bound_from_the_body()
        {
            // Act
            var response = await CreateClient().PostAsJsonAsync("/acme/orders", new BoundPropertiesOrder { Quantity = 5 });

            // Assert
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            var body = JObject.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(5, body.Value<int>("Quantity"));
        }

        [Fact]
        public async Task Property_binding_errors_are_bad_requests()
        {
            // Act
            var response = await CreateClient().GetAsync("/acme/orders?page=not-a-number");

            // Assert
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }
}
