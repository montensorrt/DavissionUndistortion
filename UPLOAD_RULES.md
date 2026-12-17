# 仓库上传与同步规则

本文件适用于 `montensorrt/DavissionUndistortion` 仓库的**多版本分支**。
各版本分支内另有更细的 `UPLOAD_RULES.md`；本文件说明仓库级共同规则。

| 项 | 值 |
|---|---|
| 仓库 | `https://github.com/montensorrt/DavissionUndistortion.git` |
| 版本索引分支 | `main`（只放版本文档与规则，不放源码） |
| GPU V1 | `v1`，真值源 `<工作区>\Algorithms\undistortion` |
| UndistortionV2 | `v2`，真值源 `<工作区>\Algorithms\undistortionV2` |
| CPU | `cpu-v0`，真值源 `<工作区>\Algorithms\undistortion_standaloneV0` |
| 同步方向 | **单向**：源工程目录 → 仓库。改仓库不会回流到工程目录 |

## 1. 分支职责

| 分支 | 内容 | 标签 |
|---|---|---|
| `main` | 版本索引：`README.md`、`VERSION_HISTORY.md`、`UPLOAD_RULES.md`、`.gitattributes` | — |
| `v1` | GPU V1 白名单快照（原 `main`） | `26453`（首版）、`v1-26513`（原 26513） |
| `v2` | UndistortionV2 白名单快照 | `26513` |
| `cpu-v0` | CPU StandaloneV0 白名单快照 | `26452` |

- 分支之间相互独立（`cpu-v0` 与 GPU 线、`v2` 与 `v1` 没有共同基线，按快照维护）。
- `main` 不是代码分支，不在上面放 `csharp/`、`trt/`、`scripts/` 等源码。
- 修改版本相关内容时，必须同时更新 `main` 的 `VERSION_HISTORY.md` 和 `README.md` 的版本表/摘要。

## 2. 白名单原则

各版本分支只取源工程白名单文件：

- 源码：`trt/`（不含 `build/`）、`csharp/` 项目源码与工程文件；
- 文档/验收证据：`document/`、`prompt/` 源需求（排除上传指令 `github.md`）；
- 脚本：`scripts/`；
- 必须入库的交付 DLL：`csharp/thirdpart/undist_api.dll`（V1）、`undist_api_v2.dll`（V2）；
- 根文件：README、自身 `.gitignore`、`UPLOAD_RULES.md`、`.gitattributes`。

**不入库**（各版本分支的共同红线）：

- 构建产物和缓存：`trt/build/`、`**/bin/`、`**/obj/`、`**/output/`、`.vs/`、`**/*.engine`；
- 运行数据：矩阵目录、配方 `.bin`、测试/预览大图、`data/`、`data/tmp/`、`data/settings.json`；
- 上传指令和凭据：`prompt/github.md`、`*access-token*`、`*secret*`、`.env*`；
- 单文件接近或超过 GitHub 限制的文件（当前最大业务文件 < 200 KB，DLL 约 100 KB）。

各分支的逐类白名单以该分支的 `UPLOAD_RULES.md` 为准。

## 3. 凭据红线（硬规则）

- 令牌只来自环境变量 `GITHUB_TOKEN`；**不写入任何文件**、不写 `.git/config`、不提交进历史。
- 推送时只在进程范围内读取：
  ```powershell
  $auth = [Convert]::ToBase64String(
      [Text.Encoding]::ASCII.GetBytes("x-access-token:$env:GITHUB_TOKEN"))
  git -c credential.helper= -c http.extraheader="AUTHORIZATION: basic $auth" push ...
  ```
- 推送后自检：
  - `git remote -v` 和 `.git/config` 不含令牌；
  - 各分支文件内容和提交历史不含令牌；
  - 关闭进程后不在磁盘/仓库留下写有令牌的临时文件。
- `.gitignore` 已包含 `*access-token*`、`*access_token*`、`*secret*`、`.env*` 作为第二道保险。

## 4. 标签规则

| 标签 | 指向 | 说明 |
|---|---|---|
| `26452` | `cpu-v0` | CPU 首版快照（2026-11-04） |
| `26453` | `v1` | GPU V1 首版快照（2026-11-04） |
| `v1-26513` | `v1` | V1 的 batch 同步点（原 `26513`，2026-12-17） |
| `26513` | `v2` | UndistortionV2 快照（2026-12-17） |

- 标签只在内容冻结后打。
- 2026-12-17 分支整理时，按需求将 `26513` 从 V1 改指 V2；原 V1 点用 `v1-26513` 保留。
  除此之外不再移动既有标签；新内容使用新标签。

## 5. 同步流程

```text
[1] 在白名单源工程修改并完成构建/验收
[2] 在临时目录准备目标分支工作区（不在源工程里建 .git）
[3] 按该版本分支的 UPLOAD_RULES.md 逐文件复制/对拍
[4] 敏感信息体检：令牌、本机凭据、排除路径、文件大小
[5] 提交并推送目标分支；标签按规则单独打
[6] 更新 main 的分支索引/版本记录（如发布内容变化）
[7] 推送后用 git ls-tree / git ls-remote 核对分支、标签与文件清单
```

## 6. 核对清单

| 检查点 | 判据 |
|---|---|
| 分支 | `main` 只有版本文档/规则；`v1`/`v2`/`cpu-v0` 只含各自白名单快照 |
| 排除项 | `data/`、`trt/build/`、`bin/`、`obj/`、`preview/`、`prompt/github.md` 不出现 |
| 凭据 | 文件与提交历史无令牌；`.git/config` 无 `extraheader`/token |
| 标签 | `26513` 指向 `v2`；`v1-26513` 指向原 V1 点；`26453`/`26452` 保持 |
| 构建 | 各分支至少通过各自 README 记录的构建/验收；源码与交付 DLL 版本一致 |
| 体积 | 单文件 < 100 MB；当前 V2 快照约 0.7 MB |

> 版本时间线与差异说明见 `VERSION_HISTORY.md`；版本入口见 `README.md`。
