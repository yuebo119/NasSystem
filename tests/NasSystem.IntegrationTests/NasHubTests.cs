namespace NasSystem.IntegrationTests;

using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using FluentAssertions;
using NasSystem.Api.Hubs;
using NasSystem.Application.Notifications;
using Xunit;

public class NasHubTests : ApiTestBase
{
    public NasHubTests(NasSystemWebApplicationFactory factory) : base(factory)
    {
        factory.EnsureDatabaseCreated();
    }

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

    [Fact]
    public async Task SessionRevoked_NotifiesOnlyAffectedUser()
    {
        var clients = new RecordingClients();
        var handler = new UserSessionRevokedHandler(new TestHubContext(clients),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<UserSessionRevokedHandler>.Instance);
        var userId = Guid.NewGuid();

        await handler.HandleAsync(new NasSystem.Domain.Events.UserSessionRevokedEvent(userId));

        clients.RequestedUsers.Should().Equal(userId.ToString());
        clients.Proxy.Events.Should().Equal("SessionRevoked");
    }

    [Fact]
    public async Task SessionPolling_WhenRevoked_SendsEventAndAbortsConnection()
    {
        var username = "hub-revoke-" + Guid.NewGuid().ToString("N")[..6];
        await GetAuthTokenAsync(username);
        Guid userId;
        using (var scope = Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<NasSystem.Domain.Repositories.IUserRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<NasSystem.Domain.Common.IUnitOfWork>();
            var user = (await users.GetAllAsync()).Single(u => u.Username == username);
            user.UpdateRole(NasSystem.Domain.Enums.UserRole.Admin);
            await users.UpdateAsync(user);
            await unitOfWork.SaveChangesAsync();
            userId = user.Id;
        }
        var clients = new RecordingClients();
        var context = new TestHubCallerContext(userId.ToString(), "revoked-connection");
        using var validationScope = Factory.Services.CreateScope();
        var hub = new NasHub(MockLogger.Instance,
            validationScope.ServiceProvider.GetRequiredService<NasSystem.Domain.Repositories.IUserRepository>(),
            TimeSpan.FromMilliseconds(5))
        {
            Context = context,
            Clients = clients
        };

        await hub.ValidateSessionLoopAsync(userId, tokenVersion: 0);

        context.WasAborted.Should().BeTrue();
        clients.RequestedUsers.Should().Equal(userId.ToString());
        clients.Proxy.Events.Should().Equal("SessionRevoked");
    }

    private sealed class TestHubCallerContext(string userIdentifier, string connectionId) : HubCallerContext
    {
        public bool WasAborted { get; private set; }
        public override string UserIdentifier => userIdentifier;
        public override string ConnectionId => connectionId;
        public override ClaimsPrincipal? User { get; } = new();
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override IFeatureCollection Features { get; } = new FeatureCollection();
        public override CancellationToken ConnectionAborted => CancellationToken.None;
        public override void Abort() => WasAborted = true;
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

    private sealed class RecordingClients : IHubClients, IHubCallerClients
    {
        public List<string> RequestedGroups { get; } = [];
        public List<string> RequestedUsers { get; } = [];
        public RecordingProxy Proxy { get; } = new();
        public IClientProxy Caller => throw new NotSupportedException();
        public IClientProxy Others => throw new NotSupportedException();
        public IClientProxy OthersInGroup(string groupName) => throw new NotSupportedException();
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
        public IClientProxy User(string userId)
        {
            RequestedUsers.Add(userId);
            return Proxy;
        }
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
