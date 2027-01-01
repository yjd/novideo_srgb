using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Windows.Threading;
using System.Xml.Linq;
using Microsoft.Win32;
using NvAPIWrapper.Display;
using MessageBox = System.Windows.Forms.MessageBox;

namespace novideo_srgb
{
    public class MainViewModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string name)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        public ObservableCollection<MonitorData> Monitors { get; }

        private string _configPath;

        private string _startupName;
        private RegistryKey _startupKey;
        private string _startupValue;

        // 全局偏好：最小化时是否隐藏到托盘（持久化在 config.xml 根元素属性中）
        private bool _minimizeToTray = true;
        public bool MinimizeToTray
        {
            get => _minimizeToTray;
            set
            {
                _minimizeToTray = value;
                SaveConfig();
            }
        }

        // 窗口位置记忆：NaN 表示从未保存过（首次运行用系统默认位置）
        private double _windowLeft = double.NaN;
        private double _windowTop = double.NaN;
        public double WindowLeft
        {
            get => _windowLeft;
            set => _windowLeft = value;
        }
        public double WindowTop
        {
            get => _windowTop;
            set => _windowTop = value;
        }

        // 界面语言（持久化在 config.xml 根元素属性 lang 中："en" / "zh"）
        private string _lang = "en";
        public string Lang
        {
            get => _lang;
            set
            {
                _lang = value == "zh" ? "zh" : "en";
                L10n.Lang = _lang;
                SaveConfig();
                NotifyLanguageChanged();
            }
        }

        // 主窗口界面文本（XAML 绑定，语言切换时经 INPC 即时刷新）
        public string AboutLabel => L10n.T("About", "关于");
        public string MinimizeToTrayLabel => L10n.T("Minimize to tray on close", "关闭/最小化到托盘");
        public string RunAtStartupLabel => L10n.T("Run at startup", "开机启动");
        public string ReapplyLabel => L10n.T("Reapply", "重新应用");
        public string AdvancedLabel => L10n.T("Advanced", "高级");
        public string NameHeader => L10n.T("Name", "名称");
        public string DitherHeader => L10n.T("Dithering", "抖动");
        public string ClampedHeader => L10n.T("Clamped", "钳制");

        private void NotifyLanguageChanged()
        {
            OnPropertyChanged(nameof(AboutLabel));
            OnPropertyChanged(nameof(MinimizeToTrayLabel));
            OnPropertyChanged(nameof(RunAtStartupLabel));
            OnPropertyChanged(nameof(ReapplyLabel));
            OnPropertyChanged(nameof(AdvancedLabel));
            OnPropertyChanged(nameof(NameHeader));
            OnPropertyChanged(nameof(DitherHeader));
            OnPropertyChanged(nameof(ClampedHeader));

            // 抖动列文本（Disabled (forced) 等）随语言刷新
            foreach (var monitor in Monitors)
            {
                monitor.NotifyDitherChanged();
            }
        }

        private readonly Dispatcher _dispatcher;

        // B2: 枚举失败时的延迟重试定时器
        private readonly DispatcherTimer _retryTimer;
        private int _retryCount;

        // B4: 自启延迟首次枚举定时器
        private readonly DispatcherTimer _delayTimer;

        // PR137: DisplaySettingsChanged 500ms 防抖（快速切屏/改分辨率事件风暴时只刷新一次）
        private DispatcherTimer _displayDebounceTimer;

        // PR137: 唤醒后 5s + 15s 两次计划刷新，覆盖 NVAPI 恢复期
        private DispatcherTimer _resumeRefreshTimer;
        private DispatcherTimer _resumeFollowUpTimer;

        private const int RetryIntervalMs = 1000;
        private const int MaxRetries = 10;
        private const int StartupDelayMs = 6000;
        private const int DisplayDebounceMs = 500;
        private const int ResumeRefreshDelaySeconds = 5;
        private const int ResumeFollowUpDelaySeconds = 15;

        public MainViewModel() : this(false)
        {
        }

        public MainViewModel(bool delayedStart)
        {
            Monitors = new ObservableCollection<MonitorData>();
            _configPath = AppDomain.CurrentDomain.BaseDirectory + "config.xml";

            _dispatcher = Dispatcher.CurrentDispatcher;

            _startupName = "novideo_srgb";
            _startupKey = Registry.CurrentUser.OpenSubKey
                ("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run", true);
            _startupValue = Application.ExecutablePath + " -minimize";

            LoadGlobalSettings();

            _retryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(RetryIntervalMs) };
            _retryTimer.Tick += delegate
            {
                _retryTimer.Stop();
                UpdateMonitors();
            };

            _delayTimer = new DispatcherTimer();
            _delayTimer.Tick += delegate
            {
                _delayTimer.Stop();
                UpdateMonitors();
            };

            _displayDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(DisplayDebounceMs) };
            _displayDebounceTimer.Tick += delegate
            {
                _displayDebounceTimer.Stop();
                UpdateMonitors();
            };

            if (delayedStart)
            {
                // B4: 开机自启（-minimize）时系统/驱动可能尚未就绪，延迟首次枚举
                _delayTimer.Interval = TimeSpan.FromMilliseconds(StartupDelayMs);
                _delayTimer.Start();
            }
            else
            {
                UpdateMonitors();
            }
        }

        private void LoadGlobalSettings()
        {
            if (!File.Exists(_configPath)) return;
            try
            {
                var root = XElement.Load(_configPath);
                var attr = root.Attribute("minimize_to_tray");
                if (attr != null) _minimizeToTray = (bool)attr;

                var leftAttr = root.Attribute("window_left");
                var topAttr = root.Attribute("window_top");
                if (leftAttr != null && topAttr != null)
                {
                    double left, top;
                    if (double.TryParse((string)leftAttr, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out left) &&
                        double.TryParse((string)topAttr, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out top))
                    {
                        _windowLeft = left;
                        _windowTop = top;
                    }
                }

                var langAttr = root.Attribute("lang");
                if (langAttr != null && (string)langAttr == "zh")
                {
                    _lang = "zh";
                    L10n.Lang = "zh";
                }
                else
                {
                    L10n.Lang = "en";
                }
            }
            catch
            {
                // 配置文件损坏时保持默认值
            }
        }

        public bool? RunAtStartup
        {
            get
            {
                var keyValue = _startupKey.GetValue(_startupName);

                if (keyValue == null)
                {
                    return false;
                }

                if ((string)keyValue == _startupValue)
                {
                    return true;
                }

                return null;
            }
            set
            {
                if (value == true)
                {
                    _startupKey.SetValue(_startupName, _startupValue);
                }
                else
                {
                    _startupKey.DeleteValue(_startupName, false);
                }
            }
        }

        private List<MonitorData> BuildMonitors()
        {
            List<XElement> config = null;
            if (File.Exists(_configPath))
            {
                config = XElement.Load(_configPath).Descendants("monitor").ToList();
            }

            var nvDisplays = Display.GetDisplays();
            var winDisplays = WindowsDisplayAPI.Display.GetDisplays();

            // B1: 任一侧枚举为空说明驱动/显示栈未就绪，整体重试而不是渲染空列表
            if (!nvDisplays.Any() || !winDisplays.Any()) return null;

            var hdrPaths = DisplayConfigManager.GetHdrDisplayPaths();
            var activePaths = DisplayConfigManager.GetActiveDisplayPaths();

            var result = new List<MonitorData>();
            var number = 1;
            foreach (var display in nvDisplays)
            {
                // B1: 两套枚举短暂不一致时跳过该显示器，而不是让整个刷新抛异常中断
                var winDisplay = winDisplays.FirstOrDefault(x => x.DisplayName == display.Name);
                if (winDisplay == null) continue;

                var path = winDisplay.DevicePath;

                var hdrActive = hdrPaths.Contains(path);
                var isActive = activePaths.Contains(path);

                // PR137: 路径匹配大小写不敏感，避免同一路径不同大小写导致配置丢失
                var settings = config?.FirstOrDefault(x =>
                    string.Equals((string)x.Attribute("path"), path, StringComparison.OrdinalIgnoreCase));
                MonitorData monitor;
                try
                {
                    if (settings != null)
                    {
                        monitor = new MonitorData(this, number++, display, path, hdrActive,
                            (bool)settings.Attribute("clamp_sdr"),
                            isActive,
                            (bool)settings.Attribute("use_icc"),
                            (string)settings.Attribute("icc_path") ?? "",
                            (bool)settings.Attribute("calibrate_gamma"),
                            (int)settings.Attribute("selected_gamma"),
                            (double)settings.Attribute("custom_gamma"),
                            (double)settings.Attribute("custom_percentage"),
                            (int)settings.Attribute("target"),
                            (bool)settings.Attribute("disable_optimization"));
                    }
                    else
                    {
                        monitor = new MonitorData(this, number++, display, path, hdrActive, false, isActive);
                    }
                }
                catch
                {
                    // 单个显示器构造失败（EDID/NVAPI 尚未就绪）→ 整体重试
                    return null;
                }

                result.Add(monitor);
            }

            foreach (var monitor in result)
            {
                monitor.ReapplyClamp();
            }

            return result;
        }

        private void UpdateMonitors()
        {
            List<MonitorData> monitors;
            try
            {
                monitors = BuildMonitors();
            }
            catch
            {
                monitors = null;
            }

            if (monitors == null || !monitors.Any())
            {
                ScheduleRetry();
                return;
            }

            _retryCount = 0;

            Monitors.Clear();
            foreach (var monitor in monitors)
            {
                Monitors.Add(monitor);
            }
        }

        private void ScheduleRetry()
        {
            if (_retryCount >= MaxRetries) return;
            _retryCount++;
            _retryTimer.Stop();
            _retryTimer.Interval = TimeSpan.FromMilliseconds(RetryIntervalMs);
            _retryTimer.Start();
        }

        public void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            // SystemEvents 的回调运行在非 UI 线程，调度回 UI 线程操作集合；
            // PR137: 用 500ms 防抖合并短时间内的连续事件
            _dispatcher.BeginInvoke(new Action(delegate
            {
                _retryCount = 0;
                _displayDebounceTimer.Stop();
                _displayDebounceTimer.Start();
            }));
        }

        public void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Resume) return;

            // PR137: 唤醒后 5s + 15s 两次计划刷新，覆盖驱动/显示栈与 NVAPI 的恢复期
            _dispatcher.BeginInvoke(new Action(delegate
            {
                _resumeRefreshTimer?.Stop();
                _resumeFollowUpTimer?.Stop();

                _resumeRefreshTimer = new DispatcherTimer
                    { Interval = TimeSpan.FromSeconds(ResumeRefreshDelaySeconds) };
                _resumeRefreshTimer.Tick += delegate
                {
                    _resumeRefreshTimer.Stop();
                    UpdateMonitors();
                };
                _resumeRefreshTimer.Start();

                _resumeFollowUpTimer = new DispatcherTimer
                    { Interval = TimeSpan.FromSeconds(ResumeFollowUpDelaySeconds) };
                _resumeFollowUpTimer.Tick += delegate
                {
                    _resumeFollowUpTimer.Stop();
                    UpdateMonitors();
                };
                _resumeFollowUpTimer.Start();
            }));
        }

        public void SaveConfig()
        {
            try
            {
                var xElem = new XElement("monitors",
                    new XAttribute("minimize_to_tray", _minimizeToTray),
                    new XAttribute("lang", _lang),
                    new XAttribute("window_left", double.IsNaN(_windowLeft) ? "NaN" : _windowLeft.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    new XAttribute("window_top", double.IsNaN(_windowTop) ? "NaN" : _windowTop.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    Monitors.Select(x =>
                        new XElement("monitor", new XAttribute("path", x.Path),
                            new XAttribute("clamp_sdr", x.ClampSdr),
                            new XAttribute("use_icc", x.UseIcc),
                            new XAttribute("icc_path", x.ProfilePath ?? ""),
                            new XAttribute("calibrate_gamma", x.CalibrateGamma),
                            new XAttribute("selected_gamma", x.SelectedGamma),
                            new XAttribute("custom_gamma", x.CustomGamma),
                            new XAttribute("custom_percentage", x.CustomPercentage),
                            new XAttribute("target", x.Target),
                            new XAttribute("disable_optimization", x.DisableOptimization))));
                xElem.Save(_configPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message + "\n\nTry extracting the program elsewhere.");
                Environment.Exit(1);
            }
        }
    }
}
