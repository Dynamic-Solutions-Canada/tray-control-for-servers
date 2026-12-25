// The kit's Windows types that the shared settings class names, in the kit's namespaces, so that class compiles here
// unchanged. The numbers and property names are what the settings file holds.
#pragma warning disable IDE0130

namespace WinUIAppKit.Theming
{
    /// <summary>The user's choice of theme.</summary>
    public enum AppThemeChoice
    {
        System = 0,
        Light = 1,
        Dark = 2,
    }
}

namespace WinUIAppKit.Windowing
{
    /// <summary>A window's place and size. On Wayland only the size can be put back.</summary>
    public sealed class WindowPlacement
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool IsMaximized { get; set; }
    }
}

#pragma warning restore IDE0130
