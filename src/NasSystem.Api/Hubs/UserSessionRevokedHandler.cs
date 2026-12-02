namespace NasSystem.Api.Hubs;

using Microsoft.AspNetCore.SignalR;
using NasSystem.Domain.Events;
using NasSystem.Domain.Services;

/// <summary>用户安全状态变化时立即通知该用户的在线连接退出。</summary>
public sealed class UserSessionRevokedHandler(
    IHubContext<NasHub> hubContext) : IDomainEventHandler<UserSessionRevokedEvent>
{
    public Task HandleAsync(UserSessionRevokedEvent domainEvent, CancellationToken cancellationToken = default) =>
        hubContext.Clients.User(domainEvent.UserId.ToString())
            .SendAsync("SessionRevoked", cancellationToken);
}
