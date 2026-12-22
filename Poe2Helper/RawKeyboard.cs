using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Poe2Helper;

// Hört Tasten mit, ohne sie dem Spiel wegzunehmen, und nur solange jemand Pressed abonniert.
// Windows erlaubt je Programm nur ein Fenster dafür, deshalb teilen sich alle dieses hier.
internal sealed class RawKeyboard : NativeWindow, IDisposable
{
    private const int WM_INPUT = 0x00FF;
    private const uint RIDEV_REMOVE = 0x00000001;
    private const uint RIDEV_INPUTSINK = 0x00000100;
    private const uint RID_INPUT = 0x10000003;
    private const uint RIM_TYPEKEYBOARD = 1;
    private const ushort RI_KEY_BREAK = 1;
    private static readonly IntPtr HWND_MESSAGE = new(-3);

    private readonly HashSet<Keys> _down = [];
    private Action<Keys>? _pressed;

    public event Action<Keys> Pressed
    {
        add
        {
            if (_pressed is null)
            {
                _down.Clear();
                Listen(true);
            }
            _pressed += value;
        }
        remove
        {
            if (_pressed is null)
                return;
            _pressed -= value;
            if (_pressed is null)
                Listen(false);
        }
    }

    public RawKeyboard() => CreateHandle(new CreateParams { Parent = HWND_MESSAGE });

    public bool IsDown(Keys key) => _down.Contains(key);

    // Ob die gerade gemeldete Taste von einem Programm kommt statt von einer Tastatur
    public bool IsSent { get; private set; }

    private void Listen(bool isActive)
    {
        var keyboard = new RawInputDevice
        {
            UsagePage = 1,
            Usage = 6,
            Flags = isActive ? RIDEV_INPUTSINK : RIDEV_REMOVE,
            Window = isActive ? Handle : IntPtr.Zero,
        };
        if (!RegisterRawInputDevices([keyboard], 1, (uint)Marshal.SizeOf<RawInputDevice>()))
            throw new Win32Exception();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_INPUT)
            Read(m.LParam);
        base.WndProc(ref m);
    }

    private void Read(IntPtr handle)
    {
        var size = (uint)Marshal.SizeOf<RawKeyboardInput>();
        var length = GetRawInputData(handle, RID_INPUT, out var input, ref size, (uint)Marshal.SizeOf<RawInputHeader>());
        if (length == uint.MaxValue || input.Header.Type != RIM_TYPEKEYBOARD)
            return;

        IsSent = input.Header.Device == IntPtr.Zero;
        var key = (Keys)input.Key;
        if ((input.Flags & RI_KEY_BREAK) != 0)
            _down.Remove(key);
        // Beim Halten meldet Windows die Taste immer wieder
        else if (_down.Add(key))
            _pressed?.Invoke(key);
    }

    public void Dispose() => DestroyHandle();

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public IntPtr Window;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader
    {
        public uint Type;
        public uint Size;
        public IntPtr Device;
        public IntPtr Parameter;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawKeyboardInput
    {
        public RawInputHeader Header;
        public ushort MakeCode;
        public ushort Flags;
        public ushort Reserved;
        public ushort Key;
        public uint Message;
        public uint ExtraInformation;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices([In] RawInputDevice[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(
        IntPtr handle, uint command, out RawKeyboardInput input, ref uint size, uint headerSize);
}
