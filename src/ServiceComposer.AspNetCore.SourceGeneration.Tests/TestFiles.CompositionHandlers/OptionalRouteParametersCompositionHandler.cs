using Microsoft.AspNetCore.Mvc;

namespace ServiceComposer.AspNetCore.SourceGeneration.Tests.TestFiles.CompositionHandlers;

[CompositionHandler]
class OptionalRouteParametersCompositionHandler
{
    [HttpGet("/sample/{ID:int}/{category?}/{page=1}/{*path}")]
    public Task Get(int id, string? category, int page, string path)
    {
        return Task.CompletedTask;
    }
}
