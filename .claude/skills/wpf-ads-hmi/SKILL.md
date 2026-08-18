---
name: wpf-ads-hmi
description: oovv-ads-control文件夹下是要开发的项目-C# WPF 上位机 / HMI 开发规范与模式,基于 Beckhoff TwinCAT ADS 与 MVVM。当涉及 WPF、XAML、ViewModel、ADS 通信、Beckhoff/TwinCAT PLC、工业触摸屏上位机开发时使用。
when_to_use: |
  - 编写或修改 WPF / XAML / ViewModel / MVVM 代码时
  - 通过 TwinCAT ADS 与 Beckhoff 控制器(如 CX20x3)读写变量或订阅 Notification 时
  - 设计工业触摸屏 kiosk 上位机界面时
  - 用户提到「上位机」「HMI」「ADS」「TwinCAT」「Beckhoff」「WPF 绑定」时
  - 不要用于:纯 PLC 侧 (TwinCAT PLC / ST 语言) 逻辑、与上位机无关的普通 C# 项目
---

# WPF + TwinCAT ADS 上位机开发规范

按以下约定编写和审查上位机代码。上位机只负责人机交互与非实时监控,真正的实时控制、联锁、安全逻辑一律在 PLC 侧,不要迁移到 C#。

## 技术栈默认约定
- 语言/运行时:C# + .NET(优先 .NET 8+),启用 `<Nullable>enable</Nullable>`
- UI:WPF + MVVM,使用 `CommunityToolkit.Mvvm`(`[ObservableProperty]` / `[RelayCommand]`)
- ADS:`Beckhoff.TwinCAT.Ads` NuGet 包(`AdsClient` / `AdsSession`)
- 分层:`App`(View)→ `ViewModels` → `Core`(领域/服务)→ `Ads`(通信封装);ViewModel 不引用 WPF 控件命名空间

## MVVM 规则
- 业务状态全部在 ViewModel;View 的 code-behind 只放纯 UI 逻辑
- 用数据绑定 + `RelayCommand` 驱动,不要在 code-behind 里直接改控件属性来跑逻辑
- 属性用 `[ObservableProperty]`,命令用 `[RelayCommand]`,避免手写 `INotifyPropertyChanged` 样板
- 集合用 `ObservableCollection<T>`;跨线程更新集合前先切回 UI 线程
- 命令的可用性用 `CanExecute` 表达,不要靠禁用按钮的 code-behind

## ADS 通信规则
- 连接生命周期集中在 `Ads` 层:App 启动建立、退出前先注销所有 Notification 再断开 `AdsClient`,避免回调打到已释放对象
- Notification 回调运行在后台线程:**更新任何绑定属性前必须** 用 `Dispatcher.BeginInvoke` 切回 UI 线程
- 高频数据(实时信号/波形)走生产者-消费者缓冲:回调里只负责入队,UI 侧按固定频率限流刷新,绝不每帧直接刷界面
- 每次读写都处理 `AdsErrorException`,区分「连接断开 / 超时」与「符号不存在」两类错误,分别给出反馈
- 断线自动重连(指数退避);重连期间界面显式显示「离线」状态,不要停留在旧数据上假装正常
- PLC 符号路径集中成常量或配置,不要在多处硬编码字符串

## 线程与响应性
- UI 线程绝不阻塞:耗时操作放 `Task.Run`;所有 I/O 与 ADS 调用用 `async/await`,方法名以 `Async` 结尾
- 禁止在 UI 线程上 `.Result` / `.Wait()` 同步等待异步(会死锁)
- 禁止 `async void`(事件处理器除外)

## 触摸屏 / kiosk
- 可点区域足够大(建议 ≥48px),避免依赖 hover;考虑现场戴手套操作
- 关键动作(运动、激光、输出使能等)要有二次确认和明确的失能(fail-safe)路径
- 全屏无边框、禁用系统手势时,提供受控退出方式(如长按 + 密码)

## 工业安全与可靠性
- 通信丢失时,相关显示值显式置为「未知 / 报警」,不要展示可能过期的旧值
- 关键操作写审计日志(时间、操作者、参数),便于现场追溯;若涉及医疗(如 Radsnipe)按 IEC 62304 留痕
- 上电自启动用 Windows 任务计划程序配置,并处理好启动竞态(等待运行时/网络就绪)

## 代码风格
- 4 空格缩进,Allman 大括号换行
- 类型/方法 PascalCase,私有字段 `_camelCase`
- 公共 API 写 XML 文档注释;插值/滤波等算法注明依据(如样条 256 点 LUT 的公式)
- 改动后保证 `dotnet build -c Release` 零警告

## 审查清单(生成或修改代码后自检)
- [ ] ADS 回调更新 UI 前切了 Dispatcher?
- [ ] 有没有在 UI 线程同步等待异步?
- [ ] 断线/超时/符号缺失都有处理?
- [ ] 安全联锁逻辑是否仍在 PLC 侧、没被挪到上位机?
- [ ] code-behind 里有没有混进业务逻辑?
