# 版本更新记录（VERSION HISTORY）

本仓库按版本分支保存去畸变的不同实现。本文件记录版本时间线、分支/标签对应关系和主要变化；
本文件只存在于 `main`（版本索引）分支。

## 1. 当前分支与标签

| 分支 | 版本 | 源码目录 | 标签 | 状态 |
|---|---|---|---|---|
| `main` | 版本索引 | — | — | 只记录分支/版本差异与上传规则，不含源码 |
| `cpu-v0` | Undistortion StandaloneV0（CPU） | `Algorithms\undistortion_standaloneV0` | `26452` | 保留 |
| `v1` | Undistortion V1（GPU，TensorRT） | `Algorithms\undistortion` | `26453`、`v1-26513` | 保留（原 `main`） |
| `v2` | UndistortionV2（紧凑表配方 + GUI） | `Algorithms\undistortionV2` | `26513` | 当前主线 |

> `26513` 原指向 V1（batch 同步提交）；2026-12-17 按要求改指 V2，原 V1 同步点保留为 `v1-26513`。
> 之后不再移动既有标签。

## 2. 时间线

### 2026-11-04 — CPU 版本（`cpu-v0`，标签 `26452`）

- 纯 CPU 实现：C++17 + AVX2 + FMA，C ABI 与 C# 示例。
- 5120×4096 单帧均值 63.82 ms（15.5 张/s）。
- 40 图 / 838.86 MPix 与参考实现 bit-exact（0 差异）。
- 不依赖 CUDA / TensorRT；矩阵和 demo 数据不入库。
- 仓库位置：`cpu-v0` 分支（独立历史）。

### 2026-11-04 — GPU V1 首版（`v1`，标签 `26453`）

- 将 CPU 去畸变算法迁移为 TensorRT 推理，封装为 `undist_api.dll`（C ABI，88 KB）与 .NET 8 C# 层。
- 初始化参数为 `UndistortionConfig`（`MatrixDir`、`Width`、`Height`、`DeviceId`）；
  12 个矩阵文件在运行期读取，不生成持久化配方。
- Mat 进 / Mat 出；交付层引擎缓存关闭（每次构造现场建引擎，约 6.7 s）。
- 单帧约 4.94 ms（库内 pinned 暂存口径）；40 图与 CPU 版本最大 ±1 LSB、PSNR ≥ 99.47 dB。
- 上层：Undistortion.Test / Tools / ATVTest；无 GUI。文档 UNDIST-101~108。

### 2026-12-17 — GPU V1 批处理同步（原标签 `26513`，现 `v1-26513`）

- `Undistortion.Tools batch`：递归、保持目录结构、按中括号规则改名。
- 新增 `Undistortion.ATVTest` 批量测试、`scripts/run_batch.ps1` 与 `tools/` 校验脚本。
- GPU V1 代码/算法数值口径不变。
- 该版本后来被保留为标签 `v1-26513`，分支为 `v1`。

### 2026-12-17 — UndistortionV2（`v2`，标签 `26513`）

按 `Algorithms\undistortionV2` 进行重构，核心变化：

1. **参数与配方分层**
   - 配方草稿：`UndistortionRecipe`（UDR2 `.bin`：metadata JSON + UNDT 紧凑表）。
   - 运行期配置：`UndistortionConfig` 只含 `TablePack` + `Width` + `Height` + `DeviceId`，不再包含矩阵目录。
   - 12 个矩阵只在导入时由 `UndistortionTableBuilder` 转为紧凑表（12 B/px，5120×4096 为 240 MiB）；
     运行期由原生 `undist_create_from_table_pack` 直接加载。
2. **原生 ABI**
   - 新 DLL `undist_api_v2.dll`（与 V1 的 `undist_api.dll` 独立）。
   - 新增 `undist_build_table_pack`、`undist_free_table_pack`、`undist_create_from_table_pack`；
     `undist_process` / `undist_get_info` / `undist_release` 保持同等推理语义。
3. **C# 分层**
   - `Undistortion.Contracts`：Recipe/UDR2 Codec/Validator/Session（实例注入，非静态）。
   - `Undistortion.Pipe`：单图调试、冻结配方批量、严格/历史容差两档比对、JSON/CSV 报告、tmp 策略。
   - `Undistortion.GUI`：完整工作区控件；四个页面（加载配方、去畸变调试、导出配方、批量测试）。
   - `Undistortion.GUI.App`：薄宿主；`Undistortion.Test` / Tools 保留 CLI 入口。
4. **共享运行资源（UNDIST-203）**
   - `UndistortionRunResources` 跨调试/批量/管道共享常驻 TRT 实例，并按表 SHA 共享紧凑表资产缓存；
     批量第一张图在前序已有实例时直接复用，不重建引擎、不重做 240 MiB 表校验。
5. **GUI 参数回填修复（UNDIST-204）**
   - 根因：`settings.json` 保存用 camelCase，读取时却用默认（PascalCase/大小写敏感）反序列化，
     导致 UI 路径与表单参数全部回默认值。
   - 修复：读写共用同一 `JsonSerializerOptions`（camelCase + 大小写不敏感）；
     新增 `--smoke-state` 回归（15 个 UI 状态字段保存 → 回填 → 再保存比对）。
6. **验收**
   - V2 vs V1 TRT，40 图严格档：差异 **0 / 838,860,800** 像素，max=0。
   - V2 vs V1 CPU，40 图历史容差档：差异 4,914，max=1，≥2=0，PSNR min 99.472 dB。
   - 共享实例：调试后批量 `engineCreateCount=1`、`engineReuseCount=1`、
     `batchEngineReusedAtFirstImage=true`；表资产 miss=1、hit=6。
   - GUI headless / window / state smoke 均通过；解决方案 0 warning / 0 error。
   - 详细报告：V2 分支 `document/UNDIST-202`、`UNDIST-203`、`UNDIST-204`。

### 2026-12-17 — 仓库分支整理

- 原 `main`（GPU V1）更名为 `v1`，并更新分支/标签说明。
- 新建 `v2` 分支，上传 `Algorithms\undistortionV2` 的白名单快照。
- `main` 改为**版本索引分支**：只放 `README.md`、`VERSION_HISTORY.md`、`UPLOAD_RULES.md`、`.gitattributes`。
- 标签处理：`26513` 改指 V2；原 V1 的 26513 点保留为 `v1-26513`。
- 不改变 V1/CPU 的源码与数值行为。

## 3. 版本差异速查

| 维度 | CPU（`cpu-v0`） | GPU V1（`v1`） | UndistortionV2（`v2`） |
|---|---|---|---|
| 计算 | AVX2 + FMA CPU | TensorRT 10.14 + CUDA 12.8 | TensorRT 10.14 + CUDA 12.8（算法同 V1） |
| 初始化输入 | 12 个矩阵目录 | 12 个矩阵目录 | UNDT 紧凑表（来自 UDR2 `.bin`） |
| 运行配置 | — | `MatrixDir` + 宽高 + DeviceId | `TablePack` + 宽高 + DeviceId |
| 持久化 | 无 | 无 | `.bin` 配方（metadata + 表），表由矩阵预生成 |
| 原生库 | CPU C++ 库 | `undist_api.dll` | `undist_api_v2.dll` |
| UI | 无 GUI | 无 GUI（CLI/工具/ATVTest） | 四页 WPF 控件 + 薄 App |
| 批量 | 脚本/示例 | Tools batch + ATVTest | GUI 批量（参考比对/报告）+ Tools verify/batch |
| 引擎复用 | — | 交付层缓存关闭 | 共享常驻实例 + 紧凑表资产缓存 |
| 数据入库 | 否 | 否 | 否（配方、矩阵、测试图均不入库） |

## 4. 相关文档索引

| 版本 | 文档 |
|---|---|
| CPU | `cpu-v0` 分支 `CAPP/document/`、`document/`、`README.md` |
| GPU V1 | `v1` 分支 `document/UNDIST-101~105`、`csharp/document/UNDIST-106~108` |
| V2 | `v2` 分支 `document/UNDIST-201~204`（设计、验收、共享资源、GUI 回填） |

> 源工程目录是各版本的唯一真值源；本仓库只保存白名单快照。具体构建与运行命令见对应分支 README。
