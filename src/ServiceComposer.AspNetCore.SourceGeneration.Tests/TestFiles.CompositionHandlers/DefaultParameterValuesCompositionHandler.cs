using System;
using Microsoft.AspNetCore.Mvc;

namespace ServiceComposer.AspNetCore.SourceGeneration.Tests.TestFiles.CompositionHandlers;

[CompositionHandler]
class DefaultParameterValuesCompositionHandler
{
    [HttpGet("/sample/{id=7}")]
    public Task Get(
        int id = 7,
        int page = 1,
        int offset = -1,
        [FromQuery(Name = "q")] string filter = "a \"quoted\" value",
        string? category = null,
        int? size = 10,
        int? limit = null,
        decimal ratio = 1.5m,
        double factor = 0.25,
        bool descending = true,
        char separator = ',',
        DefaultParameterValuesSort sort = DefaultParameterValuesSort.Date,
        Guid tenant = default,
        int count = 0)
    {
        return Task.CompletedTask;
    }
}

public enum DefaultParameterValuesSort
{
    Name,
    Date
}
