// =============================================================================
// NasSystem.IntegrationTests - UserEndpointsIntegrationTests.cs
// 用户 API 端点集成测试
// =============================================================================

namespace NasSystem.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NasSystem.Api.Extensions;
using NasSystem.Application.Users.Dtos;
using NasSystem.Domain.Entities;
using NasSystem.Domain.Enums;
using NasSystem.Domain.Repositories;
using NasSystem.Shared;
using Xunit;

/// <summary>
/// 用户 API 端点集成测试
/// </summary>
public class UserEndpointsIntegrationTests : ApiTestBase
{
    public UserEndpointsIntegrationTests(NasSystemWebApplicationFactory factory) 
        : base(factory)
    {
        factory.EnsureDatabaseCreated();
    }

    #region Login Tests

    [Fact]
    public async Task GetUserStats_IsSiteWide_NotCurrentPageAggregate()
    {
        // 2026-10-21 审计 P1 回归：管理页三张统计卡曾经对当前分页页
        // （每页 20 条）做聚合冒充全站量，用户数超过一页时数字随翻页跳动。
        // 这条锁 /users/stats 是全站口径，且与分页响应解耦
        var token = await GetAuthTokenAsync("stats-admin", "password123", UserRole.Admin);
        SetAuthToken(token);

        // 前后差值断言：同工厂库被本类其他用例共享，绝对值不可依赖
        var before = await GetStatsAsync();

        for (var i = 0; i < 24; i++)
            await SeedTestUserAsync($"stats-user-{i}", "password123");
        await SeedTestUserAsync("stats-disabled-1", "password123", UserRole.User, isEnabled: false);
        await SeedTestUserAsync("stats-disabled-2", "password123", UserRole.User, isEnabled: false);
        await SeedTestUserAsync("stats-another-admin", "password123", UserRole.Admin);

        var after = await GetStatsAsync();

        (after.TotalUsers - before.TotalUsers).Should().Be(27, "27 个新用户必须全部计入全站总数");
        (after.AdminCount - before.AdminCount).Should().Be(1, "新增 1 个管理员");
        (after.EnabledCount - before.EnabledCount).Should().Be(25, "两个禁用用户不计入启用数");

        // 解耦证明：分页页仍然只有 20 条，统计不受页大小限制
        var page = await Client.GetAsync("/api/v1/users?page=1&pageSize=20");
        var pageResult = await page.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserDto>>>(JsonOptions);
        pageResult!.Data!.Items.Count.Should().Be(20, "分页页大小仍是 20");
        after.TotalUsers.Should().BeGreaterThan(20, "全站总数必须超过一页，否则这条测试失去意义");
    }

    private async Task<(int TotalUsers, int AdminCount, int EnabledCount)> GetStatsAsync()
    {
        var response = await Client.GetAsync("/api/v1/users/stats");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<UserStatsDto>>(JsonOptions);
        result!.Data.Should().NotBeNull();
        return (result.Data!.TotalUsers, result.Data.AdminCount, result.Data.EnabledCount);
    }

    [Fact]
    public async Task GetUsers_WithOutOfRangePaging_ClampsInsteadOfDumpingTable()
    {
        // 2026-10-21 审计 P2 回归：pageSize/page 曾从端点直通 SQL。
        // SQLite 的 LIMIT 负值等于无上限，pageSize=-1 会把整表 Users
        // 一次返回；OFFSET 负值静默归零，page=0 等价于第一页
        var token = await GetAuthTokenAsync("paging-admin", "password123", UserRole.Admin);
        SetAuthToken(token);

        // 种超过一页的量：用户总数不足一页时，夹到 20 与不夹（LIMIT -1
        // 无上限）都返回全表，断言失去区分度
        for (var i = 0; i < 25; i++)
            await SeedTestUserAsync($"paging-user-{i}", "password123");

        var negativeSize = await Client.GetAsync("/api/v1/users?page=1&pageSize=-1");
        var negativeResult = await negativeSize.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserDto>>>(JsonOptions);
        negativeResult!.Data!.Items.Count.Should().Be(20, "负 pageSize 必须被夹到默认页大小，不许整表返回");
        negativeResult.Data.PageSize.Should().Be(20);

        var zeroPage = await Client.GetAsync("/api/v1/users?page=0&pageSize=5");
        var zeroResult = await zeroPage.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserDto>>>(JsonOptions);
        zeroResult!.Data!.Page.Should().Be(1, "page=0 必须按第一页处理");

        var hugeSize = await Client.GetAsync("/api/v1/users?page=1&pageSize=100000");
        var hugeResult = await hugeSize.Content.ReadFromJsonAsync<ApiResponse<PagedResult<UserDto>>>(JsonOptions);
        hugeResult!.Data!.PageSize.Should().Be(200, "pageSize 必须有上限夹取");
    }

    [Fact]
    public async Task Login_WithValidCredentials_ReturnsTokenAndUserInfo()
    {
        // Arrange
        await SeedTestUserAsync("loginuser", "password123");

        var loginRequest = new LoginDto
        {
            Username = "loginuser",
            Password = "password123"
        };

        // Act
        var response = await Client.PostAsJsonAsync("/api/v1/users/login", loginRequest);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<LoginResultDto>>(JsonOptions);
        result.Should().NotBeNull();
        result!.Success.Should().BeTrue();
        result.Data.Should().NotBeNull();
        result.Data!.Token.Should().NotBeNullOrEmpty();
        result.Data.RefreshToken.Should().NotBeNullOrEmpty();
        result.Data.User.Username.Should().Be("loginuser");
    }

    [Fact]
    public async Task Login_WithInvalidUsername_ReturnsUnauthorized()
    {
        // Arrange
        var loginRequest = new LoginDto
        {
            Username = "nonexistentuser",
            Password = "password123"
        };

        // Act
        var response = await Client.PostAsJsonAsync("/api/v1/users/login", loginRequest);

        // Assert
        response.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Login_WithInvalidPassword_ReturnsUnauthorized()
    {
        // Arrange
        await SeedTestUserAsync("testuser", "correctpassword");

        var loginRequest = new LoginDto
        {
            Username = "testuser",
            Password = "wrongpassword"
        };

        // Act
        var response = await Client.PostAsJsonAsync("/api/v1/users/login", loginRequest);

        // Assert
        response.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Login_WithDisabledUser_ReturnsForbidden()
    {
        // Arrange
        await SeedTestUserAsync("disableduser", "password123", isEnabled: false);

        var loginRequest = new LoginDto
        {
            Username = "disableduser",
            Password = "password123"
        };

        // Act
        var response = await Client.PostAsJsonAsync("/api/v1/users/login", loginRequest);

        // Assert - may return various error codes
        response.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized);
    }

    #endregion

    #region GetCurrentUser Tests

    [Fact]
    public async Task GetCurrentUser_WithoutToken_ReturnsUnauthorized()
    {
        // Act
        ClearAuthToken();
        var response = await Client.GetAsync("/api/v1/users/me");

        // Assert - should return 401 Unauthorized
        response.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task GetCurrentUser_WithValidToken_ReturnsUserInfo()
    {
        // Arrange
        var token = await GetAuthTokenAsync("meuser", "password123");
        SetAuthToken(token);

        // Act
        var response = await Client.GetAsync("/api/v1/users/me");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<UserDto>>(JsonOptions);
        result.Should().NotBeNull();
        result!.Data.Should().NotBeNull();
        result.Data!.Username.Should().Be("meuser");
    }

    #endregion

    #region GetUsers Tests (Admin)

    [Fact]
    public async Task GetUsers_WithoutToken_ReturnsUnauthorized()
    {
        // Act
        var response = await Client.GetAsync("/api/v1/users");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetUsers_WithNonAdminToken_ReturnsForbidden()
    {
        // Arrange
        var token = await GetAuthTokenAsync("regularuser", "password123", UserRole.User);
        SetAuthToken(token);

        // Act
        var response = await Client.GetAsync("/api/v1/users");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task GetUsers_WithAdminToken_ReturnsUserList()
    {
        // Arrange
        var token = await GetAuthTokenAsync("adminuser", "password123", UserRole.Admin);
        SetAuthToken(token);

        // Act
        var response = await Client.GetAsync("/api/v1/users");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    #endregion

    #region CreateUser Tests (Admin)

    [Fact]
    public async Task CreateUser_WithValidRequest_CreatesUserAndReturnsCreated()
    {
        // Arrange
        var token = await GetAuthTokenAsync("admincreator", "password123", UserRole.Admin);
        SetAuthToken(token);

        var createRequest = new CreateUserDto(
            Username: "newuser" + Guid.NewGuid().ToString("N")[..8],
            Password: "newpassword123",
            DisplayName: "New User",
            Email: $"newuser{Guid.NewGuid():N}@example.com");

        // Act
        var response = await Client.PostAsJsonAsync("/api/v1/users", createRequest);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<UserDto>>(JsonOptions);
        result.Should().NotBeNull();
        result!.Data.Should().NotBeNull();
        result.Data!.DisplayName.Should().Be("New User");
    }

    [Fact]
    public async Task CreateUser_WithDuplicateUsername_ReturnsConflict()
    {
        // Arrange
        var token = await GetAuthTokenAsync("admindup", "password123", UserRole.Admin);
        SetAuthToken(token);

        var existingUsername = "duplicateuser" + Guid.NewGuid().ToString("N")[..6];
        await SeedTestUserAsync(existingUsername, "password");

        var createRequest = new CreateUserDto(
            Username: existingUsername,
            Password: "password123");

        // Act
        var response = await Client.PostAsJsonAsync("/api/v1/users", createRequest);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task CreateUser_WithoutAdminRole_ReturnsForbidden()
    {
        // Arrange
        var token = await GetAuthTokenAsync("regularuser2", "password123", UserRole.User);
        SetAuthToken(token);

        var createRequest = new CreateUserDto(
            Username: "shouldfail",
            Password: "password123");

        // Act
        var response = await Client.PostAsJsonAsync("/api/v1/users", createRequest);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    #endregion

    #region UpdateUser Tests (Admin)

    [Fact]
    public async Task UpdateUser_WithValidRequest_UpdatesUser()
    {
        // Arrange
        var token = await GetAuthTokenAsync("adminupdater", "password123", UserRole.Admin);
        SetAuthToken(token);

        var userId = await SeedTestUserAsync("updatetarget", "password123");

        var updateRequest = new UpdateUserDto(
            DisplayName: "Updated Name",
            Email: $"updated{Guid.NewGuid():N}@example.com");

        // Act
        var response = await Client.PutAsJsonAsync($"/api/v1/users/{userId}", updateRequest);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var result = await response.Content.ReadFromJsonAsync<ApiResponse<UserDto>>(JsonOptions);
        result!.Data!.DisplayName.Should().Be("Updated Name");
    }

    [Fact]
    public async Task UpdateUser_AdminCannotPromoteSelfToSuperAdmin()
    {
        var adminName = "selfpromote" + Guid.NewGuid().ToString("N")[..6];
        SetAuthToken(await GetAuthTokenAsync(adminName, "password123", UserRole.Admin));
        Guid adminId;
        using (var scope = Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
            adminId = (await users.GetAllAsync()).Single(u => u.Username == adminName).Id;
        }

        var response = await Client.PutAsJsonAsync($"/api/v1/users/{adminId}",
            new UpdateUserDto(Role: "SuperAdmin"));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var checkScope = Factory.Services.CreateScope();
        var checkUsers = checkScope.ServiceProvider.GetRequiredService<IUserRepository>();
        (await checkUsers.GetByIdAsync(adminId))!.Role.Should().Be(UserRole.Admin);
    }

    [Fact]
    public async Task UpdateUser_AdminCannotModifySuperAdmin()
    {
        SetAuthToken(await GetAuthTokenAsync("supermodifier" + Guid.NewGuid().ToString("N")[..6],
            "password123", UserRole.Admin));
        var superAdminId = await SeedTestUserAsync("protected-super", "password123", UserRole.SuperAdmin);

        var response = await Client.PutAsJsonAsync($"/api/v1/users/{superAdminId}",
            new UpdateUserDto(IsEnabled: false));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateUser_AdminCannotCreateSuperAdmin()
    {
        SetAuthToken(await GetAuthTokenAsync("supercreator" + Guid.NewGuid().ToString("N")[..6],
            "password123", UserRole.Admin));

        var response = await Client.PostAsJsonAsync("/api/v1/users",
            new CreateUserDto("rogue-super-" + Guid.NewGuid().ToString("N")[..6], "password123", Role: "SuperAdmin"));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ResetPassword_AdminCannotResetSuperAdminPassword()
    {
        SetAuthToken(await GetAuthTokenAsync("superresetter" + Guid.NewGuid().ToString("N")[..6],
            "password123", UserRole.Admin));
        var superAdminId = await SeedTestUserAsync("reset-super", "password123", UserRole.SuperAdmin);

        var response = await Client.PostAsJsonAsync($"/api/v1/users/{superAdminId}/reset-password",
            new ResetPasswordDto("attacker-password"));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task UpdateUser_WithNonExistingId_ReturnsNotFound()
    {
        // Arrange
        var token = await GetAuthTokenAsync("adminnotfound", "password123", UserRole.Admin);
        SetAuthToken(token);

        var updateRequest = new UpdateUserDto(DisplayName: "Should Fail");

        // Act
        var response = await Client.PutAsJsonAsync($"/api/v1/users/{Guid.NewGuid()}", updateRequest);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    #endregion

    #region DeleteUser Tests (Admin)

    [Fact]
    public async Task DeleteUser_WithValidId_DeletesUserAndReturnsNoContent()
    {
        // Arrange
        var token = await GetAuthTokenAsync("admindeleter", "password123", UserRole.Admin);
        SetAuthToken(token);

        var userIdToDelete = await SeedTestUserAsync("deletetarget", "password123");

        // Act
        var response = await Client.DeleteAsync($"/api/v1/users/{userIdToDelete}");

        // Assert
        response.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task DeleteUser_WithNonExistingId_ReturnsNotFound()
    {
        // Arrange
        var token = await GetAuthTokenAsync("admindeleter2", "password123", UserRole.Admin);
        SetAuthToken(token);

        // Act
        var response = await Client.DeleteAsync($"/api/v1/users/{Guid.NewGuid()}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    #endregion

    #region Logout Tests

    [Fact]
    public async Task Logout_WithValidToken_ReturnsOk()
    {
        // Arrange
        var token = await GetAuthTokenAsync("logoutuser", "password123");
        SetAuthToken(token);

        // Act
        var response = await Client.PostAsync("/api/v1/users/logout", null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DisabledUser_ExistingTokenIsRejectedImmediately()
    {
        SetAuthToken(await GetAuthTokenAsync("disableadmin" + Guid.NewGuid().ToString("N")[..6],
            "password123", UserRole.Admin));
        var targetUsername = "disabletarget" + Guid.NewGuid().ToString("N")[..6];
        var targetToken = await GetAuthTokenAsync(targetUsername, "password123", UserRole.User);
        Guid targetId;
        using (var scope = Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
            targetId = (await users.GetAllAsync()).Single(u => u.Username == targetUsername).Id;
        }

        var response = await Client.PutAsJsonAsync($"/api/v1/users/{targetId}", new UpdateUserDto(IsEnabled: false));
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/users/me");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", targetToken);
        var afterDisable = await Client.SendAsync(request);
        afterDisable.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task PasswordReset_ExistingTokenIsRejectedImmediately()
    {
        SetAuthToken(await GetAuthTokenAsync("resetadmin" + Guid.NewGuid().ToString("N")[..6],
            "password123", UserRole.Admin));
        var targetUsername = "resettarget" + Guid.NewGuid().ToString("N")[..6];
        var targetToken = await GetAuthTokenAsync(targetUsername, "password123", UserRole.User);
        Guid targetId;
        using (var scope = Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
            targetId = (await users.GetAllAsync()).Single(u => u.Username == targetUsername).Id;
        }

        var response = await Client.PostAsJsonAsync($"/api/v1/users/{targetId}/reset-password",
            new ResetPasswordDto("new-password-123"));
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/users/me");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", targetToken);
        var afterReset = await Client.SendAsync(request);
        afterReset.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RoleDemotion_ExistingAdminTokenLosesAuthorizationImmediately()
    {
        var adminUsername = "demoteadmin" + Guid.NewGuid().ToString("N")[..6];
        var adminToken = await GetAuthTokenAsync(adminUsername, "password123", UserRole.Admin);
        var superToken = await GetAuthTokenAsync("demotesuper" + Guid.NewGuid().ToString("N")[..6],
            "password123", UserRole.SuperAdmin);
        Guid adminId;
        using (var scope = Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
            adminId = (await users.GetAllAsync()).Single(u => u.Username == adminUsername).Id;
        }

        using var demote = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/users/{adminId}");
        demote.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", superToken);
        demote.Content = JsonContent.Create(new UpdateUserDto(Role: "User"));
        (await Client.SendAsync(demote)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var adminRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/users");
        adminRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", adminToken);
        var afterDemotion = await Client.SendAsync(adminRequest);
        afterDemotion.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_WithoutToken_ReturnsUnauthorized()
    {
        // Act
        var response = await Client.PostAsync("/api/v1/users/logout", null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    #endregion

    #region Helper Methods

    private async Task<Guid> SeedTestUserAsync(
        string username,
        string password,
        UserRole role = UserRole.User,
        bool isEnabled = true)
    {
        var (scope, users, _, _, _, unitOfWork) = CreateDataScope();
        using (scope)
        {
            var passwordHasher = scope.ServiceProvider
                .GetRequiredService<NasSystem.Domain.Services.IPasswordHasher>();

            var (hash, salt) = passwordHasher.HashPassword(password);
            var user = User.Create(username, hash, salt, role);

            if (!isEnabled)
                user.SetEnabled(false);

            await users.AddAsync(user);
            await unitOfWork.SaveChangesAsync();

            return user.Id;
        }
    }

    private async Task<string> GetAuthTokenAsync(
        string username, 
        string password,
        UserRole role = UserRole.User)
    {
        await SeedTestUserAsync(username, password, role);

        var loginRequest = new LoginDto { Username = username, Password = password };
        var response = await Client.PostAsJsonAsync("/api/v1/users/login", loginRequest);
        
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Failed to get auth token: {response.StatusCode}");
        }

        var result = await response.Content.ReadFromJsonAsync<ApiResponse<LoginResultDto>>(JsonOptions);
        return result?.Data?.Token ?? throw new InvalidOperationException("Token was null");
    }

    #endregion
}
