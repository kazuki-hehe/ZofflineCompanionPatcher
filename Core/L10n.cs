using System.Windows;

namespace ZofflineCompanionPatcher.Core;

public sealed record LanguageOption(string Code, string Label);

/// <summary>
/// 界面多语言：静态文本走 Languages/*.xaml（XAML 里用 DynamicResource），
/// 代码里的文案走 L10n.T()。切换语言时替换合并字典并触发 Changed。
/// </summary>
public static class L10n
{
    public const string DefaultCode = "zh-CN";

    public static readonly LanguageOption[] Languages =
    {
        new("zh-CN", "简体中文"),
        new("zh-TW", "繁體中文"),
        new("en-US", "English"),
        new("ja-JP", "日本語")
    };

    public static string Current { get; private set; } = DefaultCode;

    public static event Action? Changed;

    public static void Apply(string? code)
    {
        var target = Normalize(code);
        var app = Application.Current;
        if (app != null)
        {
            var merged = app.Resources.MergedDictionaries;
            for (var i = merged.Count - 1; i >= 0; i--)
            {
                var src = merged[i].Source?.OriginalString ?? string.Empty;
                if (src.IndexOf("Languages/", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    merged.RemoveAt(i);
                }
            }

            merged.Add(new ResourceDictionary
            {
                Source = new Uri($"Languages/{target}.xaml", UriKind.Relative)
            });
        }

        var changed = !string.Equals(Current, target, StringComparison.Ordinal);
        Current = target;
        if (changed) Changed?.Invoke();
    }

    public static string Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return DefaultCode;
        foreach (var option in Languages)
        {
            if (string.Equals(option.Code, code, StringComparison.OrdinalIgnoreCase)) return option.Code;
        }

        foreach (var option in Languages)
        {
            if (code.StartsWith(option.Code[..2], StringComparison.OrdinalIgnoreCase)) return option.Code;
        }

        return DefaultCode;
    }

    /// <summary>取当前语言文案；找不到时回退为 key，避免界面空白。</summary>
    public static string T(string key)
    {
        try
        {
            return Application.Current?.TryFindResource(key) as string ?? key;
        }
        catch
        {
            return key;
        }
    }

    public static string F(string key, params object[] args)
    {
        try
        {
            return string.Format(T(key), args);
        }
        catch
        {
            return T(key);
        }
    }
}
