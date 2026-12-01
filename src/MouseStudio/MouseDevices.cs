using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace MouseLab5;

internal static class MouseDevices
{
    internal const int Input = 0x00FF, DeviceChange = 0x00FE;
    const uint Mouse = 0, DeviceName = 0x20000007, InputData = 0x10000003;

    [StructLayout(LayoutKind.Sequential)]
    struct Registration { public ushort Page, Usage; public uint Flags; public nint Target; }

    [StructLayout(LayoutKind.Sequential)]
    struct Device { public nint Handle; public uint Type; }

    [StructLayout(LayoutKind.Sequential)]
    struct Header { public uint Type, Size; public nint Device, Parameter; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct Packet
    {
        [FieldOffset(0)] public ushort Movement;
        [FieldOffset(4)] public ushort Buttons;
        [FieldOffset(6)] public short Wheel;
        [FieldOffset(12)] public int X;
        [FieldOffset(16)] public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MouseInput { public Header Header; public Packet Packet; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterRawInputDevices(Registration[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    static extern uint GetRawInputDeviceList([Out] Device[]? list, ref uint count, uint size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetRawInputDeviceInfo(nint handle, uint command, [Out] char[]? data, ref uint length);

    [DllImport("user32.dll")]
    static extern uint GetRawInputData(nint input, uint command, out MouseInput data, ref uint size, uint headerSize);

    internal static bool Register(nint hwnd) => RegisterRawInputDevices(
        [new Registration { Page = 1, Usage = 2, Flags = 0x2000, Target = hwnd }],
        1, (uint)Marshal.SizeOf<Registration>());

    internal static Dictionary<nint, string> List()
    {
        var result = new Dictionary<nint, string>();
        uint elementSize = (uint)Marshal.SizeOf<Device>();
        uint count = 0;
        if (GetRawInputDeviceList(null, ref count, elementSize) == uint.MaxValue || count == 0 || count > 4096)
            return result;
        var entries = new Device[count];
        uint used = GetRawInputDeviceList(entries, ref count, elementSize);
        if (used == uint.MaxValue) return result;
        foreach (var device in entries.Take((int)used))
        {
            if (device.Type != Mouse) continue;
            if (Key(device.Handle) is { } key) result[device.Handle] = key;
        }
        return result;
    }

    internal static string? Key(nint handle)
    {
        uint length = 0;
        if (handle == 0 || GetRawInputDeviceInfo(handle, DeviceName, null, ref length) == uint.MaxValue || length is 0 or > 8192)
            return null;
        // RIDI_DEVICENAME reports the capacity in characters, including the terminator.
        var name = new char[length + 1];
        length = (uint)name.Length;
        if (GetRawInputDeviceInfo(handle, DeviceName, name, ref length) == uint.MaxValue) return null;
        int end = Array.IndexOf(name, '\0');
        return end > 0 ? new string(name, 0, end) : null;
    }

    internal static bool TryRead(nint input, out nint device, out Packet packet)
    {
        uint size = (uint)Marshal.SizeOf<MouseInput>();
        uint read = GetRawInputData(input, InputData, out var data, ref size, (uint)Marshal.SizeOf<Header>());
        device = data.Header.Device;
        packet = data.Packet;
        return read == Marshal.SizeOf<MouseInput>() && data.Header.Type == Mouse && device != 0;
    }
}

internal sealed class MouseTestPointer
{
    internal Point Position { get; private set; } = new(.5, .5);
    internal int Held { get; set; }
    internal long Scroll { get; private set; }
    internal long HorizontalScroll { get; private set; }

    internal void Apply(MouseDevices.Packet packet, double width, double height)
    {
        Position = (packet.Movement & 1) != 0
            ? new Point(Math.Clamp(packet.X / 65535d, 0, 1), Math.Clamp(packet.Y / 65535d, 0, 1))
            : new Point(Math.Clamp(Position.X + packet.X / Math.Max(1, width), 0, 1),
                Math.Clamp(Position.Y + packet.Y / Math.Max(1, height), 0, 1));
        Held = (Held | (packet.Buttons & 0x155)) & ~((packet.Buttons & 0x2AA) >> 1);
        if ((packet.Buttons & 0x400) != 0) Scroll += packet.Wheel;
        if ((packet.Buttons & 0x800) != 0) HorizontalScroll += packet.Wheel;
    }
}

public partial class StudioWindow
{
    Dictionary<nint, string> mouseDeviceKeys = [];
    HashSet<string> connectedMouseKeys = new(StringComparer.OrdinalIgnoreCase);
    readonly MouseTestPointer[] mouseTest = Enumerable.Range(0, 5).Select(_ => new MouseTestPointer()).ToArray();
    readonly Border?[] mouseTestMarkers = new Border?[5];
    int enrollmentNumber;
    string? lastMovedMouse;
    bool rawMouseAvailable, mouseTestNeedsPaint;

    void RefreshConnectedMice()
    {
        mouseDeviceKeys = MouseDevices.List();
        connectedMouseKeys = mouseDeviceKeys.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (independentMouse is { } session && !connectedMouseKeys.Contains(session.DeviceKey))
        {
            StopIndependentMouse();
            independentMessages[session.Number] = "독립 조종 마우스의 연결이 끊겼습니다";
        }
        RefreshWorkspaceStatus();
        PaintMouseTest();
    }

    void StartMouseEnrollment(object sender, RoutedEventArgs e)
    {
        if (!rawMouseAvailable) rawMouseAvailable = MouseDevices.Register(hwnd);
        lastMovedMouse = null;
        enrollmentNumber = enrollmentNumber == workspaceNumber ? 0 : workspaceNumber;
        RefreshConnectedMice();
    }

    void OpenMouseDeviceList(object sender, RoutedEventArgs e)
    {
        if (sender is not Button anchor) return;
        RefreshConnectedMice();
        var menu = StyledMenu(anchor);
        foreach (var item in BuildMouseDeviceChoices(workspaceNumber)) menu.Items.Add(item);
        if (menu.Items.Count == 0)
            menu.Items.Add(new MenuItem { Header = "Windows에서 감지한 마우스 없음", IsEnabled = false });
        menu.IsOpen = true;
    }

    IEnumerable<MenuItem> BuildMouseDeviceChoices(int number)
    {
        int index = 0;
        foreach (string key in connectedMouseKeys.OrderBy(key => key, StringComparer.OrdinalIgnoreCase))
        {
            int owner = Array.FindIndex(presetStore.Mice, mouse => StringComparer.OrdinalIgnoreCase.Equals(mouse?.DeviceKey, key));
            var hardware = System.Text.RegularExpressions.Regex.Match(key, @"VID_[0-9A-F]{4}&PID_[0-9A-F]{4}",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            string label = $"감지된 마우스 {++index}";
            if (hardware.Success) label += $" · {hardware.Value[4..8]}:{hardware.Value[13..17]}";
            if (owner >= 0) label += $" · {owner + 1}번에 등록됨";
            if (StringComparer.OrdinalIgnoreCase.Equals(key, lastMovedMouse)) label += " · 최근 움직임";
            var item = new MenuItem { Header = label, IsEnabled = owner < 0 || owner == number - 1 };
            item.Click += (_, _) =>
            {
                if (workspaceNumber != number || !connectedMouseKeys.Contains(key)) return;
                enrollmentNumber = number;
                EnrollMouse(key);
                RefreshDevicePanel();
            };
            yield return item;
        }
    }

    void RemoveMouseEnrollment(object sender, RoutedEventArgs e)
    {
        if (independentMouse?.Number == workspaceNumber) StopIndependentMouse();
        int index = workspaceNumber - 1;
        var previous = presetStore.Mice[index];
        if (previous?.DeviceKey == null) return;
        presetStore.Mice[index] = previous with { DeviceKey = null };
        if (!SavePresetStore()) { presetStore.Mice[index] = previous; return; }
        independentMessages.Remove(index + 1);
        enrollmentNumber = 0;
        mouseTest[index] = new();
        RefreshWorkspaceStatus();
        PaintMouseTest();
    }

    void RefreshDevicePanel()
    {
        var key = DeviceKey(workspaceNumber);
        bool enrolling = enrollmentNumber == workspaceNumber;
        bool connected = key != null && connectedMouseKeys.Contains(key);
        bool driverNeeded = connected && !IndependentPackagePresent;
        string detail = enrolling ? (rawMouseAvailable
            ? $"{workspaceNumber}번으로 쓸 마우스로 아래 영역을 클릭하세요. 감지된 장치 {connectedMouseKeys.Count}개"
            : "입력 수신을 시작하지 못했습니다. 장치 목록에서 등록할 마우스를 선택하세요.") :
            key == null ? $"등록 장치 없음 · {presetStore.Hotkeys.GetValueOrDefault(100 + workspaceNumber, $"Ctrl+D{workspaceNumber}").Replace("+D", "+")}로 전환" :
            connected ? (independentRestartRequired ? "장치 등록됨 · Windows 다시 시작 필요" :
                driverNeeded ? "장치 등록됨 · 독립 조종 드라이버 필요" : "장치 등록됨 · 입력 확인 가능") : "등록 장치 연결 끊김";
        if (DeviceInfo.Text != detail) DeviceInfo.Text = detail;
        string? controlStatus = connected ? IndependentStatus(workspaceNumber) : null;
        IndependentDeviceStatus.Text = controlStatus ?? "";
        IndependentDeviceStatus.Visibility = controlStatus == null ? Visibility.Collapsed : Visibility.Visible;
        UpdateButtonText(RegisterMouseButton, enrolling ? "등록 취소" : key == null ? "마우스 등록" : "장치 바꾸기");
        RemoveMouseButton.Visibility = key == null ? Visibility.Collapsed : Visibility.Visible;
        IndependentControlInfoButton.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
        UpdateButtonText(IndependentControlInfoButton, independentMouse?.Number == workspaceNumber
            ? "독립 조종 끄기" : "독립 조종 켜기");
        IndependentDriverInstallButton.Visibility = driverNeeded && !independentRestartRequired
            ? Visibility.Visible : Visibility.Collapsed;
        IndependentDriverInstallButton.IsEnabled = !installingIndependentDriver;
        UpdateButtonText(IndependentDriverInstallButton, installingIndependentDriver ? "설치 진행 중" : "드라이버 설치");
        MouseEnrollPad.Visibility = enrolling && rawMouseAvailable ? Visibility.Visible : Visibility.Collapsed;
    }

    void ToggleMouseTest(object sender, RoutedEventArgs e)
    {
        MouseTestPanel.Visibility = MouseTestPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        PaintMouseTest();
    }

    void HandleDeviceInput(nint input)
    {
        if (enrollmentNumber == 0 && (MouseDashboard.Visibility != Visibility.Visible || MouseTestPanel.Visibility != Visibility.Visible))
            return;
        if (!MouseDevices.TryRead(input, out var handle, out var packet)) return;
        if (!mouseDeviceKeys.TryGetValue(handle, out var key))
        {
            if (MouseDevices.Key(handle) is not { Length: > 0 } found) return;
            mouseDeviceKeys[handle] = key = found;
            connectedMouseKeys.Add(key);
        }
        if (enrollmentNumber != 0 && (packet.X != 0 || packet.Y != 0)) lastMovedMouse = key;
        if (enrollmentNumber != 0 && ((packet.Buttons & 0x10) != 0 ||
            ((packet.Buttons & 0x01) != 0 && CursorInsideEnrollmentPad())))
        {
            EnrollMouse(key);
            return;
        }
        if (MouseTestPanel.Visibility != Visibility.Visible) return;
        int index = Array.FindIndex(presetStore.Mice, mouse => StringComparer.OrdinalIgnoreCase.Equals(mouse?.DeviceKey, key));
        if (index < 0) return;
        mouseTest[index].Apply(packet, MouseTestCanvas.ActualWidth, MouseTestCanvas.ActualHeight);
        if (packet.Buttons != 0) MouseTestStatus.Text = $"{index + 1}번 · 버튼 {(mouseTest[index].Held != 0 ? "누름" : "해제")} · 휠 {mouseTest[index].Scroll / 120d:0.##} · 가로 휠 {mouseTest[index].HorizontalScroll / 120d:0.##}";
        mouseTestNeedsPaint = true;
    }

    bool CursorInsideEnrollmentPad()
    {
        if (!MouseEnrollPad.IsVisible) return false;
        var cursor = System.Windows.Forms.Cursor.Position;
        var local = MouseEnrollPad.PointFromScreen(new Point(cursor.X, cursor.Y));
        return new Rect(MouseEnrollPad.RenderSize).Contains(local);
    }

    void EnrollMouse(string key)
    {
        int index = enrollmentNumber - 1;
        int duplicate = Array.FindIndex(presetStore.Mice, mouse => StringComparer.OrdinalIgnoreCase.Equals(mouse?.DeviceKey, key));
        if (duplicate >= 0 && index != duplicate)
        {
            string message = $"이 장치는 이미 {duplicate + 1}번에 등록되어 있습니다. 다른 마우스를 클릭하세요.";
            DeviceInfo.Text = message;
            Notify(message, true);
            return;
        }
        var previous = presetStore.Mice[index];
        presetStore.Mice[index] = (previous ?? new MouseRegistration(MouseName(index + 1), null)) with { DeviceKey = key };
        if (!SavePresetStore()) { presetStore.Mice[index] = previous; return; }
        enrollmentNumber = 0;
        mouseTest[index] = new();
        MouseTestPanel.Visibility = Visibility.Visible;
        RefreshWorkspaceStatus();
        PaintMouseTest();
        Notify($"{index + 1}번 마우스 등록 완료");
    }

    void PaintMouseTest()
    {
        mouseTestNeedsPaint = false;
        if (MouseTestPanel.Visibility != Visibility.Visible) return;
        for (int index = 0; index < mouseTest.Length; index++)
        {
            var marker = mouseTestMarkers[index];
            var key = DeviceKey(index + 1);
            if (key == null || !connectedMouseKeys.Contains(key))
            {
                if (marker != null) marker.Visibility = Visibility.Collapsed;
                continue;
            }
            if (marker == null)
            {
                var color = Palette.Colors[index];
                marker = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(7),
                    Background = Hex($"#{color.R:X2}{color.G:X2}{color.B:X2}"), BorderBrush = Hex("#182641"),
                    Child = new TextBlock { Text = (index + 1).ToString(), FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                mouseTestMarkers[index] = marker;
                MouseTestCanvas.Children.Add(marker);
            }
            marker.Visibility = Visibility.Visible;
            marker.BorderThickness = new Thickness(mouseTest[index].Held != 0 ? 2 : 0);
            Canvas.SetLeft(marker, mouseTest[index].Position.X * Math.Max(0, MouseTestCanvas.ActualWidth - marker.Width));
            Canvas.SetTop(marker, mouseTest[index].Position.Y * Math.Max(0, MouseTestCanvas.ActualHeight - marker.Height));
        }
    }
}
