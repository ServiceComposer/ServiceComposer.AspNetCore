using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace ServiceComposer.AspNetCore.Tests
{
    // For test classes whose helpers create a web application factory and return only the client:
    // the factory, and the host it starts, are disposed when the test ends.
    public abstract class DisposesWebApplicationFactories : IAsyncLifetime
    {
        readonly List<IAsyncDisposable> factories = [];

        protected TFactory DisposeAfterTest<TFactory>(TFactory factory) where TFactory : IAsyncDisposable
        {
            factories.Add(factory);
            return factory;
        }

        Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

        async Task IAsyncLifetime.DisposeAsync()
        {
            foreach (var factory in factories)
            {
                await factory.DisposeAsync();
            }
        }
    }
}
