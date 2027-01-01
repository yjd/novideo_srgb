namespace novideo_srgb
{
    // 轻量双语翻译辅助：L10n.T(英文, 中文)，全局语言存 "en" / "zh"
    public static class L10n
    {
        private static string _lang = "en";

        public static string Lang
        {
            get => _lang;
            set => _lang = value == "zh" ? "zh" : "en";
        }

        public static bool IsZh => _lang == "zh";

        public static string T(string en, string zh) => IsZh ? zh : en;
    }
}
