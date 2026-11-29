using System.Threading;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ServiceComposer.AspNetCore.SourceGeneration.Tests.TestFiles.CompositionHandlers;

[CompositionHandler]
class RequestContextParametersCompositionHandler
{
    [HttpGet("/sample/{id}")]
    public Task Get(int id, HttpRequest request, HttpContext httpContext, CancellationToken cancellationToken, ICompositionContext compositionContext)
    {
        return Task.CompletedTask;
    }
}
