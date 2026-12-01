using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading.Tasks;

namespace MouseLab5;

internal static class WindowCapture
{
    internal sealed class UnavailableException(string detail, Exception? inner = null) : InvalidOperationException(detail, inner);

    const int MaximumReplyBytes = 70_000_000;
    static readonly SemaphoreSlim lanes = new(2);
    static readonly ConcurrentBag<CaptureProcess> idle = new();
    static readonly CancellationTokenSource shutdown = new();
    static readonly object lifetime = new();

    internal static async Task<Bitmap> ReadAsync(nint window, CancellationToken token)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown.Token);
        await lanes.WaitAsync(request.Token).ConfigureAwait(false);
        CaptureProcess? worker = null;
        bool reusable = false;
        try
        {
            if (!idle.TryTake(out worker)) worker = new CaptureProcess();
            request.CancelAfter(TimeSpan.FromSeconds(3));
            var reply = await worker.ReadAsync(window, request.Token).ConfigureAwait(false);
            reusable = true;
            if (reply.Error != null) throw new UnavailableException(reply.Error);
            using var bytes = new MemoryStream(reply.Data!);
            using var decoded = new Bitmap(bytes);
            return decoded.Clone(new Rectangle(0, 0, decoded.Width, decoded.Height), PixelFormat.Format32bppArgb);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && !shutdown.IsCancellationRequested)
        {
            throw new UnavailableException("대상 창이 화면 캡처에 응답하지 않습니다");
        }
        catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception)
        {
            request.Token.ThrowIfCancellationRequested();
            throw new UnavailableException("대상 창을 일시적으로 캡처할 수 없습니다", error);
        }
        finally
        {
            lock (lifetime)
            {
                if (worker != null)
                {
                    if (reusable && !shutdown.IsCancellationRequested) idle.Add(worker);
                    else worker.Dispose();
                }
            }
            lanes.Release();
        }
    }

    internal static void Shutdown()
    {
        shutdown.Cancel();
        lock (lifetime)
            while (idle.TryTake(out var worker)) worker.Dispose();
    }

    sealed class CaptureProcess : IDisposable
    {
        readonly Process process;
        readonly Stream input;
        readonly Stream output;
        readonly byte[] buffer = new byte[8];

        internal CaptureProcess()
        {
            var info = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true
            };
            info.ArgumentList.Add("--capture-worker");
            info.ArgumentList.Add(Environment.ProcessId.ToString());
            process = Process.Start(info) ?? throw new InvalidOperationException("화면 캡처를 시작하지 못했습니다");
            input = process.StandardInput.BaseStream;
            output = process.StandardOutput.BaseStream;
        }

        internal async Task<(byte[]? Data, string? Error)> ReadAsync(nint window, CancellationToken token)
        {
            // Closing the worker releases PrintWindow even if the target never answers.
            using var registration = token.Register(Stop);
            try
            {
                BinaryPrimitives.WriteInt64LittleEndian(buffer, window);
                await input.WriteAsync(buffer, token).ConfigureAwait(false);
                await input.FlushAsync(token).ConfigureAwait(false);
                await output.ReadExactlyAsync(buffer.AsMemory(0, 4), token).ConfigureAwait(false);
                int size = BinaryPrimitives.ReadInt32LittleEndian(buffer);
                if (size is 0 or > MaximumReplyBytes or < -4096)
                    throw new IOException("화면 캡처 응답을 읽을 수 없습니다");
                var data = GC.AllocateUninitializedArray<byte>(Math.Abs(size));
                await output.ReadExactlyAsync(data, token).ConfigureAwait(false);
                return size < 0 ? (null, System.Text.Encoding.UTF8.GetString(data)) : (data, null);
            }
            catch (IOException) when (token.IsCancellationRequested)
            {
                throw new OperationCanceledException(token);
            }
        }

        void Stop()
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        public void Dispose()
        {
            Stop();
            input.Dispose();
            output.Dispose();
            process.Dispose();
        }
    }

    internal static void RunWorker(int parentId)
    {
        Process owner;
        try { owner = Process.GetProcessById(parentId); }
        catch (ArgumentException) { return; }
        using var parent = owner;
        if (parent.HasExited) return;
        parent.Exited += (_, _) => Environment.Exit(0);
        parent.EnableRaisingEvents = true;
        using var reader = new BinaryReader(Console.OpenStandardInput());
        using var writer = new BinaryWriter(Console.OpenStandardOutput());
        using var frame = new MemoryStream();
        try
        {
            while (true)
            {
                nint window = (nint)reader.ReadInt64();
                try
                {
                    using var bitmap = Capture(window);
                    frame.Position = 0;
                    frame.SetLength(0);
                    bitmap.Save(frame, ImageFormat.Bmp);
                    writer.Write((int)frame.Length);
                    writer.Write(frame.GetBuffer(), 0, (int)frame.Length);
                }
                catch (InvalidOperationException ex)
                {
                    var message = System.Text.Encoding.UTF8.GetBytes(ex.Message);
                    writer.Write(-message.Length);
                    writer.Write(message);
                }
                writer.Flush();
            }
        }
        catch (IOException) { }
    }

    static Bitmap Capture(nint window)
    {
        if (Native.IsIconic(window) || !Native.GetClientRect(window, out var bounds) ||
            bounds.Right < 1 || bounds.Bottom < 1 || (long)bounds.Right * bounds.Bottom > 17_000_000)
            throw new InvalidOperationException("대상 창을 열거나 크기를 확인해 주세요");

        var bitmap = new Bitmap(bounds.Right, bounds.Bottom, PixelFormat.Format32bppArgb);
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            var dc = graphics.GetHdc();
            try
            {
                if (!Native.PrintWindow(window, dc, 1))
                    throw new InvalidOperationException("대상 화면을 읽을 수 없습니다");
            }
            finally { graphics.ReleaseHdc(dc); }
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }
}
