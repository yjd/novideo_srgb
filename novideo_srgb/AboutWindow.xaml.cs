using System.Windows;
using System.Windows.Navigation;

namespace novideo_srgb
{
    public partial class AboutWindow : Window
    {
        public AboutWindow()
        {
            InitializeComponent();

            Title = L10n.T("About", "关于");
            LicenseRun.Text = L10n.T("Licensed under GPLv3", "基于 GPLv3 许可开源");
            SourceRun.Text = L10n.T("Source code and releases hosted at", "源代码与发布版托管于");
        }

        private void OnRequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            var processStartInfo = new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri)
            {
                UseShellExecute = true,
            };
            System.Diagnostics.Process.Start(processStartInfo);
        }
    }
}