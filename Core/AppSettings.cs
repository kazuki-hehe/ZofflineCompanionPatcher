using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZofflineCompanionPatcher.Core;

public sealed class AppSettings
{
    public string BundleId { get; set; } = AppPaths.ComboBundleId;
    public string OutputDir { get; set; } = AppPaths.DefaultOutputDir;
    public bool AutoInstall { get; set; } = false;
    public bool UninstallBeforeInstall { get; set; } = true;
    public bool KeepIntermediate { get; set; } = false;
    public bool PatchFitnessView { get; set; } = true;
    public bool UseLocalApk { get; set; }
    public string? LocalApkPath { get; set; }
    public string? CustomCertPath { get; set; }
    public string? LastDeviceSerial { get; set; }
    public string ZofflineIp { get; set; } = "192.168.1.100";
    public string Language { get; set; } = L10n.DefaultCode;

    [JsonIgnore]
    public bool UseCustomCert => !string.IsNullOrWhiteSpace(CustomCertPath) && File.Exists(CustomCertPath);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AppPaths.SettingsFile)!);
            File.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(this, Options));
        }
        catch
        {
            // 配置保存失败不应影响使用
        }
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var json = File.ReadAllText(AppPaths.SettingsFile);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, Options);
                if (loaded != null)
                {
                    if (string.IsNullOrWhiteSpace(loaded.OutputDir)) loaded.OutputDir = AppPaths.DefaultOutputDir;
                    if (string.IsNullOrWhiteSpace(loaded.BundleId)) loaded.BundleId = AppPaths.ComboBundleId;
                    return loaded;
                }
            }
        }
        catch
        {
            // 配置损坏时回退默认值
        }

        return new AppSettings();
    }
}
