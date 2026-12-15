using System.IO.Compression;
using System.Net.Http;

namespace ZofflineCompanionPatcher.Core;

public sealed class ToolStatus
{
    public string Key { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public bool Ready { get; set; }
    public string Detail { get; set; } = string.Empty;
    public string? Path { get; set; }
    public bool Required { get; init; } = true;
    public string Hint { get; init; } = string.Empty;
}

/// <summary>
/// 工具链管理：内置/自动下载 platform-tools(adb)、Apktool、Node.js、apk-mitm，并探测 Java。
/// </summary>
public sealed class Toolchain
{
    // 2.x 分支解码新版 APK 时会丢失 AndroidX 库属性定义（state_dragged / framePosition 等），
    // 导致 aapt2 link 报 "attribute ... not found"，必须用 3.x 分支。
    public const string ApktoolVersion = "3.0.3";
    public const string ApkMitmVersion = "1.3.0";

    private const string PlatformToolsUrl = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip";
    private const string NodeIndexUrl = "https://nodejs.org/dist/index.json";

    private readonly Logger _log;
    private static readonly HttpClient Http = CreateHttp();

    public Toolchain(Logger log)
    {
        _log = log;
        ToolsRoot = AppPaths.ToolsRoot;
    }

    public string ToolsRoot { get; }

    public string AdbExePath => Path.Combine(ToolsRoot, "platform-tools", "adb.exe");
    public string ApktoolJarPath => Path.Combine(ToolsRoot, "apktool.jar");
    private string ApktoolStampPath => Path.Combine(ToolsRoot, "apktool.version");
    public string NodeDir => Path.Combine(ToolsRoot, "node");
    public string NodeExePath => Path.Combine(NodeDir, "node.exe");
    public string NpmCmdPath => Path.Combine(NodeDir, "npm.cmd");
    public string ApkMitmRoot => Path.Combine(ToolsRoot, "apk-mitm");
    public string ApkMitmScriptPath => Path.Combine(ApkMitmRoot, "node_modules", "apk-mitm", "bin", "apk-mitm");
    public string JreDir => Path.Combine(ToolsRoot, "jre");
    public string JreJavaPath => Path.Combine(JreDir, "bin", "java.exe");

    public string? AdbPath { get; private set; }
    public string? ApktoolJar { get; private set; }
    public string? JavaPath { get; private set; }
    public string? NodePath { get; private set; }
    public string? ApkMitmScript { get; private set; }

    public string ToolVersions { get; private set; } = string.Empty;

    // ---------------------------------------------------------------- 探测

    public async Task<IReadOnlyList<ToolStatus>> InspectAsync(CancellationToken ct)
    {
        var list = new List<ToolStatus>();

        // Java
        var java = File.Exists(JreJavaPath) ? JreJavaPath : FindOnPath("java.exe");
        var javaDetail = L10n.T("L.JavaMissing");
        if (java != null)
        {
            var version = await ProcessRunner.CaptureAsync(java, new[] { "-version" }, null, ct);
            var match = System.Text.RegularExpressions.Regex.Match(version, @"(\d+(\.\d+)+[^\s""]*)");
            javaDetail = match.Success ? "Java " + match.Value : L10n.T("L.Found");
            if (version.Contains("LTS")) javaDetail += " (LTS)";
        }
        list.Add(new ToolStatus
        {
            Key = "java",
            Name = L10n.T("L.ToolJava"),
            Ready = java != null,
            Detail = javaDetail,
            Path = java,
            Hint = L10n.T("L.ToolJavaHint")
        });

        // Apktool
        var jar = HasCurrentApktool() ? ApktoolJarPath : null;
        var apktoolDetail = !File.Exists(ApktoolJarPath)
            ? L10n.T("L.NotDownloaded")
            : (jar != null ? $"Apktool {ApktoolVersion}" : L10n.F("L.ApktoolMismatch", ApktoolVersion));
        list.Add(new ToolStatus
        {
            Key = "apktool",
            Name = "Apktool",
            Ready = jar != null,
            Detail = apktoolDetail,
            Path = jar,
            Hint = L10n.T("L.ToolApktoolHint")
        });

        // Node
        var node = File.Exists(NodeExePath) ? NodeExePath : FindOnPath("node.exe");
        var nodeDetail = L10n.T("L.NodeMissing");
        if (node != null)
        {
            var v = await ProcessRunner.CaptureAsync(node, new[] { "--version" }, null, ct);
            nodeDetail = string.IsNullOrWhiteSpace(v) ? L10n.T("L.Found") : $"Node {v.Trim()}";
        }
        list.Add(new ToolStatus
        {
            Key = "node",
            Name = "Node.js",
            Ready = node != null,
            Detail = nodeDetail,
            Path = node,
            Hint = L10n.T("L.ToolNodeHint")
        });

        // apk-mitm
        var mitm = File.Exists(ApkMitmScriptPath) ? ApkMitmScriptPath : null;
        list.Add(new ToolStatus
        {
            Key = "apkmitm",
            Name = "apk-mitm",
            Ready = mitm != null,
            Detail = mitm == null ? L10n.T("L.NotInstalled") : $"apk-mitm {ApkMitmVersion}",
            Path = mitm,
            Hint = L10n.T("L.ToolApkMitmHint")
        });

        // adb
        var adb = File.Exists(AdbExePath) ? AdbExePath : FindOnPath("adb.exe");
        var adbDetail = L10n.T("L.AdbMissing");
        if (adb != null)
        {
            var v = await ProcessRunner.CaptureAsync(adb, new[] { "version" }, null, ct);
            var line = v.Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.StartsWith("Version", StringComparison.OrdinalIgnoreCase));
            adbDetail = string.IsNullOrEmpty(line) ? L10n.T("L.Found") : line;
        }
        list.Add(new ToolStatus
        {
            Key = "adb",
            Name = L10n.T("L.ToolAdb"),
            Ready = adb != null,
            Detail = adbDetail,
            Path = adb,
            Hint = L10n.T("L.ToolAdbHint")
        });

        AdbPath = adb;
        ApktoolJar = jar;
        JavaPath = java;
        NodePath = node;
        ApkMitmScript = mitm;

        return list;
    }

    // ---------------------------------------------------------------- 准备

    /// <summary>补齐缺失工具（仅下载缺失项）。</summary>
    public async Task<bool> EnsureAsync(IProgress<string>? status, CancellationToken ct)
    {
        void Report(string text) => status?.Report(text);

        Directory.CreateDirectory(ToolsRoot);

        // 1) Java
        if (!File.Exists(JreJavaPath) && FindOnPath("java.exe") == null)
        {
            Report("未检测到 Java，正在下载 Temurin JRE 17 …");
            try
            {
                var zip = Path.Combine(ToolsRoot, "jre-download.zip");
                await DownloadAsync("https://api.adoptium.net/v3/binary/latest/17/ga/windows/x64/jre/hotspot/normal/eclipse", zip, ct);
                ExtractZipTo(zip, JreDir, flatten: true);
                File.Delete(zip);
                Report("Java 运行时已就绪");
            }
            catch (Exception ex)
            {
                _log.Error($"Java 下载失败：{ex.Message}。可手动安装 JRE 8+ 后重试。");
                return false;
            }
        }

        // 2) Apktool（优先使用 exe 内置的 3.0.3，彻底免下载；版本标记不符时自动替换）
        if (!HasCurrentApktool())
        {
            Report($"正在释放内置 Apktool {ApktoolVersion} …");
            if (TryExtractEmbeddedApktool())
            {
                Report("Apktool 已就绪");
            }
            else
            {
                Report($"正在下载 Apktool {ApktoolVersion} …");
                try
                {
                    await DownloadAsync($"https://github.com/iBotPeaches/Apktool/releases/download/v{ApktoolVersion}/apktool_{ApktoolVersion}.jar", ApktoolJarPath, ct);
                    File.WriteAllText(ApktoolStampPath, ApktoolVersion);
                    Report("Apktool 已就绪");
                }
                catch (Exception ex) when (File.Exists(ApktoolJarPath))
                {
                    _log.Warning($"Apktool {ApktoolVersion} 下载失败（{ex.Message}），暂用现有 apktool.jar。若回编译报 attribute not found，请更换 apktool.jar。");
                }
            }
        }

        // 3) Node.js
        if (!File.Exists(NodeExePath) && FindOnPath("node.exe") == null)
        {
            Report("正在解析 Node.js LTS 版本 …");
            var nodeUrl = await ResolveNodeZipUrlAsync(ct);
            if (nodeUrl == null)
            {
                _log.Error("无法获取 Node.js 下载地址，请检查网络或手动安装 Node.js 后重试。");
                return false;
            }

            Report($"正在下载 {Path.GetFileName(nodeUrl)} …");
            var zip = Path.Combine(ToolsRoot, "node-download.zip");
            await DownloadAsync(nodeUrl, zip, ct);
            ExtractZipTo(zip, NodeDir, flatten: true);
            File.Delete(zip);
            Report("Node.js 已就绪");
        }

        // 4) apk-mitm
        if (!File.Exists(ApkMitmScriptPath))
        {
            var node = File.Exists(NodeExePath) ? NodeExePath : FindOnPath("node.exe");
            var npm = File.Exists(NpmCmdPath) ? NpmCmdPath : FindOnPath("npm.cmd");
            if (node == null || npm == null)
            {
                _log.Error("缺少 Node.js / npm，无法安装 apk-mitm。");
                return false;
            }

            Report($"正在安装 apk-mitm {ApkMitmVersion}（首次安装需要联网下载 npm 依赖）…");
            Directory.CreateDirectory(ApkMitmRoot);

            var env = new Dictionary<string, string>
            {
                ["PATH"] = Path.GetDirectoryName(node) + ";" + Environment.GetEnvironmentVariable("PATH"),
                ["npm_config_cache"] = Path.Combine(ToolsRoot, ".npm-cache"),
                ["npm_config_update_notifier"] = "false"
            };

            // 优先用 node 直接执行 npm-cli.js，避免 cmd 引号转义问题
            var npmCli = FindNpmCliJs(Path.GetDirectoryName(node)!);
            ProcessResult result;
            if (npmCli != null)
            {
                result = await ProcessRunner.RunAsync(
                    node,
                    new[] { npmCli, "install", $"apk-mitm@{ApkMitmVersion}", "--no-audit", "--no-fund", "--loglevel=error", "--save=false" },
                    ApkMitmRoot, _log, ct, env);
            }
            else
            {
                result = await ProcessRunner.RunAsync(
                    "cmd.exe",
                    new[] { "/c", "call", $"\"{npm}\"", "install", $"apk-mitm@{ApkMitmVersion}", "--no-audit", "--no-fund", "--loglevel=error", "--save=false" },
                    ApkMitmRoot, _log, ct, env);
            }

            if (result.ExitCode != 0 || !File.Exists(ApkMitmScriptPath))
            {
                _log.Error("apk-mitm 安装失败，请检查网络（npm 源）后重试。");
                return false;
            }

            Report("apk-mitm 已就绪");
        }

        // 5) platform-tools
        if (!File.Exists(AdbExePath) && FindOnPath("adb.exe") == null)
        {
            Report("正在下载 Android Platform-Tools …");
            var zip = Path.Combine(ToolsRoot, "platform-tools-download.zip");
            await DownloadAsync(PlatformToolsUrl, zip, ct);
            ExtractZipTo(zip, Path.Combine(ToolsRoot, "platform-tools"), flatten: true);
            File.Delete(zip);
            Report("Platform-Tools 已就绪");
        }

        var tools = await InspectAsync(ct);
        var missing = tools.Where(t => !t.Ready).Select(t => t.Name).ToList();
        if (missing.Count > 0)
        {
            _log.Warning("以下工具仍不可用：" + string.Join("、", missing));
            return false;
        }

        ToolVersions = string.Join(" / ", tools.Select(t => $"{t.Name}:{t.Detail}"));
        Report("工具链检查完成，全部就绪");
        return true;
    }

    // ---------------------------------------------------------------- 辅助

    private static string? FindNpmCliJs(string nodeDir)
    {
        var candidates = new[]
        {
            Path.Combine(nodeDir, "node_modules", "npm", "bin", "npm-cli.js"),
            Path.Combine(nodeDir, "npm", "bin", "npm-cli.js"),
            Path.Combine(nodeDir, "lib", "node_modules", "npm", "bin", "npm-cli.js")
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>apktool.jar 存在且版本标记与当前要求一致。</summary>
    private bool HasCurrentApktool()
    {
        if (!File.Exists(ApktoolJarPath)) return false;
        try
        {
            return File.Exists(ApktoolStampPath)
                   && File.ReadAllText(ApktoolStampPath).Trim() == ApktoolVersion;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>从 exe 内嵌资源释放 apktool.jar（离线可用）。</summary>
    private bool TryExtractEmbeddedApktool()
    {
        try
        {
            var asm = typeof(Toolchain).Assembly;
            var name = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("apktool.jar", StringComparison.OrdinalIgnoreCase));
            if (name == null) return false;

            Directory.CreateDirectory(ToolsRoot);
            using (var src = asm.GetManifestResourceStream(name))
            {
                if (src == null) return false;
                using var dst = File.Create(ApktoolJarPath);
                src.CopyTo(dst);
            }

            File.WriteAllText(ApktoolStampPath, ApktoolVersion);
            return true;
        }
        catch (Exception ex)
        {
            _log.Warning($"释放内置 Apktool 失败：{ex.Message}");
            return false;
        }
    }

    private static string? FindOnPath(string fileName)
    {
        try
        {
            var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (var dir in pathVar.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim('"'), fileName);
                    if (File.Exists(candidate)) return candidate;
                }
                catch
                {
                    // 非法路径忽略
                }
            }
        }
        catch
        {
            // ignore
        }

        return null;
    }

    private async Task<string?> ResolveNodeZipUrlAsync(CancellationToken ct)
    {
        try
        {
            var json = await Http.GetStringAsync(NodeIndexUrl, ct);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            string? preferred = null;
            string? fallback = null;

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var version = item.GetProperty("version").GetString(); // v22.23.2
                var lts = item.TryGetProperty("lts", out var ltsEl) && ltsEl.ValueKind != System.Text.Json.JsonValueKind.False;
                if (version == null) continue;

                if (version.StartsWith("v22.")) { preferred = version; break; }
                if (lts && fallback == null) fallback = version;
            }

            var chosen = preferred ?? fallback;
            if (chosen == null) return null;
            return $"https://nodejs.org/dist/{chosen}/node-{chosen}-win-x64.zip";
        }
        catch (Exception ex)
        {
            _log.Warning($"获取 Node.js 版本列表失败：{ex.Message}");
            return null;
        }
    }

    private async Task DownloadAsync(string url, string destination, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? -1L;
        var fileName = Path.GetFileName(new Uri(url).AbsolutePath);
        _log.Detail($"下载 {fileName}（{FormatSize(total)}）");

        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var target = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

        var buffer = new byte[81920];
        long readTotal = 0;
        var lastReport = DateTime.UtcNow;
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), ct);
            readTotal += read;

            if ((DateTime.UtcNow - lastReport).TotalMilliseconds > 500)
            {
                lastReport = DateTime.UtcNow;
                var text = total > 0
                    ? $"{fileName} {readTotal * 100 / total}%（{FormatSize(readTotal)} / {FormatSize(total)}）"
                    : $"{fileName} {FormatSize(readTotal)}";
                _log.Detail(text);
            }
        }

        _log.Success($"{fileName} 下载完成（{FormatSize(readTotal)}）");
    }

    private void ExtractZipTo(string zipPath, string destination, bool flatten)
    {
        Directory.CreateDirectory(destination);
        using var archive = ZipFile.OpenRead(zipPath);

        // 判断压缩包是否只有一个顶层目录
        var entries = archive.Entries.ToList();
        var roots = entries.Select(e => e.FullName.Split('/')[0]).Distinct().ToList();
        var stripPrefix = flatten && roots.Count == 1 && entries.All(e => e.FullName.Contains('/'))
            ? roots[0] + "/"
            : string.Empty;

        foreach (var entry in entries)
        {
            var name = entry.FullName;
            if (stripPrefix.Length > 0)
            {
                if (!name.StartsWith(stripPrefix, StringComparison.Ordinal)) continue;
                name = name[stripPrefix.Length..];
            }

            if (string.IsNullOrWhiteSpace(name)) continue;

            var targetPath = Path.GetFullPath(Path.Combine(destination, name));
            if (!targetPath.StartsWith(Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase)) continue;

            if (name.EndsWith('/'))
            {
                Directory.CreateDirectory(targetPath);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            entry.ExtractToFile(targetPath, overwrite: true);
        }

        _log.Detail($"已解压到 {destination}");
    }

    private static string FirstLine(string text)
    {
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).FirstOrDefault();
        return line ?? string.Empty;
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 0) return "未知大小";
        string[] units = { "B", "KB", "MB", "GB" };
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.#}{units[unit]}";
    }

    private static HttpClient CreateHttp()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ZofflineCompanionPatcher/1.0");
        return client;
    }
}
