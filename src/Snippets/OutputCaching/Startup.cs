using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.DependencyInjection;
using ServiceComposer.AspNetCore;

namespace Snippets.OutputCaching;

static class OutputCachingSnippets
{
    static void ShowRegistration()
    {
        // begin-snippet: output-caching-registration
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddViewModelComposition();
        builder.Services.AddOutputCache();

        var app = builder.Build();
        app.UseRouting();
        app.UseOutputCache();
        app.MapCompositionHandlers()
            .CacheOutput(policy => policy.SetVaryByHeader("Accept-Casing"));
        // end-snippet

        app.Run();
    }

    static void ShowTagging()
    {
        var builder = WebApplication.CreateBuilder();
        var app = builder.Build();

        // begin-snippet: output-caching-tagging-registration
        app.MapCompositionHandlers()
            .CacheOutput(policy => policy
                .SetVaryByHeader("Accept-Casing")
                .AddPolicy<TagByCartId>());
        // end-snippet
    }
}
