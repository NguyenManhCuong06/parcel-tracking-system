using Microsoft.AspNetCore.SignalR;
using RabbitMQ.Client;
using System.Text;
using System.Text.Json;
using Shared.Events;

namespace Notification.Service;

public class TrackingHub : Hub
{
    public async Task SubscribeTrackingCode(string trackingCode)
    {
        var groupName = $"tracking-{trackingCode}";
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
        Console.WriteLine($"[INFO] Client {Context.ConnectionId} joined group {groupName}");
    }
}