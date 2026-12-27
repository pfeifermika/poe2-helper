using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;

namespace Poe2Helper;

internal static class GameWindow
{
    private const string Title = "Path of Exile 2";
    // Der Titel allein reicht nicht, der Ordner des Spiels heißt genauso
    private const string ClassName = "POEWindowClass";
    private const int MostChars = 64;

    // Bereich des Spiels auf dem Bildschirm, null wenn es nicht im Vordergrund ist
    public static Rectangle? FindActive() => GetArea(GetForegroundWindow());

    // Auch wenn ein anderes Programm im Vordergrund ist
    public static Rectangle? Find() => GetArea(FindWindow(ClassName, Title));

    private static Rectangle? GetArea(IntPtr window)
    {
        if (!IsGame(window) || !GetClientRect(window, out var client))
            return null;

        var origin = new Point();
        return ClientToScreen(window, ref origin) && client is { Right: > 0, Bottom: > 0 }
            ? new Rectangle(origin, new Size(client.Right, client.Bottom))
            : null;
    }

    // Holt das Spiel nach vorne
    public static void Activate() => SetForegroundWindow(FindWindow(ClassName, Title));

    // Prozess des Spiels im Vordergrund, nach jedem Spielstart ein anderer
    public static uint? FindProcess()
    {
        var window = GetForegroundWindow();
        if (!IsGame(window))
            return null;
        GetWindowThreadProcessId(window, out var id);
        return id;
    }

    // Installationsordner des Spiels im Vordergrund
    public static string? FindFolder()
    {
        if (FindProcess() is not { } id)
            return null;

        try
        {
            using var process = Process.GetProcessById((int)id);
            return Path.GetDirectoryName(process.MainModule?.FileName);
        }
        catch (Exception e) when (e is Win32Exception or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    public static bool IsGame(IntPtr window)
    {
        var text = new char[MostChars];
        return new string(text, 0, GetWindowText(window, text, text.Length)) == Title
            && new string(text, 0, GetClassName(window, text, text.Length)) == ClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string type, string title);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, [Out] char[] text, int maxLength);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, [Out] char[] text, int maxLength);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr window, out Bounds bounds);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr window, ref Point point);
}
