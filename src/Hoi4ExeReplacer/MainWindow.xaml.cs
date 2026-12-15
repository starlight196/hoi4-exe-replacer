using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Hoi4ExeReplacer.ViewModels;

namespace Hoi4ExeReplacer;

public partial class MainWindow : Window
{
    /// <summary>最大化时内容区向内收缩的边距（与 WindowChrome 的调整边框对应，避免最大化溢出屏幕）。</summary>
    private const double MaximizedInset = 7;

    public MainWindow()
    {
        InitializeComponent();
        StateChanged += OnWindowStateChanged;
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is MainViewModel oldViewModel)
        {
            oldViewModel.LogAdded -= OnLogAdded;
        }

        if (e.NewValue is MainViewModel newViewModel)
        {
            newViewModel.LogAdded += OnLogAdded;
        }
    }

    private void OnLogAdded(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() => LogScroll.ScrollToEnd()), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
                // 鼠标已释放，忽略
            }
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        ToggleMaximize();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (RootGrid is null)
        {
            return;
        }

        bool maximized = WindowState == WindowState.Maximized;

        // 无边框窗口最大化时会超出工作区一个调整边框的宽度，用内边距抵消
        RootGrid.Margin = maximized ? new Thickness(MaximizedInset) : new Thickness(0);
        MaxIcon.Data = (Geometry)FindResource(maximized ? "IconWinRestore" : "IconWinMaximize");
    }

    // ================= 最大化时对齐显示器工作区（不遮挡任务栏） =================

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            source.AddHook(WndProc);
        }
    }

    private const int WmGetMinMaxInfo = 0x0024;
    private const uint MonitorDefaultToNearest = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmGetMinMaxInfo || lParam == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        IntPtr monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            return IntPtr.Zero;
        }

        uint dpi = GetDpiForWindow(hwnd);
        double scale = dpi == 0 ? 1.0 : dpi / 96.0;
        int border = (int)Math.Round(MaximizedInset * scale);

        MinMaxInfo minMax = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        int workWidth = info.Work.Right - info.Work.Left;
        int workHeight = info.Work.Bottom - info.Work.Top;

        // 最大化矩形 = 工作区向外扩展一个调整边框（内容区收缩 MaximizedInset 后正好落在工作区内）
        minMax.MaxPosition.X = info.Work.Left - info.Monitor.Left - border;
        minMax.MaxPosition.Y = info.Work.Top - info.Monitor.Top - border;
        minMax.MaxSize.X = workWidth + border * 2;
        minMax.MaxSize.Y = workHeight + border * 2;

        Marshal.StructureToPtr(minMax, lParam, fDeleteOld: true);
        handled = true;
        return IntPtr.Zero;
    }
}
