using System.Reflection;
using System.Text.RegularExpressions;

namespace ZofflineCompanionPatcher.Core;

public enum StepState
{
    Pending,
    Running,
    Done,
    Failed,
    Skipped
}

public sealed class PatchRequest
{
    public bool FromDevice { get; set; } = true;
    public string? Serial { get; set; }
    public string BundleId { get; set; } = AppPaths.ComboBundleId;
    public string? LocalApkPath { get; set; }
    public string OutputDir { get; set; } = AppPaths.DefaultOutputDir;
    public bool PatchFitnessView { get; set; } = true;
    public string CertPath { get; set; } = string.Empty;
    public bool AutoInstall { get; set; }
    public bool UninstallBeforeInstall { get; set; } = true;
    public bool KeepIntermediate { get; set; }
}

public sealed class PatchResult
{
    public string ApkPath { get; init; } = string.Empty;
    public string VersionName { get; init; } = string.Empty;
    public string VersionCode { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public bool Installed { get; init; }
}

/// <summary>
/// 一键补丁流水线，等价于 zoffline-companion 的 patch-zca.ps1：
/// adb pull → apktool d → 修改 remote_config_defaults.xml → apktool b → apk-mitm 注入证书并签名。
/// </summary>
public sealed class PatchPipeline
{
    public static readonly string[] StepTitles =
    {
        "定位 APK",
        "提取到本地",
        "反编译",
        "修改离屏配置",
        "重新打包",
        "去固定并签名",
        "安装到设备"
    };

    private const string FitnessKey = "react_native_fitness_view";
    private const string RemoteConfigRelativePath = @"res/xml/remote_config_defaults.xml";

    private readonly Toolchain _tools;
    private readonly AdbClient _adb;
    private readonly Logger _log;

    public PatchPipeline(Toolchain tools, AdbClient adb, Logger log)
    {
        _tools = tools;
        _adb = adb;
        _log = log;
    }

    public event Action<int, StepState>? StepChanged;

    private void SetStep(int index, StepState state) => StepChanged?.Invoke(index, state);

    public async Task<PatchResult> RunAsync(PatchRequest request, CancellationToken ct)
    {
        Directory.CreateDirectory(request.OutputDir);

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var workDir = Path.Combine(request.OutputDir, ".work", stamp);
        var buildDir = Path.Combine(workDir, "build");
        var decodedDir = Path.Combine(workDir, "decoded");
        Directory.CreateDirectory(buildDir);

        _log.Info($"工作目录：{workDir}");

        try
        {
            // ---- 步骤 0：定位 APK
            SetStep(0, StepState.Running);
            string sourceApk;
            if (request.FromDevice)
            {
                if (string.IsNullOrWhiteSpace(request.Serial))
                {
                    throw new PatchException("未选择设备，请先连接手机并刷新设备列表。");
                }

                var remotePath = await _adb.ResolveInstalledApkPathAsync(request.Serial, request.BundleId, ct);
                _log.Info($"设备内 APK 路径：{remotePath}");
                sourceApk = remotePath;
                SetStep(0, StepState.Done);

                // ---- 步骤 1：拉取
                SetStep(1, StepState.Running);
                var pulled = Path.Combine(workDir, "zca.apk");
                _log.Info("正在从设备提取 APK …");
                await _adb.PullAsync(request.Serial, remotePath, pulled, ct);
                sourceApk = pulled;
                _log.Success($"APK 已提取：{pulled}（{Toolchain.FormatSize(new FileInfo(pulled).Length)}）");
                SetStep(1, StepState.Done);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(request.LocalApkPath) || !File.Exists(request.LocalApkPath))
                {
                    throw new PatchException("请选择一个本地 APK 文件。");
                }

                _log.Info($"使用本地 APK：{request.LocalApkPath}");
                var copied = Path.Combine(workDir, "zca.apk");
                File.Copy(request.LocalApkPath, copied, overwrite: true);
                sourceApk = copied;
                SetStep(0, StepState.Done);
                SetStep(1, StepState.Done);
                _log.Detail("已复制到工作目录");
            }

            // ---- 步骤 2：反编译
            SetStep(2, StepState.Running);
            var apktool = _tools.ApktoolJar ?? throw new PatchException("缺少 apktool.jar，请先准备工具链。");
            var java = _tools.JavaPath ?? throw new PatchException("缺少 Java 运行时，请先准备工具链。");

            var decode = await ProcessRunner.RunAsync(
                java,
                new[] { "-Xmx2048M", "-jar", apktool, "d", "-f", sourceApk, "-o", decodedDir },
                workDir, _log, ct, BuildEnvironment());

            if (decode.ExitCode != 0 || !Directory.Exists(decodedDir))
            {
                throw new PatchException("反编译失败，请查看日志了解 apktool 输出。");
            }

            _log.Success("反编译完成");
            SetStep(2, StepState.Done);

            // ---- 步骤 3：修改 remote config
            SetStep(3, StepState.Running);
            if (request.PatchFitnessView)
            {
                var xmlPath = Path.Combine(decodedDir, RemoteConfigRelativePath.Replace('/', Path.DirectorySeparatorChar));
                PatchRemoteConfig(xmlPath);
            }
            else
            {
                _log.Warning("已跳过 remote config 修改，仅做证书注入。");
                SetStep(3, StepState.Skipped);
            }

            if (request.PatchFitnessView)
            {
                SetStep(3, StepState.Done);
            }

            // 版本信息
            var (versionName, versionCode) = ReadVersionInfo(decodedDir);
            _log.Info($"原始版本：{versionName}（versionCode {versionCode}）");

            // ---- 步骤 4：重新打包
            SetStep(4, StepState.Running);
            var unsignedApk = Path.Combine(buildDir, "zca.apk");
            var build = await ProcessRunner.RunAsync(
                java,
                new[] { "-Xmx2048M", "-jar", apktool, "b", decodedDir, "-o", unsignedApk },
                workDir, _log, ct, BuildEnvironment());

            if (build.ExitCode != 0 || !File.Exists(unsignedApk))
            {
                throw new PatchException("回编译失败，请查看日志了解 apktool 输出。");
            }

            _log.Success($"回编译完成：{Toolchain.FormatSize(new FileInfo(unsignedApk).Length)}");
            SetStep(4, StepState.Done);

            // ---- 步骤 5：apk-mitm
            SetStep(5, StepState.Running);
            var node = _tools.NodePath ?? throw new PatchException("缺少 Node.js，请先准备工具链。");
            var mitm = _tools.ApkMitmScript ?? throw new PatchException("缺少 apk-mitm，请先准备工具链。");
            var cert = EnsureCertificate(request.CertPath);
            _log.Info($"使用证书：{cert}");

            var mitmRun = await ProcessRunner.RunAsync(
                node,
                new[] { mitm, "--certificate", cert, Path.GetFileName(unsignedApk) },
                buildDir, _log, ct, BuildEnvironment());

            var patched = Path.Combine(buildDir, Path.GetFileNameWithoutExtension(unsignedApk) + "-patched.apk");
            if (!File.Exists(patched))
            {
                patched = Directory.GetFiles(buildDir, "*-patched.apk").FirstOrDefault() ?? string.Empty;
            }

            if (mitmRun.ExitCode != 0 || patched.Length == 0 || !File.Exists(patched))
            {
                throw new PatchException("apk-mitm 处理失败，请查看日志了解详细原因。");
            }

            _log.Success($"补丁完成：{Toolchain.FormatSize(new FileInfo(patched).Length)}");
            SetStep(5, StepState.Done);

            // ---- 产物归档
            var versionPart = string.IsNullOrWhiteSpace(versionName) ? "unknown" : versionName;
            var finalName = $"zca-patched-{versionPart}-{stamp}.apk";
            var finalPath = Path.Combine(request.OutputDir, finalName);
            File.Copy(patched, finalPath, overwrite: true);
            var latestPath = Path.Combine(request.OutputDir, "zca-patched.apk");
            File.Copy(patched, latestPath, overwrite: true);

            _log.Success($"已输出：{finalPath}");
            _log.Info($"另存副本：{latestPath}");

            // ---- 步骤 6：安装
            var installed = false;
            if (request.AutoInstall)
            {
                SetStep(6, StepState.Running);
                if (string.IsNullOrWhiteSpace(request.Serial))
                {
                    throw new PatchException("需要安装但未选择设备。");
                }

                if (request.UninstallBeforeInstall)
                {
                    _log.Warning("安装前卸载原版应用（会清除 Companion 本地数据）…");
                    await _adb.UninstallAsync(request.Serial, request.BundleId, ct);
                }

                _log.Info("正在安装到设备 …");
                await _adb.InstallAsync(request.Serial, finalPath, ct);
                installed = true;
                _log.Success("安装完成");
                SetStep(6, StepState.Done);
            }
            else
            {
                SetStep(6, StepState.Skipped);
                _log.Info("未勾选自动安装，请手动把 APK 传到手机安装。");
            }

            return new PatchResult
            {
                ApkPath = finalPath,
                VersionName = versionName,
                VersionCode = versionCode,
                SizeBytes = new FileInfo(finalPath).Length,
                Installed = installed
            };
        }
        catch (OperationCanceledException)
        {
            _log.Warning("操作已取消");
            throw;
        }
        finally
        {
            if (!request.KeepIntermediate)
            {
                TryDeleteDirectory(workDir);
                var workRoot = Path.Combine(request.OutputDir, ".work");
                try
                {
                    if (Directory.Exists(workRoot) && !Directory.EnumerateFileSystemEntries(workRoot).Any())
                    {
                        Directory.Delete(workRoot);
                    }
                }
                catch
                {
                    // 目录被占用时忽略
                }
            }
            else
            {
                _log.Info($"已保留中间文件：{workDir}");
            }
        }
    }

    /// <summary>把 remote_config_defaults.xml 中的 react_native_fitness_view 由 false 改为 true。</summary>
    public void PatchRemoteConfig(string xmlPath)
    {
        if (!File.Exists(xmlPath))
        {
            throw new PatchException(
                $"未找到 {RemoteConfigRelativePath}。当前 Companion 版本结构可能已变化，请检查 apktool 反编译结果。");
        }

        var content = File.ReadAllText(xmlPath);
        var pattern = $@"(<key>\s*{Regex.Escape(FitnessKey)}\s*</key>\s*<value>\s*)false(\s*</value>)";

        if (Regex.IsMatch(content, pattern))
        {
            var updated = Regex.Replace(content, pattern, "${1}true${2}", RegexOptions.None, TimeSpan.FromSeconds(5));
            File.WriteAllText(xmlPath, updated);
            _log.Success($"{FitnessKey}：false → true（离屏骑行视图已启用）");
            return;
        }

        var already = Regex.IsMatch(content, $@"<key>\s*{Regex.Escape(FitnessKey)}\s*</key>\s*<value>\s*true\s*</value>");
        if (already)
        {
            _log.Info($"{FitnessKey} 已为 true，无需修改");
            return;
        }

        throw new PatchException(
            $"在 remote_config_defaults.xml 中未找到 {FitnessKey} 配置项，APK 版本可能已更新。请反馈日志以便适配。");
    }

    private (string versionName, string versionCode) ReadVersionInfo(string decodedDir)
    {
        var yml = Path.Combine(decodedDir, "apktool.yml");
        var name = string.Empty;
        var code = string.Empty;

        if (File.Exists(yml))
        {
            foreach (var raw in File.ReadAllLines(yml))
            {
                var line = raw.Trim();
                if (line.StartsWith("versionName:", StringComparison.Ordinal))
                {
                    name = line["versionName:".Length..].Trim().Trim('\'', '"');
                }
                else if (line.StartsWith("versionCode:", StringComparison.Ordinal))
                {
                    code = line["versionCode:".Length..].Trim().Trim('\'', '"');
                }
            }
        }

        return (name, code);
    }

    private string EnsureCertificate(string? customPath)
    {
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
        {
            return Path.GetFullPath(customPath);
        }

        var target = AppPaths.DefaultCertPath;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("cert-zwift-com.pem", StringComparison.OrdinalIgnoreCase));

        if (resourceName == null)
        {
            throw new PatchException("内置证书资源缺失，请改用自定义证书。");
        }

        using var stream = assembly.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        var pem = reader.ReadToEnd();

        // 只有内容变化时才重写，避免频繁 IO
        if (!File.Exists(target) || File.ReadAllText(target) != pem)
        {
            File.WriteAllText(target, pem);
        }

        return target;
    }

    private Dictionary<string, string> BuildEnvironment()
    {
        var dirs = new List<string>();
        if (!string.IsNullOrEmpty(_tools.JavaPath)) dirs.Add(Path.GetDirectoryName(_tools.JavaPath)!);
        if (!string.IsNullOrEmpty(_tools.NodePath)) dirs.Add(Path.GetDirectoryName(_tools.NodePath)!);
        dirs.Add(Environment.GetEnvironmentVariable("PATH") ?? string.Empty);

        return new Dictionary<string, string>
        {
            ["PATH"] = string.Join(";", dirs.Where(d => !string.IsNullOrWhiteSpace(d)))
        };
    }

    private void TryDeleteDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex)
        {
            _log.Warning($"清理中间文件失败：{ex.Message}");
        }
    }
}
