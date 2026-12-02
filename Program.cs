using MessagingServer.Endpoints;
using MessagingServer.Services;
using MessagingServer.Services.CommandHandlers.Abstractions;
using MessagingServer.Services.CommandHandlers.Groups;
using MessagingServer.Services.CommandHandlers.Messages;
using MessagingServer.Services.CommandHandlers.System;
using MessagingServer.Services.CommandHandlers.Users;
using Microsoft.AspNetCore.Http.Features;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(new InMemoryUserStore());
builder.Services.AddSingleton<UserActionLogger>();
builder.Services.AddSingleton<ConnectionManager>();
builder.Services.AddSingleton<TemporaryFileStore>();
builder.Services.AddSingleton<GroupManager>();
builder.Services.AddSingleton<MessageHistoryStore>();
builder.Services.AddSingleton<IMessageCommandHandler, ConnectCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, CreateUserCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, PingCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, DisconnectCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, GetOnlineUsersCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, SendMessageCommandHandler>();
builder.Services.AddSingleton<BroadcastMessageCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, CreateGroupCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, FindGroupsCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, JoinGroupCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, LeaveGroupCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, SendGroupMessageCommandHandler>();
builder.Services.AddSingleton<IMessageCommandHandler, GetHistoryCommandHandler>();
builder.Services.AddSingleton<MessageHandler>();
builder.Services.AddTransient<FilesEndpoint>();
builder.Services.AddTransient<WebSocketEndpoint>();

builder.Services.Configure<FormOptions>(options =>
    options.MultipartBodyLengthLimit = TemporaryFileStore.MaximumRequestSizeBytes);
builder.WebHost.ConfigureKestrel(options =>
    options.Limits.MaxRequestBodySize = TemporaryFileStore.MaximumRequestSizeBytes);

var app = builder.Build();
_ = app.Services.GetRequiredService<TemporaryFileStore>();

app.UseWebSockets();

app.MapGet("/", () => Results.Ok(new
{
    service = "In-memory WebSocket messaging server",
    websocketEndpoint = "/ws"
}));

app.MapGet("/ws", async (HttpContext context, WebSocketEndpoint endpoint) =>
    await endpoint.HandleAsync(context));


app.MapPost("/api/files", (HttpContext context, FilesEndpoint endpoint, CancellationToken cancellationToken) =>
    endpoint.UploadAsync(context, cancellationToken));


app.MapGet("/api/files/{fileId:guid}", (Guid fileId, HttpContext context, FilesEndpoint endpoint) =>
    endpoint.DownloadAsync(context, fileId));

app.Run();
