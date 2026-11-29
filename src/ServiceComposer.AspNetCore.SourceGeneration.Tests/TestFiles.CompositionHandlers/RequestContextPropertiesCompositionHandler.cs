using System.Threading;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ServiceComposer.AspNetCore.SourceGeneration.Tests.TestFiles.CompositionHandlers;

abstract class RequestAwareCompositionHandlerBase
{
    public HttpRequest Request { get; set; } = null!;
}

[CompositionHandler]
class RequestContextPropertiesCompositionHandler : RequestAwareCompositionHandlerBase
{
    public CancellationToken RequestAborted { get; set; }

    public ICompositionContext CompositionContext { get; set; } = null!;

    // Not set: get-only, computed from the request
    public HttpContext HttpContext => Request.HttpContext;

    // Not set: the wrapper can't access the setter
    public HttpContext? PrivateSetter { get; private set; }

    [HttpGet("/sample/{id}")]
    public Task Get(int id)
    {
        return Task.CompletedTask;
    }
}
