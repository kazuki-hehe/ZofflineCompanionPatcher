using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using ZofflineCompanionPatcher.Core;
using ZofflineCompanionPatcher.Mvvm;

namespace ZofflineCompanionPatcher.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private const int MaxLogLines = 2000;

    private readonly Logger _log;
    private readonly Toolchain _tools;
    private readonly AdbClient _adb;
    private readonly PatchPipeline _pipeline;
    private readonly AppSettings _settings;
    private readonly Dispatcher _dispatcher;

    private CancellationTokenSource? _cts;
    private int _currentStep = -1;

    private bool _isBusy;
    private bool _isProgressIndeterminate;
    private double _progressValue;
    private string _statusText = "就绪";
    private string _toolSummary = "工具链尚未检测";
    private bool _toolsReady;
    private AdbDevice? _selectedDevice;
    private bool _fromDevice = true;
    private string? _localApkPath;
    private string _bundleId;
    private string _outputDir;
    private bool _autoInstall;
    private bool _uninstallFirst;
    private bool _keepIntermediate;
    private bool _patchFitnessView;
    private string _zofflineIp;
    private string? _lastApkPath;
    private string _language = L10n.DefaultCode;

    public MainViewModel()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _log = new Logger(AppPaths.LogFilePath);
        _settings = AppSettings.Load();
        _tools = new Toolchain(_log);
        _adb = new AdbClient(_log);
        _pipeline = new PatchPipeline(_tools, _adb, _log);

        _log.Written += OnLogWritten;
        _pipeline.StepChanged += OnStepChanged;

        _bundleId = _settings.BundleId;
        _outputDir = _settings.OutputDir;
        _autoInstall = _settings.AutoInstall;
        _uninstallFirst = _settings.UninstallBeforeInstall;
        _keepIntermediate = _settings.KeepIntermediate;
        _patchFitnessView = _settings.PatchFitnessView;
        _zofflineIp = _settings.ZofflineIp;
        _fromDevice = !_settings.UseLocalApk;
        _localApkPath = _settings.LocalApkPath;
        _language = L10n.Normalize(_settings.Language);
        _statusText = L10n.T("L.StatusReady");
        _toolSummary = L10n.T("L.ToolsNotChecked");

        Steps = new ObservableCollection<StepViewModel>(
            PatchPipeline.StepTitles.Select((_, i) => new StepViewModel(i, L10n.T($"L.Step{i + 1}"))));

        Tools = new ObservableCollection<ToolViewModel>
        {
            new("java", L10n.T("L.ToolJava"), L10n.T("L.ToolJavaHint")),
            new("apktool", "Apktool", L10n.T("L.ToolApktoolHint")),
            new("node", L10n.T("L.ToolNode"), L10n.T("L.ToolNodeHint")),
            new("apkmitm", "apk-mitm", L10n.T("L.ToolApkMitmHint")),
            new("adb", L10n.T("L.ToolAdb"), L10n.T("L.ToolAdbHint"))
        };

        RefreshDevicesCommand = new AsyncRelayCommand(() => RefreshDevicesAsync(force: true), () => !IsBusy);
        PrepareToolsCommand = new AsyncRelayCommand(PrepareToolsAsync, () => !IsBusy);
        StartPatchCommand = new AsyncRelayCommand(StartPatchAsync, () => !IsBusy);
        CancelCommand = new RelayCommand(Cancel, () => IsBusy && _cts != null && !_cts.IsCancellationRequested);
        BrowseApkCommand = new RelayCommand(BrowseApk, () => !IsBusy);
        BrowseOutputCommand = new RelayCommand(BrowseOutput, () => !IsBusy);
        OpenOutputCommand = new RelayCommand(OpenOutput);
        OpenToolsCommand = new RelayCommand(OpenToolsFolder);
        ClearLogCommand = new RelayCommand(() => Logs.Clear());
        CopyLogCommand = new RelayCommand(CopyLog);
        GenerateHostsCommand = new RelayCommand(GenerateHosts);
        BrowseCertCommand = new RelayCommand(BrowseCert, () => !IsBusy);
        ResetCertCommand = new RelayCommand(ResetCert, () => !IsBusy);
        InstallOutputCommand = new AsyncRelayCommand(InstallOutputAsync, () => !IsBusy && File.Exists(_lastApkPath ?? string.Empty));

        _log.Info(L10n.F("L.LogStarted", AppVersion));
        _log.Detail($"工具链目录：{_tools.ToolsRoot}");
        _log.Detail($"输出目录：{_outputDir}");
    }

    // ------------------------------------------------------------ 集合

    public ObservableCollection<LogEntry> Logs { get; } = new();
    public ObservableCollection<StepViewModel> Steps { get; }
    public ObservableCollection<ToolViewModel> Tools { get; }
    public ObservableCollection<AdbDevice> Devices { get; } = new();

    // ------------------------------------------------------------ 命令

    public AsyncRelayCommand RefreshDevicesCommand { get; }
    public AsyncRelayCommand PrepareToolsCommand { get; }
    public AsyncRelayCommand StartPatchCommand { get; }
    public AsyncRelayCommand InstallOutputCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand BrowseApkCommand { get; }
    public RelayCommand BrowseOutputCommand { get; }
    public RelayCommand OpenOutputCommand { get; }
    public RelayCommand OpenToolsCommand { get; }
    public RelayCommand ClearLogCommand { get; }
    public RelayCommand CopyLogCommand { get; }
    public RelayCommand GenerateHostsCommand { get; }
    public RelayCommand BrowseCertCommand { get; }
    public RelayCommand ResetCertCommand { get; }

    // ------------------------------------------------------------ 状态

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            OnPropertyChanged(nameof(IsIdle));
            RefreshCommands();
        }
    }

    public bool IsIdle => !IsBusy;

    public bool IsProgressIndeterminate
    {
        get => _isProgressIndeterminate;
        set => SetProperty(ref _isProgressIndeterminate, value);
    }

    public double ProgressValue
    {
        get => _progressValue;
        set => SetProperty(ref _progressValue, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string ToolSummary
    {
        get => _toolSummary;
        private set => SetProperty(ref _toolSummary, value);
    }

    public bool ToolsReady
    {
        get => _toolsReady;
        private set => SetProperty(ref _toolsReady, value);
    }

    public AdbDevice? SelectedDevice
    {
        get => _selectedDevice;
        set => SetProperty(ref _selectedDevice, value);
    }

    public bool FromDevice
    {
        get => _fromDevice;
        set
        {
            if (!SetProperty(ref _fromDevice, value)) return;
            OnPropertyChanged(nameof(UseLocalApk));
        }
    }

    public bool UseLocalApk
    {
        get => !_fromDevice;
        set
        {
            if (value == !_fromDevice) return;
            _fromDevice = !value;
            OnPropertyChanged(nameof(UseLocalApk));
            OnPropertyChanged(nameof(FromDevice));
        }
    }

    public string? LocalApkPath
    {
        get => _localApkPath;
        set => SetProperty(ref _localApkPath, value);
    }

    public string BundleId
    {
        get => _bundleId;
        set => SetProperty(ref _bundleId, value);
    }

    public string OutputDir
    {
        get => _outputDir;
        set => SetProperty(ref _outputDir, value);
    }

    public bool AutoInstall
    {
        get => _autoInstall;
        set => SetProperty(ref _autoInstall, value);
    }

    public bool UninstallFirst
    {
        get => _uninstallFirst;
        set => SetProperty(ref _uninstallFirst, value);
    }

    public bool KeepIntermediate
    {
        get => _keepIntermediate;
        set => SetProperty(ref _keepIntermediate, value);
    }

    public bool PatchFitnessView
    {
        get => _patchFitnessView;
        set => SetProperty(ref _patchFitnessView, value);
    }

    public string ZofflineIp
    {
        get => _zofflineIp;
        set => SetProperty(ref _zofflineIp, value);
    }

    public string? LastApkPath
    {
        get => _lastApkPath;
        private set
        {
            if (SetProperty(ref _lastApkPath, value)) InstallOutputCommand.RaiseCanExecuteChanged();
        }
    }

    private static readonly string AppVersion =
        System.Reflection.Assembly.GetExecutingAssembly().GetName().Version is { } v
            ? (v.Build > 0 ? $"V{v.Major}.{v.Minor}.{v.Build}" : $"V{v.Major}.{v.Minor}")
            : "V1.3.2";

    public string VersionText => AppVersion;

    // ------------------------------------------------------------ 语言

    public IReadOnlyList<LanguageOption> LanguageOptions => L10n.Languages;

    public string SelectedLanguage
    {
        get => _language;
        set
        {
            if (!SetProperty(ref _language, value)) return;
            L10n.Apply(value);
            _settings.Language = L10n.Current;
            _settings.Save();
            Relocalize();
        }
    }

    private void Relocalize()
    {
        for (var i = 0; i < Steps.Count; i++)
        {
            Steps[i].Title = L10n.T($"L.Step{i + 1}");
            Steps[i].RefreshLocalizedText();
        }

        foreach (var tool in Tools)
        {
            (tool.Name, tool.Hint) = tool.Key switch
            {
                "java" => (L10n.T("L.ToolJava"), L10n.T("L.ToolJavaHint")),
                "apktool" => ("Apktool", L10n.T("L.ToolApktoolHint")),
                "node" => (L10n.T("L.ToolNode"), L10n.T("L.ToolNodeHint")),
                "apkmitm" => ("apk-mitm", L10n.T("L.ToolApkMitmHint")),
                "adb" => (L10n.T("L.ToolAdb"), L10n.T("L.ToolAdbHint")),
                _ => (tool.Name, tool.Hint)
            };
            tool.RefreshLocalizedText();
        }

        OnPropertyChanged(nameof(CertDisplay));
        if (!IsBusy) StatusText = L10n.T("L.StatusReady");
        if (ToolsReady) ToolSummary = L10n.T("L.ToolsReady");
        _ = InspectToolsSafeAsync();
    }

    private async Task InspectToolsSafeAsync()
    {
        try
        {
            await InspectToolsAsync(CancellationToken.None);
        }
        catch
        {
            // 语言切换后的刷新失败不应影响界面
        }
    }

    public string CertDisplay => _settings.UseCustomCert
        ? Path.GetFileName(_settings.CustomCertPath!)
        : L10n.T("L.CertBuiltin");

    // ------------------------------------------------------------ 生命周期

    public async Task InitializeAsync()
    {
        await InspectToolsAsync(CancellationToken.None);
        if (ToolsReady)
        {
            await RefreshDevicesAsync(force: true);
        }
        else
        {
            _log.Warning("工具链未就绪，首次使用请点击“准备工具链”自动下载（需要联网）。");
        }
    }

    private void RefreshCommands()
    {
        RefreshDevicesCommand.RaiseCanExecuteChanged();
        PrepareToolsCommand.RaiseCanExecuteChanged();
        StartPatchCommand.RaiseCanExecuteChanged();
        InstallOutputCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        BrowseApkCommand.RaiseCanExecuteChanged();
        BrowseOutputCommand.RaiseCanExecuteChanged();
    }

    // ------------------------------------------------------------ 工具链

    private async Task InspectToolsAsync(CancellationToken ct)
    {
        var statuses = await _tools.InspectAsync(ct);
        foreach (var status in statuses)
        {
            var vm = Tools.FirstOrDefault(t => t.Key == status.Key);
            if (vm == null) continue;
            vm.Ready = status.Ready;
            vm.Detail = status.Detail;
        }

        _adb.AdbPath = _tools.AdbPath;
        ToolsReady = statuses.All(s => s.Ready);
        ToolSummary = ToolsReady
            ? L10n.T("L.ToolsReady")
            : L10n.F("L.MissingTools", string.Join(" / ", statuses.Where(s => !s.Ready).Select(s => s.Name)));
    }

    private async Task PrepareToolsAsync()
    {
        IsBusy = true;
        IsProgressIndeterminate = true;
        StatusText = L10n.T("L.StatusPreparing");
        _cts = new CancellationTokenSource();

        try
        {
            _log.Info("开始检查 / 下载工具链 …");
            var progress = new Progress<string>(text =>
            {
                StatusText = text;
                _log.Info(text);
            });
            var ok = await _tools.EnsureAsync(progress, _cts.Token);
            await InspectToolsAsync(_cts.Token);

            if (ok)
            {
                _log.Success("工具链准备完成");
                StatusText = L10n.T("L.ToolsReady");
                await RefreshDevicesAsync(force: true);
            }
            else
            {
                StatusText = L10n.T("L.ToolsIncomplete");
            }
        }
        catch (OperationCanceledException)
        {
            _log.Warning("已取消工具链准备");
            StatusText = L10n.T("L.StatusCancelled");
        }
        catch (Exception ex)
        {
            _log.Error("工具链准备失败：" + ex.Message);
            StatusText = L10n.T("L.StatusToolsFailed");
        }
        finally
        {
            IsBusy = false;
            IsProgressIndeterminate = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    // ------------------------------------------------------------ 设备

    private async Task RefreshDevicesAsync(bool force)
    {
        if (!ToolsReady && !force)
        {
            return;
        }

        if (!ToolsReady)
        {
            await InspectToolsAsync(CancellationToken.None);
            if (!ToolsReady)
            {
                _log.Warning("adb 不可用，无法枚举设备。请先准备工具链。");
                return;
            }
        }

        try
        {
            _adb.AdbPath = _tools.AdbPath;
            var previous = SelectedDevice?.Serial ?? _settings.LastDeviceSerial;
            var list = await _adb.ListDevicesAsync(CancellationToken.None);

            Devices.Clear();
            foreach (var device in list) Devices.Add(device);

            if (Devices.Count == 0)
            {
                _log.Warning("未检测到设备：请用数据线连接手机并开启 USB 调试（adb devices 可见）。");
                return;
            }

            SelectedDevice = Devices.FirstOrDefault(d => d.Serial == previous && d.IsUsable)
                             ?? Devices.FirstOrDefault(d => d.IsUsable)
                             ?? Devices[0];

            _log.Info($"检测到 {Devices.Count} 台设备，当前选择：{SelectedDevice.Display}");
        }
        catch (Exception ex)
        {
            _log.Error("枚举设备失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 主流程

    private async Task StartPatchAsync()
    {
        if (IsBusy) return;

        SaveSettings();

        if (string.IsNullOrWhiteSpace(OutputDir))
        {
            OutputDir = AppPaths.DefaultOutputDir;
        }

        if (!ToolsReady)
        {
            _log.Warning("工具链尚未就绪，先自动准备工具链 …");
            await PrepareToolsAsync();
            if (!ToolsReady)
            {
                _log.Error("工具链不可用，已中止。");
                return;
            }
        }

        if (FromDevice && SelectedDevice == null)
        {
            await RefreshDevicesAsync(force: true);
        }

        if (FromDevice && SelectedDevice == null)
        {
            _log.Error("没有可用设备。请连接手机，或改用“本地 APK 文件”模式。");
            return;
        }

        ResetSteps();

        IsBusy = true;
        IsProgressIndeterminate = true;
        _cts = new CancellationTokenSource();
        _currentStep = 0;
        StatusText = L10n.T("L.StatusPatching");

        try
        {
            var request = new PatchRequest
            {
                FromDevice = FromDevice,
                Serial = SelectedDevice?.Serial,
                BundleId = string.IsNullOrWhiteSpace(BundleId) ? AppPaths.ComboBundleId : BundleId.Trim(),
                LocalApkPath = LocalApkPath,
                OutputDir = OutputDir,
                PatchFitnessView = PatchFitnessView,
                CertPath = _settings.CustomCertPath ?? string.Empty,
                AutoInstall = AutoInstall,
                UninstallBeforeInstall = UninstallFirst,
                KeepIntermediate = KeepIntermediate
            };

            var result = await _pipeline.RunAsync(request, _cts.Token);

            LastApkPath = result.ApkPath;
            StatusText = result.Installed ? L10n.T("L.StatusDoneInstalled") : L10n.T("L.StatusDoneApk");

            _log.Blank();
            _log.Success("====== 补丁流程完成 ======");
            _log.Info($"Companion 版本：{result.VersionName}（{result.VersionCode}）");
            _log.Info($"输出文件：{result.ApkPath}");
            _log.Info($"文件大小：{Toolchain.FormatSize(result.SizeBytes)}");
            _log.Blank();
            _log.Info("后续步骤：");
            _log.Info("1. 把 APK 传到手机安装（或已自动安装）；若提示签名冲突，先卸载原版。");
            _log.Info("2. 安装 zwift-offline 官方 app-Github-release.apk 并生成 hosts.txt（可用本工具左下角一键生成）。");
            _log.Info("3. 在 App 的 Virtual Hosts 中选择 hosts.txt，关闭系统“私人 DNS”。");
            _log.Info("4. 保证手机与 zoffline 服务器在同一网络。");
        }
        catch (OperationCanceledException)
        {
            MarkCurrentStep(StepState.Failed);
            StatusText = L10n.T("L.StatusCancelled");
            _log.Warning("流程已取消");
        }
        catch (PatchException ex)
        {
            MarkCurrentStep(StepState.Failed);
            StatusText = L10n.F("L.StatusFailedWith", ex.Message);
            _log.Error(ex.Message);
        }
        catch (Exception ex)
        {
            MarkCurrentStep(StepState.Failed);
            StatusText = L10n.T("L.StatusFailed");
            _log.Error("发生未预期的错误：" + ex.Message);
            _log.Detail(ex.ToString());
        }
        finally
        {
            IsBusy = false;
            IsProgressIndeterminate = false;
            _cts?.Dispose();
            _cts = null;
            RefreshCommands();
        }
    }

    private async Task InstallOutputAsync()
    {
        if (string.IsNullOrEmpty(LastApkPath) || !File.Exists(LastApkPath)) return;
        if (SelectedDevice == null)
        {
            _log.Error("未选择设备，无法安装。");
            return;
        }

        IsBusy = true;
        IsProgressIndeterminate = true;
        StatusText = L10n.T("L.StatusInstalling");
        try
        {
            if (UninstallFirst)
            {
                await _adb.UninstallAsync(SelectedDevice.Serial, BundleId, CancellationToken.None);
            }

            await _adb.InstallAsync(SelectedDevice.Serial, LastApkPath, CancellationToken.None);
            _log.Success("安装完成");
            StatusText = L10n.T("L.StatusInstalled");
        }
        catch (Exception ex)
        {
            _log.Error(ex.Message);
            StatusText = L10n.T("L.StatusInstallFailed");
        }
        finally
        {
            IsBusy = false;
            IsProgressIndeterminate = false;
        }
    }

    private void Cancel()
    {
        if (_cts == null || _cts.IsCancellationRequested) return;
        _log.Warning("正在取消，请稍候 …");
        _cts.Cancel();
    }

    // ------------------------------------------------------------ 步骤

    private void ResetSteps()
    {
        foreach (var step in Steps) step.State = StepState.Pending;
        _currentStep = -1;
    }

    private void OnStepChanged(int index, StepState state)
    {
        _dispatcher.Invoke(() =>
        {
            if (index >= 0 && index < Steps.Count)
            {
                Steps[index].State = state;
                if (state == StepState.Running)
                {
                    _currentStep = index;
                    StatusText = Steps[index].Title + " …";
                }
            }
        });
    }

    private void MarkCurrentStep(StepState state)
    {
        if (_currentStep >= 0 && _currentStep < Steps.Count)
        {
            Steps[_currentStep].State = state;
        }
    }

    // ------------------------------------------------------------ 日志

    private void OnLogWritten(LogEntry entry)
    {
        if (_dispatcher.CheckAccess())
        {
            AppendLog(entry);
        }
        else
        {
            _dispatcher.BeginInvoke(new Action(() => AppendLog(entry)), DispatcherPriority.Background);
        }
    }

    private void AppendLog(LogEntry entry)
    {
        Logs.Add(entry);
        while (Logs.Count > MaxLogLines)
        {
            Logs.RemoveAt(0);
        }
    }

    private void CopyLog()
    {
        try
        {
            Clipboard.SetText(_log.Dump());
            StatusText = L10n.T("L.StatusLogCopied");
        }
        catch (Exception ex)
        {
            _log.Warning("复制日志失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 文件与目录

    private void BrowseApk()
    {
        var dialog = new OpenFileDialog
        {
            Title = L10n.T("L.DlgApk"),
            Filter = "APK 文件 (*.apk)|*.apk|所有文件 (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() == true)
        {
            LocalApkPath = dialog.FileName;
            UseLocalApk = true;
        }
    }

    private void BrowseCert()
    {
        var dialog = new OpenFileDialog
        {
            Title = L10n.T("L.DlgCert"),
            Filter = "PEM 证书 (*.pem;*.crt)|*.pem;*.crt|所有文件 (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() == true)
        {
            _settings.CustomCertPath = dialog.FileName;
            _settings.Save();
            OnPropertyChanged(nameof(CertDisplay));
            _log.Info("已选择自定义证书：" + dialog.FileName);
        }
    }

    private void ResetCert()
    {
        _settings.CustomCertPath = null;
        _settings.Save();
        OnPropertyChanged(nameof(CertDisplay));
        _log.Info("已恢复使用内置证书 cert-zwift-com.pem");
    }

    private void BrowseOutput()    {
        var dialog = new OpenFolderDialog
        {
            Title = L10n.T("L.DlgOutput")
        };

        if (Directory.Exists(OutputDir)) dialog.InitialDirectory = OutputDir;

        if (dialog.ShowDialog() == true)
        {
            OutputDir = dialog.FolderName;
        }
    }

    private void OpenOutput()
    {
        try
        {
            Directory.CreateDirectory(OutputDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{OutputDir}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Warning("打开目录失败：" + ex.Message);
        }
    }

    private void OpenToolsFolder()
    {
        try
        {
            Directory.CreateDirectory(_tools.ToolsRoot);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_tools.ToolsRoot}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Warning("打开工具目录失败：" + ex.Message);
        }
    }

    private void GenerateHosts()
    {
        var ip = (ZofflineIp ?? string.Empty).Trim();
        if (ip.Length == 0)
        {
            _log.Error("请先填写 zoffline 服务器的局域网 IP。");
            return;
        }

        try
        {
            Directory.CreateDirectory(OutputDir);
            var path = Path.Combine(OutputDir, "hosts.txt");
            var content = string.Join(Environment.NewLine, new[]
            {
                $"{ip} us-or-rly101.zwift.com",
                $"{ip} secure.zwift.com",
                string.Empty
            });

            File.WriteAllText(path, content);
            _log.Success($"hosts.txt 已生成：{path}");
            _log.Warning("注意：不要加入 cdn.zwift.com，Companion 需要从官方服务器加载图片。");
            SaveSettings();
        }
        catch (Exception ex)
        {
            _log.Error("生成 hosts.txt 失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 设置

    private void SaveSettings()
    {
        _settings.BundleId = BundleId;
        _settings.OutputDir = OutputDir;
        _settings.AutoInstall = AutoInstall;
        _settings.UninstallBeforeInstall = UninstallFirst;
        _settings.KeepIntermediate = KeepIntermediate;
        _settings.PatchFitnessView = PatchFitnessView;
        _settings.UseLocalApk = UseLocalApk;
        _settings.LocalApkPath = LocalApkPath;
        _settings.ZofflineIp = ZofflineIp;
        _settings.LastDeviceSerial = SelectedDevice?.Serial;
        _settings.Save();
    }

    public void Shutdown()
    {
        SaveSettings();
        _cts?.Cancel();
    }
}

