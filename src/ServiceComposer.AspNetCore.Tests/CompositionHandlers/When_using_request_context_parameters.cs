using System.Net;
using System.Net.Http;
using System.Threading;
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
    public class When_using_request_context_parameters : DisposesWebApplicationFactories
    {
        [CompositionHandler]
        public class TestCompositionHandler
        {
            [HttpGet("/request-context/{id}")]
            public Task Get(int id, HttpRequest request, HttpContext httpContext, CancellationToken cancellationToken, ICompositionContext compositionContext)
            {
                if (id == 0)
                {
                    request.SetActionResult(new NotFoundResult());
                    return Task.CompletedTask;
                }

                var vm = request.GetComposedResponseModel();
                vm.Id = id;
                vm.IsTheRequestContext = httpContext == request.HttpContext;
                vm.IsTheRequestAbortedToken = cancellationToken == httpContext.RequestAborted;
                vm.IsTheCompositionContext = compositionContext == request.GetCompositionContext();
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
                        // Setting an action result requires output formatters
                        options.ResponseSerialization.UseOutputFormatters = true;
                        options.RegisterCompositionHandler<TestCompositionHandler>();
                        options.RegisterCompositionHandler<Generated.When_using_request_context_parameters_TestCompositionHandler_Get_int_id_Microsoft_AspNetCore_Http_HttpRequest_request_Microsoft_AspNetCore_Http_HttpContext_httpContext_System_Threading_CancellationToken_cancellationToken_ServiceComposer_AspNetCore_ICompositionContext_compositionContext>();
                    });
                    services.AddRouting();
                    services.AddControllers();
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers());
                }
            )).CreateClient();

        [Fact]
        public async Task Contract_less_handlers_get_the_request_context()
        {
            // Act
            var response = await CreateClient().GetAsync("/request-context/42");

            // Assert
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

            var responseBody = JObject.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(42, responseBody.Value<int>("Id"));
            Assert.True(responseBody.Value<bool>("IsTheRequestContext"));
            Assert.True(responseBody.Value<bool>("IsTheRequestAbortedToken"));
            Assert.True(responseBody.Value<bool>("IsTheCompositionContext"));
        }

        [Fact]
        public async Task Contract_less_handlers_can_set_the_action_result_through_the_request()
        {
            // Act
            var response = await CreateClient().GetAsync("/request-context/0");

            // Assert
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }
}
