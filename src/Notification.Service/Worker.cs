using Microsoft.AspNetCore.SignalR;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Text;
using System.Text.Json;
using Shared.Events;

namespace Notification.Service;

public class Worker : BackgroundService
{
    private readonly ILogger<Worker> _logger;
    private readonly IServiceProvider _serviceProvider;
    private IConnection? _connection;
    private IChannel? _channel;
    private readonly string _rabbitHost;
    private readonly int _rabbitPort;
    private readonly string _rabbitUser;
    private readonly string _rabbitPass;
    private readonly string _exchange;
    private readonly string _queue;
    private readonly string _routingKey;
    private int _retryCount;

    public Worker(ILogger<Worker> logger, IServiceProvider serviceProvider, IConfiguration config)
    {
        _logger = logger;
        _serviceProvider = serviceProvider;
        _rabbitHost = config["RabbitMQ:Host"]
            ?? throw new InvalidOperationException("RabbitMQ:Host must be configured.");
        _rabbitPort = int.Parse(config["RabbitMQ:Port"]
            ?? throw new InvalidOperationException("RabbitMQ:Port must be configured."));
        _rabbitUser = config["RabbitMQ:Username"]
            ?? throw new InvalidOperationException("RabbitMQ:Username must be configured.");
        _rabbitPass = config["RabbitMQ:Password"]
            ?? throw new InvalidOperationException("RabbitMQ:Password must be configured.");
        _exchange = GetTopologyValue(config, "RABBITMQ_EXCHANGE", "shipment.events");
        _queue = GetTopologyValue(config, "RABBITMQ_QUEUE", "notification.shipment.events");
        _routingKey = GetTopologyValue(config, "RABBITMQ_ROUTING_KEY", "shipment.status.changed");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConnectAndConsumeAsync(stoppingToken);
                _retryCount = 0;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _retryCount++;
                var delay = Math.Min(Math.Pow(2, _retryCount), 30);
                _logger.LogError(ex, "[ERROR] RabbitMQ connection failed (attempt {RetryCount}). Retrying in {Delay}s...", _retryCount, delay);
                await Task.Delay(TimeSpan.FromSeconds(delay), stoppingToken);
            }
        }
    }

    private async Task ConnectAndConsumeAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("[INFO] Connecting to RabbitMQ at {Host}:{Port}...", _rabbitHost, _rabbitPort);

        var factory = new ConnectionFactory
        {
            HostName = _rabbitHost,
            Port = _rabbitPort,
            UserName = _rabbitUser,
            Password = _rabbitPass,
            AutomaticRecoveryEnabled = true
        };

        _connection = await factory.CreateConnectionAsync(stoppingToken);
        _channel = await _connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await _channel.ExchangeDeclareAsync(_exchange, ExchangeType.Topic, durable: true, cancellationToken: stoppingToken);
        await _channel.QueueDeclareAsync(_queue, durable: true, exclusive: false, autoDelete: false, cancellationToken: stoppingToken);
        await _channel.QueueBindAsync(_queue, _exchange, _routingKey, cancellationToken: stoppingToken);
        await _channel.BasicQosAsync(0, 1, false, cancellationToken: stoppingToken);

        _logger.LogInformation("[INFO] Connected to RabbitMQ. Waiting for messages...");

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += async (sender, ea) =>
        {
            try
            {
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var shipmentEvent = JsonSerializer.Deserialize<ShipmentStatusChangedEvent>(json);

                if (shipmentEvent is not null)
                {
                    _logger.LogInformation("[INFO] Received event: {TrackingCode} {PreviousStatus} -> {NewStatus} at {Location} (seq={Sequence})",
                        shipmentEvent.Payload.TrackingCode,
                        shipmentEvent.Payload.PreviousStatus,
                        shipmentEvent.Payload.NewStatus,
                        shipmentEvent.Payload.Location,
                        shipmentEvent.Payload.Sequence);

                    await PushToSignalRAsync(shipmentEvent, stoppingToken);
                }

                await _channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[ERROR] Failed to process message");
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                await _channel.BasicNackAsync(ea.DeliveryTag, false, true, stoppingToken);
            }
        };

        await _channel.BasicConsumeAsync(_queue, false, consumer, stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task PushToSignalRAsync(ShipmentStatusChangedEvent shipmentEvent, CancellationToken stoppingToken)
    {
        var hubContext = _serviceProvider.GetRequiredService<IHubContext<TrackingHub>>();
        var groupName = $"tracking-{shipmentEvent.Payload.TrackingCode}";

        await hubContext.Clients.Group(groupName).SendAsync("ShipmentUpdate", new
        {
            trackingCode = shipmentEvent.Payload.TrackingCode,
            status = shipmentEvent.Payload.NewStatus,
            location = shipmentEvent.Payload.Location,
            description = shipmentEvent.Payload.Description,
            timestamp = shipmentEvent.Timestamp,
            sequence = shipmentEvent.Payload.Sequence
        }, stoppingToken);

        _logger.LogInformation("[INFO] Pushed SignalR update to group {Group}", groupName);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("[INFO] Shutting down Notification Service...");
        _channel?.Dispose();
        _connection?.Dispose();
        await base.StopAsync(cancellationToken);
    }

    private static string GetTopologyValue(IConfiguration config, string key, string defaultValue)
    {
        var value = config[key];
        return string.IsNullOrWhiteSpace(value) ? defaultValue : value;
    }
}