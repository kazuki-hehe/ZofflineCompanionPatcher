using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using ZofflineCompanionPatcher.Core;

namespace ZofflineCompanionPatcher.ViewModels;

public sealed class StepViewModel : Mvvm.ObservableObject
{
    private StepState _state = StepState.Pending;

    public StepViewModel(int index, string title)
    {
        Index = index;
        Title = title;
    }

    public int Index { get; }
    public string Number => (Index + 1).ToString("00");
    public string Title { get; }

    public StepState State
    {
        get => _state;
        set
        {
            if (SetProperty(ref _state, value))
            {
                OnPropertyChanged(nameof(IsActive));
                OnPropertyChanged(nameof(IsDone));
                OnPropertyChanged(nameof(IsFailed));
                OnPropertyChanged(nameof(IsSkipped));
                OnPropertyChanged(nameof(StateText));
            }
        }
    }

    public bool IsActive => State == StepState.Running;
    public bool IsDone => State == StepState.Done;
    public bool IsFailed => State == StepState.Failed;
    public bool IsSkipped => State == StepState.Skipped;

    public string StateText => State switch
    {
        StepState.Running => "进行中",
        StepState.Done => "完成",
        StepState.Failed => "失败",
        StepState.Skipped => "跳过",
        _ => "等待"
    };
}

public sealed class ToolViewModel : Mvvm.ObservableObject
{
    private bool _ready;
    private string _detail = string.Empty;

    public ToolViewModel(string key, string name, string hint)
    {
        Key = key;
        Name = name;
        Hint = hint;
    }

    public string Key { get; }
    public string Name { get; }
    public string Hint { get; }

    public bool Ready
    {
        get => _ready;
        set => SetProperty(ref _ready, value);
    }

    public string Detail
    {
        get => _detail;
        set => SetProperty(ref _detail, value);
    }
}

public sealed class LogLevelToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var level = value is LogLevel l ? l : LogLevel.Info;
        return level switch
        {
            LogLevel.Success => new SolidColorBrush(Color.FromRgb(0x35, 0xC5, 0x6A)),
            LogLevel.Warning => new SolidColorBrush(Color.FromRgb(0xF5, 0xA5, 0x24)),
            LogLevel.Error => new SolidColorBrush(Color.FromRgb(0xFF, 0x5F, 0x57)),
            LogLevel.Command => new SolidColorBrush(Color.FromRgb(0xFF, 0x9A, 0x4D)),
            LogLevel.Detail => new SolidColorBrush(Color.FromRgb(0x7B, 0x87, 0x98)),
            _ => new SolidColorBrush(Color.FromRgb(0xD7, 0xDE, 0xE8))
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class BooleanToVisibilityInvertedConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
