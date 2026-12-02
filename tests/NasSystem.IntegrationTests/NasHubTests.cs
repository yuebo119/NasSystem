namespace NasSystem.IntegrationTests;

using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using FluentAssertions;
using NasSystem.Api.Hubs;
using NasSystem.Application.Notifications;
using Xunit;

public class NasHubTests
{
    [Fact]
    public async Task SubscribeToPath_UsesUserScopedGroup()
    {
        var hub = new NasHub(MockLogger.Instance, null!)
        {
            Context = new TestHubCallerContext("user-a", "connection-a"),
            Groups = new RecordingGroups()
        };

        await hub.SubscribeToPath("/docs");

        ((RecordingGroups)hub.Groups).Added.Should().Contain(("connection-a", "user:user-a:path:/docs"));
    }

    [Fact]
    public async Task SubscribeToAll_UsesUserScopedGroup()
    {
        var hub = new NasHub(MockLogger.Instance, null!)
        {
            Context = new TestHubCallerContext("user-a", "connection-a"),
            Groups = new RecordingGroups()
        };

        await hub.SubscribeToAll();

        ((RecordingGroups)hub.Groups).Added.Should().Contain(("connection-a", "user:user-a:all"));
    }

    [Fact]
    public async Task NotifyFileChanged_SendsOnlyToOwningUserGroups()
    {
        var clients = new RecordingClients();
        var service = new HubNotificationService(new TestHubContext(clients), new NasSystem.Infrastructure.Services.SystemDateTimeProvider());

        await service.NotifyFileChangedAsync(Guid.Parse("11111111-1111-1111-1111-111111111111"), "/docs",
            FileChangeType.Created, new { path = "/docs/a.txt" });

        clients.RequestedGroups.Should().Equal(
            "user:11111111-1111-1111-1111-111111111111:path:/docs",
            "user:11111111-1111-1111-1111-111111111111:all");
        clients.Proxy.Events.Should().Equal("FileChanged", "FileChanged");
    }

    private sealed class TestHubCallerContext(string userIdentifier, string connectionId) : HubCallerContext
    {
        public override string UserIdentifier => userIdentifier;
        public override string ConnectionId => connectionId;
        public override ClaimsPrincipal? User { get; } = new();
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override IFeatureCollection Features { get; } = new FeatureCollection();
        public override CancellationToken ConnectionAborted => CancellationToken.None;
        public override void Abort() { }
    }

    private sealed class RecordingGroups : IGroupManager
    {
        public List<(string ConnectionId, string GroupName)> Added { get; } = [];
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            Added.Add((connectionId, groupName));
            return Task.CompletedTask;
        }
        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class RecordingClients : IHubClients
    {
        public List<string> RequestedGroups { get; } = [];
        public RecordingProxy Proxy { get; } = new();
        public IClientProxy Group(string groupName)
        {
            RequestedGroups.Add(groupName);
            return Proxy;
        }
        public IClientProxy All => throw new NotSupportedException();
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
        public IClientProxy Client(string connectionId) => throw new NotSupportedException();
        public IClientProxy Clients(IReadOnlyList<string> stringIds) => throw new NotSupportedException();
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();
        public IClientProxy User(string userId) => throw new NotSupportedException();
        public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
    }

    private sealed class RecordingProxy : IClientProxy
    {
        public List<string> Events { get; } = [];
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            Events.Add(method);
            return Task.CompletedTask;
        }
    }

    private sealed class TestHubContext(IHubClients clients) : IHubContext<NasHub>
    {
        public IHubClients Clients => clients;
        public IGroupManager Groups { get; } = new RecordingGroups();
        public CancellationToken Aborted => CancellationToken.None;
    }

    private sealed class MockLogger : Microsoft.Extensions.Logging.ILogger<NasHub>
    {
        public static MockLogger Instance { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => false;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId,
            TState state, Exception? exception, Func<TState, Exception?, string> formatter) { }
    }
}
