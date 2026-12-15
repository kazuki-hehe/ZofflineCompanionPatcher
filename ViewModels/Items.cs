using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using ZofflineCompanionPatcher.Core;

namespace ZofflineCompanionPatcher.ViewModels;

public sealed class StepViewModel : Mvvm.ObservableObject
{
    private StepState _state = StepState.Pending;
    private string _title;

    public StepViewModel(int index, string title)
    {
        Index = index;
        _title = title;
    }

    public int Index { get; }
    public string Number => (Index + 1).ToString("00");

    public string Title
    {
        get => _title;
        set => SetProperty(ref _title, value);
    }

    public void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(StateText));
    }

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
        StepState.Running => L10n.T("L.StateRunning"),
        StepState.Done => L10n.T("L.StateDone"),
        StepState.Failed => L10n.T("L.StateFailed"),
        StepState.Skipped => L10n.T("L.StateSkipped"),
        _ => L10n.T("L.StatePending")
    };
}

public sealed class ToolViewModel : Mvvm.ObservableObject
{
    private bool _ready;
    private string _detail = string.Empty;
    private string _name;
    private string _hint;

    public ToolViewModel(string key, string name, string hint)
    {
        Key = key;
        _name = name;
        _hint = hint;
    }

    public string Key { get; }

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public string Hint
    {
        get => _hint;
        set => SetProperty(ref _hint, value);
    }

    public void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Hint));
    }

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
