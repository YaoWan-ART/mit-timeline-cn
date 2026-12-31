# 把“药丸减伤”上传到 GitHub（新手版）

这份指南使用 **GitHub Desktop**（图形界面），不需要背 Git 命令。整个过程分三块：

1. 把项目文件夹变成 Git 仓库并发布到 GitHub（只需要做一次）。
2. 以后每次改完代码：Commit（记录修改）→ Push（推送到 GitHub）。
3. 想发布插件给别人安装时：在 GitHub 网页上发 Release，上传 `latest.zip`，再改 `repo.json`。

> **这台电脑还没装 Git / GitHub Desktop？**
> 想马上把源码传上去，可以先走下面的“路线 A：网页上传”，不安装任何软件。
> 以后要持续更新，再安装 GitHub Desktop 按后面的步骤走。

---

## 路线 A：GitHub 网页上传（不装软件，最快）

1. 登录 [github.com](https://github.com/)，点右上角 `+` → `New repository`。
2. 填仓库名（例如 `mit-timeline-cn`）；想让朋友安装插件就选 **Public**（私有仓库也能上传，但别人无法直接安装；以后可以在 Settings 里改成 Public）。
3. 点 `Create repository`。
4. 在新仓库页面点击 `uploading an existing file`。
5. 打开本项目文件夹 `MitTimelineCN`，**只拖入以下文件/文件夹**：
   - `.gitignore`
   - `Configuration.cs`
   - `docs/`
   - `Fflogs/`
   - `Game/`
   - `GITHUB.md`
   - `MitTimelineCN.csproj`
   - `Plugin.cs`
   - `README.md`
   - `Timeline/`
   - `Windows/`
   - `packages.lock.json`
   - `repo.json`
   - `repo.json.example`
6. **不要拖入**：`bin/`、`obj/`、`NuGet.config`，以及 `%APPDATA%\XIVLauncherCN\pluginConfigs\MitTimelineCN.json`（里面有 FFLogs 密钥）。
7. 页面底部 Commit changes 填 `Initial release v0.3.4`，点 `Commit changes`（或 `Commit changes` 后再确认一次）。
8. 上传成功后，仓库首页能看到 `README.md`、`MitTimelineCN.csproj` 等文件就完成了。

> 网页上传适合第一次上传。以后每改一次代码都重新拖文件太麻烦，建议从下面“一、准备工作”开始安装 GitHub Desktop。

---

## 一、准备工作

1. 到 [github.com](https://github.com/) 注册/登录 GitHub 账号。
2. 到 [desktop.github.com](https://desktop.github.com/) 下载并安装 **GitHub Desktop**。
3. 到 [git-scm.com/download/win](https://git-scm.com/download/win) 下载并安装 **Git for Windows**（一路默认下一步即可）。
   - GitHub Desktop 自己带了一个内部 Git，但不会把它加到命令行 PATH；一开始用 Git for Windows 初始化仓库最省事。
4. 打开 GitHub Desktop，登录你的 GitHub 账号（File → Options → Accounts → Sign in）。
5. 确认本项目文件夹里有：
   - `MitTimelineCN.csproj`
   - `Plugin.cs`
   - `Fflogs/`、`Timeline/`、`Game/`、`Windows/`
   - `.gitignore`
   - `README.md`
   - `GITHUB.md`

> 注意：`bin/`、`obj/`、`NuGet.config` 已经在 `.gitignore` 里，不会被上传，这是正常的。
> 绝对不要把 `%APPDATA%\XIVLauncherCN\pluginConfigs\MitTimelineCN.json`（里面有你的 FFLogs 密钥）复制进项目文件夹或上传。

---

## 二、第一次创建仓库并上传

### 1. 在项目文件夹初始化 Git 仓库并做第一次提交

在项目文件夹的地址栏输入 `powershell` 回车（或者在 PowerShell 里执行 `cd`）：

```powershell
cd "C:\Users\12860\Documents\deepseek-harness\default-workspace\MitTimelineCN"
git init
git add .
git commit -m "Initial release v0.3.4"
```

如果 Git 提示不知道你是谁，先执行下面两行（换成你的名字和邮箱），再重新 `git commit`：

```powershell
git config --global user.name "你的名字或 GitHub 用户名"
git config --global user.email "你的邮箱"
```

`git add .` 会自动遵守 `.gitignore`，所以不会把 `bin/`、`obj/`、`NuGet.config` 加进去。

> 不想敲命令也可以：把这三行命令发给会用的朋友，或者让帮你做插件的 AI 代跑；你只需要完成下面的 GitHub Desktop 发布。

### 2. 在 GitHub Desktop 里发布

1. 打开 GitHub Desktop。
2. 点左上角 **File → Add local repository...**。
3. 选择本项目文件夹（例如 `C:\Users\12860\Documents\deepseek-harness\default-workspace\MitTimelineCN`）。
4. 确认窗口里能看到刚才的提交 `Initial release v0.3.4`。
5. 点顶部的 **Publish repository**：
   - Name：比如 `mit-timeline-cn`（只支持英文、数字、`-`、`_`）
   - Description：`FF14 CN Dalamud plugin: import FFLogs mitigation timeline and highlight actions`
   - 如果想公开给别人下载/使用，**取消勾选 “Keep this code private”**（公开仓库）
   - 点 **Publish repository**

完成！浏览器打开 `https://github.com/<你的用户名>/mit-timeline-cn` 就能看到源码了。

---

## 三、以后修改代码怎么上传

1. 你改完代码、重新构建、确认能用。
2. 打开 GitHub Desktop，左侧会自动显示修改过的文件。
3. 左下角写一句修改说明（例如 `修复 XXX`）。
4. 点 **Commit to main**。
5. 点顶部的 **Push origin**。
6. GitHub 网页上就会更新。

---

## 四、发布版本 / 给别人安装

### 1. 本地构建

在项目文件夹打开 PowerShell：

```powershell
dotnet build -c Release
```

完成后会得到：

- `bin\Release\MitTimelineCN.dll`
- `bin\Release\MitTimelineCN.json`
- `bin\Release\MitTimelineCN\latest.zip`

`latest.zip` 就是给别人安装用的包。

### 2. 在 GitHub 发 Release

1. 打开仓库网页，点右侧 **Releases** → **Draft a new release**。
2. **Choose a tag**：输入 `v0.3.4`，点 “Create new tag”。
3. **Release title**：`v0.3.4`
4. 把 `bin\Release\MitTimelineCN\latest.zip` 拖进页面底部 **Attach binaries by dropping them here or selecting them** 的附件区域上传。
   - **不要只拖进上面的 Release 正文/描述框**；那里生成的只是正文链接，不是 Release 附件，`/releases/latest/download/latest.zip` 会下载不到。
   - 上传后确认文件名叫 `latest.zip`，并且在发布后 Release 页面的 **Assets** 列表里能看到它。
5. 点 **Publish release**。

### 3. 配置插件仓库（让橙月插件管理器能安装）

1. 项目根目录已经包含填好本仓库地址的 `repo.json`；如果换了仓库名/用户名，复制 `repo.json.example` 改名 `repo.json` 后修改对应字段：
   - `RepoUrl`
   - `DownloadLinkInstall`
   - `DownloadLinkUpdate`
   - `DownloadLink`（旧字段，保留用于兼容旧版 Dalamud）
2. 新版 Dalamud 自定义仓库最关键是 **`DownloadLinkInstall` 和 `DownloadLinkUpdate`** 必须存在且非空；只有 `DownloadLink` 会报 `Value cannot be null (Parameter 'url')`。
3. 用 GitHub Desktop 提交并推送到 GitHub（步骤同上）。
4. 别人在橙月的插件安装器里添加自定义仓库：
   - 仓库地址填：`https://github.com/<你的用户名>/<仓库名>/raw/main/repo.json`
   - 然后就能看到“药丸减伤”并安装。
5. 以后每发一个新版本：
   - 修改 `MitTimelineCN.csproj` 里的 `<Version>`（以及 `repo.json` 里的 `AssemblyVersion`、`LastUpdate`）
   - 重新构建并上传新的 `latest.zip` 到新的 Release
   - `DownloadLinkInstall` / `DownloadLinkUpdate` 使用 `/releases/latest/download/latest.zip` 时通常不用改。

---

## 五、常见问题

- **为什么 `bin/`、`obj/` 没上传？** 那是构建产物，`.gitignore` 会自动忽略。别人克隆源码后自己执行 `dotnet build -c Release` 即可。
- **为什么 `NuGet.config` 没上传？** 那是本机离线缓存配置，指向本机路径，上传会让别人无法还原。仓库里不使用它；正常联网构建会走 nuget.org。
- **提示需要登录 / 权限不足？** 检查 GitHub Desktop 右上角账号是否已登录，以及是否对该仓库有写权限。
- **安装时报 `Value cannot be null (Parameter 'url')`？** 检查仓库根目录的 `repo.json` 里是否有非空的 `DownloadLinkInstall` 和 `DownloadLinkUpdate`；旧版只写 `DownloadLink` 不够。然后再检查 Release 的 Assets 里是否真的有 `latest.zip`。
- **公开仓库安全吗？** 只要不把密钥提交进去就没事。插件里的 FFLogs Client ID / Secret 存在本机 `%APPDATA%` 的 Dalamud 配置里，不跟随仓库走。
- **仓库想先私有可以吗？** 可以先 Private 上传备份；但别人无法通过插件仓库安装。要分享给别人时再改成 Public（Settings → General → Change visibility）。
- **不想公开源码只想发插件？** 可以用私有仓库 + GitHub Release 只公开 zip，但 `repo.json` 公共安装流程会麻烦很多；建议先用公开仓库测试，正式发布前再决定。
