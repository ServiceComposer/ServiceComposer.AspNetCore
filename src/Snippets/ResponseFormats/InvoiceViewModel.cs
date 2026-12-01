using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using ServiceComposer.AspNetCore;

namespace Snippets.ResponseFormats;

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

static class PdfRenderer
{
    // Renders the invoice with the PDF library of choice
    public static byte[] Render(InvoiceViewModel invoice) => [];
}
