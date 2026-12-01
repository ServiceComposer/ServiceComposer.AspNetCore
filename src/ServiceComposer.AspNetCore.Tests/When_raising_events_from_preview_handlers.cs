using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ServiceComposer.AspNetCore.Testing;
using Xunit;

namespace ServiceComposer.AspNetCore.Tests
{
    public class When_raising_events_from_preview_handlers
    {
        class PreviewEvent;

        class Received
        {
            public ConcurrentBag<string> By { get; } = [];
        }

        class RaisingPreviewHandler : IViewModelPreviewHandler
        {
            public Task Preview(HttpRequest request)
            {
                return request.GetCompositionContext().RaiseEvent(new PreviewEvent());
            }
        }

        class Handler : ICompositionRequestsHandler
        {
            [HttpGet("/sample/{id}")]
            public Task Handle(HttpRequest request) => Task.CompletedTask;
        }

        class Subscriber(Received received) : ICompositionEventsSubscriber
        {
            [HttpGet("/sample/{id}")]
            public void Subscribe(ICompositionEventsPublisher publisher)
            {
                publisher.Subscribe<PreviewEvent>((_, _) =>
                {
                    received.By.Add(nameof(Subscriber));
                    return Task.CompletedTask;
                });
            }
        }

        class EventsHandler(Received received) : ICompositionEventsHandler<PreviewEvent>
        {
            public Task Handle(PreviewEvent @event, HttpRequest request)
            {
                received.By.Add(nameof(EventsHandler));
                return Task.CompletedTask;
            }
        }

        [Fact]
        public async Task Subscribers_and_events_handlers_receive_them()
        {
            var received = new Received();
            await using var factory = new SelfContainedWebApplicationFactoryWithWebHost<When_raising_events_from_preview_handlers>
            (
                configureServices: services =>
                {
                    services.AddSingleton(received);
                    services.AddTransient<IViewModelPreviewHandler, RaisingPreviewHandler>();
                    services.AddViewModelComposition(options =>
                    {
                        options.AssemblyScanner.Disable();
                        options.RegisterCompositionHandler<Handler>();
                        options.RegisterCompositionHandler<Subscriber>();
                        options.RegisterCompositionHandler<EventsHandler>();
                    });
                    services.AddRouting();
                },
                configure: app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(builder => builder.MapCompositionHandlers());
                }
            );
            var client = factory.CreateClient();

            var response = await client.GetAsync("/sample/1");

            Assert.True(response.IsSuccessStatusCode);
            Assert.Equal([nameof(EventsHandler), nameof(Subscriber)], received.By.Order());
        }
    }
}
