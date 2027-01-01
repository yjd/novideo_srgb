using System.Windows;
using System.Windows.Controls;

namespace novideo_srgb
{
    public partial class AdvancedWindow
    {
        private AdvancedViewModel _viewModel;

        public AdvancedWindow(MonitorData monitor)
        {
            var dither = monitor.DitherControl;
            var bitDepth = monitor.BitDepth;
            if (bitDepth != 0 && dither.state == 0 && dither.mode == 0 && dither.bits == 0)
            {
                dither.mode = 4;
                dither.bits = bitDepth == 8 ? 1 : 2;
            }
            _viewModel = new AdvancedViewModel(monitor, dither);
            DataContext = _viewModel;
            InitializeComponent();

            for (var i = 0; i < 5; i++)
            {
                ((ComboBoxItem)DitherMode.Items[i]).IsEnabled = ((dither.modeCaps >> i) & 1) == 1;
            }

            for (var i = 0; i < 3; i++)
            {
                ((ComboBoxItem)DitherBits.Items[i]).IsEnabled = ((dither.bitsCaps >> i) & 1) == 1;
            }

            ApplyLanguage();
        }

        private void ApplyLanguage()
        {
            Title = L10n.T("Advanced", "高级");
            CalibrationGroup.Header = L10n.T("Calibration", "校准");
            TargetLabel.Text = L10n.T("Target", "目标");
            UseEdidText.Text = L10n.T("Use EDID primaries", "使用 EDID 原色");
            RedLabel.Content = L10n.T("Red ", "红 ");
            GreenLabel.Content = L10n.T("Green ", "绿 ");
            BlueLabel.Content = L10n.T("Blue ", "蓝 ");
            EdidWarningText.Text = L10n.T("Primaries match target – cannot clamp", "原色与目标一致——无法钳制");
            HdrWarningText.Text = L10n.T("HDR is active – cannot clamp", "HDR 已激活——无法钳制");
            UseIccText.Text = L10n.T("Use ICC profile", "使用 ICC 配置文件");
            BrowseButton.Content = L10n.T("Browse...", "浏览...");
            CalibrateGammaCheck.Content = L10n.T("Calibrate gamma to", "校准伽马至");
            WithText.Text = L10n.T("with", "使用");
            OffsetText.Text = L10n.T("% black output offset", "% 黑色输出偏移");
            DisableOptCheck.Content = L10n.T("Disable 8-bit color optimization", "禁用 8-bit 色彩优化");
            DitheringGroup.Header = L10n.T("Dithering", "抖动");
            StateLabel.Content = L10n.T("State", "状态");
            ModeLabel.Content = L10n.T("Mode", "模式");
            BitsLabel.Content = L10n.T("Bits", "位深");
            OkButton.Content = L10n.T("OK", "确定");
            CancelButton.Content = L10n.T("Cancel", "取消");

            ((ComboBoxItem)DitherState.Items[0]).Content = L10n.T("Default", "默认");
            ((ComboBoxItem)DitherState.Items[1]).Content = L10n.T("Enable", "启用");
            ((ComboBoxItem)DitherState.Items[2]).Content = L10n.T("Disable", "禁用");

            ((ComboBoxItem)GammaCombo.Items[2]).Content = L10n.T("Absolute", "绝对");
            ((ComboBoxItem)GammaCombo.Items[3]).Content = L10n.T("Relative", "相对");

            for (var i = 0; i < 3; i++)
            {
                var bits = 6 + 2 * i;
                ((ComboBoxItem)DitherBits.Items[i]).Content = bits + L10n.T(" bit", " 位");
            }
        }

        private static string BrowseProfiles()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "ICC Profiles|*.icc;*.icm"
            };

            var result = dlg.ShowDialog();

            return result == true ? dlg.FileName : null;
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            var profilePath = BrowseProfiles();
            if (!string.IsNullOrEmpty(profilePath))
            {
                _viewModel.ProfilePath = profilePath;
            }
        }

        private void OK_Click(object sender, RoutedEventArgs e)
        {
            _viewModel.ApplyChanges();
            DialogResult = true;
        }

        public bool ChangedCalibration => _viewModel.ChangedCalibration;
        public bool ChangedDither => _viewModel.ChangedDither;
    }
}