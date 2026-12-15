using System.Text.RegularExpressions;

namespace ZofflineCompanionPatcher.Core;

public sealed class AdbDevice
{
    public string Serial { get; init; } = string.Empty;
    public string State { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;

    public bool IsUsable => string.Equals(State, "device", StringComparison.OrdinalIgnoreCase);

    public string Display => string.IsNullOrWhiteSpace(Model)
        ? $"{Serial}  ({State})"
        : $"{Model}  ·  {Serial}  ({State})";
}

public sealed class AdbClient
{
    private readonly Logger _log;

    public AdbClient(Logger log)
    {
        _log = log;
    }

    public string? AdbPath { get; set; }

    private string RequireAdb()
    {
        if (string.IsNullOrEmpty(AdbPath) || !File.Exists(AdbPath))
        {
            throw new PatchException("未找到 adb，请先在“工具链”中完成准备。");
        }

        return AdbPath;
    }

    private string[] WithSerial(string? serial, params string[] args)
    {
        if (string.IsNullOrWhiteSpace(serial)) return args;
        return new[] { "-s", serial }.Concat(args).ToArray();
    }

    public async Task<List<AdbDevice>> ListDevicesAsync(CancellationToken ct)
    {
        var devices = new List<AdbDevice>();
        var adb = RequireAdb();

        var result = await ProcessRunner.RunAsync(adb, new[] { "devices", "-l" }, null, _log, ct, echoCommand: false);
        foreach (var raw in result.StdOut.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.StartsWith("*", StringComparison.Ordinal)) continue;

            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;

            var model = parts.FirstOrDefault(p => p.StartsWith("model:", StringComparison.OrdinalIgnoreCase));
            devices.Add(new AdbDevice
            {
                Serial = parts[0],
                State = parts[1],
                Model = model == null ? string.Empty : model["model:".Length..].Replace('_', ' ')
            });
        }

        return devices;
    }

    /// <summary>通过 pm path 取得设备上已安装 APK 的绝对路径（优先 base.apk）。</summary>
    public async Task<string> ResolveInstalledApkPathAsync(string? serial, string bundleId, CancellationToken ct)
    {
        var adb = RequireAdb();
        var result = await ProcessRunner.RunAsync(adb, WithSerial(serial, "shell", "pm", "path", bundleId), null, _log, ct);

        if (result.ExitCode != 0 && string.IsNullOrWhiteSpace(result.StdOut))
        {
            throw new PatchException($"读取设备上的 {bundleId} 失败，请确认设备已解锁授权且已安装 Zwift Companion。");
        }

        var paths = result.StdOut
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("package:", StringComparison.Ordinal))
            .Select(l => l["package:".Length..].Trim())
            .Where(p => p.Length > 0)
            .ToList();

        if (paths.Count == 0)
        {
            throw new PatchException($"设备上未找到 {bundleId}，请先在手机上安装 Zwift Companion。");
        }

        var baseApk = paths.FirstOrDefault(p => p.EndsWith("/base.apk", StringComparison.OrdinalIgnoreCase));
        return baseApk ?? paths[0];
    }

    public async Task<bool> PullAsync(string? serial, string remotePath, string localPath, CancellationToken ct)
    {
        var adb = RequireAdb();
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);

        var result = await ProcessRunner.RunAsync(adb, WithSerial(serial, "pull", remotePath, localPath), null, _log, ct);
        var ok = result.ExitCode == 0 && File.Exists(localPath) && new FileInfo(localPath).Length > 0;
        if (!ok)
        {
            throw new PatchException("从设备提取 APK 失败：" + LastMeaningfulLine(result.StdErr));
        }

        return true;
    }

    public async Task<bool> InstallAsync(string? serial, string apkPath, CancellationToken ct)
    {
        var adb = RequireAdb();
        var result = await ProcessRunner.RunAsync(adb, WithSerial(serial, "install", "-r", apkPath), null, _log, ct, echoCommand: true);
        var text = result.StdOut + result.StdErr;

        if (text.Contains("Success", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (text.Contains("INSTALL_FAILED_UPDATE_INCOMPATIBLE", StringComparison.OrdinalIgnoreCase)
            || text.Contains("signatures do not match", StringComparison.OrdinalIgnoreCase))
        {
            throw new PatchException("安装失败：签名与原版不一致。请勾选“安装前卸载原版应用”后重试（会清除应用数据）。");
        }

        throw new PatchException("安装失败：" + LastMeaningfulLine(text));
    }

    public async Task UninstallAsync(string? serial, string bundleId, CancellationToken ct)
    {
        var adb = RequireAdb();
        var result = await ProcessRunner.RunAsync(adb, WithSerial(serial, "uninstall", bundleId), null, _log, ct);
        var text = result.StdOut + result.StdErr;

        if (text.Contains("Success", StringComparison.OrdinalIgnoreCase))
        {
            _log.Info($"已卸载设备上的 {bundleId}");
            return;
        }

        if (text.Contains("not installed", StringComparison.OrdinalIgnoreCase)
            || text.Contains("DELETE_FAILED_INTERNAL_ERROR", StringComparison.OrdinalIgnoreCase))
        {
            _log.Warning("设备上未安装该应用（或卸载无需处理），继续安装。");
            return;
        }

        _log.Warning("卸载返回：" + LastMeaningfulLine(text));
    }

    private static string LastMeaningfulLine(string text)
    {
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .LastOrDefault(l => l.Length > 0);
        return line ?? "未知错误";
    }
}

public sealed class PatchException : Exception
{
    public PatchException(string message) : base(message)
    {
    }
}
