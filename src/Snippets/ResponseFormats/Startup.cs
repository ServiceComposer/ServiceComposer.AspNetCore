using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ServiceComposer.AspNetCore;

namespace Snippets.ResponseFormats;

static class ResponseFormatsSnippets
{
    static void OutputFormatterRegistration()
    {
        var builder = WebApplication.CreateBuilder();

        // begin-snippet: response-formats-output-formatter-registration
        builder.Services.AddViewModelComposition(options =>
        {
            options.ResponseSerialization.UseOutputFormatters = true;
        });
        builder.Services.AddControllers(options =>
        {
            options.OutputFormatters.Add(new PdfOutputFormatter());
        });
        // end-snippet
    }

    static void EndpointFilter()
    {
        var builder = WebApplication.CreateBuilder();
        var app = builder.Build();

        // begin-snippet: response-formats-endpoint-filter
        app.MapCompositionHandlers()
            .AddEndpointFilter(async (context, next) =>
            {
                var result = await next(context);
                if (result is InvoiceViewModel invoice
                    && context.HttpContext.Request.Query["format"] == "pdf")
                {
                    return Results.File(PdfRenderer.Render(invoice), "application/pdf", $"invoice-{invoice.InvoiceId}.pdf");
                }

                return result;
            });
        // end-snippet

        app.Run();
    }
}
