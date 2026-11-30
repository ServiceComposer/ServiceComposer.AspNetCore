using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ServiceComposer.AspNetCore.Testing;
using ServiceComposer.AspNetCore.Tests.Utils;
using Xunit;

namespace ServiceComposer.AspNetCore.Tests.ScatterGather;

public class When_using_query_string
{
    [Fact]
    public async Task Returns_expected_response()
    {
        // Arrange
        await using var aSampleSourceFactory = new SelfContainedWebApplicationFactoryWithWebHost<Dummy>
        (
            configureServices: services =>
            {
                services.AddRouting();
            },
            configure: app =>
            {
                app.UseRouting();
                app.UseEndpoints(builder =>
                {
                    builder.MapGet("/samples/ASamplesSource", (string culture) =>
                    {
                        return new[] { new { Value = "ASample", Culture = culture } };
                    });
                });
            }
        );
        var aSampleSourceClient = aSampleSourceFactory.CreateClient();

        await using var anotherSampleSourceFactory = new SelfContainedWebApplicationFactoryWithWebHost<Dummy>
        (
            configureServices: services =>
            {
                services.AddRouting();
            },
            configure: app =>
            {
                app.UseRouting();
                app.UseEndpoints(builder =>
                {
                    builder.MapGet("/samples/AnotherSamplesSource", (string culture) =>
                    {
                        return new[] { new { Value = "AnotherSample", Culture = culture } };
                    });
                });
            }
        );
        var anotherSampleSourceClient = anotherSampleSourceFactory.CreateClient();

        await using var factory = new SelfContainedWebApplicationFactoryWithWebHost<Dummy>
        (
            configureServices: services =>
            {
                HttpClient ClientProvider(string name) =>
                    name switch
                    {
                        "ASamplesSource" => aSampleSourceClient,
                        "AnotherSamplesSource" => anotherSampleSourceClient,
                        _ => throw new NotSupportedException($"Missing HTTP client for {name}")
                    };

                services.AddRouting();
                services.Replace(
                    new ServiceDescriptor(typeof(IHttpClientFactory),
                    new DelegateHttpClientFactory(ClientProvider)));
            },
            configure: app =>
            {
                app.UseRouting();
                app.UseEndpoints(builder =>
                {
                    builder.MapScatterGather(template: "/samples", new ScatterGatherOptions
                    {
                        Gatherers = new List<IGatherer>
                        {
                            new HttpGatherer(key: "ASamplesSource", destinationUrl: "/samples/ASamplesSource"),
                            new HttpGatherer(key: "AnotherSamplesSource", destinationUrl: "/samples/AnotherSamplesSource")
                        }
                    });
                });
            }
        );
        var client = factory.CreateClient();

        // Act
        var culture = "it-IT";
        var response = await client.GetAsync($"/samples?culture={culture}");

        // Assert
        Assert.True(response.IsSuccessStatusCode);

        var responseString = await response.Content.ReadAsStringAsync();
        var responseArray = JsonNode.Parse(responseString)!.AsArray();
        var responseArrayAsJsonStrings = new HashSet<string>(responseArray.Select(n => n!.ToJsonString()));

        var expectedArray = JsonNode.Parse(JsonSerializer.Serialize(new[]
        {
            new { Value = "ASample", Culture = culture },
            new { Value = "AnotherSample", Culture = culture }
        }, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        }))!.AsArray();
        var expectedArrayAsJsonStrings = new HashSet<string>(expectedArray.Select(n => n!.ToJsonString()));

        Assert.Equal(2, responseArray.Count);
        Assert.Equivalent(expectedArrayAsJsonStrings, responseArrayAsJsonStrings);
    }
}
