# 规则说明（UndistortionV2 / `v2` 分支）

本文件是 `montensorrt/DavissionUndistortion` 仓库 **`v2` 分支（UndistortionV2）** 的上传边界与核验口径。
沿用同仓库 V1 的 GOLDENLINE 白名单机制与规则 1~6，按 V2 结构做最小必要替换。

| 项 | 值 |
|---|---|
| 真值源 | `<工作区>\Algorithms\undistortionV2`（**不是** git 仓库，单向同步） |
| 目标仓库 | `https://github.com/montensorrt/DavissionUndistortion.git` |
| 目标分支 | **`v2`**（UndistortionV2：紧凑表配方 + 四页 WPF 控件 + 共享运行资源） |
| 目标标签 | **`26513`**（附注标签，按 2026-12-17 分支整理要求指向 V2） |
| 仓库分支 | `main`（仅版本索引与规则）· `v1`（GPU V1，原 `main`）· `v2`（本分支）· `cpu-v0`（CPU 版本） |
| 同步方向 | **单向**：工程目录 → 仓库。改代码改工程目录，别改仓库后指望下次同步保留 |
| 仓库根 | 对应 `Algorithms\undistortionV2\` 这一层（不是 `csharp\`） |

---

## 规则 1 —— 屏蔽路径（按目录名匹配，任何层级生效）

遍历时直接剪枝，不进入以下目录：

```text
trt/build/             # CMake/Ninja 产物 + 引擎缓存（可重建）
trt/build-*/  trt/out/
csharp/**/bin/  csharp/**/obj/  csharp/**/output/  csharp/**/.vs/
data/                  # 配方、矩阵、测试图、UI 状态均属本机运行数据
document/data/preview/
bin/  obj/  .vs/  out/  dist/  build/  publish/  _out/  _logs/  __pycache__/
node_modules/  .vscode/  .tmp_strip/
```

> **注意**：`obj/` 会被 .NET 还原/构建自动写回。提交前必须用显式文件清单对拍，
> 不能凭“我刚才看过了”。

---

## 规则 2 —— 工程根白名单

`Algorithms\undistortionV2` 根下只取：

| 条目 | 取什么 | 理由 |
|---|---|---|
| `README.md` | 工程自述（本次加“仓库说明 + V2 版本”头部） | 第一入口 |
| `.gitignore` | 排除规则 | 第二道保险 |
| `csharp/` | 7 个 C# 项目 + `thirdpart/undist_api_v2.dll` + 2 份 props/sln | 交付层 |
| `trt/` | `CMakeLists.txt` + `include/` 3 + `src/` 3 | 原生库源码（**不含 build/**） |
| `scripts/` | 6 个 `.ps1` | 构建/测试/验收/批量/复用验证 |
| `document/` | UNDIST-201~204 HTML + `data/` 10 份实测证据 | 设计、验收与分析 |
| `prompt/` | `v2.md` | 需求原文留档（`github.md` 为上传指令，**不入库**） |

新增根文件：`UPLOAD_RULES.md`（本文件）、`.gitattributes`（行尾策略）。

### 规则 3 —— 逐类白名单（等价于逐文件）

| 路径 | 文件 | 说明 |
|---|---|---|
| `csharp/` | `Directory.Build.props`、`Undistortion.sln` | 公共属性 + 解决方案 |
| `csharp/Undistortion.Inference/` | `Undistorter.cs`、`UndistortionConfig.cs`、`UndistortionInfo.cs`、`UndistortionException.cs`、`UndistortionTableBuilder.cs`、`UndistortionTablePack.cs`、`NativeMethods.cs`、`Undistortion.Inference.csproj` | 8 文件；表包构建 + 原生加载 |
| `csharp/Undistortion.Contracts/` | `UndistortionRecipe.cs`、`UndistortionRecipeCodec.cs`、`UndistortionRecipeValidator.cs`、`UndistortionSession.cs`、`UndistortionTableContract.cs`、`Undistortion.Contracts.csproj` | 6 文件；UDR2 配方与 Session |
| `csharp/Undistortion.Pipe/` | `UndistortionPipe.cs`、`UndistortionAdapters.cs`、`UndistortionPipeModels.cs`、`UndistortionRunResources.cs`、`UndistortionTemp.cs`、`Verify/ImageComparer.cs`、`Undistortion.Pipe.csproj` | 7 文件；调试/批量/资源复用/比对 |
| `csharp/Undistortion.GUI/` | `UndistortionWorkspaceControl.cs`、`UndistortionWorkspaceOptions.cs`、`UndistortionUiState.cs`、`ImageDisplay.cs`、`UiFormat.cs`、`GlobalUsings.cs`、`Pages/` 4 页、`Undistortion.GUI.csproj` | 11 文件；可复用控件 |
| `csharp/Undistortion.GUI.App/` | `Program.cs`、`MainWindow.cs`、`Undistortion.GUI.App.csproj` | 3 文件；薄壳 App |
| `csharp/Undistortion.Test/` | `Program.cs`、`Undistortion.Test.csproj` | 2 文件；配方/单图/批量/复用 CLI |
| `csharp/Undistortion.Tools/` | `Program.cs`、`BatchRunner.cs`、`Undistortion.Tools.csproj` | 3 文件；verify + 保留 V1 改名 batch |
| `csharp/thirdpart/` | `undist_api_v2.dll`（98,816 B）、`README.md` | **交付快照**，客户端不编译也能跑 |
| `trt/include/` | `undist_api.h`、`undist_engine.h`、`undist_tables.h` | C ABI + 引擎 + 表 |
| `trt/src/` | `undist_api.cpp`、`undist_engine.cpp`、`undist_tables.cpp` | 实现 |
| `scripts/` | `_env.ps1`、`build_native.ps1`、`run_test.ps1`、`run_verify.ps1`、`run_acceptance.ps1`、`run_batch.ps1` | 6 个 |
| `document/` | `UNDIST-201~204-*.html`（4 份）；`document/data/` 10 份 JSON/TXT 证据 | 14 个 |
| `prompt/` | `v2.md` | 1 个 |

**为什么 `thirdpart/undist_api_v2.dll` 要入库**：客户端没有 VS/CMake/CUDA SDK，
靠这一个 98 KB 的文件就能跑；`trt/build/` 里的同名产物反而不入库（可重建、且含缓存）。
V2 的 DLL 与 V1 的 `undist_api.dll` 文件名和 ABI 独立，不能混用。

---

## 规则 4 —— 其余一律不传

| 条目 | 体积 | 排除理由 |
|---|---:|---|
| `data/recipes/botong25_5120x4096.bin` | 251,658,815 B | 运行期配方，含 240 MiB 紧凑表，超 GitHub 单文件限制；可由矩阵重建 |
| `data/recipes/davissen24.bin` | 251,658,817 B | 同上 |
| `data/recipes/botong25/` | 12 × 83,886,080 B | 12 个源矩阵，超大运行数据；不入库 |
| `data/test/Top_CUP1_1_1.bmp` | 20,972,598 B | 测试图；不入库 |
| `data/settings.json` | 1,015 B | 机器本机 UI 状态 |
| `data/tmp/` | — | 运行期临时目录（成功清理/失败保留） |
| `trt/build/` | — | 构建产物 + 引擎缓存（`.engine` 绑定 GPU 架构与 TRT 版本） |
| `csharp/**/bin|obj|output` | — | .NET 构建产物 |
| `prompt/github.md` | 465 B | 上传指令，不入库 |
| `document/data/preview/` | — | 预览大图（如有），属运行期产物 |

> 本快照不包含 `data/` 下任何运行期文件；首次使用需按 `README` 从矩阵目录新建配方，
> 或从本地已有 `.bin` 加载。配方文件本身有 240 MiB，不适合进 Git 仓库。

---

## 规则 5 —— 凭据红线（硬规则，无例外）

- 令牌来源：环境变量 `GITHUB_TOKEN`（**仅**注入推送进程、不落盘）；
- 令牌**只允许**出现在推送命令的进程参数里（`http.extraheader`），用完即失效于进程；
  **不得**写入 `.git/config`、不得写进任何文件、不得进提交历史；
- 推送使用 `-c credential.helper=` 关闭凭据缓存，避免被 Windows 凭据管理器留存；
- 推完自检：`git remote -v` 不应含令牌；`git config -l | findstr -i token` 应为空；
- 本工程 `.gitignore` 已包含 `*access-token*`、`*access_token*`、`*secret*`、`.env*` 作为第二道保险。

---

## 规则 6 —— 变更记录纪律

- 每次同步在仓库根 `README.md` 的“快照统计”块里更新文件数/体积/时间；
- 本次同步：V2 快照（UNDIST-201/202/203/204，2026-12-17）；标签 `26513` 指向 V2；
- `v2` 分支由 `Algorithms\undistortionV2` 白名单快照构成，历史与 V1 独立；
- 标签只在**内容冻结**时打；按 2026-12-17 分支整理要求，`26513` 由 V1 改指 `v2`，
  原 V1 同步点保留为 `v1-26513`；之后不再移动既有标签；
- 修复记录写进工程 `document/` 的文档，不要只写在提交信息里。

---

## 上传逻辑（五步）

```text
[1/5] 白名单枚举     按规则 2/3 列出文件（74 个业务文件）
[2/5] 逐文件对拍     v2 新建；以工程白名单为准，核对每个文件路径/大小
[3/5] 敏感信息体检   凭据 0；确认无 data/、build/、bin/、obj/、prompt/github.md
[4/5] 逐字节复制     从工程目录复制到临时目录（不放工程目录，工程目录不建 .git）
[5/5] 写自述文件     README.md（仓库说明 + V2 版本）/ UPLOAD_RULES.md / .gitattributes
```

推送（令牌只在第 2 条命令里出现，不落盘）：

```powershell
# 在临时目录准备 v2 分支（工程目录不建 .git）
git checkout --orphan v2
git add -A
git commit -m "feat(v2): UndistortionV2 紧凑表配方、四页 GUI 与共享运行资源"

# 令牌只在进程参数里；不写 .git/config
$token = $env:GITHUB_TOKEN
$auth = [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes("x-access-token:$token"))
git -c credential.helper= -c http.extraheader="AUTHORIZATION: basic $auth" push -u origin v2
git tag -a 26513 -m "UndistortionV2 快照 · 26513（紧凑表配方 + 四页 WPF 控件 + 共享运行资源）"
git -c credential.helper= -c http.extraheader="AUTHORIZATION: basic $auth" push origin 26513
```

---

## 核验清单（提交前 / 推送后）

| # | 检查点 | 判据 |
|---|---|---|
| 1 | 业务文件数 | 74（仓库文件共 76，含 `UPLOAD_RULES.md`/`.gitattributes`） |
| 2 | 业务体积 | 约 0.72 MB |
| 3 | 无排除路径混入 | `git ls-files` 不含 `data/`、`trt/build`、`preview`、`bin/`、`obj/`、`prompt/github.md` |
| 4 | 凭据 0 | 文件名/内容扫描无 `ghp_`、`github_pat_`、`PRIVATE KEY`、`GITHUB_TOKEN=` |
| 5 | 无二进制大件 | 最大单文件 `UNDIST-201*.html` 约 172 KB；`undist_api_v2.dll` 98,816 B |
| 6 | 仓库根自述 | `README.md` + `UPLOAD_RULES.md` + `.gitignore` + `.gitattributes` |
| 7 | 分支/标签 | `v2` + 附注标签 `26513`；V1 原标签为 `v1-26513` |

### 已知但不阻断的事项

- `document/data/*.json` 的实测记录里含**本机绝对路径**（`E:\algrithm\project\botong\davissionNew\...`）。
  这是测量证据的一部分（记录当时的数据目录），不含凭据；如需脱敏可后续统一改为相对路径。
- 本快照不包含任何 `.bin` 配方、矩阵或测试图；`README` 中的示例命令以工作区路径书写，
  克隆后请改用 clone 根下对应相对路径。
- 文档文件名保留历史编号 `UNDIST-201~204`，与仓库目录名不同，属历史命名，不影响构建。
