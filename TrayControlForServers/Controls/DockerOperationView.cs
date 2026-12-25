using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Presentation;

namespace TrayControlForServers.Controls;

/// <summary>
/// What the user had done to a stack, on the server's page: each image with how much of it has arrived, each
/// container with what is happening to it, and what Docker had to say. Its result stays until it is closed.
/// </summary>
public sealed class DockerOperationView
{
    private const string DoneGlyph = "\uE73E", FailedGlyph = "\uEA39", CloseGlyph = "\uE711", WaitingGlyph = "\uE823";

    private readonly DockerOperation _operation;
    private readonly TextBlock _title;
    private readonly StackPanel _steps = new() { Spacing = 6 };
    private readonly List<StepRow> _rows = [];
    private readonly TextBlock _messages;
    private readonly ScrollViewer _messageArea;

    /// <param name="close">Puts the result away.</param>
    public DockerOperationView(DockerOperation operation, Action close)
    {
        _operation = operation;
        _title = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        _messages = new TextBlock
        {
            Style = ServerVisuals.Style("CaptionTextBlockStyle"),
            Foreground = ServerVisuals.Brush("TextFillColorSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
        };
        _messageArea = new ScrollViewer { Content = _messages, MaxHeight = 160 };

        Element = new Border
        {
            Background = ServerVisuals.Brush("SubtleFillColorSecondaryBrush"),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(12, 8, 12, 10),
            Child = new StackPanel { Spacing = 8, Children = { BuildTitleLine(close), _steps, _messageArea } },
        };
        AutomationProperties.SetAutomationId(Element, "Operation_" + operation.Action.Stack);
        Refresh();
    }

    public Border Element { get; }

    /// <summary>Show how far it is, in place.</summary>
    public void Refresh()
    {
        _title.Text = $"{_operation.Action.Target}  ·  {DockerText.OperationText(_operation)}";
        foreach (var step in _operation.Steps.Skip(_rows.Count))
        {
            var row = new StepRow(step);
            _rows.Add(row);
            _steps.Children.Add(row.Element);
        }

        _rows.ForEach(row => row.Refresh());
        _steps.Visibility = _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        string messages = string.Join('\n', _operation.Messages);
        if (_messages.Text != messages)
        {
            _messages.Text = messages;   // setting it again would drop what the user selected
        }

        _messageArea.Visibility = messages.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A clock while it waits, a ring while it runs, and afterwards how it went. The button takes it back before it runs and closes the result after. The view is rebuilt in between.</summary>
    private Grid BuildTitleLine(Action close)
    {
        var line = new Grid
        {
            ColumnSpacing = 10,
            MinHeight = RowIconButton.Size,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
            },
        };
        FrameworkElement icon = _operation.IsRunning ? new ProgressRing { Width = 16, Height = 16, IsActive = true }
            : _operation.State == OperationState.Waiting ? new FontIcon { Glyph = WaitingGlyph, FontSize = 16 }
            : _operation.State == OperationState.Done ? new FontIcon { Glyph = DoneGlyph, FontSize = 16, Foreground = ServerVisuals.Brush("SystemFillColorSuccessBrush") }
            : AttentionVisuals.Icon(isProblem: true, 16);
        line.Children.Add(icon);
        Grid.SetColumn(_title, 1);
        line.Children.Add(_title);
        if (!_operation.IsRunning)
        {
            var button = RowIconButton.Build(new FontIcon { Glyph = CloseGlyph },
                UiText.Format(_operation.State == OperationState.Waiting ? "update.take-back" : "docker.close-result", ("name", _operation.Action.Target)), "CloseResult_" + _operation.Action.Stack);
            button.Click += (_, _) => close();
            Grid.SetColumn(button, 2);
            line.Children.Add(button);
        }

        return line;
    }

    /// <summary>One image or container: its name, what is happening, and for an image a bar with its percentage.</summary>
    private sealed class StepRow
    {
        private readonly OperationStep _step;
        private readonly TextBlock _state = Caption();
        private readonly TextBlock _percent = Caption();
        private readonly ProgressBar _bar = new() { VerticalAlignment = VerticalAlignment.Center };
        private readonly FontIcon _icon = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };

        public StepRow(OperationStep step)
        {
            _step = step;
            Element = new Grid
            {
                ColumnSpacing = 10,
                ColumnDefinitions =
                {
                    new ColumnDefinition { Width = new GridLength(16) },
                    new ColumnDefinition { Width = new GridLength(4, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) },
                    new ColumnDefinition { Width = new GridLength(40) },
                },
            };
            var name = Caption();
            name.Text = step.Name;
            name.Foreground = ServerVisuals.Brush("TextFillColorPrimaryBrush");
            ToolTipService.SetToolTip(name, step.Name);
            _percent.HorizontalAlignment = HorizontalAlignment.Right;
            AutomationProperties.SetName(_bar, step.Name);

            FrameworkElement[] parts = [_icon, name, _state, _bar, _percent];
            for (int i = 0; i < parts.Length; i++)
            {
                Grid.SetColumn(parts[i], i);
                Element.Children.Add(parts[i]);
            }
        }

        public Grid Element { get; }

        public void Refresh()
        {
            bool failed = _step.Phase == StepPhase.Failed;
            _icon.Glyph = failed ? FailedGlyph : _step.Phase == StepPhase.Done ? DoneGlyph : "";
            _icon.Foreground = ServerVisuals.Brush(failed ? "SystemFillColorCriticalBrush" : "SystemFillColorSuccessBrush");
            _state.Text = DockerText.StepText(_step);

            var percent = _step.Percent;
            _bar.Visibility = _step.IsImage ? Visibility.Visible : Visibility.Collapsed;
            _bar.IsIndeterminate = percent == null && _step.Phase == StepPhase.Downloading;
            _bar.Value = percent ?? 0;
            _percent.Text = percent is { } p ? ServerText.Percent(p) : "";
        }

        private static TextBlock Caption() => new()
        {
            Style = ServerVisuals.Style("CaptionTextBlockStyle"),
            Foreground = ServerVisuals.Brush("TextFillColorSecondaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }
}
