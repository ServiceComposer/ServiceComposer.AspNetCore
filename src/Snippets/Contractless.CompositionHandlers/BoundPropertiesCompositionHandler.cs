using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using ServiceComposer.AspNetCore;

namespace Snippets.Contractless.CompositionHandlers;

// begin-snippet: contract-less-handler-bound-properties
[CompositionHandler]
class OrdersCompositionHandlers
{
    [FromRoute(Name = "tenant")]
    public string Tenant { get; set; } = "";

    [FromQuery]
    public int Page { get; set; }

    [HttpGet("/{tenant}/orders")]
    public Task List()
    {
        // Uses Tenant and Page
        return Task.CompletedTask;
    }

    [HttpGet("/{tenant}/orders/{id}")]
    public Task Get(int id)
    {
        // Uses Tenant
        return Task.CompletedTask;
    }
}
// end-snippet
