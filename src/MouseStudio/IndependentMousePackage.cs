using Microsoft.Win32;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace MouseLab5;

internal static class IndependentMousePackage
{
    const string Source = "https://github.com/oblitum/Interception/releases/download/v1.0.1/Interception.zip";
    const string PackageHash = "AD038963D6413055765128B0B931F6E765147C9916DBA79E65D872B261F9AF10";
    const string InstallerHash = "E137863A79DA797F08E7A137280FF2A123809044A888FD75CE9C973198915ABE";
    internal const string LibraryHash = "AB88164C11B1B48488772D4C3BFAA4509D5B0AE9DBC5A691DC4F96F0260443C8";
    const string InstallerName = "install-interception.exe";
    internal const string LibraryName = "interception.dll";
    static readonly HttpClient download = new() { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 4 * 1024 * 1024 };

    static string Home => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MouseStudio", "IndependentMouse", "1.0.1");
    internal static string LibraryPath => Path.Combine(Home, LibraryName);

    internal static bool DriverFilesPresent()
    {
        try
        {
            using var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\mouse");
            return service != null && File.Exists(Path.Combine(Environment.SystemDirectory, "drivers", "mouse.sys"));
        }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static async Task<byte[]> ReadPackageAsync()
    {
        using var bundled = typeof(IndependentMousePackage).Assembly.GetManifestResourceStream("MouseStudio.Interception.zip");
        if (bundled == null) return await download.GetByteArrayAsync(Source).ConfigureAwait(false);
        using var bytes = new MemoryStream();
        await bundled.CopyToAsync(bytes).ConfigureAwait(false);
        return bytes.ToArray();
    }

    internal static (byte[] Installer, byte[] Library) VerifyPackage(byte[] package)
    {
        VerifyHash(package, PackageHash);
        using var archive = new ZipArchive(new MemoryStream(package, writable: false), ZipArchiveMode.Read);
        return (ReadEntry(archive, "Interception/command line installer/" + InstallerName, InstallerHash),
                ReadEntry(archive, "Interception/library/x64/" + LibraryName, LibraryHash));
    }

    static byte[] ReadEntry(ZipArchive archive, string path, string hash)
    {
        // The upstream ZIP uses Windows separators in its entry names.
        var entry = archive.Entries.SingleOrDefault(item => item.FullName.Replace('\\', '/') == path)
            ?? throw new InvalidDataException("드라이버 설치 패키지의 구성 파일이 없습니다.");
        using var input = entry.Open();
        using var bytes = new MemoryStream();
        input.CopyTo(bytes);
        byte[] data = bytes.ToArray();
        VerifyHash(data, hash);
        return data;
    }

    static void VerifyHash(byte[] content, string expected)
    {
        if (Convert.ToHexString(SHA256.HashData(content)) != expected)
            throw new InvalidDataException("드라이버 설치 파일을 확인할 수 없습니다. 다시 시도하세요.");
    }

    internal static async Task<bool> InstallAsync()
    {
        var files = VerifyPackage(await ReadPackageAsync().ConfigureAwait(false));
        Directory.CreateDirectory(Home);
        string temporaryLibrary = Path.Combine(Home, Guid.NewGuid().ToString("N") + ".dll");
        await File.WriteAllBytesAsync(temporaryLibrary, files.Library).ConfigureAwait(false);
        try
        {
            if (!File.Exists(LibraryPath) || Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(LibraryPath))) != LibraryHash)
                File.Move(temporaryLibrary, LibraryPath, overwrite: true);
        }
        finally { File.Delete(temporaryLibrary); }
        if (DriverFilesPresent()) return true;

        var staging = Directory.CreateTempSubdirectory("MouseStudioDriver-");
        string installer = Path.Combine(staging.FullName, InstallerName);
        try
        {
            using (var write = new FileStream(installer, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await write.WriteAsync(files.Installer).ConfigureAwait(false);
            using var readLock = File.Open(installer, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (Convert.ToHexString(SHA256.HashData(readLock)) != InstallerHash)
                throw new InvalidDataException("실행할 드라이버 설치 파일이 변경되었습니다.");
            var options = new ProcessStartInfo(installer) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            options.ArgumentList.Add("/install");
            using var process = Process.Start(options) ?? throw new InvalidOperationException("드라이버 설치 프로그램을 시작하지 못했습니다.");
            await process.WaitForExitAsync().ConfigureAwait(false);
            return process.ExitCode == 0 && DriverFilesPresent();
        }
        finally
        {
            File.Delete(installer);
            staging.Delete();
        }
    }
}
