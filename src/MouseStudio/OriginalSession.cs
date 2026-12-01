namespace MouseLab5;

internal sealed class OriginalSession : IDisposable
{
    internal const string Image = "ImageMacro";
    internal const string Auto = "AutoMacro";
    readonly Process process;
    readonly string directory, stateFile;
    DateTime lastChanged;
    long sequence, pendingStart, acknowledged;
    bool active;
    string status = "원본 프로그램 여는 중";
    internal bool Running => active || pendingStart > acknowledged;
    internal bool Ready { get; private set; }
    internal string State => pendingStart > acknowledged && !active ? "시작 요청 중" : status;
    internal bool Exited => process.HasExited;
    internal string? ExitFailure
    {
        get
        {
            if (!Exited || process.ExitCode == 0) return null;
            try
            {
                var message = File.ReadLines(Path.Combine(directory, "error.txt")).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(message)) return message;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return $"원본 프로그램이 종료되었습니다 (0x{process.ExitCode:X8})";
        }
    }

    OriginalSession(Process process, string directory)
    {
        this.process = process;
        this.directory = directory;
        stateFile = Path.Combine(directory, "state.txt");
    }

    internal static OriginalSession Launch(string kind, int number, string storage)
    {
        if (kind is not (Image or Auto)) throw new ArgumentOutOfRangeException(nameof(kind));
        var binary = Path.Combine(AppContext.BaseDirectory, "Original", kind, kind + ".exe");
        if (!File.Exists(binary)) throw new FileNotFoundException("원본 프로그램을 찾을 수 없습니다. 배포 ZIP 전체를 풀어 주세요.", binary);
        var commands = Path.Combine(storage, ".control", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(commands);
        var start = new ProcessStartInfo(binary) { UseShellExecute = false, CreateNoWindow = true };
        if (kind == Auto) start.ArgumentList.Add("--numbered-workspace");
        start.ArgumentList.Add(commands);
        start.ArgumentList.Add(storage);
        start.ArgumentList.Add(number.ToString(System.Globalization.CultureInfo.InvariantCulture));
        try
        {
            var process = Process.Start(start) ?? throw new InvalidOperationException("원본 프로그램을 열 수 없습니다.");
            return new OriginalSession(process, commands);
        }
        catch
        {
            RemoveMailbox(commands);
            throw;
        }
    }

    internal bool Request(string verb)
    {
        if (Exited) return false;
        string target = Path.Combine(directory, $"{++sequence:D16}.cmd");
        string temp = target + ".tmp";
        File.WriteAllText(temp, verb);
        File.Move(temp, target);
        if (verb is "run" or "record") pendingStart = sequence;
        return true;
    }

    internal void Poll()
    {
        try
        {
            var modified = File.GetLastWriteTimeUtc(stateFile);
            if (modified == lastChanged || !File.Exists(stateFile)) return;
            using var stream = new FileStream(stateFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var busy = reader.ReadLine();
            var ready = reader.ReadLine();
            var message = reader.ReadLine();
            if (message == null || !long.TryParse(reader.ReadLine(), out long handled)) return;
            active = busy == "1";
            Ready = ready == "1";
            status = message;
            acknowledged = handled;
            lastChanged = modified;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    static void RemoveMailbox(string path)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(path)) File.Delete(file);
            Directory.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        if (Exited) RemoveMailbox(directory);
        process.Dispose();
    }
}
