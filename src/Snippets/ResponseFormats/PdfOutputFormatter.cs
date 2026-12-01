using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Formatters;

namespace Snippets.ResponseFormats;

// begin-snippet: response-formats-pdf-output-formatter
public class PdfOutputFormatter : OutputFormatter
{
    public PdfOutputFormatter()
    {
        SupportedMediaTypes.Add("application/pdf");
    }

    // Only invoices can be rendered as PDF
    protected override bool CanWriteType(Type? type) => type == typeof(InvoiceViewModel);

    public override async Task WriteResponseBodyAsync(OutputFormatterWriteContext context)
    {
        var invoice = (InvoiceViewModel)context.Object!;
        await context.HttpContext.Response.Body.WriteAsync(PdfRenderer.Render(invoice));
    }
}
// end-snippet
