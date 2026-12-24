using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using global::Windows.Foundation;

namespace TrayControlForServers.Controls;

/// <summary>
/// Lays its children out as equally wide tiles: as many side by side as fit, never more than there are, so
/// a few tiles still fill the width. Tiles beside each other share the height of the tallest.
/// </summary>
public sealed partial class TilePanel : Panel
{
    private const double Gap = 8;

    /// <summary>The narrowest a tile may be before there are fewer in a row.</summary>
    public double MinimumTileWidth { get; set; } = 230;

    protected override Size MeasureOverride(Size availableSize)
    {
        double height = 0;
        foreach (var (row, tileWidth) in Rows(availableSize.Width))
        {
            foreach (var tile in row)
            {
                tile.Measure(new Size(tileWidth, double.PositiveInfinity));
            }

            height += (height > 0 ? Gap : 0) + row.Max(tile => tile.DesiredSize.Height);
        }

        return new Size(availableSize.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double top = 0;
        foreach (var (row, tileWidth) in Rows(finalSize.Width))
        {
            double height = row.Max(tile => tile.DesiredSize.Height);
            for (int i = 0; i < row.Length; i++)
            {
                row[i].Arrange(new Rect(i * (tileWidth + Gap), top, tileWidth, height));
            }

            top += height + Gap;
        }

        return finalSize;
    }

    /// <summary>The children in rows, with the width each tile gets.</summary>
    private IEnumerable<(UIElement[] Tiles, double TileWidth)> Rows(double width)
    {
        int fitting = (int)Math.Floor((width + Gap) / (MinimumTileWidth + Gap));
        int columns = Math.Clamp(fitting, 1, Math.Max(1, Children.Count));
        double tileWidth = (width - (columns - 1) * Gap) / columns;
        return Children.Chunk(columns).Select(row => (row, tileWidth));
    }
}
