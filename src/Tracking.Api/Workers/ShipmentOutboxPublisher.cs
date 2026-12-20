using System.Text;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using Tracking.Api.Data;

namespace Tracking.Api.Workers;

public sealed class ShipmentOutboxPublisher : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ShipmentOutboxPublisher> _logger;
    private readonly string _rabbitHost;
    private readonly int _rabbitPort;
    private readonly string _rabbitUser;
    private readonly string _rabbitPassword;
    private readonly string _exchange;
    private readonly string _queue;
    private readonly string _routingKey;
    private readonly int _maxDelaySeconds;
    private long? _retryingMessageId;
    private int _attempt;

    public ShipmentOutboxPublisher(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<ShipmentOutboxPublisher> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _rabbitHost = configuration["RABBITMQ_HOST"]
            ?? throw new InvalidOperationException("RABBITMQ_HOST must be configured.");
        _rabbitPort = int.Parse(configuration["RABBITMQ_PORT"]
            ?? throw new InvalidOperationException("RABBITMQ_PORT must be configured."));
        _rabbitUser = configuration["RABBITMQ_USERNAME"]
            ?? throw new InvalidOperationException("RABBITMQ_USERNAME must be configured.");
        _rabbitPassword = configuration["RABBITMQ_PASSWORD"]
            ?? throw new InvalidOperationException("RABBITMQ_PASSWORD must be configured.");
        _exchange = GetTopologyValue(configuration, "RABBITMQ_EXCHANGE", "shipment.events");
        _queue = GetTopologyValue(configuration, "RABBITMQ_QUEUE", "notification.shipment.events");
        _routingKey = GetTopologyValue(configuration, "RABBITMQ_ROUTING_KEY", "shipment.status.changed");
        _maxDelaySeconds = int.Parse(configuration["TRACKING_PUBLISH_MAX_DELAY_SECONDS"] ?? "30");
        if (_maxDelaySeconds <= 0)
            throw new InvalidOperationException("TRACKING_PUBLISH_MAX_DELAY_SECONDS must be a positive integer.");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PublishNextAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to read or update the shipment event outbox");
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
        }
    }

    private async Task PublishNextAsync(CancellationToken stoppingToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TrackingDbContext>();
        var message = await db.TrackingOutboxMessages
            .Where(item => item.PublishedAt == null)
            .OrderBy(item => item.Id)
            .FirstOrDefaultAsync(stoppingToken);

        if (message is null)
        {
            _retryingMessageId = null;
            _attempt = 0;
            await Task.Delay(TimeSpan.FromMilliseconds(500), stoppingToken);
            return;
        }

        if (_retryingMessageId != message.Id)
        {
            _retryingMessageId = message.Id;
            _attempt = 0;
        }
        _attempt++;

        _logger.LogInformation(
            "Publishing outbox event {EventId} for {TrackingCode} sequence {Sequence}, attempt {Attempt}",
            message.EventId,
            message.TrackingCode,
            message.Sequence,
            _attempt);

        try
        {
            await PublishAsync(message.EventJson, stoppingToken);
            message.PublishedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(stoppingToken);
            _logger.LogInformation(
                "Published outbox event {EventId} for {TrackingCode} sequence {Sequence}",
                message.EventId,
                message.TrackingCode,
                message.Sequence);
            _retryingMessageId = null;
            _attempt = 0;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var delaySeconds = Math.Min(Math.Pow(2, _attempt - 1), _maxDelaySeconds);
            _logger.LogWarning(
                ex,
                "Outbox publish attempt {Attempt} failed for event {EventId} ({TrackingCode}, sequence {Sequence}); retrying in {DelaySeconds}s",
                _attempt,
                message.EventId,
                message.TrackingCode,
                message.Sequence,
                delaySeconds);
            await Task.Delay(TimeSpan.FromSeconds(delaySeconds), stoppingToken);
        }
    }

    private async Task PublishAsync(string eventJson, CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _rabbitHost,
            Port = _rabbitPort,
            UserName = _rabbitUser,
            Password = _rabbitPassword
        };

        await using var connection = await factory.CreateConnectionAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(
                publisherConfirmationsEnabled: true,
                publisherConfirmationTrackingEnabled: true),
            stoppingToken);

        await channel.ExchangeDeclareAsync(_exchange, ExchangeType.Topic, durable: true, cancellationToken: stoppingToken);
        await channel.QueueDeclareAsync(
            _queue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);
        await channel.QueueBindAsync(
            _queue,
            _exchange,
            _routingKey,
            cancellationToken: stoppingToken);

        var body = Encoding.UTF8.GetBytes(eventJson);
        await channel.BasicPublishAsync(
            _exchange,
            _routingKey,
            mandatory: true,
            body,
            stoppingToken);
    }

    private static string GetTopologyValue(IConfiguration configuration, string key, string defaultValue)
    {
        var value = configuration[key];
        return string.IsNullOrWhiteSpace(value) ? defaultValue : value;
    }
}
