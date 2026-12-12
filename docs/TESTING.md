# NAS System 测试文档

> 测试代码是唯一事实来源。本文只保留策略与运行方式；文件清单、示例代码与覆盖率
> 百分比不再记录（清单会漂移，示例是重复代码，无测量方法的百分比不可核查）。

## 1 策略

| 层 | 工具 | 验证对象 |
|---|---|---|
| 单元测试 | xUnit + Moq + FluentAssertions | 领域不变量、服务分支、映射 |
| 集成测试 | xUnit + `WebApplicationFactory` | 真实 SQLite 上的 HTTP 契约、隔离、并发 |
| 契约/形状 | 集成测试内的专用用例 | JSON 字段、错误码、Schema、部署配置 |
| 前端 | Vitest | 组件逻辑与视图分支（`web/` 内运行） |

## 2 运行

```bash
# 全部
dotnet test --solution NasSystem.sln

# 单项目
dotnet test --project tests/NasSystem.UnitTests
dotnet test --project tests/NasSystem.IntegrationTests

# 过滤（VSTest 语法）
dotnet test --filter "FullyQualifiedName~UserTests"

# 覆盖率（MTP + coverlet.MTP）
dotnet test --coverlet --coverlet-output-format cobertura
```

本机若 MTP 宿主集成异常，可直接运行测试可执行文件：
`tests/NasSystem.UnitTests/bin/Debug/net11.0/NasSystem.UnitTests.exe`（集成测试同理）。
前端：`cd web && npm run test:unit`。

## 3 必测形态

新增或修改生产代码时，至少覆盖：

- **错误路径**：未认证 401、越权 403/404、非法输入 400、未知错误 500。
- **边界**：空目录、零字节、上限值、超限值、名称冲突。
- **并发/竞态**：分享码碰撞、OCR 首次识别同图 upsert、下载计数闸门。
- **跨用户隔离**：路径同构场景必须拒绝在 IO 之前发生。
- **Schema 与唯一索引**：`SchemaAndEnumTests`、`PalormSemanticsTests`。
- **序列化形状**：`JsonSerializationShapeTests`、`ErrorStatusContractTests`。
- **部署配置**：`DeploymentConfigGuardTests`（含失效配置键检查）。
- **API 文档**：`OpenApiDocumentTests`（`/openapi/v1.json` 可生成且关键路由在列）。

## 4 写法约定

- 测试类之间零状态依赖，不依赖执行顺序；每个测试类用独立临时 SQLite 文件库
  （PalORM 无内存 provider，真库顺带覆盖唯一索引与外键）。
- 文件系统测试用临时目录 + `try/finally` 清理。
- 断言行为与契约，不复制实现细节；断言具体条目而非集合长度。
- 命名至少 `Method_Scenario` 两段式。门禁基线：无下划线命名 ≤ 6 个（存量债务，
  由 `CodeConventionTests` 守住，只减不增）。
- 任务涉及的端点/服务变更，同次提交补锁定测试；修复类变更必须证明修复前红、修复后绿。

## 5 覆盖率的立场

不设全局百分比门槛。覆盖率高低不构成质量证据：高覆盖可以全是无断言用例，
低覆盖也可以关键路径全覆盖。需要评估时用 `coverlet.MTP` 出报告，按变更范围
看分支与错误路径是否被覆盖，而不是看项目总分。
