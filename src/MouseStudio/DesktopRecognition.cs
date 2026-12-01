using System.Drawing;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace MouseLab5;

internal static class DesktopRecognition
{
    internal sealed record Result(
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("reason")] string? Reason,
        [property: JsonPropertyName("point")] int[]? Point,
        [property: JsonPropertyName("box")] int[]? Box,
        [property: JsonPropertyName("ms")] double Milliseconds,
        [property: JsonPropertyName("rect")] int[]? Rect,
        [property: JsonPropertyName("image")] string? Image,
        [property: JsonPropertyName("dpi")] int Dpi,
        [property: JsonPropertyName("hwnd")] long Window);

    internal sealed class UnavailableException(Exception inner) :
        IOException("이미지 인식 프로세스가 일시적으로 응답하지 않습니다", inner);

    const string ExecutableName = "ImageMacro.exe";
    static readonly SemaphoreSlim gate = new(1);
    static readonly ConditionalWeakTable<string, string> assets = new();
    static readonly CancellationTokenSource lifetime = new();
    static Process? worker;
    internal static bool Selecting { get; set; }

    static Process Start(params string[] arguments)
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Original", "ImageMacro", ExecutableName);
        if (!File.Exists(file)) throw new InvalidOperationException("이미지 인식 구성 파일이 없습니다. 실행 파일을 다시 받아 주세요.");
        var options = new ProcessStartInfo(file)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        options.ArgumentList.Add("--recognition-worker");
        foreach (var arg in arguments) options.ArgumentList.Add(arg);
        options.ArgumentList.Add(Environment.ProcessId.ToString());
        return Process.Start(options) ?? throw new InvalidOperationException("이미지 인식을 시작할 수 없습니다.");
    }

    internal static Task WarmAsync() => ExchangeAsync(new { warmup = true }, CancellationToken.None);

    internal static async Task<Result> PickAsync(string mode, CancellationToken token)
    {
        using var picker = Start("--select", mode);
        using var registration = token.Register(() => Kill(picker));
        return Decode(await picker.StandardOutput.ReadLineAsync(token).ConfigureAwait(false));
    }

    internal static async Task<Result> FindAsync(MacroStep step, bool quick, bool preview, CancellationToken token,
        bool wait = false, bool continuous = false, int budget = 1, bool background = false)
    {
        string identifier = assets.GetValue(step.Template, static value =>
            Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(value))));
        int[]? roi = step.RegionWidth > 0 && step.RegionHeight > 0 ?
            [step.RegionX, step.RegionY, step.RegionWidth, step.RegionHeight] : null;
        double threshold = step.ImageThreshold ?? step.Threshold / 100d;
        int? dpi = step.CaptureDpi > 0 ? step.CaptureDpi : null;
        string? ticket = wait || background ? Guid.NewGuid().ToString("N") : null;
        async Task<Result> StartRequest(string? image) =>
            await ExchangeAsync(new { asset = identifier, image, roi, dpi, threshold, quick, preview, ticket, wait, continuous,
                budget, scales = step.ImageScales, offset = step.ImageOffset, stable = step.ImageStableFrames,
                repeatVisible = step.RepeatWhileVisible }, token).ConfigureAwait(false);
        bool pending = ticket != null;
        try
        {
            var result = await StartRequest(null).ConfigureAwait(false);
            if (result.Status == "need_image")
                result = await StartRequest(step.Template).ConfigureAwait(false);
            while (result.Status == "pending")
            {
                await Task.Delay(10, token).ConfigureAwait(false);
                result = await ExchangeAsync(new { ticket, poll = true }, token).ConfigureAwait(false);
            }
            pending = false;
            if (result.Status == "error") throw new InvalidOperationException(result.Reason);
            return result;
        }
        finally
        {
            if (pending && !lifetime.IsCancellationRequested)
            {
                try { await ExchangeAsync(new { ticket, cancel = true }, lifetime.Token).ConfigureAwait(false); }
                catch (Exception error) when (error is IOException or OperationCanceledException or InvalidOperationException) { }
            }
        }
    }

    static async Task<Result> ExchangeAsync<T>(T request, CancellationToken token)
    {
        using var queued = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        await gate.WaitAsync(queued.Token).ConfigureAwait(false);
        try
        {
            queued.Token.ThrowIfCancellationRequested();
            if (worker == null || worker.HasExited)
            {
                worker?.Dispose();
                worker = null;
                worker = Start();
            }
            var process = worker;
            Result result;
            // Once a request starts, read its complete reply before another pointer can use the shared stream.
            using var exchange = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            exchange.CancelAfter(TimeSpan.FromSeconds(6));
            using var registration = exchange.Token.Register(() => Kill(process));
            try
            {
                await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request).AsMemory(), exchange.Token)
                    .ConfigureAwait(false);
                string? reply = await process.StandardOutput.ReadLineAsync(exchange.Token).ConfigureAwait(false);
                if (reply == null) throw new EndOfStreamException();
                result = Decode(reply);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or InvalidOperationException or JsonException)
            {
                Kill(process);
                process.Dispose();
                worker = null;
                lifetime.Token.ThrowIfCancellationRequested();
                token.ThrowIfCancellationRequested();
                throw new UnavailableException(error);
            }
            queued.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (System.ComponentModel.Win32Exception error) { throw new UnavailableException(error); }
        finally { gate.Release(); }
    }

    static Result Decode(string? message) => message == null ?
        throw new InvalidOperationException("이미지 인식 프로세스에서 응답을 받지 못했습니다.") :
        JsonSerializer.Deserialize<Result>(message) ?? throw new InvalidOperationException("이미지 인식 응답을 읽지 못했습니다.");

    static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    internal static void Shutdown()
    {
        lifetime.Cancel();
        if (gate.Wait(0))
        {
            try { if (worker is { } process) { Kill(process); process.Dispose(); worker = null; } }
            finally { gate.Release(); }
        }
    }
}
