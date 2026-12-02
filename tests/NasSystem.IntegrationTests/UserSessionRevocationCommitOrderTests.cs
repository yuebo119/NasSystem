namespace NasSystem.IntegrationTests;

using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NasSystem.Application;
using NasSystem.Application.Users;
using NasSystem.Application.Users.Dtos;
using NasSystem.Domain.Common;
using NasSystem.Domain.Entities;
using NasSystem.Domain.Enums;
using NasSystem.Domain.Repositories;
using NasSystem.Domain.Services;
using NasSystem.Infrastructure;
using Xunit;

public class UserSessionRevocationCommitOrderTests
{
    [Fact]
    public async Task SessionRevokedEvent_IsDispatchedOnlyAfterTokenVersionCommit()
    {
        RecordingDispatcher.ObservedVersions.Clear();
        var dbPath = Path.Combine(Path.GetTempPath(), $"RevokeOrder_{Guid.NewGuid():N}.db");
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = $"Data Source={dbPath};Pooling=False",
                ["Jwt:SecretKey"] = "integration-test-secret-key-with-adequate-length-32",
                ["Jwt:Issuer"] = "NasSystem",
                ["Jwt:Audience"] = "NasSystemUsers",
            }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddInfrastructureServices(config);
        services.AddApplicationServices();
        services.Configure<NasSystem.Application.Common.JwtSettings>(config.GetSection("Jwt"));
        services.AddScoped<IDomainEventDispatcher, RecordingDispatcher>();
        using var provider = services.BuildServiceProvider();
        try
        {
            provider.InitializeDatabaseAsync().GetAwaiter().GetResult();
            Guid userId;
            using (var scope = provider.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
                var (hash, salt) = hasher.HashPassword("password123");
                var user = User.Create("revoke-order", hash, salt);
                await users.AddAsync(user);
                await unitOfWork.SaveChangesAsync();
                userId = user.Id;
            }

            using (var scope = provider.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<IUserService>();
                var result = await users.UpdateAsync(userId, new UpdateUserDto(Role: "Admin"),
                    Guid.NewGuid(), UserRole.SuperAdmin);
                result.IsSuccess.Should().BeTrue();
            }

            RecordingDispatcher.ObservedVersions.Should().Equal(new int?[] { 1 },
                "事件处理器必须读到已提交的 TokenVersion，而不是事务前的旧值");
        }
        finally
        {
            File.Delete(dbPath);
        }
    }

    private sealed class RecordingDispatcher(IServiceProvider services) : IDomainEventDispatcher
    {
        public static List<int?> ObservedVersions { get; } = [];

        public async Task DispatchAsync(IDomainEvent domainEvent, CancellationToken cancellationToken = default)
        {
            if (domainEvent is not NasSystem.Domain.Events.UserSessionRevokedEvent revoked)
                return;
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
            var user = await users.GetByIdAsync(revoked.UserId, cancellationToken);
            ObservedVersions.Add(user?.TokenVersion);
        }

        public async Task DispatchAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken = default)
        {
            foreach (var domainEvent in domainEvents)
                await DispatchAsync(domainEvent, cancellationToken);
        }
    }
}
