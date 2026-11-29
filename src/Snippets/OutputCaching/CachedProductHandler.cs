using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using ServiceComposer.AspNetCore;

namespace Snippets.OutputCaching;

// begin-snippet: output-caching-attribute
public class ProductDetailsHandler : ICompositionRequestsHandler
{
    [OutputCache(VaryByHeaderNames = ["Accept-Casing"])]
    [HttpGet("/products/{id}")]
    public Task Handle(HttpRequest request)
    {
        // Compose the product details
        return Task.CompletedTask;
    }
}
// end-snippet
