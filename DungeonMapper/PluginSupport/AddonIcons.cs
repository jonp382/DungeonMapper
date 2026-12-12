using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace DungeonMapper.PluginSupport;

/// the icons addons can name: line drawings on a 24 x 24 grid, drawn in the
/// piece's color
public static class AddonIcons
{
    public static readonly Dictionary<string, string> Paths = new()
    {
        ["crosshair"] = "M3,12 A9,9 0 1 0 21,12 A9,9 0 1 0 3,12 M12,1.5 V7 M12,17 V22.5 M1.5,12 H7 M17,12 H22.5",
        ["sword"] = "M20.5,3.5 L9.5,14.5 M20.5,3.5 H16.5 M20.5,3.5 V7.5 M6.5,12.5 L11.5,17.5 M9,15 L4,20 M3,19 L5,21",
        ["shield"] = "M12,2.5 L20,5.5 V11.5 C20,16.5 16.5,20 12,21.5 C7.5,20 4,16.5 4,11.5 V5.5 Z",
        ["star"] = "M12,2.5 L14.9,8.6 L21.5,9.3 L16.6,13.8 L18,20.4 L12,17 L6,20.4 L7.4,13.8 L2.5,9.3 L9.1,8.6 Z",
        ["coin"] = "M3,12 A9,9 0 1 0 21,12 A9,9 0 1 0 3,12 M14.5,9.2 C14.5,7.6 9.5,7.4 9.5,9.6 C9.5,11.8 14.5,11.2 14.5,14 C14.5,16.6 9.5,16.4 9.5,14.8 M12,6.2 V17.8",
        ["skull"] = "M12,2.5 C7,2.5 4,6 4,10.5 C4,13.5 5.5,15.2 7,15.8 V20.5 H17 V15.8 C18.5,15.2 20,13.5 20,10.5 C20,6 17,2.5 12,2.5 Z M7.5,11 A1.5,1.5 0 1 0 10.5,11 A1.5,1.5 0 1 0 7.5,11 M13.5,11 A1.5,1.5 0 1 0 16.5,11 A1.5,1.5 0 1 0 13.5,11 M10.5,20.5 V17.5 M13.5,20.5 V17.5",
        ["house"] = "M3,11 L12,3 L21,11 M5,9.5 V21 H19 V9.5 M10,21 V15 H14 V21",
        ["alert"] = "M12,2.5 L22,20.5 H2 Z M12,9 V14 M12,17 V17.5",
        ["heart"] = "M12,20 C5,15 3,11.5 3,8.5 C3,5.5 5.5,3.5 8,3.5 C9.8,3.5 11.2,4.5 12,6 C12.8,4.5 14.2,3.5 16,3.5 C18.5,3.5 21,5.5 21,8.5 C21,11.5 19,15 12,20 Z",
        ["moon"] = "M20,14.5 A8.5,8.5 0 1 1 9.5,4 A7,7 0 0 0 20,14.5 Z",
        ["flame"] = "M12,21 C8,21 5.5,18.5 5.5,15 C5.5,11 9,9 9.5,4.5 C12,6.5 13,8.5 13,10.5 C14,9.5 14.5,8.5 14.5,7 C17,9 18.5,12 18.5,15 C18.5,18.5 16,21 12,21 Z",
        ["bolt"] = "M13,2.5 L4.5,13.5 H11.5 L10.5,21.5 L19.5,10 H12.5 Z",
        ["book"] = "M4,4.5 C6.5,3.5 9.5,3.5 12,5.5 C14.5,3.5 17.5,3.5 20,4.5 V19.5 C17.5,18.5 14.5,18.5 12,20.5 C9.5,18.5 6.5,18.5 4,19.5 Z M12,5.5 V20.5",
        ["eye"] = "M2.5,12 C5,7 8.5,5 12,5 C15.5,5 19,7 21.5,12 C19,17 15.5,19 12,19 C8.5,19 5,17 2.5,12 Z M9,12 A3,3 0 1 0 15,12 A3,3 0 1 0 9,12",
    };

    public static IReadOnlyCollection<string> Names => Paths.Keys;

    /// the icon as a control, size px square, in a color
    public static Control Make(string name, IBrush color, double size = 14)
    {
        var path = new Path
        {
            Data = Geometry.Parse(Paths.TryGetValue(name, out var d) ? d : Paths["alert"]),
            Stroke = color, StrokeThickness = 2, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
            Width = 24, Height = 24, Stretch = Stretch.None,
        };
        return new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { path } } };
    }
}
