using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using LPML.App.Avalonia.Localization;
using LPML.App.Avalonia.Services;
using LPML.Core.Instances;

namespace LPML.App.Avalonia.Views;

public partial class InstancesPage : UserControl
{
    private Border? _selected;

    public InstancesPage()
    {
        InitializeComponent();
        BuildCards();
    }

    private void BuildCards()
    {
        var instances = LauncherHost.Context?.Instances.Instances ?? new List<GameInstance>();

        CountText.Text = Lang.F("String.Avalonia.CardCount", instances.Count);
        EmptyHint.IsVisible = instances.Count == 0;

        foreach (var instance in instances)
            CardHost.Children.Add(CreateCard(instance));

        if (CardHost.Children.Count > 0 && CardHost.Children[0] is Border first)
            Select(first);
    }

    /// <summary>一张实例卡片：竖色条 + 名称 + 版本 + 最近游玩，颜色全部来自样式类。</summary>
    private Border CreateCard(GameInstance instance)
    {
        var bar = new Border
        {
            Width = 4,
            CornerRadius = new CornerRadius(2),
            Margin = new Thickness(0, 2, 12, 2)
        };
        bar.Classes.Add("accent-bar");

        var title = new TextBlock { Text = instance.Name };
        title.Classes.Add("h2");

        var version = new TextBlock { Text = instance.VersionId + " · " + instance.LoadersText };
        version.Classes.Add("muted");

        var played = new TextBlock { Text = instance.PlayTimeText + " · " + instance.LastPlayed.ToString("yyyy-MM-dd") };
        played.Classes.Add("caption");

        var text = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(title);
        text.Children.Add(version);
        text.Children.Add(played);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        grid.Children.Add(bar);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var card = new Border
        {
            Width = 236,
            Margin = new Thickness(0, 0, 12, 12),
            Child = grid
        };
        card.Classes.Add("card");

        card.PointerPressed += (_, _) =>
        {
            card.Classes.Add("pressed");
            Select(card);
        };
        card.PointerReleased += (_, _) => card.Classes.Remove("pressed");
        card.PointerExited += (_, _) => card.Classes.Remove("pressed");

        return card;
    }

    /// <summary>选中态互斥：同时只有一张卡带 .selected（背景与描边由样式决定）。</summary>
    private void Select(Border card)
    {
        if (ReferenceEquals(_selected, card)) return;
        _selected?.Classes.Remove("selected");
        card.Classes.Add("selected");
        _selected = card;
    }
}
