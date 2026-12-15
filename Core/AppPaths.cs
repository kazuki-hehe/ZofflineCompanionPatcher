namespace ZofflineCompanionPatcher.Core;

public static class AppPaths
{
    public const string AppName = "ZofflineCompanionPatcher";
    public const string ComboBundleId = "com.zwift.android.prod";

    /// <summary>程序所在目录（优先作为工具链根目录，绿色便携）。</summary>
    public static string BaseDir => AppContext.BaseDirectory;

    public static string DataRoot
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>工具链根目录：程序目录可直接写入时用便携模式，否则落到本地应用数据目录。</summary>
    public static string ToolsRoot
    {
        get
        {
            var portable = Path.Combine(BaseDir, "tools");
            try
            {
                Directory.CreateDirectory(portable);
                var probe = Path.Combine(portable, ".write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return portable;
            }
            catch
            {
                var fallback = Path.Combine(DataRoot, "tools");
                Directory.CreateDirectory(fallback);
                return fallback;
            }
        }
    }

    public static string SettingsFile => Path.Combine(DataRoot, "settings.json");
    public static string LogFilePath => Path.Combine(DataRoot, "logs", $"patcher-{DateTime.Now:yyyyMMdd}.log");
    public static string DefaultCertPath => Path.Combine(DataRoot, "cert-zwift-com.pem");

    public static string DefaultOutputDir
    {
        get
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return Path.Combine(string.IsNullOrEmpty(docs) ? BaseDir : docs, "zoffline-companion");
        }
    }
}
