using System.Collections.Specialized;
using System.Windows;
using System.Windows.Threading;
using ZofflineCompanionPatcher.ViewModels;

namespace ZofflineCompanionPatcher;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow()
    {
        InitializeComponent();

        // 适配不同 DPI / 小屏，避免窗口超出可视区域
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, Math.Max(MinWidth, area.Width - 16));
        Height = Math.Min(Height, Math.Max(MinHeight, area.Height - 16));

        _vm = new MainViewModel();
        DataContext = _vm;
        _vm.Logs.CollectionChanged += OnLogsChanged;

        Loaded += async (_, _) => await _vm.InitializeAsync();
        Closing += (_, _) => _vm.Shutdown();
    }

    private void OnLogsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Add) return;

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (LogList.Items.Count > 0)
            {
                LogList.ScrollIntoView(LogList.Items[^1]);
            }
        }), DispatcherPriority.Background);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}



