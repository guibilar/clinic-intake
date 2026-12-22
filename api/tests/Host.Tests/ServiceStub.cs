using System.Net;
using System.Text;
using ClinicIntake.Modules.Integrations;
using ClinicIntake.Simulator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicIntake.Host.Tests;

/// <summary>Plays an external service in memory. Without an answer of a test, the real simulator answers.</summary>
internal sealed class ServiceStub : IAsyncDisposable
{
    private readonly WebApplication _simulator =
        SimulatorApp.Create(["--environment", "Testing"], builder => builder.WebHost.UseTestServer());

    /// <summary>What the external services saw.</summary>
    public List<HttpRequestMessage> Requests { get; } = [];

    /// <summary>Null sends the request to the simulator.</summary>
    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? Answer { get; set; }

    public static async Task<ServiceStub> StartAsync()
    {
        var stub = new ServiceStub();
        await stub._simulator.StartAsync(TestContext.Current.CancellationToken);
        return stub;
    }

    public ApiFactory Api(
        DatabaseFixture database, Guid workspaceId, TimeProvider? time = null, bool hasSimulator = true,
        int searchesPerSecond = 1000, bool sendsDeliveries = false) =>
        new(database.AppConnectionString, workspaceId: workspaceId, time: time, configure: builder =>
        {
            builder.UseSetting("Integrations:MedicationSearchUrl", "http://services.test/REST/");
            builder.UseSetting("Integrations:HealthRecordUrl", "http://services.test/fhir/");
            builder.UseSetting("Integrations:MedicationSearchesPerSecond", $"{searchesPerSecond}");
            builder.UseSetting("Integrations:SendsDeliveries", $"{sendsDeliveries}");
            if (hasSimulator)
            {
                builder.UseSetting("Integrations:SimulatorUrl", "http://services.test/");
            }
            builder.ConfigureTestServices(services =>
            {
                foreach (var name in ServiceNames.All)
                {
                    services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler(() => new Handler(this));
                }
            });
        });

    public static HttpResponseMessage Reply(HttpStatusCode status, string body = "", TimeSpan? retryAfter = null)
    {
        var response = new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        if (retryAfter is { } wait)
        {
            response.Headers.RetryAfter = new(wait);
        }
        return response;
    }

    public ValueTask DisposeAsync() => _simulator.DisposeAsync();

    private sealed class Handler(ServiceStub stub) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _simulator = new(stub._simulator.GetTestServer().CreateHandler());

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (stub.Requests)
            {
                stub.Requests.Add(request);
            }
            return stub.Answer?.Invoke(request, cancellationToken) ?? _simulator.SendAsync(request, cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            _simulator.Dispose();
            base.Dispose(disposing);
        }
    }
}
