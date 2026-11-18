using MessagingServer.Endpoints;
using MessagingServer.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<ConnectionManager>();
builder.Services.AddSingleton<IMessageCommandHandler, ConnectCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, SendMessageCommandHandler>();
builder.Services.AddSingleton<MessageHandler>();
builder.Services.AddTransient<WebSocketEndpoint>();

var app = builder.Build();

app.UseWebSockets();

app.MapGet("/", () => Results.Ok(new
{
    service = "In-memory WebSocket messaging server",
    websocketEndpoint = "/ws"
}));

app.MapGet("/ws", async (HttpContext context, WebSocketEndpoint endpoint) =>
    await endpoint.HandleAsync(context));

app.Run();
