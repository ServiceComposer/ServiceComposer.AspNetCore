using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ServiceComposer.AspNetCore.Testing;
using Xunit;

namespace ServiceComposer.AspNetCore.Tests
{
    public class When_writing_other_response_formats
    {
        public class InvoiceViewModel
        {
            public string InvoiceId { get; set; } = "";
            public decimal Total { get; set; }
        }

        class InvoiceViewModelFactory : IEndpointScopedViewModelFactory
        {
            [HttpGet("/invoices/{id}")]
            public object CreateViewModel(HttpContext httpContext, ICompositionContext compositionContext)
            {
                return new InvoiceViewModel { InvoiceId = (string)httpContext.GetRouteValue("id")! };
            }
        }

        class InvoiceTotalHandler : ICompositionRequestsHandler
        {
            [HttpGet("/invoices/{id}")]
            public Task Handle(HttpRequest request)
            {
                request.GetComposedResponseModel<InvoiceViewModel>().Total = 42;
                return Task.CompletedTask;
            }
        }

        class FakePdfOutputFormatter : OutputFormatter
        {
            public FakePdfOutputFormatter()
            {
                SupportedMediaTypes.Add("application/pdf");
            }

            protected override bool CanWriteType(Type? type) => type == typeof(InvoiceViewModel);

            public override async Task WriteResponseBodyAsync(OutputFormatterWriteContext context)
            {
                var invoice = (InvoiceViewModel)context.Object!;
                await context.HttpContext.Response.Body.WriteAsync(Encoding.UTF8.GetBytes($"PDF {invoice.InvoiceId} {invoice.Total}"));
            }
        }

        static SelfContainedWebApplicationFactoryWithWebHost<When_writing_other_response_formats> CreateFactory()
        {
            return new SelfContainedWebApplicationFactoryWithWebHost<When_writing_other_response_formats>
            (
                configureServices: services =>
                {
                    services.AddViewModelComposition(options =>
                    {
                        options.AssemblyScanner.Disable();
                        options.RegisterCompositionHandler<InvoiceViewModelFactory>();
                        options.RegisterCompositionHandler<InvoiceTotalHandler>();
                        options.ResponseSerialization.UseOutputFormatters = true;
                    });
                    services.AddRouting();
                    services.AddControllers(options => options.OutputFormatters.Add(new FakePdfOutputFormatter()));
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers());
                }
            );
        }

        [Fact]
        public async Task An_output_formatter_writes_the_composed_view_model_in_the_requested_format()
        {
            await using var factory = CreateFactory();
            var request = new HttpRequestMessage(HttpMethod.Get, "/invoices/7");
            request.Headers.Add("Accept", "application/pdf");

            var response = await factory.CreateClient().SendAsync(request);

            Assert.True(response.IsSuccessStatusCode);
            Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("PDF 7 42", await response.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task Other_requests_get_json()
        {
            await using var factory = CreateFactory();
            var request = new HttpRequestMessage(HttpMethod.Get, "/invoices/7");
            request.Headers.Add("Accept", "application/json");

            var response = await factory.CreateClient().SendAsync(request);

            Assert.True(response.IsSuccessStatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            Assert.Contains("\"total\":42", await response.Content.ReadAsStringAsync());
        }
    }
}
