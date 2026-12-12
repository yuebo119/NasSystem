# NAS System 设计文档

> 代码是事实来源。本文只保留从代码里读不出来的设计判断；实体字段、枚举、接口签名、
> 目录树不再复述，直接指向源文件。分层依赖由 `CodeConventionTests` 强制，API 文档与
> 路由的一致性由 `ApiReferenceRouteTests` 强制。

## 1 系统架构

```
客户端（Vue 3 / API Client / 分享页）
        ↓
Nginx（反向代理 / TLS / 静态资源）
        ↓
NasSystem.Api（Minimal API / SignalR / 中间件 / Scalar）
        ↓
NasSystem.Application（用例编排 / DTO / 验证）
        ↓
NasSystem.Domain（实体 / 值对象 / 领域事件 / 仓储接口）
        ↓
NasSystem.Infrastructure（PalORM + SQLite / 文件系统 / JWT / 缩略图 / OCR）
```

| 层 | 职责 |
|---|---|
| Api | HTTP 端点、认证授权、限流、实时推送 |
| Application | 用例编排、DTO、跨聚合校验 |
| Domain | 实体与不变量、值对象、仓储接口 |
| Infrastructure | 数据访问、文件系统、外部进程与模型 |
| Shared | `Result` / `ApiResponse` / 分页信封，零业务依赖 |

依赖规则：外层依赖内层。`Domain` 零 ProjectReference/PackageReference；
`Application` 只引用 `Domain` + `Shared`。违规由 `CodeConventionTests` 直接失败。

## 2 技术栈

版本号以 `global.json`、`Directory.Build.props`、`Directory.Packages.props` 为唯一真源，
本文不重复记录（历史版本表已多次漂移）。值得保留的选择：

- **PalORM + SQLite**：编译期生成 SQL，无运行时反射映射；单机部署不需要独立数据库进程。
- **Minimal API**：端点数与中间件规模不需要控制器抽象。
- **Vue 3 + Vite + Element Plus**：前端构建产物由 ASP.NET Core 托管。
- 选型取舍与迁移理由见 `docs/decisions/ADR-0002-palorm-migration.md` 等 ADR。

## 3 数据模型

实体与字段：`src/NasSystem.Domain/Entities`。关系：

- `User` 1–N `FileItem`（归属过滤的锚点）
- `StoragePool` 1–N `FileItem`
- `FileItem` 自引用父子树（软删除标记整棵子树）
- `FileItem` 1–N `FileVersion`
- `FileItem` 1–N `FileShare`

容量口径（2026-10-17 用户裁决）：存储池大小 = NAS 管理文件的数据库记账 SUM，与"已用"
同源同值；外部直接放到磁盘、不经本应用的文件不计入（扫描同步会把它们收编）。
可用空间 = 配额剩余与磁盘物理剩余取小，每次调用一次 syscall，不遍历目录。

唯一性由数据库索引兜底（`FileItems.Path`、`FileShares.ShareCode`、`Users.Username`、
`FileVersions(FileItemId, VersionNumber)`）；应用层查重不能替代唯一索引。

## 4 模块

| 模块 | 目录 | 说明 |
|---|---|---|
| 用户 | `Application/Users` | 登录、JWT、配额、角色 |
| 文件 | `Application/Files` | 浏览/传输/回收/同步四个窄接口 |
| 分享 | `Application/FileShares` | 管理 + 公开访问 + 令牌 |
| 版本 | `Application/FileVersions` | 覆盖上传与永久删除前自动产版本 |
| 存储 | `Application/Storage` | 池管理、容量、空间预检 |
| 媒体 | `Api/Endpoints/Media*`、`Infrastructure/Media` | 缩略图、元数据、HLS 转码 |
| 语义 | `Infrastructure/Semantic` | CLIP 向量 + sqlite-vec KNN |
| 系统 | `Application/System*`、`Api/Endpoints/System*` | 配置、健康检查、信息域 |

接口签名以各自 `I*.cs` 为准。文件域拆成四个窄接口是 ITM-T3 的接口隔离决定，不是遗漏。

## 5 API

端点清单不再手写：OpenAPI 文档由路由注册生成，浏览器看 `/scalar/v1`，机器读
`/openapi/v1.json`。`OpenApiDocumentTests` 保证文档端点可用且关键路由在列。

统一响应信封 `ApiResponse<T>`：`success` / `data` / `error`。错误码到 HTTP 状态的
映射在 `ResultExtensions`；未知错误码默认 500，禁止 BadRequest 兜底
（`ErrorStatusContractTests` 锁定）。

## 6 安全

- 密码：PBKDF2-SHA256，≥100k 迭代，独立盐。
- JWT：密钥只来自环境变量；`appsettings*.json` 必须是 `<SET-VIA-ENV>` 占位符，启动 fail-fast。
- 分享令牌：HMAC-SHA256 签名，绑定 shareCode 与口令指纹；匿名媒体标签用 query 是唯一合法形态。
- 路径穿越：`FilePath` 值对象归一化并校验落在挂载根内；跨用户路径同构，拒绝必须先于 IO。
- 上传：Kestrel `MaxRequestBodySize` 是唯一上限（500MB）；`MultipartReader` 流式解析，
  字段顺序要求 `path`/`overwrite` 先于 `file`。
- 安全红线的机械检查在 `tools/gates/gate-check.sh`（本机快速门禁），跨环境生效的规则由测试承担。

## 7 部署

`Dockerfile` 与 `docker-compose.yml` 是唯一真源。卷：`nas-data`（SQLite）、
`nas-storage`（文件）、`nas-logs`（日志）。生产必须注入 JWT 密钥与管理员初始密码；
反向代理场景配置 `NasSystem__ForwardedHeaders__KnownProxies`，否则限流与锁定会把
所有客户端视为同一个来源。
