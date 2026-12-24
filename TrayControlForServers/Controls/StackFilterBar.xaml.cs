using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using WinUIAppKit.Localization;
using TrayControlForServers.Classes;
using TrayControlForServers.Services.Docker;

namespace TrayControlForServers.Controls;

/// <summary>
/// The line above the stacks on a server's page: search, one menu with the filter and the order, and a button that opens
/// or closes all of them. The order is a setting, for every server. What the user looks for lasts only as long as the
/// page: a forgotten filter would hide a problem.
/// </summary>
public sealed partial class StackFilterBar : UserControl
{
    /// <summary>The choices' texts, in the order of <see cref="StackShow"/> and <see cref="StackSort"/>.</summary>
    private static readonly string[] ShowKeys = ["stacks.show-all", "stacks.show-failing", "stacks.show-updates", "stacks.show-stopped"],
        SortKeys = ["stacks.sort-status", "stacks.sort-name", "stacks.sort-updates"];

    /// <summary>The arrows are those the stacks themselves have.</summary>
    private const string FilterGlyph = "\uE71C", ExpandGlyph = "\uE70D", CollapseGlyph = "\uE70E";

    private readonly FontIcon _menuIcon = new() { Glyph = FilterGlyph }, _openIcon = new();
    private readonly Button _menuButton, _openButton;
    private readonly MenuFlyout _menu = new() { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
    private bool _allOpen;

    public StackFilterBar()
    {
        InitializeComponent();
        _menuButton = RowIconButton.Build(_menuIcon, "", "StackMenuButton");
        _menuButton.Flyout = _menu;
        _openButton = RowIconButton.Build(_openIcon, "", "ToggleAllButton");
        _openButton.Click += (_, _) => ExpandAll?.Invoke(!_allOpen);
        Buttons.Children.Add(_menuButton);
        Buttons.Children.Add(_openButton);
        Relabel();
    }

    /// <summary>The user looks for something else.</summary>
    public event Action? FilterChanged;

    /// <summary>The user wants all the shown stacks open (true) or closed.</summary>
    public event Action<bool>? ExpandAll;

    public StackFilter Filter { get; private set; } = StackFilter.None;

    /// <summary>Write the texts again. The page calls this when the language changes, as it knows when it is gone.</summary>
    public void Relabel()
    {
        SearchBox.PlaceholderText = UiText.Get("stacks.search");
        AutomationProperties.SetName(SearchBox, UiText.Get("stacks.search"));

        _menu.Items.Clear();
        AddChoices(ShowKeys, (int)Filter.Show, index => Change(Filter with { Show = (StackShow)index }));
        _menu.Items.Add(new MenuFlyoutSeparator());
        AddChoices(SortKeys, (int)SettingsManager.Current.StackSort, index => MainWindow.ChangeSettings(settings => settings.StackSort = (StackSort)index));
        ShowState(_allOpen);
    }

    /// <summary>Show what the buttons stand for now. The page calls this whenever the list changes.</summary>
    /// <param name="allOpen">True when every stack in the list is open, so that the button closes them.</param>
    public void ShowState(bool allOpen)
    {
        _allOpen = allOpen;
        _openIcon.Glyph = allOpen ? CollapseGlyph : ExpandGlyph;
        RowIconButton.SetName(_openButton, UiText.Get(allOpen ? "stacks.collapse-all" : "stacks.expand-all"));

        // The menu hides which filter is on, so its icon has to say that one is.
        bool isFiltered = Filter.Show != StackShow.All;
        string name = UiText.Get("stacks.menu");
        RowIconButton.SetName(_menuButton, isFiltered ? $"{name}  ·  {UiText.Get(ShowKeys[(int)Filter.Show])}" : name);
        if (isFiltered)
        {
            _menuIcon.Foreground = ServerVisuals.Brush("AccentTextFillColorPrimaryBrush");
        }
        else
        {
            _menuIcon.ClearValue(IconElement.ForegroundProperty);
        }
    }

    /// <summary>Add a group of which one is chosen.</summary>
    /// <param name="keys">Their texts, which also name the group.</param>
    private void AddChoices(string[] keys, int selected, Action<int> choose)
    {
        for (int i = 0; i < keys.Length; i++)
        {
            int index = i;
            var item = new RadioMenuFlyoutItem { Text = UiText.Get(keys[i]), GroupName = keys[0], IsChecked = i == selected };
            AutomationProperties.SetAutomationId(item, keys[i]);
            item.Click += (_, _) => choose(index);
            _menu.Items.Add(item);
        }
    }

    private void Search_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) =>
        Change(Filter with { Text = sender.Text.Trim() });

    private void Change(StackFilter filter)
    {
        if (filter != Filter)
        {
            Filter = filter;
            FilterChanged?.Invoke();
        }
    }
}
