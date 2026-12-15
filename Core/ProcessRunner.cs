using System.Diagnostics;
using System.Text;

namespace ZofflineCompanionPatcher.Core;

public sealed class ProcessResult
{
    public int ExitCode { get; init; }
    public string StdOut { get; init; } = string.Empty;
    public string StdErr { get; init; } = string.Empty;
}

public static class ProcessRunner
{
    /// <summary>执行外部程序，逐行回调输出；返回结果（不抛异常，除非启动失败）。</summary>
    public static async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        string? workingDirectory,
        Logger log,
        CancellationToken ct,
        IDictionary<string, string>? environment = null,
        bool echoCommand = true)
    {
        var argList = arguments.ToList();
        var psi = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = string.IsNullOrEmpty(workingDirectory) ? Environment.CurrentDirectory : workingDirectory
        };

        foreach (var arg in argList)
        {
            psi.ArgumentList.Add(arg);
        }

        if (environment != null)
        {
            foreach (var kv in environment)
            {
                psi.Environment[kv.Key] = kv.Value;
            }
        }

        if (echoCommand)
        {
            log.Command($"> {Path.GetFileName(fileName)} {string.Join(" ", argList.Select(QuoteForLog))}");
        }

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            stdout.AppendLine(e.Data);
            if (e.Data.Length > 0) log.Detail(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            stderr.AppendLine(e.Data);
            if (e.Data.Length > 0) log.Detail(e.Data);
        };

        using var registration = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch
            {
                // ignore
            }
        });

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        process.WaitForExit();

        return new ProcessResult
        {
            ExitCode = process.ExitCode,
            StdOut = stdout.ToString(),
            StdErr = stderr.ToString()
        };
    }

    /// <summary>静默执行并抓取输出（用于版本探测），失败返回空字符串。</summary>
    public static async Task<string> CaptureAsync(string fileName, IEnumerable<string> arguments, string? workingDirectory, CancellationToken ct, int timeoutMs = 20000)
    {
        try
        {
            var argList = arguments.ToList();
            var psi = new ProcessStartInfo(fileName)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = string.IsNullOrEmpty(workingDirectory) ? Environment.CurrentDirectory : workingDirectory
            };
            foreach (var arg in argList) psi.ArgumentList.Add(arg);

            using var process = new Process { StartInfo = psi };
            process.Start();
            var outTask = process.StandardOutput.ReadToEndAsync();
            var errTask = process.StandardError.ReadToEndAsync();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            try
            {
                await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); } catch { }
                return string.Empty;
            }

            var text = (await outTask.ConfigureAwait(false)) + (await errTask.ConfigureAwait(false));
            return text.Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string QuoteForLog(string arg) => arg.Contains(' ') ? $"\"{arg}\"" : arg;
}
