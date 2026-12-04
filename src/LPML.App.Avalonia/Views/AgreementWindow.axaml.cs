using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Localization;
using LPML.Core;
using LPML.Core.Config;

namespace LPML.App.Avalonia.Views;

/// <summary>
/// 首次启动（或协议版本更新后）显示的用户协议窗口。
/// 与 WPF 版共用 launcher.json 的 AcceptedAgreementVersion 和同一份内置协议正文。
/// </summary>
public partial class AgreementWindow : Window
{
    public const int CurrentVersion = 1;

    public bool Accepted { get; private set; }

    public AgreementWindow()
    {
        InitializeComponent();
    }

    public AgreementWindow(string markdown) : this()
    {
        BodyText.Text = ToPlainText(markdown);
        Closing += (_, _) => { if (!Accepted) Log.Warn("App", Lang.T("String.Agreement.DeclinedLog")); };
    }

    /// <summary>极简 Markdown 转纯文本：协议页只需可读，不做富文本排版。</summary>
    private static string ToPlainText(string markdown)
        => string.Join("\n", markdown.Replace("\r\n", "\n").Split('\n')
            .Select(line => line.TrimStart('#', '>', ' ')
                .Replace("**", "")
                .Replace("`", "")));

    private void Accept_OnClick(object? sender, RoutedEventArgs e)
    {
        Accepted = true;
        Close();
    }

    private void Decline_OnClick(object? sender, RoutedEventArgs e)
    {
        Accepted = false;
        Close();
    }

    /// <summary>从内置文档读取当前语言协议；缺失时用语言包兜底。</summary>
    public static string ReadAgreement(LauncherContext context)
    {
        var language = context.Settings.Language == LauncherLanguage.English ? "en-US" : "zh-CN";
        return LPML.App.Data.EmbeddedDocuments.GetWithFallback(language, "agreement.md")
               ?? "# " + Lang.T("String.Agreement.Title") + "\n\n"
                  + Lang.T("String.Agreement.FallbackBody");
    }
}
