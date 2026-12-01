using System;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ServiceComposer.AspNetCore.Testing;
using Xunit;

namespace ServiceComposer.AspNetCore.Tests
{
    public class When_endpoint_filters_return_results
    {
        class Handler : ICompositionRequestsHandler
        {
            [HttpGet("/documents/{id}")]
            public Task Handle(HttpRequest request)
            {
                request.GetComposedResponseModel().Title = "a document";
                return Task.CompletedTask;
            }
        }

        static SelfContainedWebApplicationFactoryWithWebHost<When_endpoint_filters_return_results> CreateFactory(
            Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> filter)
        {
            return new SelfContainedWebApplicationFactoryWithWebHost<When_endpoint_filters_return_results>
            (
                configureServices: services =>
                {
                    services.AddViewModelComposition(options =>
                    {
                        options.AssemblyScanner.Disable();
                        options.RegisterCompositionHandler<Handler>();
                    });
                    services.AddRouting();
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers().AddEndpointFilter(filter));
                }
            );
        }

        [Fact]
        public async Task A_result_returned_after_composition_is_executed()
        {
            await using var factory = CreateFactory(async (context, next) =>
            {
                dynamic viewModel = (await next(context))!;
                return Results.File(Encoding.UTF8.GetBytes((string)viewModel.Title), "application/pdf");
            });

            var response = await factory.CreateClient().GetAsync("/documents/1");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("a document", await response.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task A_result_short_circuiting_the_request_is_executed()
        {
            await using var factory = CreateFactory((_, _) => ValueTask.FromResult<object?>(Results.NotFound()));

            var response = await factory.CreateClient().GetAsync("/documents/1");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(string.Empty, await response.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task An_error_status_set_before_composition_gets_an_empty_body()
        {
            await using var factory = CreateFactory((context, next) =>
            {
                context.HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
                return next(context);
            });

            var response = await factory.CreateClient().GetAsync("/documents/1");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(string.Empty, await response.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task The_view_model_is_still_serialized()
        {
            await using var factory = CreateFactory((context, next) => next(context));

            var response = await factory.CreateClient().GetAsync("/documents/1");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("{\"title\":\"a document\"}", await response.Content.ReadAsStringAsync());
        }
    }
}
