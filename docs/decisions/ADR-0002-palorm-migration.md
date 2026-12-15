# ADR-0002：数据访问层由 EF Core 迁移至 PalORM

- 状态：已接受
- 日期：2026-10-12
- 相关：ADR-0001、docs/perf/baseline.md、docs/perf/comparison.md

## 背景

项目自 2026-01 起用 EF Core 10 + SQLite。2026-08-25 的 ITM-N8 裁决记录了一条结论：
EF Core 动态查询不兼容 Native AOT，因而移除了 `IsAotCompatible` 的假声明。
2026-10-12 决定把数据访问层换成 PalORM（自研微 ORM，编译期生成），
同时把目标框架从 .NET 10 升到 .NET 11。迁移启动时 PalORM 为 6.1.0，同日完成
6.4.1 适配轮（外键约束补齐、原生枚举、LIKE 转义修正，见下方复核记录），
2026-10-14 随依赖统一升级到 6.5.0（见下方复核记录），2026-12-16 升至 7.7.0。

动机有三个，按权重排序：拆掉 AOT 的最大阻断、降低数据层运行时开销、
把自研库放进真实项目验证。

## 决策

采用**影子持久化模型**路线：在 `NasSystem.Infrastructure.Persistence` 建 5 个带
`[Table]` 注解的行模型承接映射，Domain 实体保持零外部依赖，只增加 `internal static Restore`
工厂用于从持久化状态恢复。

## 依据

### 为什么不是让领域实体直接挂注解

领域实体是私有 setter 加私有无参构造的 DDD 形状。PalORM 的生成器要求公共无参构造与
可写属性，编译器直接报 CS0310。要直接挂注解就得把 5 个实体改成贫血可写模型，
破坏封装，还要改 `CONVENTIONS §1.1` 与 gate NAS-G1（Domain csproj 零 PackageReference）。
影子模型把这些代价限制在基础设施层内，Domain 与 66 个单测零改动。

### 为什么不用 PalORM 的 `[SoftDelete]`

该特性硬绑定 `deleted_at` 列（规则 PALORM014）。本 schema 是 `IsDeleted` 位加
`DeletedAt` 时间戳，且唯一部分索引写作 `WHERE [IsDeleted] = 0`。
改用 `deleted_at` 会牵动索引定义与全部查询谓词，收益却只是少写一个条件。

### 为什么保留意图队列而不是让仓储各自提交

应用层有 28 处"改几个仓储，最后 SaveChangesAsync 一次"的调用形态，依赖
"一次调用 = 一个隐式事务"。改成每条语句独立提交会让中途失败留下半成品状态，
且 Application 层要大改。`PalormUnitOfWork` 用意图队列保住这个契约，
领域事件也从 ChangeTracker 扫描改为队列自己记录。

### 收益数据

三臂同机对比（详见 comparison.md）：

| 指标 | net10+EF | net11+EF | net11+PalORM |
|---|---:|---:|---:|
| API 吞吐 | 4,718 req/s | 4,470 req/s | 13,944 req/s |
| API P99 | 8.13 ms | 8.03 ms | 1.17 ms |
| 冷启动中位 | 1,151 ms | 1,076 ms | 566 ms |
| 稳态工作集 | 105 MB | 107 MB | 86 MB |
| Release 体积 | 380 MB | 380 MB | 411 MB |

运行时升级（net10 → net11）的影响在噪声量级，收益几乎全部来自换 ORM。
写入类改善最大：Insert 20 行从 4.42 ms 降到 0.72 ms。

## 后果

**得到**：API 吞吐约 3 倍、P99 下降 85%、冷启动减半、稳态内存降 18%。
数据层不再依赖 EF 的变更追踪与表达式树翻译，AOT 的最大阻断拆除。

**付出**：

1. 27 个查询方法从 LINQ 改成手写 SQL 字符串。类型安全从编译期检查退到
   PALORM 的 44 条编译期诊断加人工 review。
2. 多一层影子模型与映射代码，出错面从查询逻辑移到映射逻辑。
3. Release 发布体积增加 31 MB（SQLite3MC 多平台原生包）。
4. `Microsoft.Data.Sqlite` 从 10.0.12 升到 11.0.0-rc.1（PalORM.Sqlite 的依赖）。
5. 集成测试从 EF InMemory 改为每类独立临时 SQLite 文件库，慢了约 0.3 秒。
6. PalORM 总下载量四位数，排错资料少，出问题只有仓库 issues 一条路。

**顺带修掉的存量缺陷**：EF InMemory 不校验唯一索引，藏住了一个测试缺陷——
种子辅助重复建同名目录会撞 `FileItems.Path` 的唯一部分索引。换真库后暴露并已修。

## 放弃的替代方案

| 方案 | 放弃原因 |
|---|---|
| 实体直接挂 PalORM 注解 | 破坏 DDD 封装与 Domain 纯净门禁 |
| 用 `[SoftDelete]` | 需改 schema 与全部索引谓词，收益不抵代价 |
| 仓储各自立即提交，去掉工作单元 | 破坏 28 处调用点的事务契约 |
| 保留 EF，只做 `dotnet ef dbcontext optimize --precompile-queries` | EF AOT 仍是实验性，且拿不到运行时开销的收益 |
| 等 .NET 11 GA 再动手 | GA 在 2026-11-10，等待期无收益；RC1 已可用，GA 后只需重跑基准确认 |

## 复核触发条件

出现以下任一情况应重新评估本决策：

- .NET 11 GA 后基准复跑，收益相对 RC1 缩水超过 20%
- PalORM 出现阻塞性缺陷且一个月内无修复
- 需要接入 SQLite 之外的数据库（当前影子模型按 PascalCase SQLite schema 定制）
- 项目要对外分发且 AGPL-3.0-only 许可成为障碍（PalORM 全系 AGPL）

## 复核记录

### 2026-10-12：PalORM 6.1.0 → 6.4.1 适配轮

数据见 `docs/perf/comparison-palorm641.md`。

版本升级是净收益：数据层全面快 10% 到 15%，API 吞吐 +9.3%，无回归。
GetByPath 改善最大（−54%），来自 6.4.1 的 GetByKey 命令复用优化。

本轮修了两个基准测不出来的正确性缺陷，都是影子模型路线的直接后果：

1. 行模型漏声明 `[ForeignKey]`，新建库外键数为 0（EF 时代有 7 个）。
   存量库不受影响，但新建库删父行不再被 RESTRICT 拦住。
2. `EscapeLike` 生成的转义序列在 SQLite 里不生效（LIKE 没有默认转义字符），
   搜索 `rep_ort` 返回 0 条。

两者都由新增测试抓出。教训：**影子模型让"模型与 schema 一致"从 EF 的编译期约定
变成运行时责任**，必须靠针对 schema 的测试兜住，不能只靠数据断言。

适配侧实测了五项，采用零项。三条"减少往返"的优化（多结果集、JOIN、投影）
在本地 SQLite 上全部慢 12% 到 13%，因为往返成本接近零，而预处理、宽结果集、
投影物化都是真实成本。真正的收益来自编译期生成本身与版本内的命令复用优化。
后续若再做查询优化，方向应是"减少每行成本"而非"减少往返次数"。

### 2026-10-14：PalORM 6.4.1 → 6.5.0 例行升级（依赖统一升级轮）

随"全部依赖升最新版"一并完成，无适配改动：6.5.0 是性能与缺陷修复版本
（会话池、弹性执行器惰性化、tx-open 形态 EC 泄漏修复），公开 API 与生成物契约
无破坏性变更，148 单测 + 72 集成测试升级前后全绿。同轮 Microsoft 11 系包
rc.1 → rc.2（11.0.0-rc.2.26504.105），Microsoft.Data.Sqlite.Core 在
Infrastructure 显式钉 rc.2（高于 PalORM 传递的 rc.1），与 Benchmark 的
ADO.NET 地板臂同版本，基准两臂口径对等。

### 2026-12-16：.NET 11 GA 基准复跑（复核触发器执行）

环境：SDK 11.0.101 / 运行时 11.0.1、PalORM 7.7.0、SQLite3MC 2.8.0、提交 7a05eb9，
同机同种子（10,000 行）。报告：`docs/perf/net11-palorm-20261215-175958.md`（数据层）、
`-181156`（API）、`-181702`（进程级）。

复跑前修了四处夹具腐烂（否则基准跑不起来或数据不可读，均属 2026-10-12 之后的代码演化）：
1. 夹具 schema 停在 5 张表：缺 `FileOcrTexts` / `FileOcrTextsFts`（SearchAsync 双通道
   搜索无条件引用）与 `Users.TokenVersion`（PalORM 7.7 列顺序校验直接报错）。
2. 地板臂 SQL 与仓储漂移：Search 缺 OCR 通道且 LIMIT 500 截断，GetDescendants 仍带
   `IsDeleted = 0`（仓储 2026-10-19 起为永久删除故意不过滤）。两臂结果校验因此失败。
3. API 基准以 Production 启动会撞限流（公开分享 20 次/分 + 枚举全局闸 600 次/分），
   9,295 个请求里 1,142 个 429；基准子进程改用环境变量放开阈值。
4. 冷启动测量混入了 Windows SYN 重试等待：首个 GetAsync 74ms 发起、1178ms 才返回，
   而服务端日志 698ms 已监听。ConnectTimeout 改 100ms 后中位由 1087 降到 786ms。

数据层同操作对照（ORM P50，毫秒，RC1 D3 → 本次）：GetByPath 0.022 → 0.030、
GetChildren 1.491 → 2.147、Search 2.793 → 3.679、GetStatistics 6.783 → 5.820、
GetDescendants 1.533 → 1.792、GetPagedUsers 0.063 → 0.081、PathExists 0.011 → 0.007、
GetByStoragePool 6.445 → 7.931、GetDeletedItems 1.683 → 2.219、
CalculateStoragePoolUsedSpace 0.382 → 0.504、Insert 0.666 → 0.648、Update 0.373 → 0.387、
Delete 1.274 → 1.287。ORM 相对地板臂的比值逐项接近（Search 0.74→0.71、
GetStatistics 0.71→0.57、Insert 0.20→0.14、Update 0.12→0.11）。两个大差异有明确归因：
CalculateUserUsedSpace 0.025 → 1.101 是 F-079 把种子文件归属集中到 admin（9507/10000 行）；
GetDescendants 比值 0.45 → 1.66 是地板臂按仓储现行语义（不过滤 IsDeleted）修正后的结果。
[推断] 数据层无系统性退化，GA 运行时下 PalORM 相对裸 SQL 的优势保持。

API 端到端（8 并发 15 秒）：1,046 req/s、P99 45.7ms（RC1 D3：13,046 req/s、1.29ms）。
差异不归因到运行时：health 0.32 vs 0.37、storage/overview 0.52 vs 0.61、
file-shares 0.72 vs 0.67、public-shares 0.65 vs 0.59 均持平；慢的四个端点都对应
RC1 之后的改动：statistics 29.5ms 与 users 18.6ms 要扫 admin 名下 9,507 行
（F-079 归属，且 users 多了 2026-10-21 的已用空间聚合），browse 2.78ms 与
search 3.70ms 多了权限判定与 OCR 双通道查询。原生 SQLite 8 连接并发扫描 10k 行
只扩展 2.4 倍（429 → 1,049 qps），重扫描端点在并发下的排队主要来自引擎本身。
[推断] 吞吐 1,046 与 13,046 不可比，不能作为运行时退化的证据。

进程级：冷启动中位 786ms（RC1 582、EF 基线 1,151），稳态工作集 102MB（RC1 89、
EF 105），Release 发布体积 870MB（RC1 411、EF 380）。启动比 RC1 多了 OCR FTS 建表与回填、
TokenVersion 列迁移、FileVersions 外键迁移与 11 个行模型校验。体积增长来自 RC1 之后加入
的 OCR/CLIP 依赖：`runtimes/*/native/libSkiaSharp.pdb` 约 288MB、多平台 onnxruntime
原生件约 250MB，不是本轮升级引入。

结论：按字面数字，API 吞吐相对 RC1 缩水远超 20%，触发器形式上命中；但缩水来自
RC1 之后的代码与夹具演化，不是 .NET 11 GA 或 PalORM 7.x。决策的三条动机中，
AOT 阻断拆除与自研库验证不受影响，性能收益在唯一可比的对照（数据层两臂比值）上保持。
决定：维持本决策。后续跨轮对比需按当前 schema 与端点重新建立基线，不要直接拿
2026-10-12 的数字对比。

