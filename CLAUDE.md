# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 仓库结构

本仓库包含三个互不依赖的顶层部分：

- **`oovv-ads-control/`** — 实际正在开发的项目：一个通过 ADS 与 Beckhoff TwinCAT PLC 通信的 C# WPF 上位机 / HMI 应用。这是唯一持续修改的代码库，所有实际工作都在这里进行。
- **`BNCT-ADS-TWINCAT/`** — TwinCAT 3 PLC 工程（`.tsproj`/`.plcproj`，PLC 侧 ST 代码在 `bnct_plc/POUs` 和 `bnct_plc/DUTs`），是 `oovv-ads-control` 连接的 ADS 目标。除非明确要求修改 PLC 逻辑，否则将其视为只读参考，用于了解 PLC 符号名/结构体定义。
- **`TF6000_ADS_DOTNET_V5_Samples-main/`** — Beckhoff 官方的 ADS .NET 上游示例仓库，仅供参考，不要修改；可用于查阅 ADS API 用法（例如 `Sources/ClientSamples/WpfAdsSession` 与本项目的连接模式最接近）。

## 构建与运行（`oovv-ads-control`）

仅限 Windows（WPF，`net8.0-windows`）。在 `oovv-ads-control/` 目录下：

```powershell
dotnet build -c Release      # 改动完成前必须做到零警告
dotnet run                   # 启动 WPF 应用
```

目前仓库中没有测试项目。

## 架构

`oovv-ads-control` 是纯手写的 MVVM 应用（未使用 CommunityToolkit.Mvvm —— `ViewModels/` 下的 `ViewModelBase`/`RelayCommand` 都是自己实现的最小版本）。分层关系：

`App`（XAML 资源 / DataTemplate）→ `Views` → `ViewModels` → `Ads`（ADS 连接封装）

- **`Ads/AdsConnectionManager.cs`** — 唯一直接接触 `TwinCAT.Ads` 类型（`AdsSession`/`AdsConnection`）的地方，把 session/connection/router/PLC 状态事件都包装成普通的 `EventHandler`，ViewModel 因此完全不引用 `TwinCAT.Ads`。实例在 `ShellViewModel` 中创建一次，以引用方式共享给所有页面 ViewModel —— 各页面不会各自创建连接。
- **`ViewModels/ShellViewModel.cs`** — 应用的"壳"：持有唯一的 `AdsConnectionManager`、常驻连接栏（AmsNetId/Port/Connect/Disconnect）、状态栏，以及页面导航（`Pages` 集合 + `CurrentPage`）。启动时运行 `StartupConnectAsync`，这是一个重试循环：每轮显示全屏的 `ConnectingViewModel` 加载页并配合 5 秒进度动画，直到第一次连接成功；此后 `IsStartingUp` 永久为 `false`，后续的断线/重连都在常规连接栏里处理，不会再回到加载页。
- **`ViewModels/Pages/*`** — 每个可导航页面对应一个 ViewModel，都实现 `IPageViewModel`（只有一个 `Title`），并通过构造函数拿到共享的 `AdsConnectionManager`。新增页面时可参照 `DashboardViewModel` 的写法。
- **`Views/Pages/*`** — 与页面 ViewModel 一一对应的 XAML 视图，通过 `App.xaml` 中注册的 `DataTemplate`（`DataType` → View）关联。**新增页面需要两步注册**：在 `ShellViewModel` 构造函数里 `Pages.Add(new XxxViewModel(_connectionManager))`，并在 `App.xaml` 里加一条对应的 `<DataTemplate DataType="{x:Type pageVm:XxxViewModel}">`。
- **`Converters/`** — `InverseBooleanConverter`、`InverseBooleanToVisibilityConverter`，用于驱动 `MainWindow.xaml` 中启动加载页与主界面之间的可见性切换。

## 本项目特有的约定

以下约定由项目技能 `wpf-ads-hmi`（`.claude/skills/wpf-ads-hmi/SKILL.md`，中文编写）强制执行 —— 对 `oovv-ads-control` 做非平凡改动前应完整阅读该文件。以下是代码本身不易看出的要点：

- **实时控制、联锁、安全逻辑一律留在 PLC 侧。** C# 上位机只负责人机交互和非实时监控，绝不能把安全/联锁逻辑迁移到本项目。
- **ADS Notification 回调运行在后台线程。** 回调里更新任何绑定属性前，必须先通过 `Dispatcher.BeginInvoke`/`Dispatcher.Invoke` 切回 UI 线程（参见 `ShellViewModel` 里的事件处理写法）。
- **禁止在 UI 线程上同步等待异步 ADS 调用**（不用 `.Result`/`.Wait()`）；异步方法名以 `Async` 结尾；除事件处理器外禁止 `async void`。
- **断开连接的清理顺序很关键**：先解绑事件 → 再释放 `Connection` → 最后释放 `Session`（参见 `AdsConnectionManager.Disconnect()`），避免回调打到已释放的对象上。
- 断线/超时时，相关显示值应明确置为"未知/报警"状态，而不是停留在可能过期的旧值上。
- PLC 符号路径应集中成常量或配置，不要在代码多处硬编码字符串。
- 触摸屏 / kiosk 场景：可点区域要足够大（≥48px），不依赖 hover；关键操作（运动、激光、输出使能等）需要二次确认；全屏 kiosk 模式要留有受控的退出方式。
- 代码风格：4 空格缩进，Allman 大括号换行；类型/方法用 PascalCase，私有字段用 `_camelCase`；公共 API 写 XML 文档注释。

## 语言
- 始终用简体中文回答，无论我用什么语言提问。代码、命令、变量名、报错信息保持原文不翻译。



192.168.0.169.1.1
10.1.181.112.1.1