namespace Ravia.Compiler.Styling;

internal static partial class TailwindParser
{
    private static bool TryApplyM5b1Token(string token, StyleDelta d)
    {
        switch (token)
        {
            case "cursor-auto": d.CursorStyle = "Auto"; return true;
            case "cursor-default": d.CursorStyle = "Default"; return true;
            case "cursor-pointer": d.CursorStyle = "Pointer"; return true;
            case "cursor-text": d.CursorStyle = "Text"; return true;
            case "cursor-grab": d.CursorStyle = "Grab"; return true;
            case "cursor-grabbing": d.CursorStyle = "Grabbing"; return true;
            case "cursor-move": d.CursorStyle = "Move"; return true;
            case "cursor-crosshair": d.CursorStyle = "Crosshair"; return true;
            case "cursor-not-allowed": d.CursorStyle = "NotAllowed"; return true;
            case "cursor-ew-resize": d.CursorStyle = "ResizeEw"; return true;
            case "cursor-ns-resize": d.CursorStyle = "ResizeNs"; return true;
            case "cursor-nwse-resize": d.CursorStyle = "ResizeNwse"; return true;
            case "cursor-nesw-resize": d.CursorStyle = "ResizeNesw"; return true;
            default: return false;
        }
    }
}
