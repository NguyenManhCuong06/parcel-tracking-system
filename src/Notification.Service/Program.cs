using Notification.Service;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSignalR();
builder.Services.AddHostedService<Worker>();

var app = builder.Build();

app.MapHub<TrackingHub>("/trackinghub");
app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }));

app.Run();