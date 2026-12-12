// =============================================================================
// NasSystem.IntegrationTests - OpenApiDocumentTests.cs
// API 参考由代码生成的 OpenAPI 文档承担，不再维护手写文档。
// 本测试保证文档端点可用、路由集合非空且包含关键端点。
// =============================================================================

namespace NasSystem.IntegrationTests;

using System.Net;
using System.Text.Json;
using FluentAssertions;
using Xunit;

/// <summary>
/// OpenAPI 文档冒烟测试：文档由路由注册生成，路由变更自动反映。
/// </summary>
public class OpenApiDocumentTests : IClassFixture<NasSystemWebApplicationFactory>
{
    private readonly HttpClient _client;

    public OpenApiDocumentTests(NasSystemWebApplicationFactory factory)
    {
        factory.EnsureDatabaseCreated();
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task OpenApiDocument_ContainsVersionedRoutes()
    {
        var response = await _client.GetAsync("/openapi/v1.json");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths")
            .EnumerateObject()
            .Select(p => p.Name)
            .ToList();

        paths.Should().Contain("/api/v1/files/search");
        paths.Should().Contain("/api/v1/file-shares");
        paths.Count.Should().BeGreaterThan(80);
    }
}
