using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using Application = System.Windows.Application;
using MessageBox = System.Windows.Forms.MessageBox;

namespace novideo_srgb
{
    public partial class MainWindow
    {
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
        private readonly MainViewModel _viewModel;

        private ContextMenu _contextMenu;

        public MainWindow()
        {
            if (Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName).Length > 1)
            {
                MessageBox.Show("Already running!");
                Close();
                return;
            }

            var args = Environment.GetCommandLineArgs().ToList();
            args.RemoveAt(0);
            var minimizedStart = args.Contains("-minimize");

            InitializeComponent();
            DataContext = new MainViewModel(minimizedStart);
            _viewModel = (MainViewModel)DataContext;
            SystemEvents.DisplaySettingsChanged += _viewModel.OnDisplaySettingsChanged;
            SystemEvents.PowerModeChanged += _viewModel.OnPowerModeChanged;

            if (minimizedStart)
            {
                // 开机自启：无论 MinimizeToTray 开关如何，都直接隐藏进托盘
                WindowState = WindowState.Minimized;
                Hide();
            }
            else
            {
                RestoreWindowPosition();
            }

            InitializeTrayIcon();
        }

        // 恢复上次保存的窗口位置；位置不在当前虚拟屏幕范围内（如拔掉副屏）时回退系统默认位置
        private void RestoreWindowPosition()
        {
            if (_viewModel == null || double.IsNaN(_viewModel.WindowLeft) || double.IsNaN(_viewModel.WindowTop)) return;

            var vs = SystemInformation.VirtualScreen;
            const double margin = 40;
            if (_viewModel.WindowLeft >= vs.Left - margin && _viewModel.WindowLeft <= vs.Right - margin &&
                _viewModel.WindowTop >= vs.Top - margin && _viewModel.WindowTop <= vs.Bottom - margin)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = _viewModel.WindowLeft;
                Top = _viewModel.WindowTop;
            }
        }

        private void SaveWindowPosition()
        {
            if (_viewModel == null) return;
            if (WindowState != WindowState.Normal) return; // 最大化/最小化时不记录位置

            // 首次保存（WindowLeft 为 NaN）时无条件写入；注意 NaN 与任何数比较恒为 false，
            // 不能放进下面的 > 0.5 判断里
            var firstSave = double.IsNaN(_viewModel.WindowLeft) || double.IsNaN(_viewModel.WindowTop);
            if (firstSave || Math.Abs(_viewModel.WindowLeft - Left) > 0.5 || Math.Abs(_viewModel.WindowTop - Top) > 0.5)
            {
                _viewModel.WindowLeft = Left;
                _viewModel.WindowTop = Top;
                _viewModel.SaveConfig();
            }
        }

        // 从托盘显示窗口并激活到前台：
        // WPF Activate() 受 Windows 前台锁定限制可能失败，用 SetForegroundWindow + 短暂 Topmost 双保险
        private void ShowFromTray()
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
            SetForegroundWindow(new WindowInteropHelper(this).Handle);

            // 若仍被前台锁定压制，置顶兜底，120ms 后取消避免长期压住其他窗口
            Topmost = true;
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(120)
            };
            timer.Tick += delegate
            {
                timer.Stop();
                Topmost = false;
            };
            timer.Start();
        }

        protected override void OnStateChanged(EventArgs e)
        {
            if (WindowState == WindowState.Minimized && _viewModel?.MinimizeToTray != false)
            {
                SaveWindowPosition();
                Hide();
            }
            else if (WindowState == WindowState.Normal && _viewModel != null)
            {
                // 任务栏点击从最小化恢复时也拉到前台
                Activate();
            }

            base.OnStateChanged(e);
        }

        private void AboutButton_Click(object sender, RoutedEventArgs o)
        {
            var window = new AboutWindow
            {
                Owner = this
            };
            window.ShowDialog();
        }

        private void AdvancedButton_Click(object sender, RoutedEventArgs e)
        {
            if (Application.Current.Windows.Cast<Window>().Any(x => x is AdvancedWindow)) return;
            var monitor = ((FrameworkElement)sender).DataContext as MonitorData;
            var window = new AdvancedWindow(monitor)
            {
                Owner = this
            };

            void CloseWindow(object o, EventArgs e2) => window.Close();

            SystemEvents.DisplaySettingsChanged += CloseWindow;
            if (window.ShowDialog() == false) return;
            SystemEvents.DisplaySettingsChanged -= CloseWindow;

            if (window.ChangedCalibration)
            {
                _viewModel.SaveConfig();
                monitor?.ReapplyClamp(userInitiated: true);
            }

            if (window.ChangedDither)
            {
                monitor?.ApplyDither(window.DitherState.SelectedIndex, Math.Max(window.DitherBits.SelectedIndex, 0),
                    Math.Max(window.DitherMode.SelectedIndex, 0));
            }
        }

        private void ReapplyButton_Click(object sender, RoutedEventArgs e)
        {
            ReapplyMonitorSettings();
        }

        private void InitializeTrayIcon()
        {
            var notifyIcon = new NotifyIcon
            {
                Text = "Novideo sRGB",
                Icon = Properties.Resources.icon,
                Visible = true
            };

            // 托盘图标左键单击：显示窗口并强制激活到前台
            notifyIcon.MouseClick +=
                delegate(object sender, MouseEventArgs e)
                {
                    if (e.Button != MouseButtons.Left) return;
                    ShowFromTray();
                };

            _contextMenu = new ContextMenu();

            _contextMenu.Popup += delegate { UpdateContextMenu(); };

            notifyIcon.ContextMenu = _contextMenu;

            Closed += delegate { notifyIcon.Dispose(); };
        }

        private void UpdateContextMenu()
        {
            _contextMenu.MenuItems.Clear();

            foreach (var monitor in _viewModel.Monitors)
            {
                var item = new MenuItem();
                _contextMenu.MenuItems.Add(item);
                item.Text = monitor.Name;
                item.Checked = monitor.Clamped;
                item.Enabled = monitor.CanClamp;
                item.Click += (sender, args) => monitor.Clamped = !monitor.Clamped;
            }

            _contextMenu.MenuItems.Add("-");

            var reapplyItem = new MenuItem();
            _contextMenu.MenuItems.Add(reapplyItem);
            reapplyItem.Text = L10n.T("Reapply", "重新应用");
            reapplyItem.Click += delegate { ReapplyMonitorSettings(); };

            _contextMenu.MenuItems.Add("-");

            // 语言切换子菜单
            var langItem = new MenuItem();
            _contextMenu.MenuItems.Add(langItem);
            langItem.Text = L10n.T("Language", "语言");

            var enItem = new MenuItem();
            langItem.MenuItems.Add(enItem);
            enItem.Text = "English";
            enItem.Checked = _viewModel.Lang == "en";
            enItem.Click += delegate { _viewModel.Lang = "en"; };

            var zhItem = new MenuItem();
            langItem.MenuItems.Add(zhItem);
            zhItem.Text = "中文";
            zhItem.Checked = _viewModel.Lang == "zh";
            zhItem.Click += delegate { _viewModel.Lang = "zh"; };

            _contextMenu.MenuItems.Add("-");

            // 开机启动开关（与主界面 Run at startup 复选框读写同一注册表项）
            var startupItem = new MenuItem();
            _contextMenu.MenuItems.Add(startupItem);
            startupItem.Text = L10n.T("Run at startup", "开机启动");
            startupItem.Checked = _viewModel.RunAtStartup == true;
            startupItem.Click += delegate
            {
                _viewModel.RunAtStartup = _viewModel.RunAtStartup != true;
            };

            var exitItem = new MenuItem();
            _contextMenu.MenuItems.Add(exitItem);
            exitItem.Text = L10n.T("Exit", "退出");
            exitItem.Click += delegate
            {
                _realExit = true;
                Close();
            };
        }

        // 点右上角关闭（X）/Alt+F4：受 Minimize to tray 开关控制，默认隐藏到托盘而不是退出；
        // 真正退出只能通过托盘右键菜单的 Exit
        private bool _realExit;

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // 无论进托盘还是真正退出，都先记住当前位置
            SaveWindowPosition();

            if (!_realExit && _viewModel?.MinimizeToTray != false)
            {
                e.Cancel = true;
                Hide();
            }

            base.OnClosing(e);
        }

        private void ReapplyMonitorSettings()
        {
            foreach (var monitor in _viewModel.Monitors)
            {
                monitor.ReapplyClamp(userInitiated: true);
            }
        }
    }
}