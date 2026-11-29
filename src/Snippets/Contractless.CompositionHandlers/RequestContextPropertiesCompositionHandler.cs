using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ServiceComposer.AspNetCore;

namespace Snippets.Contractless.CompositionHandlers;

// begin-snippet: contract-less-handler-request-context-properties
[CompositionHandler]
class HotelCompositionHandlers
{
    public HttpRequest Request { get; set; } = null!;

    [FromRoute(Name = "id")]
    public int HotelId { get; set; }

    [HttpGet("/hotels/{id}")]
    public Task Get()
    {
        var vm = Request.GetComposedResponseModel();
        vm.HotelId = HotelId;
        return Task.CompletedTask;
    }

    [HttpDelete("/hotels/{id}")]
    public Task Delete()
    {
        Request.SetActionResult(new NoContentResult());
        return Task.CompletedTask;
    }
}
// end-snippet

// begin-snippet: contract-less-handler-request-context-base-class
abstract class RequestAwareCompositionHandler
{
    public HttpRequest Request { get; set; } = null!;

    protected dynamic ViewModel => Request.GetComposedResponseModel();
}

[CompositionHandler]
class RoomCompositionHandlers : RequestAwareCompositionHandler
{
    [HttpGet("/rooms/{id}")]
    public Task Get(int id)
    {
        ViewModel.RoomId = id;
        return Task.CompletedTask;
    }
}
// end-snippet
