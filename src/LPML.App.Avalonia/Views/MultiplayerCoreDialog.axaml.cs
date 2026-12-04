using Avalonia.Controls;
using Avalonia.Interactivity;
using LPML.App.Avalonia.Services;
using LPML.Core;
using LPML.Core.Multiplayer;

namespace LPML.App.Avalonia.Views;

/// <summary>联机核心配置：默认路线可完全覆盖（包地址 / 版本 / 校验 / 外部核心 / 节点 / 固定邀请码）。</summary>
public partial class MultiplayerCoreDialog : Window
{
    private readonly LauncherContext _ctx;

    public MultiplayerCoreDialog(LauncherContext ctx)
    {
        _ctx = ctx;
        InitializeComponent();

        var s = ctx.Settings.Terracotta;
        UrlBox.Text = s.PackageUrl;
        VersionBox.Text = s.VersionOverride;
        ChecksumBox.Text = s.ExpectedChecksum;
        VerifyCheck.IsChecked = s.VerifyChecksum;
        MetadataCheck.IsChecked = s.UseOnlineMetadata;
        ExternalBox.Text = s.ExternalCorePath ?? "";
        NodesBox.Text = string.Join("\n", s.CustomPublicNodes ?? new List<string>());
        FixedCodeBox.Text = s.FixedRoomCode;
        PlayerBox.Text = s.PlayerName;
    }

    /// <summary>以模态方式打开，返回是否保存。</summary>
    public static async Task<bool> ShowAsync(Window? owner, LauncherContext ctx)
    {
        var window = new MultiplayerCoreDialog(ctx);
        if (owner is not null) await window.ShowDialog(owner);
        else window.Show();
        return window._saved;
    }

    private bool _saved;

    private void Save_OnClick(object? sender, RoutedEventArgs e)
    {
        var s = _ctx.Settings.Terracotta;
        s.PackageUrl = UrlBox.Text?.Trim() ?? "";
        s.VersionOverride = VersionBox.Text?.Trim() ?? "";
        s.ExpectedChecksum = (ChecksumBox.Text ?? "").Trim().ToUpperInvariant();
        s.VerifyChecksum = VerifyCheck.IsChecked ?? true;
        s.UseOnlineMetadata = MetadataCheck.IsChecked ?? true;
        s.ExternalCorePath = ExternalBox.Text?.Trim() ?? "";
        s.CustomPublicNodes = ParseNodes(NodesBox.Text);
        s.FixedRoomCode = NormalizeFixedCode(FixedCodeBox.Text);
        s.PlayerName = PlayerBox.Text?.Trim() ?? "";
        _ctx.Save();
        _saved = true;
        Close();
    }

    private static List<string> ParseNodes(string? text)
    {
        var list = new List<string>();
        foreach (var line in (text ?? "").Replace("\r", "").Split('\n'))
        {
            var node = line.Trim();
            if (!string.IsNullOrWhiteSpace(node)) list.Add(node);
        }
        return list;
    }

    /// <summary>固定邀请码统一成官方格式；留空表示由陶瓦每次生成。</summary>
    private static string NormalizeFixedCode(string? text)
        => string.IsNullOrWhiteSpace(text) ? "" : TerracottaCore.NormalizeRoomCode(text);

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => Close();
}
