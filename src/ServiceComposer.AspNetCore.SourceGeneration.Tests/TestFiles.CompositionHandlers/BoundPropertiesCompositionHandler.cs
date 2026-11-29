using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;

namespace ServiceComposer.AspNetCore.SourceGeneration.Tests.TestFiles.CompositionHandlers;

public interface IClock
{
}

public class OrderLine
{
}

abstract class TenantCompositionHandlerBase
{
    [FromRoute(Name = "tenant")]
    public string Tenant { get; set; } = "";
}

[CompositionHandler]
class BoundPropertiesCompositionHandler : TenantCompositionHandlerBase
{
    [FromQuery]
    public int Page { get; set; }

    [FromBody]
    public List<OrderLine> Lines { get; set; } = [];

    [FromServices]
    public IClock Clock { get; set; } = null!;

    // Not bound: no binding attribute
    public string NotBound { get; set; } = "";

    [HttpPost("/{tenant}/orders/{id}")]
    public Task Post(int id, [FromQuery] int page)
    {
        return Task.CompletedTask;
    }
}
