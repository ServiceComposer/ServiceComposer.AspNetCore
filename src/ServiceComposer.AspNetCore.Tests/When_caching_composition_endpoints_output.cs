using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ServiceComposer.AspNetCore.Testing;
using Xunit;

namespace ServiceComposer.AspNetCore.Tests
{
    public class When_caching_composition_endpoints_output : DisposesWebApplicationFactories
    {
        class Compositions
        {
            int count;
            public int Count => count;
            public int Next() => Interlocked.Increment(ref count);
        }

        class Handler(Compositions compositions) : ICompositionRequestsHandler
        {
            [HttpGet("/carts/{id}")]
            public Task Handle(HttpRequest request)
            {
                var vm = request.GetComposedResponseModel();
                vm.Id = (string)request.RouteValues["id"]!;
                vm.Composition = compositions.Next();
                return Task.CompletedTask;
            }
        }

        class TagByCartId : IOutputCachePolicy
        {
            public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
            {
                context.Tags.Add($"cart-{context.HttpContext.GetRouteValue("id")}");
                return ValueTask.CompletedTask;
            }

            public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation) => ValueTask.CompletedTask;
            public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation) => ValueTask.CompletedTask;
        }

        SelfContainedWebApplicationFactoryWithWebHost<When_caching_composition_endpoints_output> CreateFactory(Compositions compositions)
        {
            return DisposeAfterTest(new SelfContainedWebApplicationFactoryWithWebHost<When_caching_composition_endpoints_output>
            (
                configureServices: services =>
                {
                    services.AddSingleton(compositions);
                    services.AddViewModelComposition(options =>
                    {
                        options.AssemblyScanner.Disable();
                        options.RegisterCompositionHandler<Handler>();
                    });
                    services.AddRouting();
                    services.AddOutputCache();
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseOutputCache();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers()
                        .CacheOutput(policy => policy
                            .SetVaryByHeader("Accept-Casing")
                            .AddPolicy<TagByCartId>()));
                }
            ));
        }

        [Fact]
        public async Task Repeated_requests_are_served_from_the_cache()
        {
            var compositions = new Compositions();
            var client = CreateFactory(compositions).CreateClient();

            var first = await client.GetStringAsync("/carts/1");
            var second = await client.GetStringAsync("/carts/1");

            Assert.Equal(1, compositions.Count);
            Assert.Equal(first, second);
        }

        [Fact]
        public async Task Evicting_a_tag_recomposes_only_the_evicted_responses()
        {
            var compositions = new Compositions();
            var factory = CreateFactory(compositions);
            var client = factory.CreateClient();
            await client.GetStringAsync("/carts/1");
            await client.GetStringAsync("/carts/2");

            var store = factory.Services.GetRequiredService<IOutputCacheStore>();
            await store.EvictByTagAsync("cart-1", CancellationToken.None);

            var evicted = await client.GetStringAsync("/carts/1");
            await client.GetStringAsync("/carts/2");

            Assert.Equal(3, compositions.Count);
            Assert.Contains("\"composition\":3", evicted);
        }

        [Fact]
        public async Task Responses_vary_by_the_requested_casing()
        {
            var compositions = new Compositions();
            var client = CreateFactory(compositions).CreateClient();

            var camel = await client.GetStringAsync("/carts/1");
            var pascalRequest = new HttpRequestMessage(HttpMethod.Get, "/carts/1");
            pascalRequest.Headers.Add("Accept-Casing", "casing/pascal");
            var pascal = await (await client.SendAsync(pascalRequest)).Content.ReadAsStringAsync();

            Assert.Equal(2, compositions.Count);
            Assert.Contains("\"composition\":1", camel);
            Assert.Contains("\"Composition\":2", pascal);
        }

        class CachedHandler(Compositions compositions) : ICompositionRequestsHandler
        {
            [OutputCache]
            [HttpGet("/products/{id}")]
            public Task Handle(HttpRequest request)
            {
                request.GetComposedResponseModel().Composition = compositions.Next();
                return Task.CompletedTask;
            }
        }

        class NotCachedHandler(Compositions compositions) : ICompositionRequestsHandler
        {
            [HttpGet("/stock/{id}")]
            public Task Handle(HttpRequest request)
            {
                request.GetComposedResponseModel().Composition = compositions.Next();
                return Task.CompletedTask;
            }
        }

        [Fact]
        public async Task The_output_cache_attribute_on_a_handler_caches_only_its_route()
        {
            var compositions = new Compositions();
            await using var factory = new SelfContainedWebApplicationFactoryWithWebHost<When_caching_composition_endpoints_output>
            (
                configureServices: services =>
                {
                    services.AddSingleton(compositions);
                    services.AddViewModelComposition(options =>
                    {
                        options.AssemblyScanner.Disable();
                        options.RegisterCompositionHandler<CachedHandler>();
                        options.RegisterCompositionHandler<NotCachedHandler>();
                    });
                    services.AddRouting();
                    services.AddOutputCache();
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseOutputCache();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers());
                }
            );
            var client = factory.CreateClient();

            await client.GetStringAsync("/products/1");
            await client.GetStringAsync("/products/1");
            Assert.Equal(1, compositions.Count);

            await client.GetStringAsync("/stock/1");
            await client.GetStringAsync("/stock/1");
            Assert.Equal(3, compositions.Count);
        }

        [Fact]
        public async Task Requests_with_credentials_are_not_cached_by_default()
        {
            var compositions = new Compositions();
            var client = CreateFactory(compositions).CreateClient();
            client.DefaultRequestHeaders.Add("Authorization", "Bearer a-token");

            await client.GetStringAsync("/carts/1");
            await client.GetStringAsync("/carts/1");

            Assert.Equal(2, compositions.Count);
        }
    }
}
