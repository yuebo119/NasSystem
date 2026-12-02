// =============================================================================
// NasSystem.Api - AuthenticationExtensions.cs
// 认证配置扩展
// =============================================================================

namespace NasSystem.Api.Extensions;

using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using NasSystem.Application.Common;
using NasSystem.Domain.Repositories;
using NasSystem.Infrastructure.Services;

/// <summary>
/// 认证配置扩展方法
/// </summary>
public static class AuthenticationExtensions
{
    /// <summary>
    /// 添加 JWT 认证服务
    /// </summary>
    public static IServiceCollection AddJwtAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        // 绑定 JWT 配置
        var jwtSettings = new JwtSettings();
        configuration.GetSection(JwtSettings.SectionName).Bind(jwtSettings);
        services.Configure<JwtSettings>(configuration.GetSection(JwtSettings.SectionName));

        // ITM-N1：密钥只能来自环境变量/用户机密。占位符或缺失时：
        // 生产环境 fail-fast；非生产环境自动生成进程级临时随机密钥并告警。
        // 必须在服务注册期执行（AddJwtBearer 的 options 委托是惰性的，届时容器已只读）。
        if (string.IsNullOrWhiteSpace(jwtSettings.SecretKey) || jwtSettings.SecretKey == "<SET-VIA-ENV>")
        {
            if (!environment.IsProduction())
            {
                jwtSettings.SecretKey = Convert.ToBase64String(
                    System.Security.Cryptography.RandomNumberGenerator.GetBytes(64));
                Serilog.Log.Warning("JWT SecretKey 未配置，已生成临时随机密钥（重启后所有令牌失效）。生产环境请设置环境变量 Jwt__SecretKey");
            }
            else
            {
                throw new InvalidOperationException(
                    "JWT SecretKey 未配置：请通过环境变量 Jwt__SecretKey 注入至少 32 字符的强密钥");
            }
        }

        // 解析后的密钥回灌 DI Options——JwtService(IOptions<JwtSettings>) 与认证中间件同源
        services.Configure<JwtSettings>(o => o.SecretKey = jwtSettings.SecretKey);

        // 配置认证
        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
        })
        .AddJwtBearer(options =>
        {

            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.SecretKey));

            // 关掉 inbound claim 类型映射：默认映射会把 sub/role/name 等短名改写成
            // WS-Fed 长 URI，每请求多一次逐条查表与 ClaimsIdentity 重建。
            // JwtService 已显式写 ClaimTypes.NameIdentifier / Name / Role 长名，
            // 端点一律 FindFirst(ClaimTypes.NameIdentifier)、策略一律 RequireRole，
            // 关掉后取值与授权判定都不变（由 UserEndpointsIntegrationTests 的
            // 无管理员角色返回 403 一条锁住）。
            options.MapInboundClaims = false;

            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = key,
                ValidateIssuer = jwtSettings.ValidateIssuer,
                ValidIssuer = jwtSettings.Issuer,
                ValidateAudience = jwtSettings.ValidateAudience,
                ValidAudience = jwtSettings.Audience,
                ValidateLifetime = jwtSettings.ValidateLifetime,
                ClockSkew = TimeSpan.FromSeconds(jwtSettings.ClockSkewSeconds),
                RequireExpirationTime = true
            };

            // SignalR 和文件下载支持: 从查询参数获取令牌
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    var accessToken = context.Request.Query["access_token"];
                    // 也支持 "token" 参数（前端使用）
                    if (string.IsNullOrEmpty(accessToken))
                    {
                        accessToken = context.Request.Query["token"];
                    }
                    
                    var path = context.HttpContext.Request.Path;

                    // 【保留论证】为什么允许 query string 传令牌（看似违反安全惯例）：
                    // ① SignalR 的 WebSocket 握手协议无法携带自定义 Header，query 是规范允许的唯一通道；
                    // ② 前端下载/预览已改走 fetch+Authorization 头，此处保留 download/thumbnails 白名单
                    //    仅服务于 <img>/<video> 标签直接引用 URL 的场景（标签无法设头）。
                    // 风险收窄三件套：路径白名单（仅 3 段前缀）+ JWT 短时效 + 不落浏览器历史
                    // （前端经 blob objectURL 引用）。扩大白名单需重新评审。
                    if (!string.IsNullOrEmpty(accessToken) && 
                        (path.StartsWithSegments("/hubs") || 
                         path.StartsWithSegments("/api/v1/files/download") ||
                         path.StartsWithSegments("/api/v1/thumbnails")))
                    {
                        context.Token = accessToken;
                    }

                    return Task.CompletedTask;
                },
                OnTokenValidated = async context =>
                {
                    var principal = context.Principal;
                    var idClaim = principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                    var versionClaim = principal?.FindFirst(JwtService.TokenVersionClaim)?.Value;
                    if (!Guid.TryParse(idClaim, out var userId) || !int.TryParse(versionClaim, out var tokenVersion))
                    {
                        context.Fail("令牌缺少用户或会话版本");
                        return;
                    }

                    var users = context.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
                    var user = await users.GetByIdAsync(userId, context.HttpContext.RequestAborted);
                    if (user is null || !user.IsEnabled || user.TokenVersion != tokenVersion)
                    {
                        context.Fail("用户已禁用、删除或会话已撤销");
                        return;
                    }

                    // 角色以数据库当前值为准，避免降权后旧令牌继续通过 RequireAdmin
                    var identity = (ClaimsIdentity)principal!.Identity!;
                    var existingRole = identity.FindFirst(ClaimTypes.Role);
                    if (existingRole is not null)
                        identity.RemoveClaim(existingRole);
                    identity.AddClaim(new Claim(ClaimTypes.Role, user.Role.ToString()));
                },
                OnAuthenticationFailed = context =>
                {
                    // 令牌过期时添加特殊头
                    if (context.Exception.GetType() == typeof(SecurityTokenExpiredException))
                    {
                        context.Response.Headers.Append("Token-Expired", "true");
                    }
                    return Task.CompletedTask;
                }
            };
        });

        // 配置授权策略
        services.AddAuthorizationBuilder()
            .AddPolicy("RequireAdmin", policy =>
                policy.RequireRole("SuperAdmin", "Admin"))
            .AddPolicy("RequireSuperAdmin", policy =>
                policy.RequireRole("SuperAdmin"))
            .AddPolicy("RequireUser", policy =>
                policy.RequireRole("SuperAdmin", "Admin", "User"));

        return services;
    }

    /// <summary>
    /// 使用认证和授权中间件
    /// </summary>
    public static IApplicationBuilder UseJwtAuthentication(this IApplicationBuilder app)
    {
        app.UseAuthentication();
        app.UseAuthorization();
        return app;
    }
}
