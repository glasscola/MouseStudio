using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MouseLab5;

internal sealed class IndependentMouseDriver : IDisposable
{
    const string Library = IndependentMousePackage.LibraryName;
    const ushort MouseEvents = 0x1fff;
    static readonly Regex UsbProduct = new(@"VID_[0-9A-F]{4}&PID_[0-9A-F]{4}", RegexOptions.IgnoreCase);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Stroke
    {
        internal ushort Buttons, Flags;
        internal short Wheel;
        internal int X, Y;
        internal uint Information;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int DeviceFilter(int device);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern nint interception_create_context();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern void interception_destroy_context(nint context);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern uint interception_get_hardware_id(nint context, int device, [Out] byte[] text, uint size);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern void interception_set_filter(nint context, DeviceFilter predicate, ushort filter);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern ushort interception_get_filter(nint context, int device);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int interception_wait_with_timeout(nint context, uint milliseconds);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int interception_receive(nint context, int device, out Stroke stroke, uint count);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int interception_send(nint context, int device, in Stroke stroke, uint count);

    static IndependentMouseDriver()
    {
        NativeLibrary.SetDllImportResolver(typeof(IndependentMouseDriver).Assembly, (name, _, _) =>
        {
            if (name != Library) return 0;
            string file = IndependentMousePackage.LibraryPath;
            if (!File.Exists(file))
                file = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, "IndependentMouse", Library);
            if (!File.Exists(file)) throw new DllNotFoundException();
            using var stream = File.OpenRead(file);
            if (Convert.ToHexString(SHA256.HashData(stream)) != IndependentMousePackage.LibraryHash)
                throw new BadImageFormatException();
            return NativeLibrary.Load(file);
        });
    }

    readonly nint context;
    readonly int device;
    readonly DeviceFilter filter;
    bool enabled;

    IndependentMouseDriver(nint context, int device)
    {
        this.context = context;
        this.device = device;
        filter = candidate => candidate == device ? 1 : 0;
    }

    internal static string Product(string key) => UsbProduct.Match(key).Value.ToUpperInvariant();

    internal static IndependentMouseDriver? TryOpen(string product, out string error)
    {
        nint handle = 0;
        try
        {
            handle = interception_create_context();
            if (handle == 0)
            {
                error = "Windows에서 독립 조종 드라이버를 열 수 없습니다.";
                return null;
            }
            var devices = Enumerable.Range(11, 10).Select(device =>
            {
                var buffer = new byte[512];
                uint count = interception_get_hardware_id(handle, device, buffer, (uint)buffer.Length);
                return (Device: device, Product: count == 0 || count > buffer.Length ? "" :
                    Product(Encoding.Unicode.GetString(buffer, 0, (int)count)));
            }).Where(entry => entry.Product.Length != 0).ToArray();
            var match = devices.Where(entry => entry.Product == product).ToArray();
            if (match.Length != 1 || devices.Length < 2 || product.Length == 0)
            {
                error = "서로 구분 가능한 USB 마우스 두 대가 필요합니다.";
                return null;
            }
            var driver = new IndependentMouseDriver(handle, match[0].Device);
            handle = 0;
            error = "";
            return driver;
        }
        catch (Exception exception) when (exception is DllNotFoundException or BadImageFormatException or
            EntryPointNotFoundException or IOException or UnauthorizedAccessException)
        {
            error = "이 PC에서 독립 조종용 드라이버 구성 요소를 사용할 수 없습니다.";
            return null;
        }
        finally
        {
            if (handle != 0) interception_destroy_context(handle);
        }
    }

    internal string? Enable()
    {
        if (interception_get_filter(context, device) != 0)
            return "다른 입력 필터가 이 마우스를 사용 중입니다";
        interception_set_filter(context, filter, MouseEvents);
        ushort reported = interception_get_filter(context, device);
        // Some Interception builds acknowledge GET_FILTER without returning a value.
        // In that case the first real device packet confirms start, or the caller times out.
        enabled = reported == 0 || (reported & MouseEvents) == MouseEvents;
        if (!enabled) interception_set_filter(context, filter, 0);
        return enabled ? null : "드라이버가 이 마우스의 입력 분리를 시작하지 못했습니다";
    }

    internal bool Read(out Stroke stroke, uint timeout = 35)
    {
        stroke = default;
        int source = interception_wait_with_timeout(context, timeout);
        if (source == 0 || interception_receive(context, source, out stroke, 1) != 1) return false;
        if (source == device) return true;
        interception_send(context, source, in stroke, 1);
        return false;
    }

    public void Dispose()
    {
        if (enabled) interception_set_filter(context, filter, 0);
        interception_destroy_context(context);
    }
}
