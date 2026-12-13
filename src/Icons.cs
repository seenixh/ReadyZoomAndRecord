namespace ReadyZoom;

/// <summary>Toolbar icons as path data on a 16 × 16 grid (drawn as strokes, so no icon font is needed).</summary>
internal static class Icons
{
    public const string Pen = "M3,13 L3.6,10.4 L10.6,3.4 L12.6,5.4 L5.6,12.4 Z M9.4,4.6 L11.4,6.6";
    public const string Highlighter = "M5.5,9.5 L10.5,3 L13.5,6 L7,11 Z M5.5,9.5 L4,12.5 L7,11 M2,14.5 H9";
    public const string Line = "M3,13 L13,3";
    public const string Arrow = "M3,13 L13,3 M7.5,3 H13 V8.5";
    public const string Rectangle = "M2.5,4 H13.5 V12 H2.5 Z";
    public const string Ellipse = "M2,8 A6,4.6 0 1 1 14,8 A6,4.6 0 1 1 2,8 Z";
    public const string Text = "M3,3.5 H13 M8,3.5 V13.5 M5.8,13.5 H10.2";
    public const string Blur = "M2.5,2.5 H13.5 V13.5 H2.5 Z M5,6.2 Q6.5,4.7 8,6.2 T11,6.2 M5,9.8 Q6.5,8.3 8,9.8 T11,9.8";
    public const string Zoom = "M10.5,6.5 A4,4 0 1 1 2.5,6.5 A4,4 0 1 1 10.5,6.5 Z M9.4,9.4 L14,14 M6.5,4.6 V8.4 M4.6,6.5 H8.4";
    public const string Pixelate = "M2.5,2.5 H13.5 V13.5 H2.5 Z M6.2,2.5 V13.5 M9.8,2.5 V13.5 M2.5,6.2 H13.5 M2.5,9.8 H13.5";
    public const string Camera = "M2,5 H5 L6.2,3.2 H9.8 L11,5 H14 V13 H2 Z M8,6.8 A2.5,2.5 0 1 1 7.99,6.8";
    public const string Board = "M2,3 H14 V11 H2 Z M5,14 L8,11 L11,14";
    public const string Eraser ="M6,13.5 L2.5,10 L9,3.5 L13.5,8 L8,13.5 Z M5.2,7.3 L9.7,11.8 M8,13.5 H14";
    public const string Undo = "M5.5,3.5 L2.5,6.5 L5.5,9.5 M2.5,6.5 H10 A3.5,3.5 0 0 1 10,13.5 H7";
    public const string Redo = "M10.5,3.5 L13.5,6.5 L10.5,9.5 M13.5,6.5 H6 A3.5,3.5 0 0 0 6,13.5 H9";
    public const string Trash = "M2.5,4.5 H13.5 M6,4.5 V2.5 H10 V4.5 M4,4.5 L4.8,14 H11.2 L12,4.5 M6.8,7 V11.5 M9.2,7 V11.5";
    public const string Lock = "M3.5,7.5 H12.5 V14 H3.5 Z M5.5,7.5 V5.2 A2.5,2.5 0 0 1 10.5,5.2 V7.5";
    public const string Copy = "M5.5,5.5 H13.5 V14 H5.5 Z M2.5,11 V2.5 H10.5";
    public const string Save = "M8,2.5 V10 M4.8,7 L8,10.2 L11.2,7 M2.5,11.5 V13.5 H13.5 V11.5";
    public const string Minus = "M3.5,8 H12.5";
    public const string Plus = "M3.5,8 H12.5 M8,3.5 V12.5";
    public const string Select = "M4,2 V13 L6.8,10.4 L8.9,14.6 L10.8,13.7 L8.7,9.6 L12.5,9.6 Z";
    public const string Cutout = "M2,2 H4 M6,2 H8.5 M2,4 V6 M2,8 V10 M10.5,2 V3.5 M3.5,10.5 H2 M6,6 H14 V14 H6 Z";
    public const string CustomColor = "M8,1.8 A6.2,6.2 0 1 1 7.99,1.8 M8,5 V11 M5,8 H11";
    public const string Close = "M4,4 L12,12 M12,4 L4,12";
    public const string Counter = "M8,1.8 A6.2,6.2 0 1 1 7.99,1.8 M6.6,6 L8.4,4.8 V11.2 M6.6,11.2 H10";
    public const string Bubble = "M3.5,2.5 H12.5 A1.5,1.5 0 0 1 14,4 V9 A1.5,1.5 0 0 1 12.5,10.5 H7.5 L4.5,13.5 V10.5 H3.5 A1.5,1.5 0 0 1 2,9 V4 A1.5,1.5 0 0 1 3.5,2.5 Z";
    public const string Crop = "M4.5,1.5 V11.5 H14.5 M1.5,4.5 H11.5 V14.5";
    public const string RotateLeft = "M2.5,2.5 V6.5 H6.5 M2.9,6.3 A5.5,5.5 0 1 1 3.2,10.8";
    public const string RotateRight = "M13.5,2.5 V6.5 H9.5 M13.1,6.3 A5.5,5.5 0 1 0 12.8,10.8";
    public const string Resize = "M2.5,9.5 V13.5 H6.5 M2.5,13.5 L7,9 M9.5,2.5 H13.5 V6.5 M13.5,2.5 L9,7";
    public const string Invert = "M8,1.8 A6.2,6.2 0 1 1 7.99,1.8 M8,1.8 V14.2 M8,4.6 L12.2,3.4 M8,7.6 L14,5.9 M8,10.6 L13.6,9.3 M8,13.4 L11.4,12.9";
    public const string Floppy = "M2.5,2.5 H11.2 L13.5,4.8 V13.5 H2.5 Z M5,2.5 V5.8 H10.5 V2.5 M4.8,13.5 V9 H11.2 V13.5";
    public const string FloppyAs = "M2.5,2.5 H11.2 L13.5,4.8 V8 M8,13.5 H2.5 V2.5 M5,2.5 V5.8 H10.5 V2.5 M4.8,13.5 V9 H8 M9.5,14.5 L10,12.3 L13.6,8.7 L15.3,10.4 L11.7,14 Z";
    public const string Print = "M4.5,6 V2.5 H11.5 V6 M4.5,11.5 H2.5 V6 H13.5 V11.5 H11.5 M4.5,9.5 H11.5 V14 H4.5 Z";
    public const string OpenIn = "M9.5,2.5 H13.5 V6.5 M13.5,2.5 L7.5,8.5 M11.5,9.5 V13.5 H2.5 V4.5 H6.5";
    public const string DeleteOne = "M8,1.8 A6.2,6.2 0 1 1 7.99,1.8 M5,8 H11";
    public const string TrimStart = "M4.5,2.5 V13.5 M7,8 H13.5 M10.5,5 L13.5,8 L10.5,11";
    public const string TrimEnd = "M11.5,2.5 V13.5 M2.5,8 H9 M6,5 L9,8 L6,11";
    /// <summary>Copy and cut: a dashed selection with scissors.</summary>
    public const string CopyCut = "M1.5,4 V1.5 H4 M6.5,1.5 H9 M1.5,6.5 V9 M1.5,11.5 V14 H4 M6.9,12.5 A1.6,1.6 0 1 1 10.1,12.5 A1.6,1.6 0 1 1 6.9,12.5 Z M10.9,12.5 A1.6,1.6 0 1 1 14.1,12.5 A1.6,1.6 0 1 1 10.9,12.5 Z M9.6,11.2 L13.6,5.2 M11.4,11.2 L7.4,5.2";
    public const string Paste = "M5.5,3 H3.5 V14.5 H12.5 V3 H10.5 M5.5,1.8 H10.5 V4.6 H5.5 Z M6,8 H10 M6,11 H10";
    public const string Scissors = "M2.5,12 A2,2 0 1 1 6.5,12 A2,2 0 1 1 2.5,12 Z M9.5,12 A2,2 0 1 1 13.5,12 A2,2 0 1 1 9.5,12 Z M5.7,10.4 L11,2.5 M10.3,10.4 L5,2.5";
    public const string KeepAll = "M2.5,8 H13.5 M5,5.5 L2.5,8 L5,10.5 M11,5.5 L13.5,8 L11,10.5";
    public const string Player = "M5,3 L12.5,8 L5,13 Z";
    public const string Emoji = "M8,1.8 A6.2,6.2 0 1 1 7.99,1.8 M5.8,6.2 V6.9 M10.2,6.2 V6.9 M5,9.4 Q8,12.8 11,9.4";
    public const string Canvas = "M5.5,5.5 H10.5 V10.5 H5.5 Z M2.5,5 V2.5 H5 M7,2.5 H9 M11,2.5 H13.5 V5 M13.5,7 V9 M13.5,11 V13.5 H11 M9,13.5 H7 M5,13.5 H2.5 V11 M2.5,9 V7";
    public const string Wheel = "M8,1.5 A3,3 0 0 1 11,4.5 V11 A3,3 0 0 1 5,11 V4.5 A3,3 0 0 1 8,1.5 Z M8,3.8 V6.4";
    public const string Fit = "M2.5,6 V2.5 H6 M10,2.5 H13.5 V6 M13.5,10 V13.5 H10 M6,13.5 H2.5 V10";
    public const string Grayscale = "M2,3 H14 V13 H2 Z M8,3 V13 M10,3 V13 M11.6,3 V13 M12.9,3 V13";
}
