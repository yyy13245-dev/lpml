using Avalonia.Markup.Xaml;

namespace LPML.App.Avalonia.Localization;

/// <summary>
/// XAML 里写 {loc:Tr String.Main.StartGame} 取文案。
/// 目前文案在启动时定型，切换语言需要重启（与 WPF 版行为一致）。
/// </summary>
public sealed class TrExtension : MarkupExtension
{
    public TrExtension() { }

    public TrExtension(string key) => Key = key;

    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Lang.T(Key);
}
