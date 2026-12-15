# hoi4-exe-replacer

《钢铁雄心4》带 mod 解锁成就的启动 exe 替换工具（非官方） | Mod-friendly HOI4 launcher replacer with Steam achievements enabled.

![界面截图（浅色主题）](docs/screenshot.png)

![界面截图（深色主题）](docs/screenshot-dark.png)

## 功能

- **自动定位游戏目录**：读取 Steam 注册表、`libraryfolders.vdf` 与卸载信息自动查找 `hoi4.exe`，也支持手动选择目录
- **文件信息检测**：显示 `hoi4.exe` 的大小、版本、修改时间、SHA-256，以及原始备份与当前状态（原版 / 已替换）
- **替换文件来源**：内置 GitHub Releases 替换源，自动获取 [`starlight196/HOI4`](https://github.com/starlight196/HOI4/releases) 的最新正式 Release，选择其中的 `hoi4.exe` 资产并校验 SHA-256；支持在界面中一键检查更新
- **安全替换**：首次替换自动把原始文件备份为 `hoi4.exe.bak`；替换文件流式写入同目录临时文件，写入前校验 SHA-256 与大小，写入后再校验一次；失败自动清理临时文件
- **一键还原**：随时使用 `hoi4.exe.bak` 还原原始 `hoi4.exe` 并删除备份
- **运行保护**：检测到 `hoi4.exe` 正在运行时禁止替换与还原；权限不足、文件占用、网络受限等情况会给出明确提示
- **现代化界面**：浅色 / 深色双主题（顶栏按钮一键切换并自动记忆）、卡片式布局、三步流程指示、状态徽章、进度显示与运行日志
- **替换源可插拔**：替换文件来源通过 `IReplacementSource` 接口接入，可替换为任意自定义来源

## 当前状态

> 替换源已接入：默认从 GitHub 仓库 `starlight196/HOI4` 的最新 Release 下载替换文件（约 54 MB），需要联网。替换前会自动备份原始 `hoi4.exe`，替换后可随时还原。

## 使用方法

1. 启动程序，会自动检测 Steam 游戏库并定位《Hearts of Iron IV》的安装目录；未找到时可点击「选择目录…」手动选择游戏根目录
2. 在「替换源」卡片中确认最新版本、文件大小与 SHA-256，点击「检查更新」可重新获取最新 Release
3. 点击「开始替换」，在确认弹窗中确认后等待下载、校验与写入完成
4. 需要回退时点击「还原原版」，确认后即可恢复原始 `hoi4.exe`
5. 点击顶栏右侧的「深色 / 浅色」按钮切换主题；也可以在「关于」页面中选择，偏好会自动保存

> 若游戏安装在受保护目录（例如 `C:\Program Files`），请右键以管理员身份运行本工具。

## 替换源

默认使用 `GitHubReleaseReplacementSource`（`src/Hoi4ExeReplacer.Core/GitHubReleaseReplacementSource.cs`）：

- 请求 GitHub API `repos/starlight196/HOI4/releases/latest`
- 优先选择名为 `hoi4.exe` 的资产（否则取第一个 `.exe` 资产）
- 使用 Release 资产记录的 `sha256` 摘要做写入前校验，并在替换时流式下载

如需更换为其他来源，实现 `IReplacementSource` 接口，并在 `src/Hoi4ExeReplacer/App.xaml.cs` 的启动处赋值给 `ReplacementSourceProvider.Current`：

```csharp
using Hoi4ExeReplacer.Core;

public sealed class MyReplacementSource : IReplacementSource
{
    public string Id => "my-source";
    public string DisplayName => "我的替换源";
    public string Description => "一句话描述";
    public bool IsConfigured => true;

    public async Task<ReplacementPackage?> ResolveAsync(CancellationToken cancellationToken = default)
    {
        // 在此定位 / 下载 / 校验替换文件，例如从内嵌资源或本地路径读取
        byte[] bytes = await File.ReadAllBytesAsync("path/to/launcher.exe", cancellationToken);

        return new ReplacementPackage
        {
            DisplayName = "HOI4 成就启动器",
            Version = "1.0.0",
            Size = bytes.Length,
            Sha256 = HashUtil.ComputeSha256(bytes), // 建议提供，写入前会严格校验
            OpenReadAsync = _ => Task.FromResult<Stream>(new MemoryStream(bytes, writable: false)),
        };
    }
}
```

```csharp
// App.xaml.cs
ReplacementSourceProvider.Current = new MyReplacementSource();
```

`ReplacementPackage` 字段说明：

| 字段 | 说明 |
| --- | --- |
| `DisplayName` | 展示名称 |
| `Version` / `Notes` | 版本号与补充说明（可选） |
| `Size` | 文件字节数，未知时填 `0`（仅影响写入进度显示） |
| `Sha256` | 期望的 SHA-256（可选）；提供后写入前会严格校验，不一致立即中止且不改动游戏文件 |
| `ReleaseUrl` | 对应的发布页面地址（可选），用于在界面中跳转查看 |
| `OpenReadAsync` | 打开替换文件内容流；替换引擎负责释放该流 |

内置的 `GitHubReleaseReplacementSource` 已在 `App.xaml.cs` 中默认接入；未设置任何替换源时会回退到 `NotConfiguredReplacementSource`（界面正常可用但不执行替换）。

## 工作原理

1. **检查**：确认游戏目录中存在 `hoi4.exe`，且游戏未在运行
2. **获取替换文件**：解析最新 Release 并打开 `hoi4.exe` 资产的下载流；此步骤失败不会对游戏目录做任何改动
3. **备份**：若 `hoi4.exe.bak` 不存在，则将当前 `hoi4.exe` 复制为备份；已有备份时不会覆盖（始终保留最初的原始版本）
4. **写入**：把替换流式写入同目录的 `hoi4.exe.<guid>.tmp`，同时计算 SHA-256；与替换包声明的 SHA-256 / 大小不符则删除临时文件并中止
5. **替换**：`File.Move(tmp, hoi4.exe, overwrite: true)` 原子覆盖
6. **校验**：重新计算 `hoi4.exe` 的 SHA-256，确认写入无误后报告成功
7. **还原**：从 `hoi4.exe.bak` 写回并校验，成功后删除备份

状态判定规则：

- 存在备份且当前 `hoi4.exe` 与备份哈希不同 → **已替换**（可还原）
- 存在备份且哈希一致，或没有备份 → **原版**
- 目录中缺少 `hoi4.exe` → **缺少 hoi4.exe**

## 构建

需要 .NET 8 SDK（Windows）。

```bash
# 构建
dotnet build Hoi4ExeReplacer.sln -c Release

# 运行单元测试
dotnet test tests/Hoi4ExeReplacer.Tests/Hoi4ExeReplacer.Tests.csproj

# 直接运行界面
dotnet run --project src/Hoi4ExeReplacer
```

发布自包含单文件（目标机器无需安装 .NET 运行时）：

```bash
dotnet publish src/Hoi4ExeReplacer/Hoi4ExeReplacer.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o dist/win-x64
```

## 项目结构

```
src/Hoi4ExeReplacer.Core/       核心逻辑（无 UI 依赖）：Steam 库定位、目录校验、状态检测、替换/还原引擎、替换源（GitHub Releases）
src/Hoi4ExeReplacer/            WPF 界面（.NET 8，浅色 / 深色主题）
tests/Hoi4ExeReplacer.Tests/    单元测试（xUnit）
docs/                           README 截图等文档资源
```

## 设置存储

上次使用的游戏目录与主题偏好（`Light` / `Dark`）保存在 `%AppData%\Hoi4ExeReplacer\settings.json`；可通过环境变量 `HOI4REPLACER_DATA_DIR` 重定向数据目录（便携使用或测试）。

## 免责声明 / Disclaimer

> 本项目是《Hearts of Iron IV》启动器 exe 的第三方替换工具，与 Paradox Interactive 及其关联公司无关，未获其认可或授权。
> 本仓库仅包含本项目自身的源代码，不包含任何游戏本体文件或厂家的代码、资源；替换文件由第三方仓库 starlight196/HOI4 的 Release 提供，本仓库不托管任何可执行文件；使用需自备正版游戏。
> 本软件按“现状”提供，不附带任何明示或暗示的担保。使用本工具产生的一切后果（游戏异常、存档损坏、账号问题等）及 bug 均由使用者自行承担。
> 仅影响本地单人成就，请勿用于联机或刷榜。
>
> This is an unofficial third-party launcher exe replacer for Hearts of Iron IV. Not affiliated with, endorsed by, or authorized by Paradox Interactive. This repository contains only our own source code, with no game files or proprietary code from the publisher. Provided "as is", without warranty of any kind. Use at your own risk.

## 许可证

[GPL-3.0](LICENSE)
