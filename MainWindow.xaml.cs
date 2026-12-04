using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NetSpeedMonitor
{
    public class AppSettings
    {
        public string Theme { get; set; } = "Orange";
        public string Mode { get; set; } = "Full";
        public double Scale { get; set; } = 1.0;
        public int Fps { get; set; } = 30;
        public double? Left { get; set; }
        public double? Top { get; set; }
    }

    public partial class MainWindow : Window
    {
        // ---------- آیکون‌ها ----------
        private const string WifiGlyph = "\uE701";
        private const string EthernetGlyph = "\uE839";
        private const string OfflineGlyph = "\uE7BA";
        private const string OtherGlyph = "\uE774";

        // ---------- موج ----------
        private const int SampleCount = 26;
        private const double WaveW = 296;
        private const double WaveH = 44;
        private readonly double[] _samples = new double[SampleCount];
        private double _peak = 100 * 1024;
        private double _t;
        private double _phase;

        private readonly Stopwatch _speedClock = Stopwatch.StartNew();
        private readonly Stopwatch _sinceSample = Stopwatch.StartNew();
        private readonly Stopwatch _frameClock = Stopwatch.StartNew();

        // ---------- وضعیت ----------
        private long _lastReceived;
        private long _lastSent;
        private int _tick;
        private bool _compact;
        private int _fps = 30;

        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
        private readonly DispatcherTimer _animTimer = new(DispatcherPriority.Render);

        // ---------- تنظیمات ----------
        private AppSettings _settings = new();
        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "NetSpeedMonitor", "settings.json");

        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "NetSpeedMonitor";

        public MainWindow()
        {
            InitializeComponent();

            _settings = LoadSettings();

            ApplyTheme(_settings.Theme);
            UpdateConnectionIcon();
            (_lastReceived, _lastSent) = GetTotals();

            _timer.Tick += (_, _) => Update();
            _timer.Start();
            _animTimer.Tick += AnimTick;

            _fps = _settings.Fps;
            double scale = Math.Clamp(_settings.Scale, 0.5, 2.5);
            Scale.ScaleX = scale;
            Scale.ScaleY = scale;
            SetMode(_settings.Mode);
            PlaceWindow(scale);

            StartupItem.IsChecked = IsStartupEnabled();
        }

        // ---------- ذخیره و بازیابی تنظیمات ----------
        private static AppSettings LoadSettings()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath));
                    if (s != null) return s;
                }
            }
            catch { /* فایل خراب بود: با پیش‌فرض‌ها ادامه میدیم */ }
            return new AppSettings();
        }

        private void SaveSettings()
        {
            try
            {
                _settings.Mode = _compact ? "Compact" : "Full";
                _settings.Scale = Scale.ScaleX;
                _settings.Fps = _fps;
                _settings.Left = Left;
                _settings.Top = Top;

                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
                File.WriteAllText(SettingsPath,
                    JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { /* ذخیره نشد: مهم نیست */ }
        }

        private void PlaceWindow(double scale)
        {
            double w = RootGrid.Width * scale;
            double h = RootGrid.Height * scale;

            bool valid = _settings.Left.HasValue && _settings.Top.HasValue
                && _settings.Left.Value + 50 > SystemParameters.VirtualScreenLeft
                && _settings.Left.Value < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 50
                && _settings.Top.Value + 50 > SystemParameters.VirtualScreenTop
                && _settings.Top.Value < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 50;

            WindowStartupLocation = WindowStartupLocation.Manual;
            if (valid)
            {
                Left = _settings.Left!.Value;
                Top = _settings.Top!.Value;
            }
            else
            {
                var wa = SystemParameters.WorkArea;
                Left = wa.Right - w;
                Top = wa.Bottom - h - 10;
            }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            SaveSettings();
            base.OnClosing(e);
        }

        // ---------- اجرا همراه ویندوز ----------
        private static bool IsStartupEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
                return key?.GetValue(RunValueName) != null;
            }
            catch { return false; }
        }

        private void Startup_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true)
                                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);

                if (StartupItem.IsChecked)
                {
                    string? exe = Environment.ProcessPath;
                    if (!string.IsNullOrEmpty(exe))
                        key.SetValue(RunValueName, $"\"{exe}\"");
                }
                else
                {
                    key.DeleteValue(RunValueName, false);
                }
            }
            catch
            {
                StartupItem.IsChecked = IsStartupEnabled();
            }
        }

        // ---------- سرعت شبکه ----------
        private static (long received, long sent) GetTotals()
        {
            var adapters = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                         && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                         && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel);

            long rx = 0, tx = 0;
            foreach (var a in adapters)
            {
                var s = a.GetIPv4Statistics();
                rx += s.BytesReceived;
                tx += s.BytesSent;
            }
            return (rx, tx);
        }

        private static string Format(double bytesPerSec) =>
            bytesPerSec >= 1024 * 1024
                ? $"{bytesPerSec / 1024.0 / 1024.0:0.0} MB/s"
                : $"{bytesPerSec / 1024.0:0} KB/s";

        private void Update()
        {
            var (rx, tx) = GetTotals();

            double secs = _speedClock.Elapsed.TotalSeconds;
            _speedClock.Restart();
            if (secs < 0.05) secs = 1;

            double downBps = Math.Max(0, rx - _lastReceived) / secs;
            double upBps = Math.Max(0, tx - _lastSent) / secs;
            _lastReceived = rx;
            _lastSent = tx;

            string down = Format(downBps);
            string up = Format(upBps);
            DownText.Text = down;
            UpText.Text = up;
            CDownText.Text = down;
            CUpText.Text = up;

            if (!_compact)
            {
                PushSample(downBps + upBps);
                if (_fps == 0)
                {
                    _t = 0;
                    RedrawWave();
                }
            }

            if (++_tick % 3 == 0) UpdateConnectionIcon();
        }

        // ---------- موج ----------
        private void PushSample(double totalBps)
        {
            _peak = Math.Max(Math.Max(_peak * 0.97, 100 * 1024), totalBps);

            Array.Copy(_samples, 1, _samples, 0, SampleCount - 1);
            _samples[SampleCount - 1] = Math.Min(1.0, totalBps / _peak);

            _sinceSample.Restart();
            _t = 0;
        }

        private void AnimTick(object? sender, EventArgs e)
        {
            _t = Math.Min(1.0, _sinceSample.Elapsed.TotalSeconds);
            _phase += _frameClock.Elapsed.TotalSeconds * 2.0;
            _frameClock.Restart();
            RedrawWave();
        }

        private void RedrawWave()
        {
            double step = WaveW / (SampleCount - 3);
            var pts = new Point[SampleCount];

            for (int i = 0; i < SampleCount; i++)
            {
                double x = (i - 1 - _t) * step;
                double v = _samples[i];
                double y = WaveH * 0.70
                           - v * WaveH * 0.55
                           + Math.Sin(_phase + x * 0.045) * (2.0 + 4.0 * v);
                y = Math.Clamp(y, 3, WaveH - 3);
                pts[i] = new Point(x, y);
            }

            var line = new StreamGeometry();
            using (var ctx = line.Open())
            {
                ctx.BeginFigure(pts[0], false, false);
                AddCurve(ctx, pts);
            }
            line.Freeze();

            var fill = new StreamGeometry();
            using (var ctx = fill.Open())
            {
                ctx.BeginFigure(new Point(pts[0].X, WaveH), true, true);
                ctx.LineTo(pts[0], false, false);
                AddCurve(ctx, pts);
                ctx.LineTo(new Point(pts[SampleCount - 1].X, WaveH), false, false);
            }
            fill.Freeze();

            Wave.Data = line;
            WaveGlowInner.Data = line;
            WaveGlowOuter.Data = line;
            WaveFill.Data = fill;
        }

        private static void AddCurve(StreamGeometryContext ctx, Point[] pts)
        {
            for (int i = 1; i < pts.Length - 1; i++)
            {
                var mid = new Point((pts[i].X + pts[i + 1].X) / 2, (pts[i].Y + pts[i + 1].Y) / 2);
                ctx.QuadraticBezierTo(pts[i], mid, true, true);
            }
            ctx.LineTo(pts[^1], true, true);
        }

        private void ApplyAnimationState()
        {
            bool run = !_compact && _fps > 0;
            if (run)
            {
                _animTimer.Interval = TimeSpan.FromMilliseconds(1000.0 / _fps);
                _frameClock.Restart();
                if (!_animTimer.IsEnabled) _animTimer.Start();
            }
            else
            {
                _animTimer.Stop();
            }
        }

        private void Anim_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && item.Tag is string s && int.TryParse(s, out var fps))
            {
                _fps = fps;
                if (_fps == 0) { _t = 0; RedrawWave(); }
                ApplyAnimationState();
                SaveSettings();
            }
        }

        // ---------- آیکون اتصال ----------
        private static string DetectConnectionGlyph()
        {
            try
            {
                var active = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up
                             && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                             && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    .Where(n => n.GetIPProperties().GatewayAddresses.Any(g =>
                        !g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any)))
                    .ToList();

                if (active.Count == 0) return OfflineGlyph;

                bool cable = active.Any(n =>
                    n.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                    n.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet ||
                    n.NetworkInterfaceType == NetworkInterfaceType.FastEthernetT ||
                    n.NetworkInterfaceType == NetworkInterfaceType.FastEthernetFx);
                if (cable) return EthernetGlyph;

                bool wifi = active.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
                if (wifi) return WifiGlyph;

                return OtherGlyph;
            }
            catch
            {
                return OtherGlyph;
            }
        }

        private void UpdateConnectionIcon()
        {
            string glyph = DetectConnectionGlyph();
            WifiIcon.Text = glyph;
            CIcon.Text = glyph;
        }

        // ---------- تم‌ها ----------
        private void ApplyTheme(string name)
        {
            Color accent, glow, bgTop, bgBottom;

            switch (name)
            {
                case "White":
                    accent = Color.FromRgb(0xF2, 0xF8, 0xFF);
                    glow = Color.FromRgb(0xBF, 0xE0, 0xFF);
                    bgTop = Color.FromArgb(0xE6, 0x1A, 0x24, 0x33);
                    bgBottom = Color.FromArgb(0xE6, 0x08, 0x0D, 0x16);
                    break;
                case "Red":
                    accent = Color.FromRgb(0xFF, 0x2D, 0x2D);
                    glow = Color.FromRgb(0xFF, 0x00, 0x00);
                    bgTop = Color.FromArgb(0xE6, 0x33, 0x05, 0x08);
                    bgBottom = Color.FromArgb(0xE6, 0x10, 0x01, 0x03);
                    break;
                default:
                    name = "Orange";
                    accent = Color.FromRgb(0xFF, 0xA2, 0x1F);
                    glow = Color.FromRgb(0xFF, 0x8A, 0x00);
                    bgTop = Color.FromArgb(0xE6, 0x2B, 0x14, 0x00);
                    bgBottom = Color.FromArgb(0xE6, 0x0D, 0x06, 0x00);
                    break;
            }
            _settings.Theme = name;

            var accentBrush = new SolidColorBrush(accent);
            var glowBrush = new SolidColorBrush(glow);
            var dividerBrush = new SolidColorBrush(Color.FromArgb(0x99, accent.R, accent.G, accent.B));

            BoxBorder.BorderBrush = accentBrush;

            Wave.Stroke = accentBrush;
            WaveGlowInner.Stroke = glowBrush;
            WaveGlowOuter.Stroke = glowBrush;
            FillTop.Color = Color.FromArgb(0x50, glow.R, glow.G, glow.B);
            FillBottom.Color = Color.FromArgb(0x00, glow.R, glow.G, glow.B);

            WifiIcon.Foreground = accentBrush;
            DownArrow.Foreground = accentBrush;
            UpArrow.Foreground = accentBrush;
            Divider.Fill = dividerBrush;

            CIcon.Foreground = accentBrush;
            CDownArrow.Foreground = accentBrush;
            CUpArrow.Foreground = accentBrush;
            CDivider.Fill = dividerBrush;

            BoxGlow.Color = glow;
            BgTop.Color = bgTop;
            BgBottom.Color = bgBottom;
        }

        private void Theme_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && item.Tag is string name)
            {
                ApplyTheme(name);
                SaveSettings();
            }
        }

        // ---------- حالت نمایش ----------
        private void SetMode(string mode)
        {
            _compact = mode == "Compact";
            FullContent.Visibility = _compact ? Visibility.Collapsed : Visibility.Visible;
            CompactContent.Visibility = _compact ? Visibility.Visible : Visibility.Collapsed;
            RootGrid.Height = _compact ? 92 : 182;
            BoxBorder.CornerRadius = new CornerRadius(_compact ? 26 : 20);

            ApplyAnimationState();
            if (!_compact) RedrawWave();
        }

        private void Mode_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && item.Tag is string mode)
            {
                SetMode(mode);
                SaveSettings();
            }
        }

        // ---------- سایز ----------
        private void SetScale(double value)
        {
            value = Math.Clamp(value, 0.5, 2.5);

            double oldW = RootGrid.Width * Scale.ScaleX;
            double oldH = RootGrid.Height * Scale.ScaleY;

            Scale.ScaleX = value;
            Scale.ScaleY = value;

            double newW = RootGrid.Width * value;
            double newH = RootGrid.Height * value;

            Left -= (newW - oldW) / 2;
            Top -= (newH - oldH) / 2;
        }

        private void Size_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && item.Tag is string s
                && double.TryParse(s, System.Globalization.NumberStyles.Float,
                                   System.Globalization.CultureInfo.InvariantCulture, out var value))
            {
                SetScale(value);
                SaveSettings();
            }
        }

        private void Window_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                SetScale(Scale.ScaleX + (e.Delta > 0 ? 0.1 : -0.1));
                SaveSettings();
                e.Handled = true;
            }
        }

        // ---------- بقیه ----------
        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                DragMove();
                SaveSettings(); // بعد از رها کردن موس، جای جدید ذخیره میشه
            }
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            Application.Current.Shutdown();
        }
    }
}