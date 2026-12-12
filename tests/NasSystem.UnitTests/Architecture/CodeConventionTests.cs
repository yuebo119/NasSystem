// =============================================================================
// NasSystem.UnitTests - CodeConventionTests.cs
// 把 docs/CONVENTIONS.md 中可机械判定的条款固化为测试。
// 这些规则原先只存在于 .ai/scripts/gate-check.sh（不在版本控制内），
// 克隆仓库与 CI 都拿不到；测试是唯一能随仓库走的强制载体。
// =============================================================================

namespace NasSystem.UnitTests.Architecture;

using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

/// <summary>
/// 代码约定门禁：分层依赖、异步形态、时间源、随机数与类型命名。
/// </summary>
public sealed partial class CodeConventionTests
{
    /// <summary>src 下非注释 DateTime.UtcNow 存量上限（只减不增）。</summary>
    private const int UtcNowBaseline = 16;

    /// <summary>老式测试方法名存量上限（只减不增）。</summary>
    private const int LegacyTestNameBaseline = 6;

    /// <summary>
    /// 同步等待的唯一豁免：ZIP/Crypto 同步 Dispose 的桥接泵。
    /// 它等待的是自己刚启动的写完成通知，不是同步调用下游，无死锁面。
    /// </summary>
    private static readonly string[] SyncWaitExemptFiles = ["AsyncPumpStream.cs"];

    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly string SrcRoot = Path.Combine(RepoRoot, "src");

    [Fact]
    public void DomainProject_HasNoProjectOrPackageReferences()
    {
        var doc = XDocument.Load(Csproj("NasSystem.Domain"));
        var references = doc.Descendants()
            .Where(e => e.Name.LocalName is "ProjectReference" or "PackageReference")
            .ToList();

        references.Should().BeEmpty("Domain 层必须零外部依赖（CONVENTIONS §1.1）");
    }

    [Fact]
    public void ApplicationProject_ReferencesOnlyDomainAndShared()
    {
        var doc = XDocument.Load(Csproj("NasSystem.Application"));
        var referencedProjects = doc.Descendants()
            .Where(e => e.Name.LocalName == "ProjectReference")
            .Select(e => Path.GetFileNameWithoutExtension((string?)e.Attribute("Include") ?? string.Empty))
            .ToList();

        referencedProjects.Should().BeEquivalentTo(new[] { "NasSystem.Domain", "NasSystem.Shared" });
    }

    [Fact]
    public void CoreLayers_DoNotReferenceInfrastructureOrPresentationTypes()
    {
        // 关键词表随数据层演进：PalORM 迁移后新增 DataSession/DbOptions/PalormSessionHolder。
        var forbidden = new Regex(
            "DbContext|SqlConnection|SqliteConnection|DbCommand|DataSession|DbOptions|PalormSessionHolder|HttpClient|HttpContext|IHubContext",
            RegexOptions.Compiled);

        var violations = ScanSource(["NasSystem.Domain", "NasSystem.Application"])
            .Where(f => forbidden.IsMatch(f.Line))
            .Select(f => f.ToString())
            .ToList();

        violations.Should().BeEmpty("Domain/Application 不得引用基础设施或表现层类型（CONVENTIONS §1.3 §1.4）");
    }

    [Fact]
    public void ConcreteExceptionTypes_AreSealed()
    {
        var pattern = new Regex(@"public\s+(?:class|record\s+class)\s+\w+Exception", RegexOptions.Compiled);

        var violations = ScanSource(["NasSystem.Domain", "NasSystem.Application", "NasSystem.Infrastructure", "NasSystem.Api", "NasSystem.Shared"])
            .Where(f => pattern.IsMatch(f.Line))
            .Select(f => f.ToString())
            .ToList();

        violations.Should().BeEmpty("具体异常类型必须 sealed（CONVENTIONS §1.6）");
    }

    [Fact]
    public void ApplicationLayer_HasNoRawFileSystemCalls()
    {
        // 错误码字符串形如 "File.NotFound"，不是 IO 调用，测试里显式剔除。
        var rawIo = new Regex(
            @"\b(?:File|Directory)\.(?:Exists|Open|Create|Delete|Copy|Move|Replace|ReadAll\w*|WriteAll\w*|AppendAll\w*|Enumerate\w*|GetFiles|GetDirectories|GetAttributes|SetAttributes)\b|new\s+(?:FileStream|StreamReader|StreamWriter|ZipArchive|DriveInfo|FileInfo|DirectoryInfo)\s*\(",
            RegexOptions.Compiled);

        var violations = ScanSource(["NasSystem.Application"])
            .Where(f => rawIo.IsMatch(f.Line)
                        && !f.Line.Contains("\"File.", StringComparison.Ordinal)
                        && !f.Line.Contains("\"Directory.", StringComparison.Ordinal))
            .Select(f => f.ToString())
            .ToList();

        violations.Should().BeEmpty("Application 层文件系统访问必须收口 IFileSystemService（CONVENTIONS §1.5）");
    }

    [Fact]
    public void ProductionCode_HasNoAsyncVoid()
    {
        var pattern = new Regex(@"\basync\s+void\b", RegexOptions.Compiled);

        var violations = ScanSource(["NasSystem.Domain", "NasSystem.Application", "NasSystem.Infrastructure", "NasSystem.Api", "NasSystem.Shared"])
            .Where(f => pattern.IsMatch(f.Line))
            .Select(f => f.ToString())
            .ToList();

        violations.Should().BeEmpty("禁 async void；事件处理器也不例外，需显式返回 Task（CONVENTIONS §2.1）");
    }

    [Fact]
    public void ProductionCode_HasNoSyncOverAsync()
    {
        var pattern = new Regex(@"\.Result\b|\.Wait\(\)|GetAwaiter\(\)\.GetResult\(", RegexOptions.Compiled);
        var violations = new List<string>();

        foreach (var file in ScanSource(["NasSystem.Domain", "NasSystem.Application", "NasSystem.Infrastructure", "NasSystem.Api", "NasSystem.Shared"]))
        {
            if (!pattern.IsMatch(file.Line) || SyncWaitExemptFiles.Contains(file.FileName))
            {
                continue;
            }

            // IsCompletedSuccessfully 快路径豁免：等待的是已完成的 Task（CONVENTIONS §2.2）。
            var window = file.BlockContext(4);
            if (!window.Contains("IsCompletedSuccessfully", StringComparison.Ordinal))
            {
                violations.Add(file.ToString());
            }
        }

        violations.Should().BeEmpty("禁止同步阻塞异步（CONVENTIONS §2.2）");
    }

    [Fact]
    public void ProductionCode_HasNoTransactionScope()
    {
        var violations = ScanSource(["NasSystem.Domain", "NasSystem.Application", "NasSystem.Infrastructure", "NasSystem.Api", "NasSystem.Shared"])
            .Where(f => f.Line.Contains("TransactionScope", StringComparison.Ordinal))
            .Select(f => f.ToString())
            .ToList();

        violations.Should().BeEmpty("事务统一走 IUnitOfWork.BeginTransactionAsync（CONVENTIONS §2.3）");
    }

    [Fact]
    public void PublicInterfaces_HaveIPrefix()
    {
        var pattern = new Regex(@"public\s+(?:partial\s+)?interface\s+(?<name>\w+)", RegexOptions.Compiled);
        var violations = new List<string>();

        foreach (var file in ScanSource(["NasSystem.Domain", "NasSystem.Application", "NasSystem.Infrastructure", "NasSystem.Api", "NasSystem.Shared"]))
        {
            var match = pattern.Match(file.Line);
            if (match.Success && !match.Groups["name"].Value.StartsWith('I'))
            {
                violations.Add(file.ToString());
            }
        }

        violations.Should().BeEmpty("公共接口必须 I 前缀（CONVENTIONS §1.6）");
    }

    [Fact]
    public void HardcodedUtcNow_DoesNotExceedBaseline()
    {
        var utcNow = new Regex(@"DateTime(?:Offset)?\.UtcNow", RegexOptions.Compiled);
        var localNow = new Regex(@"DateTime(?:Offset)?\.Now\b", RegexOptions.Compiled);

        var files = ScanSource(["NasSystem.Domain", "NasSystem.Application", "NasSystem.Infrastructure", "NasSystem.Api", "NasSystem.Shared"]).ToList();
        var utcCount = files.Count(f => utcNow.IsMatch(f.Line));
        var localHits = files.Where(f => localNow.IsMatch(f.Line)).Select(f => f.ToString()).ToList();

        localHits.Should().BeEmpty("用户可见时间统一 UtcNow，禁 DateTime.Now（CONVENTIONS §5.2）");
        utcCount.Should().BeLessThanOrEqualTo(
            UtcNowBaseline,
            $"硬编码 UtcNow 只减不增；超限时注入 IDateTimeProvider（CONVENTIONS §5.1）");
    }

    [Fact]
    public void CredentialGeneration_DoesNotUseSystemRandom()
    {
        var violations = ScanSource(["NasSystem.Domain", "NasSystem.Application", "NasSystem.Infrastructure", "NasSystem.Api", "NasSystem.Shared"])
            .Where(f => Regex.IsMatch(f.Line, @"new\s+Random\s*\("))
            .Select(f => f.ToString())
            .ToList();

        violations.Should().BeEmpty("凭据/分享码必须用 RandomNumberGenerator（CONVENTIONS §4.3）");
    }

    [Fact]
    public void TestMethods_KeepAtLeastTwoPartNamingBaseline()
    {
        // 实际强制口径：测试方法名至少含一个下划线（Method_Scenario）。
        // 存量 167 个两段式命名不在清理范围；三段式是目标态不是门槛。
        var attribute = new Regex(@"\[(?:Fact|Theory)\]", RegexOptions.Compiled);
        var method = new Regex(@"(?:public|private|internal|protected)\s+(?:static\s+)?(?:async\s+)?(?:Task|ValueTask|void)\s+(?<name>\w+)\s*\(", RegexOptions.Compiled);
        var legacy = new List<string>();

        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepoRoot, "tests"), "*.cs", SearchOption.AllDirectories)
                     .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                                 && !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (!attribute.IsMatch(lines[i]))
                {
                    continue;
                }

                for (var j = i + 1; j < Math.Min(i + 6, lines.Length); j++)
                {
                    var match = method.Match(lines[j]);
                    if (!match.Success)
                    {
                        continue;
                    }

                    var name = match.Groups["name"].Value;
                    if (!name.Contains('_'))
                    {
                        legacy.Add($"{Path.GetRelativePath(RepoRoot, file)}:{j + 1} {name}");
                    }

                    break;
                }
            }
        }

        legacy.Count.Should().BeLessThanOrEqualTo(
            LegacyTestNameBaseline,
            "测试方法名至少 Method_Scenario 两段式；存量无下划线命名只减不增（CONVENTIONS §6.2）:\n" + string.Join('\n', legacy));
    }

    private static string Csproj(string project)
        => Path.Combine(SrcRoot, project, project + ".csproj");

    private static IEnumerable<SourceLine> ScanSource(IReadOnlyList<string> projects)
    {
        foreach (var project in projects)
        {
            var root = Path.Combine(SrcRoot, project);
            foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    continue;
                }

                var lines = File.ReadAllLines(file);
                var inBlockComment = false;
                for (var i = 0; i < lines.Length; i++)
                {
                    var trimmed = lines[i].TrimStart();
                    if (inBlockComment)
                    {
                        if (trimmed.Contains("*/", StringComparison.Ordinal))
                        {
                            inBlockComment = false;
                        }

                        continue;
                    }

                    if (trimmed.StartsWith("/*", StringComparison.Ordinal))
                    {
                        inBlockComment = !trimmed.Contains("*/", StringComparison.Ordinal);
                        continue;
                    }

                    if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith('*'))
                    {
                        continue;
                    }

                    yield return new SourceLine(file, lines, i);
                }
            }
        }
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

    private sealed record SourceLine(string FilePath, string[] Lines, int Index)
    {
        public string FileName => Path.GetFileName(FilePath);

        public string Line => Lines[Index];

        public string BlockContext(int lineCount)
            => string.Join('\n', Lines.Skip(Math.Max(0, Index - lineCount + 1)).Take(lineCount));

        public override string ToString() => $"{Path.GetRelativePath(RepoRoot, FilePath)}:{Index + 1} {Line.Trim()}";
    }
}
