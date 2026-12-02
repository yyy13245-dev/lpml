using System.Windows;
using LPML.App.Data;

namespace LPML.App.Windows;

/// <summary>
/// 查看 GPL-3.0 全文与版权署名。以前这两份文本是程序目录下的独立文件，
/// 现在编译在 C# 里，窗口直接从 EmbeddedDocuments 取，不需要磁盘文件。
/// </summary>
public partial class LicenseWindow : Window
{
    public LicenseWindow()
    {
        InitializeComponent();
        LicenseText.Text =
            "GNU GENERAL PUBLIC LICENSE — Version 3, 29 June 2007\n" +
            new string('=', 72) + "\n\n" +
            EmbeddedDocuments.License + "\n\n" +
            new string('=', 72) + "\n" +
            "NOTICE\n" +
            new string('=', 72) + "\n\n" +
            EmbeddedDocuments.Notice;
    }

    private void Close_OnClick(object sender, RoutedEventArgs e) => Close();
}
