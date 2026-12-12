// =============================================================================
// NasSystem.UnitTests - ApiReferenceRouteTests.cs
// docs/API_REFERENCE.md 与 Minimal API 路由注册的双向对账。
// 文档里每个 /api/v1 路由都必须在代码中注册，反之亦然；
// 公共 API 变更必须同次提交同步文档（CONVENTIONS §8.3）。
// =============================================================================

namespace NasSystem.UnitTests.Architecture;

using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

/// <summary>
/// API 文档与代码路由的一致性门禁。
/// </summary>
public sealed partial class ApiReferenceRouteTests
{
    private static readonly string RepoRoot = FindRepoRoot();

    [Fact]
    public void ApiReference_AndRegisteredRoutes_AreInSync()
    {
        var codeRoutes = ExtractCodeRoutes();
        var docRoutes = ExtractDocRoutes();

        // 只对账版本化端点；/api/version 之类不带 v1 的运维端点不在本文档口径内。
        var codeV1 = codeRoutes.Where(r => r.StartsWith("/api/v1/", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        var docV1 = docRoutes.Where(r => r.StartsWith("/api/v1/", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);

        var undocumented = codeV1.Except(docV1).OrderBy(r => r, StringComparer.Ordinal).ToList();
        var stale = docV1.Except(codeV1).OrderBy(r => r, StringComparer.Ordinal).ToList();

        undocumented.Should().BeEmpty("代码已注册但 API_REFERENCE.md 未记录的路由（补文档或删端点）");
        stale.Should().BeEmpty("API_REFERENCE.md 记录但代码未注册的路由（删文档或补端点）");
    }

    private static IEnumerable<string> ExtractCodeRoutes()
    {
        var groupDeclaration = new Regex(
            @"(?:var\s+)?(?<var>\w+)\s*=\s*\w+\.MapGroup\(\s*""(?<path>[^""]+)""",
            RegexOptions.Compiled);
        var routeDeclaration = new Regex(
            @"(?<var>\w+)\.Map(?:Get|Post|Put|Delete|Patch)\(\s*""(?<path>[^""]*)""",
            RegexOptions.Compiled);
        var appRouteDeclaration = new Regex(
            @"app\.Map(?:Get|Post|Put|Delete|Patch)\(\s*""(?<path>[^""]*)""",
            RegexOptions.Compiled);

        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepoRoot, "src", "NasSystem.Api"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            var source = File.ReadAllText(file);

            // app 上的绝对路由（不挂在 apiGroup 下）
            foreach (Match match in appRouteDeclaration.Matches(source))
            {
                yield return Normalize(match.Groups["path"].Value);
            }

            var groups = groupDeclaration.Matches(source)
                .ToDictionary(m => m.Groups["var"].Value, m => m.Groups["path"].Value);

            foreach (Match match in routeDeclaration.Matches(source))
            {
                var path = match.Groups["path"].Value;
                var variable = match.Groups["var"].Value;
                if (!groups.TryGetValue(variable, out var prefix))
                {
                    continue;
                }

                var full = prefix + path;
                if (!full.StartsWith("/api/v1", StringComparison.Ordinal))
                {
                    full = "/api/v1" + full;
                }

                yield return Normalize(full);
            }
        }
    }

    private static IEnumerable<string> ExtractDocRoutes()
    {
        var doc = File.ReadAllText(Path.Combine(RepoRoot, "docs", "API_REFERENCE.md"));
        var boldRoute = new Regex(@"\*\*(?:GET|POST|PUT|DELETE|PATCH)\*\*\s*`(?<path>[^`]+)`", RegexOptions.Compiled);
        var listRoute = new Regex(@"^-\s+(?:GET|POST|PUT|DELETE|PATCH)\s+(?<path>/api/[^\s—]+)", RegexOptions.Compiled | RegexOptions.Multiline);

        foreach (Match match in boldRoute.Matches(doc))
        {
            yield return Normalize(match.Groups["path"].Value);
        }

        foreach (Match match in listRoute.Matches(doc))
        {
            yield return Normalize(match.Groups["path"].Value);
        }
    }

    private static string Normalize(string route)
    {
        var path = route.Split('?')[0];
        path = Regex.Replace(path, @"\{[^}]*\}", "{}");
        path = path.TrimEnd('/');
        return path;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "NasSystem.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("找不到仓库根（NasSystem.sln）");
    }
}
