> **Read when:** adding or changing any window, page, flyout, server row, button or card.
> **Governs:** `TrayControlForServers/**/*.xaml`, `TrayControlForServers/**/*.xaml.cs`, `TrayControlForServers/Controls/**`, `TrayControlForServers/Windows/**`, `TrayControlForServers/Pages/**`, `TrayControlForServers/App.xaml`

# UI conventions

This app's own interface conventions. The shared family rules are in the standards' [ui.md](https://github.com/Dynamic-Solutions-Canada/app-standards/blob/main/standards/ui.md); this file records only what is specific to this app.

## Details window and pages

- `DetailsWindow` hosts the kit's `SettingsShell` (title bar, navigation, built-in Settings, and the fixed footer: "Our other apps", then About). The window adds its own menu items in code: Overview, then this PC, then a "Servers" header with one item per server, and "Add server", which opens the dialog and is never selected. Never add footer items or restyle the shell.
- Every page is `ScrollViewer` then `StackPanel Style="{StaticResource PageContentStyle}"`, a `PageTitleStyle` title, then sections. A section is a `SectionHeaderStyle` heading (`FirstSectionHeaderStyle` for the first one under the title) above a `CardBorderStyle` card. These styles come from winui-app-kit's shared XAML (merged in `App.xaml`); use them rather than repeating margins or brushes.
- The Settings page uses the kit's `StartupSetting`, `LanguageSetting` and `ThemeSetting` rows and saves what they report; app-specific controls sit in the same cards with their own `Header`. A note under a control is a secondary-coloured `CaptionTextBlockStyle` text block.
- About is the kit's `AboutPage`, filled from `AboutContent.Create()`; never build an app About page or restyle its cards. Product-specific cards go in `AboutInfo.ExtraCards`.
- Pages that follow live state derive from `LivePage` and redraw from its `OnAttach` handlers, both on the service's `Changed` and on a language change. Pages are never re-navigated to refresh.
- Dialogs open through `DetailsWindow` (`AddServer`, `EditServer`, `RemoveServer`), never from one page, so they work whichever page is showing. A dialog that saves something stays open with the reason when it can't, so nothing typed is lost.

## Tray flyout

- `ServersFlyout` is three rows: a `BodyStrongTextBlockStyle` header with the `LayoutPicker`, the servers (built in code, scrolling only once the flyout is as tall as the screen allows, with no fixed limit), and a footer on `LayerOnAcrylicFillColorDefaultBrush` with a top `CardStrokeColorDefaultBrush` border holding the status line and Details.

## Server rows and figures

- The list is `ServerList` in both the flyout and Overview (where each server also has a three-dot `ServerMenuButton` after Terminal: edit, move, remove from list), messages included. Do not build a second list.
- A server in a list is a `ServerRow` in the layout chosen with the `LayoutPicker` on the same view (`ServerListLayout`): **Graphs** (default: one line per server under one heading, a line graph under each figure), **Bars** (the same with the minute as ten bars beside the figure), **Boxes** (the name over four boxes with the graph behind the text) or **Tiles** (a card per server with large gauges and no history, placed by `TilePanel`). The popup and Overview always use the same one. Every layout shows the same parts: a status dot, the name, the figures (or, in their place, the reason there are none), and the buttons, which sit at the end of the name's own line, never in a column of their own. They are `RowIconButton`s: an icon without a box until the pointer is over it. The tooltip on disk and network has both rates; the combined one is written out only where there is no percentage. A borderless button under the whole item opens the server's page. The whole item owns the hover and press highlight; the inner button's own is switched off so it reads as one.
- Brushes set from code come from `ServerVisuals.Brush`, never `Application.Current.Resources`, which answers for Windows' theme even when the app is set to the other one. Views built in code rebuild on `ActualThemeChanged`.
- Show a server as `ServerVisuals.Name(server)`, which also names this PC; use `Alias` for ids, `ssh` and anything about the SSH config itself.
- A menu with an item that can be ticked has no icons: Windows gives ticks and icons a column each, so they never line up.
- On Overview the rows can be dragged into another order (`ReorderDrag`, mouse and pen). Everything a drag does is also in the menu, for touch and keyboard.
- Tiles are cards, so Overview drops the card around the list for them.
- Rows are rebuilt on the service's `Changed` and on a language change. A new reading only changes the texts in place (`ShowReading`), since it comes every second and a rebuild would flicker and drop an open tooltip.
- Each figure has a picture: `HistoryGraph` (a line), `HistoryBars` or, in Tiles, `CapacityBar` (a gauge). They show CPU and memory use, how busy the busiest disk is, and the share of the network card's link speed. A figure whose limit isn't known shows its rate instead, with a grey graph of it and no gauge. When a server doesn't report its link speed, its page asks for it under the figures and Edit has a field for it; both stay away from a server that does. Colours come from `LevelColours`, which blends from green (up to 40%) through amber (75%) to red (95% and up); it is never the only cue, so the percentage is always written beside it. Colour in a picture is load, not status. Status is the dot beside a name in a list (green online, amber when the server needs attention, a grey ring otherwise) and the badge on the server's page (accent online, amber when the server needs attention, subtle otherwise).
- A graph (`UsageCard` and the small ones, which share `HistoryGraph`'s drawing) has a fixed scale for percentages. Rates have no natural maximum, so theirs spans the minute's peak, but never less than 1 MB/s, so an idle server looks idle. A second line is dashed and neutral, and the captions carry each line's key.
- The badge, state labels, status line and every number format come from `ServerVisuals`; take them from there rather than formatting per view.
- Button content with an icon uses `IconLabelStyle` (a horizontal panel) with a `FontIcon` in `ButtonGlyphStyle` (14 px), then the label. A panel gives the button no accessible name, so name it too: `l10n:Localize.Name` with the label's key in XAML, `AutomationProperties.SetName` in code. A button repeated per server has the server's name in its accessible name.

## Text

- Visible text follows [localization.md](localization.md).
