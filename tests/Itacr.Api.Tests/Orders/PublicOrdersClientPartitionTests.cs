using System.Net;
using Itacr.Api.Tests.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Itacr.Api.Tests.Orders;

/// <summary>The limit of the public order routes is counted for each address; a request without a known address shares one group (ITACR-76).</summary>
public sealed class PublicOrdersClientPartitionTests(DatabaseFixture database) : DatabaseTest(database)
{
    private const string TestAddressHeader = "X-Test-Address";

    [Fact]
    public async Task Get_ShouldCountTheLimitForEachAddress_WhenTheRequestsComeFromDifferentAddresses()
    {
        // Arrange
        await using var baseFactory = new AuthApiFactory(Database, new Dictionary<string, string> { ["PublicOrders:StatusPermitLimit"] = "1" });
        await using var factory = baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter, TestAddressStartupFilter>()));
        using var client = factory.CreateClient();
        var route = $"/api/v1/public/orders/{Guid.NewGuid()}";

        // Act
        using var firstFromOne = await Get(client, route, "10.0.0.1");
        using var secondFromOne = await Get(client, route, "10.0.0.1");
        using var firstFromTwo = await Get(client, route, "10.0.0.2");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, firstFromOne.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, secondFromOne.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, firstFromTwo.StatusCode);
    }

    private static Task<HttpResponseMessage> Get(HttpClient client, string route, string address)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        request.Headers.Add(TestAddressHeader, address);
        return client.SendAsync(request);
    }

    /// <summary>The test server has no network, so it takes the address of the client from a header.</summary>
    private sealed class TestAddressStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, pipeline) =>
            {
                if (context.Request.Headers.TryGetValue(TestAddressHeader, out var address))
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse(address.ToString());
                }

                return pipeline();
            });
            next(app);
        };
    }
}
