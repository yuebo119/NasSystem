#!/usr/bin/env bash
# ═══════════════════════════════════════════════════════════════
# 🔬 NAS System 门禁扫描（NAS-G1..G22）
# ═══════════════════════════════════════════════════════════════
#
# 用法：
#   bash tools/gates/gate-check.sh                # 全部检查
#   bash tools/gates/gate-check.sh --allow-dirty  # 跳过 G22 工作树脏检查
#
# 定位：本机快速门禁，补充前端与配置扫描；后端的跨环境强制载体是
#   tests/NasSystem.UnitTests/Architecture/CodeConventionTests.cs。
# 真源：
#   - docs/CONVENTIONS.md（判断与安全规则）
#   - 基线数字以本脚本常量为准（UtcNow 16 / 裸 IO 0 / 测试命名 6）
#
# 哲学：失败即真实违规，不得为了过门禁而放宽检查。
#   FAIL 项分两类：
#   ① 新违规 —— 立即修复
#   ② 已登记存量债务 —— lessons.md ITM-N1..N8 有编号，修复后基线数字同步下调
#
# 说明：不用 set -e。本脚本大量使用 `grep ... | wc -l` 模式，grep 无匹配时返回 1，
# pipefail 会让管道非零，set -e 会误退出脚本（继承自 Pal.DDD 版的真实教训）。
# 改用 check_zero 统一判定 + 各处 `|| true` 兜底。
# ═══════════════════════════════════════════════════════════════

set -uo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT_DIR="$(cd "$SCRIPT_DIR/../.." && pwd)"
SRC="$ROOT_DIR/src"
WEB_SRC="$ROOT_DIR/web/src"
TESTS="$ROOT_DIR/tests"

PASSED=0
FAILED=0
WARNED=0
RED='\033[0;31m'
GREEN='\033[0;32m'
YELLOW='\033[0;33m'
NC='\033[0m'

# ── 基线常量（只减不增；改动须同步 docs/CONVENTIONS.md §1.5/§5.1/§6.2）──
# 2026-10-22 审计 F-027/F-028 收口后重定标（两批）：
#   UtcNow 35 → 33 → 16。第一批注入版本/分享/转码/WebDAV 守卫/JWT/仓储/
#     存储域；第二批（同日续）覆盖 Api 层端点（导出/系统/WebDAV/版本/Hub）、
#     Infrastructure 四服务（缩略图/OCR/快照/系统信息）与 Application
#     （FileService/UserService）。余下 16 处 = Domain 实体 13 处
#     （Entity 基类 MarkAsModified、IDomainEvent、FileVersion/SystemSetting/
#     FileItem/FileShare/User/BackupDevice/FileOcrText 的工厂与变更方法）
#     + Shared ApiResponse 信封 2 处 + SystemDateTimeProvider 自身 1 处（合法）。
#     实体层要「把时间戳穿进每个工厂与变更方法」，是领域语义改动，
#     单独批次处理（生产语义本就正确：实体在请求内创建/变更时读当时时间）
#   裸 IO 21 → 0（FileVersionStore 服务化 + 版本/分享/扫描/磁盘探测域
#     全部经 IFileSystemService；Application 层裸 IO 清零）
BASELINE_UTCNOW=16        # src 下非注释 DateTime(Uffset).UtcNow 存量（CONVENTIONS §5.1）
BASELINE_RAW_IO=0         # Application 层裸 IO 存量（CONVENTIONS §1.5；2026-10-22 F-027 收口归零）
BASELINE_TEST_NAMING=6    # 老式测试方法名存量（CONVENTIONS §6.2）

# ── 辅助函数（继承自 Pal.DDD 版的健壮性设计）──────────────────

count_matches() {
    local pattern="$1"
    shift
    local output
    output=$(grep -rnE --include='*.cs' "$pattern" "$@" 2>/dev/null \
        | grep -v '/obj/' \
        | grep -v '/bin/' \
        | grep -v ':[[:space:]]*//' \
        | grep -v ':[[:space:]]*///' \
        || true)
    if [ -z "$output" ]; then
        printf '%s' '0'
    else
        printf '%s\n' "$output" | wc -l | tr -d ' \t\n'
    fi
}

grep_count() {
    local text="$1"
    [ -z "$text" ] && { printf '%s' '0'; return; }
    printf '%s\n' "$text" | awk 'END{print NR}'
}

pass() {
    printf "${GREEN}PASS %s: %s${NC}\n" "$1" "$2"
    PASSED=$((PASSED + 1))
}

fail() {
    printf "${RED}FAIL %s: %s${NC}\n" "$1" "$2"
    FAILED=$((FAILED + 1))
}

warn() {
    printf "${YELLOW}WARN %s: %s${NC}\n" "$1" "$2"
    WARNED=$((WARNED + 1))
}

check_zero() {
    local count
    count=$(printf '%s' "$3" | tr -d ' \t\n\r')
    if [ "$count" -eq 0 ]; then
        pass "$1" "$2"
    else
        printf "${RED}FAIL %s: %s（违规数：%s）${NC}\n" "$1" "$2" "$count"
        FAILED=$((FAILED + 1))
    fi
}

# check_baseline：基线类检查——当前计数 ≤ 基线则 PASS（超出部分=新违规），否则 FAIL
check_baseline() {
    local id="$1" desc="$2" current="$3" baseline="$4"
    if [ "$current" -le "$baseline" ]; then
        printf "${GREEN}PASS %s: %s（%s/%s ≤ 基线）${NC}\n" "$id" "$desc" "$current" "$baseline"
        PASSED=$((PASSED + 1))
    else
        printf "${RED}FAIL %s: %s（当前 %s > 基线 %s，新增违规 %s 处）${NC}\n" "$id" "$desc" "$current" "$baseline" "$((current - baseline))"
        FAILED=$((FAILED + 1))
    fi
}

printf '═══════ NAS System 门禁扫描（NAS-G1..G22）═══════\n'
printf '时间：%s\n' "$(date '+%Y-%m-%d %H:%M:%S')"
printf '真源：docs/CONVENTIONS.md\n\n'

# ──────────────────────────────────────────────────────────────
# NAS-G1：Domain 层零依赖（零 ProjectReference / 零 PackageReference）
# 真源：CONVENTIONS §1.1
# ──────────────────────────────────────────────────────────────
domain_csproj="$SRC/NasSystem.Domain/NasSystem.Domain.csproj"
g1=0
if [ -f "$domain_csproj" ]; then
    refs=$(grep -cE '<(Project|Package)Reference' "$domain_csproj" || true)
    if [ "$refs" -gt 0 ]; then
        printf '  Domain 含 %s 个引用（应为 0）\n' "$refs"
        g1=$refs
    fi
else
    printf '  Domain csproj 不存在：%s\n' "$domain_csproj"
    g1=1
fi
check_zero NAS-G1 'Domain 层零 ProjectReference/PackageReference' "$g1"

# ──────────────────────────────────────────────────────────────
# NAS-G2：Application 层仅依赖 Domain + Shared
# 真源：CONVENTIONS §1.2
# ──────────────────────────────────────────────────────────────
app_csproj="$SRC/NasSystem.Application/NasSystem.Application.csproj"
g2=0
if [ -f "$app_csproj" ]; then
    bad_refs=$(grep -E '<ProjectReference' "$app_csproj" | grep -vE 'NasSystem\.(Domain|Shared)\.csproj' || true)
    if [ -n "$bad_refs" ]; then
        printf '%s\n' "$bad_refs" | sed 's/^/  违规引用: /'
        g2=$(printf '%s\n' "$bad_refs" | wc -l | tr -d ' ')
    fi
else
    printf '  Application csproj 不存在\n'
    g2=1
fi
check_zero NAS-G2 'Application 层仅依赖 Domain+Shared' "$g2"

# ──────────────────────────────────────────────────────────────
# NAS-G3：Domain+Application 零基础设施关键字（DbContext/SqlConnection/SqliteConnection/DbCommand）
# 真源：CONVENTIONS §1.3
# ──────────────────────────────────────────────────────────────
g3=0
for layer in "$SRC/NasSystem.Domain" "$SRC/NasSystem.Application"; do
    # 关键词表随数据访问栈同步：PalORM 迁移后新增 DataSession/DbOptions/PalormSessionHolder
    # 三个泄漏向量（2026-10-12 补）。原先只列 EF 时代四关键字，PalORM 类型可无声漏进核心层
    hits=$(count_matches 'DbContext|SqlConnection|SqliteConnection|DbCommand|DataSession|DbOptions|PalormSessionHolder' "$layer")
    g3=$((g3 + hits))
done
check_zero NAS-G3 'Domain+Application 零基础设施关键字' "$g3"

# ──────────────────────────────────────────────────────────────
# NAS-G4：Domain+Application 零表现层关键字（HttpClient/HttpContext/IHubContext）
# 真源：CONVENTIONS §1.4
# ──────────────────────────────────────────────────────────────
g4=0
for layer in "$SRC/NasSystem.Domain" "$SRC/NasSystem.Application"; do
    hits=$(count_matches 'HttpClient|HttpContext|IHubContext' "$layer")
    g4=$((g4 + hits))
done
check_zero NAS-G4 'Domain+Application 零表现层关键字' "$g4"

# ──────────────────────────────────────────────────────────────
# NAS-G5：具体异常类型必须 sealed
# 真源：CONVENTIONS §1.6
# ──────────────────────────────────────────────────────────────
exceptions=$(grep -rE 'public[[:space:]]+(class|record class)[[:space:]]+[A-Za-z0-9_]*Exception' \
    "$SRC" --include='*.cs' 2>/dev/null \
    | grep -v '/obj/' | grep -v '/bin/' \
    | grep -v -E 'sealed|abstract' \
    || true)
[ -z "$exceptions" ] && g5_count=0 || g5_count=$(printf '%s\n' "$exceptions" | wc -l | tr -d ' ')
check_zero NAS-G5 '具体异常类型 sealed' "$g5_count"

# ──────────────────────────────────────────────────────────────
# NAS-G6：禁止 async void
# 真源：CONVENTIONS §2.1
# ──────────────────────────────────────────────────────────────
g6=$(count_matches 'async[[:space:]]+void' "$SRC")
check_zero NAS-G6 '禁止 async void' "$g6"

# ──────────────────────────────────────────────────────────────
# NAS-G7：禁止同步阻塞异步（.Result/.Wait()/GetAwaiter().GetResult()）
# 真源：CONVENTIONS §2.2（IsCompletedSuccessfully 快路径豁免）
# ──────────────────────────────────────────────────────────────
result_hits=$(grep -rnE --include='*.cs' '\.Result\b' "$SRC" 2>/dev/null \
    | grep -v '/obj/' | grep -v '/bin/' \
    | grep -v ':[[:space:]]*//' | grep -v ':[[:space:]]*///' \
    | while IFS= read -r line; do
        file=$(printf '%s' "$line" | cut -d: -f1)
        lineno=$(printf '%s' "$line" | cut -d: -f2)
        start=$((lineno-3)); [ $start -lt 1 ] && start=1
        context=$(sed -n "${start},${lineno}p" "$file" 2>/dev/null || true)
        if ! printf '%s' "$context" | grep -q 'IsCompletedSuccessfully'; then
            printf '%s\n' "$line"
        fi
    done || true)
g7_result=$(grep_count "$result_hits")
# 真源 CONVENTIONS §2.2 的快路径豁免覆盖三种形态（.Result/.Wait()/GetAwaiter().GetResult()），
# 但原实现只对 .Result 分支判上下文，导致 IsCompletedSuccessfully 已守住的
# ValueTask 同步释放路径被误报（2026-10-12 PalORM 迁移实测，PalormSessionHolder.Dispose）。
# 这里补上同一豁免：上下文含 IsCompletedSuccessfully 即视为已走快路径。
g7_wait_raw=$(grep -rnE --include='*.cs' '\.Wait\(\)|GetAwaiter\(\)\.GetResult\(' "$SRC" 2>/dev/null \
    | grep -v '/obj/' | grep -v '/bin/' \
    | grep -v ':[[:space:]]*//' | grep -v ':[[:space:]]*///' \
    | while IFS= read -r line; do
        file=$(printf '%s' "$line" | cut -d: -f1)
        lineno=$(printf '%s' "$line" | cut -d: -f2)
        start=$((lineno-3)); [ $start -lt 1 ] && start=1
        context=$(sed -n "${start},${lineno}p" "$file" 2>/dev/null || true)
        if ! printf '%s' "$context" | grep -q 'IsCompletedSuccessfully'; then
            printf '%s\n' "$line"
        fi
    done || true)
# 第三处豁免（2026-10-22 审计实测）：AsyncPumpStream 是 ZipArchive/CryptoStream
# 同步 dispose 的桥接层——Kestrel 禁同步 IO，ZipArchive 的同步 Write 必须经
# 这个泵以 GetAwaiter().GetResult() 等"异步写完成"信号（等待的是完成通知，
# 不是同步调下游 Write）。等待的始终是自己刚启动的写操作，无死锁面。
# 形态豁免：该方法体含"同步排空"注释锚点
g7_wait_raw=$(printf '%s\n' "$g7_wait_raw" | grep -v 'AsyncPumpStream.cs' || true)
g7_wait=$(grep_count "$g7_wait_raw")
g7=$((g7_result + g7_wait))
check_zero NAS-G7 '禁止同步阻塞异步' "$g7"

# ──────────────────────────────────────────────────────────────
# NAS-G8：禁止 TransactionScope（用 IUnitOfWork.BeginTransactionAsync 替代）
# 真源：CONVENTIONS §2.3
# ──────────────────────────────────────────────────────────────
g8=$(count_matches 'TransactionScope' "$SRC")
check_zero NAS-G8 '禁止 TransactionScope' "$g8"

# ──────────────────────────────────────────────────────────────
# NAS-G9：公共接口必须 I 前缀
# 真源：CONVENTIONS §1.6
# ──────────────────────────────────────────────────────────────
g9=0
while IFS= read -r file; do
    [ -f "$file" ] || continue
    hits=$(perl -0777 -ne '
        while (/\bpublic\s+(?:partial\s+)?interface\s+([A-Za-z_]\w*)/gs) {
            my $name = $1;
            next if $name =~ /^I[A-Z]/;
            print "$name\n";
        }
    ' "$file" 2>/dev/null || true)
    if [ -n "$hits" ]; then
        while IFS= read -r m; do
            printf '  接口命名违规：%s 中的 %s\n' "${file#$ROOT_DIR/}" "$m"
            g9=$((g9 + 1))
        done <<< "$hits"
    fi
done < <(find "$SRC" -name '*.cs' -not -path '*/obj/*' -not -path '*/bin/*' 2>/dev/null || true)
check_zero NAS-G9 '公共接口必须 I 前缀' "$g9"

# ══════════════════════════════════════════════════════════════
# 安全红线段（G10-G14）——2026-08-24 适配快照时全部为已登记债务
# （lessons.md ITM-N1..N4）。修复一项转绿一项，禁止放宽规则。
# ══════════════════════════════════════════════════════════════

# ──────────────────────────────────────────────────────────────
# NAS-G10：JWT SecretKey 不入库（appsettings*.json 必须是占位符形态）
# 真源：CONVENTIONS §4.1｜存量债务 ITM-N1
# ──────────────────────────────────────────────────────────────
g10=0
while IFS= read -r cfg; do
    [ -f "$cfg" ] || continue
    # 排除法口径：SecretKey 行且值不含 <SET-VIA-ENV> 占位符即为明文密钥
    hits=$(grep -nE '"SecretKey"' "$cfg" 2>/dev/null | grep -v '<SET-VIA-ENV>' || true)
    if [ -n "$hits" ]; then
        while IFS= read -r h; do
            printf '  明文密钥：%s: %s\n' "${cfg#$ROOT_DIR/}" "$(printf '%s' "$h" | cut -c1-40)..."
            g10=$((g10 + 1))
        done <<< "$hits"
    fi
done < <(find "$SRC" -name 'appsettings*.json' -not -path '*/obj/*' -not -path '*/bin/*' 2>/dev/null || true)
check_zero NAS-G10 'JWT SecretKey 必须为 <SET-VIA-ENV> 占位符（真实密钥走环境变量）' "$g10"

# ──────────────────────────────────────────────────────────────
# NAS-G11：代码内禁默认 JWT 密钥字符串
# 真源：CONVENTIONS §4.1｜存量债务 ITM-N1
# ──────────────────────────────────────────────────────────────
g11_raw=$(grep -rnE --include='*.cs' 'SecretKey.*=.*"[A-Za-z0-9_]{20,}"' "$SRC" 2>/dev/null \
    | grep -v '/obj/' | grep -v '/bin/' \
    | grep -v ':[[:space:]]*//' | grep -v ':[[:space:]]*///' \
    | grep -viE 'configuration|GetSection|environment|env\[|\?\?|string\.Empty|null' \
    || true)
g11=$(grep_count "$g11_raw")
check_zero NAS-G11 '代码内禁默认 JWT 密钥字面量（启动 fail-fast 校验环境变量）' "$g11"

# ──────────────────────────────────────────────────────────────
# NAS-G12：生产 CORS 配置禁 AllowAnyOrigin
# 真源：CONVENTIONS §4.2｜存量债务 ITM-N2
# ──────────────────────────────────────────────────────────────
g12=0
for f in "$SRC/NasSystem.Api/Extensions/ServiceCollectionExtensions.cs" "$SRC/NasSystem.Api/Program.cs"; do
    [ -f "$f" ] || continue
    # Production 策略块内含 AllowAnyOrigin 即违规（默认策略白名单不受限）
    hits=$(awk '/AddPolicy\("Production"/,/\}\);/' "$f" 2>/dev/null | grep -c 'AllowAnyOrigin' || true)
    if [ "$hits" -gt 0 ]; then
        printf '  生产策略 AllowAnyOrigin：%s\n' "${f#$ROOT_DIR/}"
        g12=$((g12 + hits))
    fi
done
check_zero NAS-G12 '生产 CORS 策略禁 AllowAnyOrigin（白名单来自配置）' "$g12"

# ──────────────────────────────────────────────────────────────
# NAS-G13：安全随机数——禁 new Random() 生成凭据/分享码（src）；前端禁 Math.random() 生成密码
# 真源：CONVENTIONS §4.3｜存量债务 ITM-N3
# ──────────────────────────────────────────────────────────────
g13_src=$(count_matches 'new Random\(' "$SRC")
# 前端口径：生成密码/分享码上下文的 Math.random 才算违规
g13_web=$(grep -rnE '(password|Password|shareCode|ShareCode).*Math\.random\(\)|Math\.random\(\).*(password|shareCode)' "$WEB_SRC" 2>/dev/null | wc -l | tr -d ' ')
g13=$((g13_src + g13_web))
check_zero NAS-G13 '凭据/分享码必须加密随机数（RandomNumberGenerator/crypto.getRandomValues）' "$g13"

# ──────────────────────────────────────────────────────────────
# NAS-G14：上传防护存在性——限流或请求体大小限制至少一项配置
# 真源：CONVENTIONS §4.5｜存量债务 ITM-N4
# ──────────────────────────────────────────────────────────────
g14=0
has_guard=$(grep -rnE 'MaxRequestBodySize|RequestSizeLimit|AddRateLimiter|UseRateLimiter' \
    "$SRC/NasSystem.Api" --include='*.cs' 2>/dev/null \
    | grep -v '/obj/' | wc -l | tr -d ' ')
if [ "${has_guard:-0}" -eq 0 ]; then
    printf '  未配置任何上传大小限制或限流中间件\n'
    g14=1
fi
check_zero NAS-G14 '上传端点必须有大小限制/限流（MaxRequestBodySize 或 RateLimiter）' "$g14"

# ══════════════════════════════════════════════════════════════
# 基线只减不增段（G15-G17）——存量债务有基线额度，新增即 FAIL
# ══════════════════════════════════════════════════════════════

# ──────────────────────────────────────────────────────────────
# NAS-G15：硬编码 UtcNow 基线 ≤16（目标态：注入 IDateTimeProvider）
# 真源：CONVENTIONS §5.1/§5.2
# F-095 补漏：原先只匹配 UtcNow，漏掉 DateTime.Now——§5.2 明令禁止本地时间
# 混用，FileService 复制名兜底曾有 `DateTime.Now` 而门禁报绿
# ──────────────────────────────────────────────────────────────
g15_raw=$(grep -rnE --include='*.cs' 'DateTimeOffset\.UtcNow|DateTime\.UtcNow|DateTimeOffset\.Now|DateTime\.Now' \
    "$SRC" 2>/dev/null \
    | grep -v '/obj/' | grep -v '/bin/' \
    | grep -v ':[[:space:]]*//' | grep -v ':[[:space:]]*///' || true)
g15=$(grep_count "$g15_raw")
check_baseline NAS-G15 '硬编码 UtcNow/Now 只减不增（目标注入 IDateTimeProvider）' "$g15" "$BASELINE_UTCNOW"

# ──────────────────────────────────────────────────────────────
# NAS-G16：Application 层裸 IO 基线 ≤21（目标态：收口 IFileSystemService）
# 真源：CONVENTIONS §1.5
# ──────────────────────────────────────────────────────────────
# 白名单式方法名匹配——通配 [A-Z] 会把错误码字符串 "File.InvalidPath" 误判为 IO 调用
# （N24 修复新增错误码时实测 +1 误报）；白名单只认真实 System.IO 成员。
# F-084 补漏：原先漏了 new FileInfo/new DirectoryInfo，FileService.Sync 的两处
# 绕过了 IFileSystemService 而基线仍报 0（假绿）。补齐后与 CONVENTIONS §1.5 同口径
g16_raw=$(grep -rnE --include='*.cs' '\b(File\.(Exists|Create|Delete|Copy|Move|ReadAll|WriteAll|Open|OpenRead|OpenWrite)|Directory\.(Exists|CreateDirectory|Delete|GetDirectories|GetFiles|GetParent|Move|Enumerate))|new (FileStream|StreamReader|StreamWriter|ZipArchive|DriveInfo|FileInfo|DirectoryInfo)' \
    "$SRC/NasSystem.Application" 2>/dev/null \
    | grep -v '/obj/' | grep -v '/bin/' \
    | grep -v ':[[:space:]]*//' | grep -v ':[[:space:]]*///' || true)
g16=$(grep_count "$g16_raw")
check_baseline NAS-G16 'Application 层裸 IO 只减不增（目标收口 IFileSystemService）' "$g16" "$BASELINE_RAW_IO"

# ──────────────────────────────────────────────────────────────
# NAS-G17：老式测试命名基线 ≤6（目标态 Method_Scenario_ExpectedResult 三段式）
# 真源：CONVENTIONS §6.2
# ──────────────────────────────────────────────────────────────
g17=$(grep -rhE --include="*.cs" -A3 '\[Fact\]|\[Theory\]' "$TESTS" 2>/dev/null \
    | grep -oE "public (async )?(Task|void) [A-Za-z0-9_]+\(" \
    | sed -E 's/public (async )?(Task|void) //; s/\($//' \
    | grep -vE '_' \
    | sort -u | wc -l | tr -d ' ')
check_baseline NAS-G17 '测试方法三段式命名只减不增' "${g17:-0}" "$BASELINE_TEST_NAMING"

# ══════════════════════════════════════════════════════════════
# 前端段（G18-G19）
# ══════════════════════════════════════════════════════════════

# ──────────────────────────────────────────────────────────────
# NAS-G18：Element Plus 按需引入——main.ts 禁全量 import 与图标全局注册
# 真源：CONVENTIONS §7.1/§7.2｜存量债务 ITM-N5
# ──────────────────────────────────────────────────────────────
g18=0
main_ts="$WEB_SRC/main.ts"
if [ -f "$main_ts" ]; then
    full_import=$(grep -cE "import ElementPlus from ['\"]element-plus['\"]" "$main_ts" || true)
    full_css=$(grep -cE "element-plus/dist/index.css" "$main_ts" || true)
    icon_global=$(grep -cE "import \* as ElementPlusIconsVue" "$main_ts" || true)
    [ "$full_import" -gt 0 ] && { printf '  main.ts 全量导入 ElementPlus\n'; g18=$((g18+1)); }
    [ "$full_css" -gt 0 ] && { printf '  main.ts 全量引入 element-plus CSS\n'; g18=$((g18+1)); }
    [ "$icon_global" -gt 0 ] && { printf '  main.ts 图标库全局注册\n'; g18=$((g18+1)); }
else
    printf '  web/src/main.ts 不存在\n'
    g18=1
fi
check_zero NAS-G18 'Element Plus 按需引入（unplugin resolver 生效）' "$g18"

# ──────────────────────────────────────────────────────────────
# NAS-G19：认证 token 禁入 URL query string
# 真源：CONVENTIONS §7.6｜存量债务 ITM-N6
# ──────────────────────────────────────────────────────────────
# NPD-6 豁免：api/fileShare.ts 的分享访问令牌（verify 签发、24h、绑定 shareCode）
# 经 query 传给公开页媒体标签——该端点本就匿名、媒体标签无法设 Header，query 是唯一形态；
# G19 威胁模型是"认证 JWT 进 URL 泄漏日志/历史"，不含此场景
# 测试豁免：__tests__ 下的断言字符串不是生产代码，2026-12-12 审计实测命中
# fileUrl.spec.ts 的 URL 期望值（误报），排除测试目录
g19_raw=$(grep -rnE '\?token=|\&token=|token=\$\{' "$WEB_SRC" 2>/dev/null \
    | grep -v 'fileShare.ts' \
    | grep -v '__tests__' || true)
g19=$(grep_count "$g19_raw")
check_zero NAS-G19 '认证 token 走 Header/签名 URL，禁拼 query string' "$g19"

# ──────────────────────────────────────────────────────────────
# NAS-G21：错误码映射防回归——ResultExtensions 未知错误码默认分支必须为 500
# 真源：CONVENTIONS §4.5 错误语义｜来源 ITM-N21（默认 400 掩盖运行时故障与账户禁用错位）
# ──────────────────────────────────────────────────────────────
g21=0
result_ext="$SRC/NasSystem.Api/Extensions/ResultExtensions.cs"
if [ -f "$result_ext" ]; then
    if grep -qE '^\s*_ => Results\.BadRequest' "$result_ext" 2>/dev/null; then
        printf '  ResultExtensions 未知错误码默认分支为 BadRequest（应为 InternalServerError，ITM-N21 回归）
'
        g21=1
    fi
else
    printf '  %s 不存在
' "${result_ext#$ROOT_DIR/}"
    g21=1
fi
check_zero NAS-G21 '未知错误码默认必须 500（禁止 BadRequest 兜底）' "$g21"

# ──────────────────────────────────────────────────────────────
# NAS-G22：工作树脏检查（--allow-dirty 跳过）
# 真源：CONVENTIONS §8.4
# 暂存（git add 后）视为合法中间态放行；未暂存修改/未跟踪文件 FAIL
# ──────────────────────────────────────────────────────────────
if [ "${1:-}" = "--allow-dirty" ]; then
    printf "${YELLOW}SKIP${NC} NAS-G22: --allow-dirty 指定，跳过工作树检查\n"
    WARNED=$((WARNED + 1))
else
    g20_dirty=0
    if [ -n "$(git -C "$ROOT_DIR" status --short 2>/dev/null)" ]; then
        unstaged=$(git -C "$ROOT_DIR" diff --name-only 2>/dev/null | grep -c . || true)
        untracked=$(git -C "$ROOT_DIR" ls-files --others --exclude-standard 2>/dev/null | grep -c . || true)
        if [ "$unstaged" -gt 0 ] || [ "$untracked" -gt 0 ]; then
            dirty_count=$((unstaged + untracked))
            printf "${RED}FAIL${NC} NAS-G22: 工作树有未提交改动（未暂存 %s + 未跟踪 %s）\n" "$unstaged" "$untracked"
            FAILED=$((FAILED + 1))
            g20_dirty=1
        fi
    fi
    # .ai 嵌套仓独立检查
    AI_DIR="$ROOT_DIR/.ai"
    if [ -d "$AI_DIR/.git" ] && [ -n "$(git -C "$AI_DIR" status --short 2>/dev/null)" ]; then
        ai_unstaged=$(git -C "$AI_DIR" diff --name-only 2>/dev/null | grep -c . || true)
        ai_untracked=$(git -C "$AI_DIR" ls-files --others --exclude-standard 2>/dev/null | grep -c . || true)
        if [ "$ai_unstaged" -gt 0 ] || [ "$ai_untracked" -gt 0 ]; then
            ai_dirty=$((ai_unstaged + ai_untracked))
            printf "${RED}FAIL${NC} NAS-G22: .ai 仓有未提交改动（未暂存 %s + 未跟踪 %s）\n" "$ai_unstaged" "$ai_untracked"
            FAILED=$((FAILED + 1))
            g20_dirty=1
        fi
    fi
    if [ "$g20_dirty" -eq 0 ]; then
        staged=$(git -C "$ROOT_DIR" diff --cached --name-only 2>/dev/null | grep -c . || true)
        printf "${GREEN}PASS${NC} NAS-G22: 双仓工作树清洁（%s 个已暂存待提交——合法中间态）\n" "$staged"
        PASSED=$((PASSED + 1))
    fi
fi

# ── 汇总 ──────────────────────────────────────────────────────
printf '\n═══════ 扫描完成 ═══════\n'
printf '通过：%s  警告：%s  失败：%s  总计：%s\n' \
    "$PASSED" "$WARNED" "$FAILED" "$((PASSED + WARNED + FAILED))"
if [ "$FAILED" -gt 0 ]; then
    printf '已知存量债务对应：lessons.md ITM-N1..N6（修复后同步下调 CONVENTIONS.md 基线）\n'
fi
printf '权威依据：docs/CONVENTIONS.md\n'

if [ "$FAILED" -gt 0 ]; then
    exit 1
fi
