using MessagingServer.Endpoints;
using MessagingServer.Services;
using MessagingServer.Services.CommandHandlers.Abstractions;
using MessagingServer.Services.CommandHandlers.Groups;
using MessagingServer.Services.CommandHandlers.Messages;
using MessagingServer.Services.CommandHandlers.System;
using MessagingServer.Services.CommandHandlers.Users;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(new InMemoryUserStore());
builder.Services.AddSingleton<UserActionLogger>();
builder.Services.AddSingleton<ConnectionManager>();
builder.Services.AddSingleton<GroupManager>();
builder.Services.AddSingleton<MessageHistoryStore>();
builder.Services.AddSingleton<IMessageCommandHandler, ConnectCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, CreateUserCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, PingCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, DisconnectCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, SendMessageCommandHandler>();
builder.Services.AddSingleton<BroadcastMessageCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, CreateGroupCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, FindGroupsCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, JoinGroupCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, LeaveGroupCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, SendGroupMessageCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, GetHistoryCommandHandler>();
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
