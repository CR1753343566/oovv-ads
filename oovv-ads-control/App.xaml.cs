using System;
using System.Windows;
using System.Windows.Threading;
using Serilog;
using oovv_ads_control.Config;
using oovv_ads_control.Logging;

namespace oovv_ads_control
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            AppLogging.Initialize();
            AppStateService.Initialize();

            // 未处理异常统一记到日志文件里再弹窗提示，而不是让程序直接静默崩掉——
            // 这是一个长期连着 PLC 的控制软件，崩溃比多一次弹窗提示更糟。
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;

            base.OnStartup(e);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            DispatcherUnhandledException -= OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException -= OnAppDomainUnhandledException;

            // 等运行时状态的最后一次落盘收尾（最多等几秒），再关日志——万一 flush 出错还能被记下来。
            AppStateService.ShutdownAsync().GetAwaiter().GetResult();
            AppLogging.Shutdown();
            base.OnExit(e);
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Log.Fatal(e.Exception, "UI 线程未处理异常");
            MessageBox.Show($"发生未处理的异常，已记录到日志：\n{AppLogging.LogDirectory}\n\n{e.Exception.Message}",
                "未处理异常", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }

        private void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            Log.Fatal(e.ExceptionObject as Exception, "非 UI 线程未处理异常（IsTerminating={IsTerminating}）", e.IsTerminating);

            if (e.IsTerminating)
            {
                // 进程马上要终止了，正常的 OnExit 不一定会走到——尽量给运行时状态的落盘一次机会，
                // 不保证一定成功，但比完全不做强。
                try
                {
                    AppStateService.ShutdownAsync(TimeSpan.FromSeconds(1)).GetAwaiter().GetResult();
                }
                catch
                {
                    // 都要崩了，这里出错也没什么好处理的，不要因为兜底逻辑本身又抛一次
                }

                Log.CloseAndFlush();
            }
        }
    }
}
