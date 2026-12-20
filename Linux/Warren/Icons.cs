using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Warren.App;

/// <summary>Warren's icons, drawn as lines on a 24 by 24 grid, so they need no icon font.</summary>
public static class Icons
{
    public const string
        Back = "M15,5 L8,12 L15,19", Forward = "M9,5 L16,12 L9,19", Up = "M12,20 V4 M5,11 L12,4 L19,11",
        ChevronLeft = Back, ChevronRight = Forward, ChevronDown = "M5,9 L12,16 L19,9", ChevronUp = "M5,15 L12,8 L19,15",
        Search = "M4,10.5 A6.5,6.5 0 1 0 17,10.5 A6.5,6.5 0 1 0 4,10.5 M15.3,15.3 L21,21",
        Filter = "M3,6 H21 M7,12 H17 M10,18 H14",
        Refresh = "M20,12 A8,8 0 1 1 17,5.8 M17.5,2 V6.5 H13",
        Stop = "M6,6 H18 V18 H6 Z",
        More = "M5,12 H5.01 M12,12 H12.01 M19,12 H19.01",
        Folder = "M3,6 V18 A1.5,1.5 0 0 0 4.5,19.5 H19.5 A1.5,1.5 0 0 0 21,18 V8.5 A1.5,1.5 0 0 0 19.5,7 H12 L10,4.5 H4.5 A1.5,1.5 0 0 0 3,6 Z",
        Document = "M6,3 H14 L19,8 V21 H6 Z M14,3 V8 H19",
        Clock = "M3.5,12 A8.5,8.5 0 1 0 20.5,12 A8.5,8.5 0 1 0 3.5,12 M12,7 V12 L15.5,14",
        Trash = "M4,6.5 H20 M9,6.5 V4 H15 V6.5 M6,6.5 L7,20.5 H17 L18,6.5 M10,10.5 V16.5 M14,10.5 V16.5",
        Download = "M12,4 V15 M7,10.5 L12,15.5 L17,10.5 M4,20 H20",
        Film = "M3,5 H21 V19 H3 Z M7.5,5 V19 M16.5,5 V19 M3,12 H21 M3,8.5 H7.5 M3,15.5 H7.5 M16.5,8.5 H21 M16.5,15.5 H21",
        Box = "M12,3 L20,7.5 V16.5 L12,21 L4,16.5 V7.5 Z M4,7.5 L12,12 L20,7.5 M12,12 V21",
        Gear = "M8.5,12 A3.5,3.5 0 1 0 15.5,12 A3.5,3.5 0 1 0 8.5,12 M12,3 V6 M12,18 V21 M3,12 H6 M18,12 H21 M5.6,5.6 L7.8,7.8 M16.2,16.2 L18.4,18.4 M5.6,18.4 L7.8,16.2 M16.2,7.8 L18.4,5.6",
        People = "M5.5,8 A3.5,3.5 0 1 0 12.5,8 A3.5,3.5 0 1 0 5.5,8 M2.5,20 A6.5,6.5 0 0 1 15.5,20 M15,4.8 A3.5,3.5 0 0 1 15,11.2 M17.5,14.5 A6.5,6.5 0 0 1 21.5,20",
        Lock = "M5,11 H19 V20 H5 Z M8,11 V8 A4,4 0 0 1 16,8 V11",
        Eye = "M2,12 C5,6.5 9,5 12,5 C15,5 19,6.5 22,12 C19,17.5 15,19 12,19 C9,19 5,17.5 2,12 Z M4,20 L20,4",
        Bulb = "M9,17.5 C9,14.5 6,13.5 6,9.5 A6,6 0 0 1 18,9.5 C18,13.5 15,14.5 15,17.5 Z M9.5,20.5 H14.5",
        Wrench = "M14.5,6.5 A4.5,4.5 0 0 1 20.5,3.9 L17.5,7 L18,9 L20,9.5 L21,7.5 A4.5,4.5 0 0 1 14.8,11.6 L7,19.8 A2,2 0 0 1 4.2,17 L12.4,9.2 A4.5,4.5 0 0 1 14.5,6.5 Z",
        Phone = "M7,2.5 H17 V21.5 H7 Z M11,18.5 H13",
        Drive = "M3,14 L6,5 H18 L21,14 V19 H3 Z M3,14 H21 M16.5,16.5 H17.5",
        Globe = "M3.5,12 A8.5,8.5 0 1 0 20.5,12 A8.5,8.5 0 1 0 3.5,12 M3.5,12 H20.5 M12,3.5 C8,8 8,16 12,20.5 C16,16 16,8 12,3.5",
        Copy = "M8,8 H20 V21 H8 Z M16,8 V4 H4 V16 H8",
        Terminal = "M3,4.5 H21 V19.5 H3 Z M7,9 L10,12 L7,15 M12.5,15 H16.5",
        Warning = "M12,3.5 L21.5,20 H2.5 Z M12,9.5 V14 M12,17 H12.01",
        Completed = "M3.5,12 A8.5,8.5 0 1 0 20.5,12 A8.5,8.5 0 1 0 3.5,12 M8,12.3 L11,15.2 L16,9.3",
        Chip = "M6,6 H18 V18 H6 Z M10,10 H14 V14 H10 Z M9,6 V3 M15,6 V3 M9,21 V18 M15,21 V18 M6,9 H3 M6,15 H3 M21,9 H18 M21,15 H18",
        Archive = "M3,4.5 H21 V9 H3 Z M4.5,9 V20 H19.5 V9 M9.5,13 H14.5",
        Branch = "M6,3.5 V14 M6,20.5 A2.5,2.5 0 1 1 6.01,20.5 M18,9 A2.5,2.5 0 1 1 18.01,9 M18,9 C18,14 6,12 6,15.5",
        Apps = "M4,4 H10.5 V10.5 H4 Z M13.5,4 H20 V10.5 H13.5 Z M4,13.5 H10.5 V20 H4 Z M13.5,13.5 H20 V20 H13.5 Z",
        Shield = "M12,3 L20,6 V11.5 C20,16.5 16.5,19.8 12,21.5 C7.5,19.8 4,16.5 4,11.5 V6 Z",
        LargeFile = "M6,3 H14 L19,8 V21 H6 Z M12.5,18 V11 M9.5,14 L12.5,11 L15.5,14",
        // The layout picker: four tiles, tiles over lines, lines.
        LayoutMap = Apps, LayoutList = "M4,6 H20 M4,12 H20 M4,18 H20", LayoutBoth = "M4,4 H20 V12 H4 Z M4,16 H20 M4,20 H20";

    public static string For(CleanupGroup g) => g switch
    {
        CleanupGroup.Applications => Apps,
        CleanupGroup.AppData => Box,
        CleanupGroup.AppCaches => Archive,
        CleanupGroup.DeveloperCaches => Wrench,
        CleanupGroup.BuildOutput => Gear,
        CleanupGroup.Sdks => Phone,
        CleanupGroup.Docker => Box,
        CleanupGroup.Downloads => Download,
        CleanupGroup.Media => Film,
        CleanupGroup.Trash => Trash,
        CleanupGroup.OtherUsers => People,
        CleanupGroup.System => Chip,
        _ => Document,
    };

    /// <summary>Icons for the names suggestions use.</summary>
    public static string Named(string symbol) => symbol switch
    {
        "hammer" => Wrench,
        "gear" => Gear,
        "archive" => Archive,
        "trash" => Trash,
        "download" => Download,
        "clock" => Clock,
        "package" or "cube" => Box,
        "phone" => Phone,
        "cpu" => Chip,
        _ => Bulb,
    };
}

public sealed class IconView : Control
{
    static readonly Dictionary<string, Geometry> cache = new();
    string data;
    IBrush brush;

    public IconView(string data, IBrush brush, double size)
    {
        this.data = data;
        this.brush = brush;
        Width = Height = size;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        // Arrows follow the reading direction; pictures such as a clock must not be mirrored.
        if (data is not (Icons.Back or Icons.Forward)) FlowDirection = FlowDirection.LeftToRight;
    }

    public string Data { get => data; set { data = value; InvalidateVisual(); } }
    public IBrush Brush { get => brush; set { brush = value; InvalidateVisual(); } }

    public override void Render(DrawingContext context)
    {
        if (!cache.TryGetValue(data, out var geometry)) cache[data] = geometry = Geometry.Parse(data);
        double side = Math.Min(Bounds.Width, Bounds.Height), scale = side / 24;
        if (scale <= 0) return;
        // The same line width on screen at every size.
        double line = data == Icons.More ? 3.2 : Math.Clamp(1.4 / scale, 1.5, 2.6);
        var pen = new Pen(brush, line, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (context.PushTransform(Matrix.CreateScale(scale, scale) *
                   Matrix.CreateTranslation((Bounds.Width - side) / 2, (Bounds.Height - side) / 2)))
            context.DrawGeometry(null, pen, geometry);
    }
}
