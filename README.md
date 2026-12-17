# DavissionUndistortion —— 去畸变版本索引

本仓库是去畸变工程的白名单快照仓库，**单向同步**：真值源在工作区的 `Algorithms/` 工程目录，
改本仓库不会回流。不同版本按分支保存，本 `main` 分支**只维护版本索引、版本差异与上传规则**，不包含源码。

## 先选分支

| 需求 | 分支 | 标签 | 说明 |
|---|---|---|---|
| 使用 **UndistortionV2**（推荐）：紧凑表配方 + 四页 WPF 控件 + 共享运行资源 | [`v2`](https://github.com/montensorrt/DavissionUndistortion/tree/v2) | `26513` | 源码目录 `Algorithms\undistortionV2` |
| 使用 **GPU V1**：矩阵目录初始化，TensorRT + CUDA | [`v1`](https://github.com/montensorrt/DavissionUndistortion/tree/v1) | `26453`、`v1-26513` | 源码目录 `Algorithms\undistortion`（原 `main`） |
| 使用 **CPU 版本**：AVX2 + FMA 独立实现 | [`cpu-v0`](https://github.com/montensorrt/DavissionUndistortion/tree/cpu-v0) | `26452` | 源码目录 `Algorithms\undistortion_standaloneV0` |
| 查看版本索引与规则 | `main`（本分支） | — | 仅 `README.md`、`VERSION_HISTORY.md`、`UPLOAD_RULES.md`、`.gitattributes` |

入口文档：

- V2：[`v2/README.md`](https://github.com/montensorrt/DavissionUndistortion/blob/v2/README.md)
  · [UNDIST-201 设计](https://github.com/montensorrt/DavissionUndistortion/blob/v2/document/UNDIST-201-去畸变UndistortionV2_紧凑表配方与GUI重构设计_20261217.html)
  · [UNDIST-202 验收](https://github.com/montensorrt/DavissionUndistortion/blob/v2/document/UNDIST-202-去畸变UndistortionV2_实现与算法验收报告_20261217.html)
  · [UNDIST-203 共享资源](https://github.com/montensorrt/DavissionUndistortion/blob/v2/document/UNDIST-203-去畸变UndistortionV2_实例共用与共享表资产缓存_20261217.html)
  · [UNDIST-204 GUI 回填](https://github.com/montensorrt/DavissionUndistortion/blob/v2/document/UNDIST-204-去畸变UndistortionV2_GUI参数回填问题分析与修复_20261217.html)
- V1：[`v1/README.md`](https://github.com/montensorrt/DavissionUndistortion/blob/v1/README.md)
- CPU：[`cpu-v0/README.md`](https://github.com/montensorrt/DavissionUndistortion/blob/cpu-v0/README.md)
- 详细时间线：[`VERSION_HISTORY.md`](VERSION_HISTORY.md)
- 上传边界与凭据红线：[`UPLOAD_RULES.md`](UPLOAD_RULES.md)

## 版本差异

| 维度 | `cpu-v0` | `v1`（GPU V1） | `v2`（UndistortionV2） |
|---|---|---|---|
| 真值源目录 | `Algorithms\undistortion_standaloneV0` | `Algorithms\undistortion` | `Algorithms\undistortionV2` |
| 推理实现 | C++ AVX2 + FMA | TensorRT 10.14 + CUDA 12.8 | TensorRT 10.14 + CUDA 12.8；去畸变数学与 V1 同源 |
| 单帧性能（5120×4096，RTX 5060 Laptop） | 63.82 ms（CPU） | ≈ 4.94 ms（Mat 路径） | 与 V1 同算法；验收批量均值约 5.6 ms |
| 初始化/参数载体 | 12 个矩阵目录 | `UndistortionConfig`：`MatrixDir` + `Width` + `Height` + `DeviceId` | `UndistortionConfig`：`TablePack` + `Width` + `Height` + `DeviceId`；没有矩阵目录 |
| 持久化对象 | 无 | 无（每次从矩阵目录初始化） | UDR2 `.bin` 配方：metadata JSON + UNDT 紧凑表；表由矩阵预生成，运行期直接加载 |
| 原生交付 | C++ 库 + C ABI | `undist_api.dll`，`undist_create` 读矩阵目录 | `undist_api_v2.dll`，`undist_build_table_pack` / `undist_create_from_table_pack` / `undist_process` |
| C# / GUI | C# 示例程序 | `Undistortion.Inference` + Test/Tools/ATVTest；无 GUI | Contracts + Inference + Pipe + 可复用四页 WPF 控件 + `GUI.App`；Session 注入 |
| 批量形态 | 脚本/示例 | `Undistortion.Tools batch`（递归、保持结构、中括号改名）+ `ATVTest` | GUI 批量（保持相对目录/原名，可选参考比对、严格/历史两档、JSON/CSV 报告）+ Tools `verify`/`batch` |
| 引擎/资源复用 | — | 交付层引擎缓存关闭；每次构造引擎 | 共享常驻 TRT 实例 + 紧凑表资产缓存；调试/批量/控件共用，已有实例时批量第一张图直接复用 |
| 主要验证 | 40 图 bit-exact | 40 图最大 ±1 LSB、PSNR ≥ 99.47 dB | 对 V1 TRT 40 图严格档 **0 差异**；对 V1 CPU 历史档 4914 点、max=1；共享复用 PASS |
| 运行依赖 | AVX2 CPU | TensorRT 10.14 / CUDA 12.8 / VC++ x64（不需要 cuDNN） | 同 V1 + .NET 8、OpenCvSharp（NuGet）；不需要 cuDNN |
| 标签 | `26452` | `26453`（首版）、`v1-26513`（原 26513） | `26513` |

### 标签迁移说明

- `26452`：2026-11-04，CPU StandaloneV0 首版快照（`cpu-v0`）。
- `26453`：2026-11-04，GPU V1 首版快照（`v1`）。
- `26513`：原为 2026-12-17 的 GPU V1 batch 同步标签；按本次分支整理要求，现在指向 **V2**。
  原来的 V1 同步提交仍可通过 **`v1-26513`** 访问，V2 的 26513 内容见 [`v2` 分支](https://github.com/montensorrt/DavissionUndistortion/tree/v2)。
- 后续同步不再移动既有标签；新版本使用新标签。

## 版本更新记录（摘要）

| 日期 | 事件 | 分支/标签 |
|---|---|---|
| 2026-11-04 | CPU StandaloneV0 快照（AVX2+FMA，40 图 bit-exact） | `cpu-v0` / `26452` |
| 2026-11-04 | GPU V1 首版快照（TensorRT 10.14 + CUDA 12.8） | `v1` / `26453` |
| 2026-12-17 | GPU V1 增加 Tools batch、ATVTest、校验工具 | `v1` / 原 `26513` → 现 `v1-26513` |
| 2026-12-17 | UndistortionV2：紧凑表配方、UDR2、四页 WPF 控件、共享运行资源、GUI 状态修复 | `v2` / `26513` |
| 2026-12-17 | 仓库整理：原 `main` → `v1`；新建 `v2`；`main` 改为版本索引 | `main` |

完整说明见 [`VERSION_HISTORY.md`](VERSION_HISTORY.md)；各版本具体构建/使用/验收命令见对应分支的 `README.md`。

## 仓库规则

- 每个版本分支只保存该版本工程的**白名单快照**；`data/`、构建产物、引擎缓存、矩阵、配方 `.bin`、测试图、凭据文件都不入库。
- 上传/同步边界、逐类白名单、核验清单见 [`UPLOAD_RULES.md`](UPLOAD_RULES.md)；
  各分支内还有各自更细的 `UPLOAD_RULES.md`。
- 令牌只从环境变量 `GITHUB_TOKEN` 注入推送进程，不写入仓库、`.git/config` 或提交历史。
- 本仓库不是双向开发仓库：请在工作区源工程或对应分支的本地克隆中开发，再按白名单同步。

> 本仓库当前不提供配方/矩阵/测试图。V2 的配方 `.bin` 约 240 MiB，需使用工作区的矩阵目录现场生成，
> 具体命令见 [`v2/README.md`](https://github.com/montensorrt/DavissionUndistortion/blob/v2/README.md)。
