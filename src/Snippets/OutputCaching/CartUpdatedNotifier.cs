using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.SignalR;

namespace Snippets.OutputCaching;

class CartsHub : Hub;

record CartUpdated(string CartId);

// begin-snippet: output-caching-evict-and-notify
class CartUpdatedNotifier(IOutputCacheStore cache, IHubContext<CartsHub> hub)
{
    public async Task Handle(CartUpdated message, CancellationToken cancellationToken)
    {
        // Evict first, so clients reacting to the notification
        // don't get the stale cached response
        await cache.EvictByTagAsync($"cart-{message.CartId}", cancellationToken);

        // Only the clients that joined the cart group are notified
        await hub.Clients.Group($"cart-{message.CartId}")
            .SendAsync("CartUpdated", message.CartId, cancellationToken);
    }
}
// end-snippet
