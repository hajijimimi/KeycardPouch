using System;
using System.Globalization;

namespace KeycardPouch
{
    /// <summary>
    /// The bilingual client follows the language selected in EFT's own localization manager.
    /// Unknown/non-Chinese cultures use English. UI titles and notifications use this helper;
    /// both editions share exactly the same item/grid IDs and gameplay code.
    /// </summary>
    internal static class PouchLocalization
    {
        internal static bool IsChinese
        {
            get
            {
                try
                {
                    var manager = EFT.LocalizationManager.Instance;
                    var culture = manager != null ? manager.Culture : null;
                    if (!string.IsNullOrWhiteSpace(culture))
                        return LooksChinese(culture);
                }
                catch
                {
                    // LocalizationManager may not exist yet during very early plugin loading.
                }

                var ui = CultureInfo.CurrentUICulture;
                return LooksChinese(ui.Name) || LooksChinese(ui.TwoLetterISOLanguageName);
            }
        }

        private static bool LooksChinese(string culture)
        {
            if (string.IsNullOrWhiteSpace(culture))
                return false;

            var normalized = culture.Trim().ToLowerInvariant();
            return normalized == "ch"
                || normalized == "cn"
                || normalized == "chs"
                || normalized.StartsWith("ch-", StringComparison.Ordinal)
                || normalized.StartsWith("zh", StringComparison.Ordinal)
                || normalized.Contains("chinese")
                || normalized.Contains("中文");
        }

        internal static string T(string chinese, string english)
        {
            return IsChinese ? chinese : english;
        }
    }
}
