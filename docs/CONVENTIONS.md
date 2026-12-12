# NAS System 编码规范

> 可机械判定的规则已移入测试，本文不再复制规则文本。载体：
>
> - `tests/NasSystem.UnitTests/Architecture/CodeConventionTests.cs`：分层依赖、基础设施/
>   表现层关键字、裸 IO、异常与接口命名、async void、同步阻塞、TransactionScope、
>   UtcNow/Now 基线、System.Random、测试方法命名基线。
> - `tests/NasSystem.IntegrationTests/OpenApiDocumentTests.cs`：OpenAPI 文档端点冒烟。
> - `.ai/scripts/gate-check.sh`：本机快速门禁，补充前端与安全字符串扫描；该脚本不在版本
>   控制内，跨环境以测试为准。
>
> 规范与测试冲突时，以测试为准，并修正本文。本文只写测试无法表达的判断。

## §1 分层架构

依赖方向：Api → Application → Domain；Infrastructure 实现 Domain/Application 的接口；
Shared 被各层引用且零业务依赖。外层依赖内层，内层不得反向引用。

判断：`Application` 只放用例编排与 DTO，不放 SQL、HTTP、文件系统细节。文件系统访问
一律经 `IFileSystemService`（裸 IO 基线为 0，测试守住）。具体异常必须 `sealed`，
公共接口用 `I` 前缀。

## §2 异步与并发

禁止 `async void`、`.Result`、`.Wait()`、`GetAwaiter().GetResult()`、`TransactionScope`。
唯一豁免是 ZIP/Crypto 同步 Dispose 的桥接泵 `AsyncPumpStream`：它等待自己刚启动的
写完成通知，不是同步调用下游。`IsCompletedSuccessfully` 快路径可在同步 Dispose 中等待。

判断：大文件必须流式（下载 `Results.File(stream)`，ZIP 直接写 `FileStream`，不进
`MemoryStream`）；目录扫描异步枚举并设深度上限；循环体接 `CancellationToken`。
并行写共享状态必须先设计隔离，不能靠重试掩盖竞态。

## §3 数据库（SQLite）

- 业务唯一性由数据库唯一索引兜底：`FileItems.Path`、`FileShares.ShareCode`、
  `Users.Username`、`FileVersions(FileItemId, VersionNumber)`。应用层查重不能替代索引（TOCTOU）。
- 统计聚合在 SQL 端完成，列表分页在数据库端完成；禁止全表加载后内存过滤再分页。
- 删除默认软删除（`IsDeleted=true` 标记子树），`Permanent=true` 才物理删除；回收站读软删记录。
- PRAGMA 由 PalORM provider 在连接级调优（WAL、busy_timeout=5000、synchronous=NORMAL），
  不再手写拦截器。

## §4 安全

| # | 规则 |
|---|---|
| 4.1 | JWT 密钥只来自环境变量/用户机密；`appsettings*.json` 必须是 `<SET-VIA-ENV>`，启动 fail-fast，代码内无默认密钥 |
| 4.2 | 生产 CORS 禁 `AllowAnyOrigin`，白名单来自配置 |
| 4.3 | 密码 PBKDF2-SHA256 ≥100k + 独立盐；分享码/令牌用 `RandomNumberGenerator`，禁 `new Random()` |
| 4.4 | 分享访问令牌必须 HMAC 签名并绑定 shareCode 与口令指纹；Base64 明文拼接无效 |
| 4.5 | 网络端点四件套：认证端点限流、上传大小限制、错误路径测试、结构化日志（不含密钥/PII） |
| 4.6 | 路径防穿越：虚拟路径归一化并校验落在挂载根内；跨用户同构路径必须先拒绝再 IO |

上传链路只有 Kestrel `MaxRequestBodySize`（500MB）一个上限，`MultipartReader` 流式解析
（单趟磁盘 IO，半成品 `.uploading-` 由扫描同步跳过）；字段顺序要求 `path`/`overwrite`
先于 `file`。分享令牌经 query 传给匿名媒体标签是合法形态（媒体标签无法设 Header）。

## §5 时间

库代码时间注入 `IDateTimeProvider`；用户可见时间戳统一 UtcNow，禁 `DateTime.Now`。
存量 16 处硬编码 UtcNow 的合法例外：Domain 实体工厂与变更方法 13 处（时间戳进实体的
领域语义改动，单独批次）、`ApiResponse` 信封 2 处、`SystemDateTimeProvider` 自身 1 处。
实体级测试因此无法冻结时间；新增代码不得扩大这个集合。

## §6 测试

策略与运行方式见 `docs/TESTING.md`。硬性要求：

- 新增/修改的生产代码必须有测试：正向 + 边界/异常各至少一个。
- 断言行为不测实现；断言具体条目，不用集合长度代替内容。
- 测试间无状态依赖；SQLite 用每测试类独立临时文件库。
- 命名至少 `Method_Scenario`；无下划线命名只减不增（基线 6，测试守住）。

## §7 前端（Vue 3 + Element Plus）

| # | 规则 |
|---|---|
| 7.1 | Element Plus 按需引入（unplugin resolver）；`main.ts` 禁全量 import 与全量 CSS |
| 7.2 | 图标按需 import 为组件对象，禁 `import * as ElementPlusIconsVue` 全局注册 |
| 7.3 | API 封装返回类型与运行时一致（拦截器解包后是 `ApiResponse<T>`），禁止新增 `as any` |
| 7.4 | 批量操作一次请求传数组，禁前端循环逐项调用支持数组的 API |
| 7.5 | 实时状态走 SignalR（`/hubs/nas`），轮询间隔 ≥30s 且后台标签页暂停 |
| 7.6 | 认证 JWT 走 Header 或一次性签名 URL，禁拼 query string；公开分享令牌例外 |

## §8 构建与工程化

- 目标框架、LangVersion、分析器级别以 `Directory.Build.props` 为唯一真源；包版本以
  `Directory.Packages.props` 为唯一真源。
- 新警告不得引入；`TreatWarningsAsErrors` 是目标态，当前存量警告未清零。
- 公共 API/行为变更同次提交同步文档；路由变更自动反映到 `/openapi/v1.json`，
  由 `OpenApiDocumentTests` 守住文档端点可用。
- 任务切换前工作树必须清洁，或在交付说明里显式声明未提交改动。

## §9 口径数字

基线数字只存在于两处：测试常量（`CodeConventionTests`）与 `.ai/scripts/gate-check.sh`。
文档不复制计数；需要引用时给载体名，不写数字。
