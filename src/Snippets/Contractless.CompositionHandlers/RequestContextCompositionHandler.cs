using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ServiceComposer.AspNetCore;

namespace Snippets.Contractless.CompositionHandlers;

class ProductDetails
{
    public string Name { get; set; } = "";
}

// begin-snippet: contract-less-handler-request-context-parameters
[CompositionHandler]
class ProductCompositionHandlers
{
    [HttpGet("/products/{id}")]
    public Task Get(int id, HttpRequest request, CancellationToken cancellationToken)
    {
        var vm = request.GetComposedResponseModel();
        vm.ProductId = id;
        return Task.CompletedTask;
    }

    [HttpPost("/products/{id}")]
    public Task Save(int id, [FromBody] ProductDetails details, HttpRequest request)
    {
        if (string.IsNullOrWhiteSpace(details.Name))
        {
            request.SetActionResult(new BadRequestResult());
            return Task.CompletedTask;
        }

        return Task.CompletedTask;
    }
}
// end-snippet
