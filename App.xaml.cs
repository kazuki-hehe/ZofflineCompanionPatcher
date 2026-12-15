using System.Text;
using System.Windows;
using System.Windows.Threading;
using ZofflineCompanionPatcher.Core;

namespace ZofflineCompanionPatcher;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                ShowFatal(ex);
            }
        };

        if (e.Args.Length > 0 && e.Args[0].StartsWith("--", StringComparison.Ordinal))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var args = e.Args;
            _ = Task.Run(async () =>
            {
                await RunCommandLineAsync(args);
                Dispatcher.Invoke(Shutdown);
            });
            return;
        }

        L10n.Apply(AppSettings.Load().Language);

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    /// <summary>无界面模式：--prepare-tools 或 --patch-local &lt;apk&gt; &lt;输出目录&gt; [--no-config]。</summary>
    private static async Task RunCommandLineAsync(string[] args)
    {
        var report = new StringBuilder();
        var log = new Logger(AppPaths.LogFilePath);
        log.Written += entry => report.AppendLine($"[{entry.TimeText}] {entry.Level}: {entry.Message}");

        var tools = new Toolchain(log);
        var adb = new AdbClient(log);
        var pipeline = new PatchPipeline(tools, adb, log);
        var exitCode = 0;

        try
        {
            log.Info("命令行模式启动：" + string.Join(" ", args));

            if (args[0] == "--prepare-tools")
            {
                var ok = await tools.EnsureAsync(new Progress<string>(t => log.Info(t)), CancellationToken.None);
                log.Write(ok ? LogLevel.Success : LogLevel.Error, ok ? "工具链准备完成" : "工具链准备未完成");
                if (!ok) exitCode = 2;
            }
            else if (args[0] == "--patch-local" && args.Length >= 3)
            {
                if (!await tools.EnsureAsync(new Progress<string>(t => log.Info(t)), CancellationToken.None))
                {
                    throw new PatchException("工具链不可用");
                }

                var useConfig = !args.Contains("--no-config");
                var request = new PatchRequest
                {
                    FromDevice = false,
                    LocalApkPath = args[1],
                    OutputDir = args[2],
                    PatchFitnessView = useConfig,
                    KeepIntermediate = args.Contains("--keep-intermediate"),
                    AutoInstall = false
                };

                pipeline.StepChanged += (i, state) => log.Info($"步骤 {i + 1} {PatchPipeline.StepTitles[i]} → {state}");
                var result = await pipeline.RunAsync(request, CancellationToken.None);
                log.Success($"完成：{result.ApkPath}（{Toolchain.FormatSize(result.SizeBytes)}）");
            }
            else
            {
                log.Error("未知参数。可用：--prepare-tools | --patch-local <apk> <输出目录> [--no-config]");
                exitCode = 1;
            }
        }
        catch (Exception ex)
        {
            log.Error("命令行执行失败：" + ex.Message);
            exitCode = 3;
        }

        try
        {
            var resultFile = Path.Combine(AppPaths.DataRoot, "cli-result.txt");
            File.WriteAllText(resultFile, report.ToString());
        }
        catch
        {
            // ignore
        }

        Environment.ExitCode = exitCode;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ShowFatal(e.Exception);
        e.Handled = true;
    }

    private static void ShowFatal(Exception ex)
    {
        try
        {
            MessageBox.Show(L10n.T("L.FatalPrefix") + ex.Message, L10n.T("L.AppTitle"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch
        {
            // 连弹窗都失败时忽略
        }
    }
}
