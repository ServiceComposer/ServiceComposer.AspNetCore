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
    // A user-defined base class: request context properties are set when inherited too
    public abstract class RequestAwareCompositionHandler
    {
        public HttpRequest Request { get; set; } = null!;

        protected dynamic ViewModel => Request.GetComposedResponseModel();
    }

    public class When_using_request_context_properties : DisposesWebApplicationFactories
    {
        [CompositionHandler]
        public class TestCompositionHandler : RequestAwareCompositionHandler
        {
            public CancellationToken RequestAborted { get; set; }

            [HttpGet("/request-context-properties/{id}")]
            public Task Get(int id)
            {
                if (id == 0)
                {
                    Request.SetActionResult(new NotFoundResult());
                    return Task.CompletedTask;
                }

                ViewModel.Id = id;
                ViewModel.IsTheRequestAbortedToken = RequestAborted == Request.HttpContext.RequestAborted;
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
                        options.RegisterCompositionHandler<Generated.When_using_request_context_properties_TestCompositionHandler_Get_int_id>();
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
        public async Task Request_context_properties_are_set()
        {
            // Act
            var response = await CreateClient().GetAsync("/request-context-properties/42");

            // Assert
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

            var responseBody = JObject.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(42, responseBody.Value<int>("Id"));
            Assert.True(responseBody.Value<bool>("IsTheRequestAbortedToken"));
        }

        [Fact]
        public async Task Contract_less_handlers_can_set_the_action_result_through_the_request_property()
        {
            // Act
            var response = await CreateClient().GetAsync("/request-context-properties/0");

            // Assert
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }
}
