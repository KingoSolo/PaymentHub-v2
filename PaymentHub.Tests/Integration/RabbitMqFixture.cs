using RabbitMQ.Client;
using Testcontainers.RabbitMq;

namespace PaymentHub.Tests.Integration;

// Starts one real RabbitMQ 4 container for a test class, then removes it.
public class RabbitMqFixture : IAsyncLifetime
{
    private readonly RabbitMqContainer _container = new RabbitMqBuilder("rabbitmq:4").Build();
    private ConnectionFactory _factory = null!;

    // Connection settings, for tests that start PaymentHub against this broker.
    public ConnectionFactory Factory => _factory;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        _factory = new ConnectionFactory { Uri = new Uri(_container.GetConnectionString()) };
    }

    public Task<IConnection> ConnectAsync() => _factory.CreateConnectionAsync();

    public async Task DisposeAsync() => await _container.DisposeAsync();
}
