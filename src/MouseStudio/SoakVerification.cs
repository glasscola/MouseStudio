using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;

namespace MouseLab5;

internal static class SoakVerification
{
    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint state);

    internal static void Run(string path, int durationSeconds)
    {
        bool displayKeptAwake = SetThreadExecutionState(0x80000003) != 0;
        try
        {
            var report = RunAsync(durationSeconds, displayKeptAwake).GetAwaiter().GetResult();
            File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            File.WriteAllText(path, JsonSerializer.Serialize(new { passed = false, error = ex.ToString() }));
        }
        finally
        {
            if (displayKeptAwake) SetThreadExecutionState(0x80000000);
            DesktopRecognition.Shutdown();
            WindowCapture.Shutdown();
        }
    }

    static Process LaunchReceiver(string id)
    {
        var config = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        config.ArgumentList.Add("--receiver");
        config.ArgumentList.Add(id);
        return Process.Start(config) ?? throw new InvalidOperationException("Receiver did not launch");
    }

    static async Task<nint> FindReceiver(string id)
    {
        for (int attempt = 0; attempt < 200; attempt++)
        {
            var window = Native.FindWindow(null, "MouseStudio.Check." + id);
            if (window != 0) return window;
            await Task.Delay(40);
        }
        throw new TimeoutException("Receiver did not open");
    }

    static void CloseReceiver(Process process)
    {
        if (!process.HasExited) process.Kill();
    }

    static long ManagedBytes() => GC.GetTotalMemory(forceFullCollection: true);

    static async Task<object> RunAsync(int durationSeconds, bool displayKeptAwake)
    {
        string id = Guid.NewGuid().ToString("N");
        using var receiver = LaunchReceiver(id);
        using var blockedReceiver = LaunchReceiver(id + "-blocked");
        var desktopInfo = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        desktopInfo.ArgumentList.Add("--visible-test-target");
        desktopInfo.ArgumentList.Add("MultiMouse.Soak." + id);
        using var desktopReceiver = Process.Start(desktopInfo) ?? throw new InvalidOperationException("Desktop fixture did not launch");
        try
        {
            var window = await FindReceiver(id);
            var blockedWindow = await FindReceiver(id + "-blocked");
            Native.PostMessage(blockedWindow, Verification.StallCapture, 0, 0);
            for (int attempt = 0; attempt < 50 && Native.GetProp(blockedWindow, "StallReady") == 0; attempt++)
                await Task.Delay(20);
            if (Native.GetProp(blockedWindow, "StallReady") == 0)
                throw new InvalidOperationException("Receiver did not acknowledge the stalled capture fixture");
            var image = new MacroStep
            {
                Action = "이미지 기다리기", Value = 5000, WaitWithoutLimit = true, DelayAfter = 0,
                Threshold = 100, RegionX = 100, RegionY = 45, RegionWidth = 64, RegionHeight = 48
            };
            using (var template = new Bitmap(16, 16))
            using (var graphics = Graphics.FromImage(template))
            using (var stream = new MemoryStream())
            {
                Verification.DrawMarker(graphics, 0, 0);
                template.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                image.Template = Convert.ToBase64String(stream.ToArray());
            }
            var click = new MacroStep { Action = "클릭", DelayAfter = 0 };
            if (!Routing.CaptureClient(image, window, 0, 0) || !Routing.CaptureClient(click, window, 60, 50))
                throw new InvalidOperationException("Receiver could not be bound");
            nint desktopWindow = 0;
            for (int attempt = 0; attempt < 200; attempt++)
            {
                desktopWindow = Native.FindWindow(null, "MultiMouse.Soak." + id);
                if (desktopWindow != 0 && Native.GetProp(desktopWindow, "FixtureReady") != 0) break;
                await Task.Delay(40);
            }
            if (desktopWindow == 0 || Native.GetProp(desktopWindow, "FixtureReady") == 0)
                throw new InvalidOperationException("Desktop fixture was not ready");
            Native.ShowWindow(desktopWindow, 8);
            Native.SetWindowPos(desktopWindow, -1, 0, 0, 0, 0, 0x0053);
            await DesktopRecognition.WarmAsync();
            Native.PostMessage(desktopWindow, DesktopVerification.RenderExact, 0, 0);
            for (int attempt = 0; attempt < 100 && Native.GetProp(desktopWindow, "Scale") != 1; attempt++)
                await Task.Delay(20);
            await Task.Delay(500);
            var origin = new Native.Pt(0, 0);
            Native.ClientToScreen(desktopWindow, ref origin);
            var desktopImage = new MacroStep { Action = "이미지 기다리기", DesktopSearch = true, Threshold = 90,
                WaitWithoutLimit = true, RepeatWhileVisible = true, RearmOnDisappearance = false, DelayAfter = 0,
                RegionX = origin.X + 75, RegionY = origin.Y + 40, RegionWidth = 190, RegionHeight = 100 };
            var marker = DesktopVerification.Marker;
            int sampleX = origin.X + marker.X, sampleY = origin.Y + marker.Y;
            if (Native.WindowFromPoint(new Native.Pt(sampleX + 10, sampleY + 10)) != desktopWindow)
                throw new InvalidOperationException($"Desktop fixture was covered at ({sampleX}, {sampleY})");
            using (var template = new Bitmap(marker.Width, marker.Height))
            using (var graphics = Graphics.FromImage(template))
            using (var buffer = new MemoryStream())
            {
                graphics.CopyFromScreen(sampleX, sampleY, 0, 0, template.Size);
                var color = template.GetPixel(10, 10);
                if (color.R < 100 || color.R <= color.G || color.G <= color.B + 40)
                    throw new InvalidOperationException($"Desktop fixture did not show its orange marker ({color})");
                template.Save(buffer, System.Drawing.Imaging.ImageFormat.Png);
                desktopImage.Template = Convert.ToBase64String(buffer.ToArray());
            }
            using (var warmup = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
            {
                var match = await DesktopRecognition.FindAsync(desktopImage, false, false, warmup.Token);
                if (match.Status != "found")
                    throw new InvalidOperationException($"Desktop soak fixture recognition: {match.Status}, {match.Reason}");
            }
            var desktopJob = StudioWindow.CreateImageClickJob(desktopImage, "왼쪽", true);
            desktopJob.Steps[1].DelayAfter = 80;
            desktopJob.Protected = target => target != desktopWindow;
            var legacyImage = StudioWindow.CreateImageClickJob(image, "왼쪽", true);
            legacyImage.Steps[1].ActionRepeat = 2;
            var secondDesktop = StudioWindow.CreateImageClickJob(PresetStore.Copy(new MacroJob { Steps = [desktopImage] }).Steps[0], "왼쪽", true);
            secondDesktop.Steps[1].DelayAfter = 155;
            secondDesktop.Protected = desktopJob.Protected;
            var absent = new MacroStep
            {
                Action = "이미지 기다리기", DesktopSearch = true, WaitWithoutLimit = true, Threshold = 99,
                Template = desktopImage.Template, RegionX = origin.X + 5, RegionY = origin.Y + 5,
                RegionWidth = marker.Width, RegionHeight = marker.Height
            };
            var missingImage = StudioWindow.CreateImageClickJob(absent, "왼쪽", true);
            var jobs = new[] { legacyImage, new MacroJob { Steps = [click], Repeat = 0, Interval = 55 }, desktopJob, secondDesktop, missingImage };
            foreach (var job in jobs)
                if (!MacroPreparation.TryPrepare(job, null, Point.Empty, out var error))
                    throw new InvalidOperationException(error);
            var slots = Enumerable.Range(1, 5).Select(number => new PointerSlot(number) { Running = true }).ToArray();
            foreach (var job in jobs) job.Reset();
            var watch = Stopwatch.StartNew();
            Task<bool> stalled = CaptureTimesOut(blockedWindow);
            int pulses = 0, pauses = 0, expectedPulses = 0;
            long baselineBytes = 0, peakGrowth = 0;
            long nextSignal = 150, nextSample = 12000, lastPause = 0;
            bool showing = false, desktopShowing = true;
            long nextDesktopChange = 9000, lastDesktopPause = 0;
            int desktopPauses = 0, desktopChanges = 0;
            var desktopTrace = new List<object>();
            long nextDesktopTrace = 2000;
            while (watch.Elapsed.TotalSeconds < durationSeconds)
            {
                long now = watch.ElapsedMilliseconds;
                if (stalled.IsCompleted && !await stalled)
                    throw new InvalidOperationException("The stalled capture did not reach its expected timeout");
                if (now >= nextSignal)
                {
                    showing = !showing;
                    Native.PostMessage(window, showing ? Verification.ShowMarker : Verification.HideMarker, 0, 0);
                    if (showing) pulses++;
                    nextSignal = now + (showing ? 780 : 730);
                }
                if (!showing && now - lastPause >= 3600)
                {
                    jobs[0].Pause(slots[0], now);
                    jobs[0].Resume(now + 30);
                    lastPause = now;
                    pauses++;
                }
                if (now >= nextDesktopChange)
                {
                    desktopShowing = !desktopShowing;
                    Native.PostMessage(desktopWindow, desktopShowing ? DesktopVerification.RenderExact : DesktopVerification.HideMarker, 0, 0);
                    desktopChanges++;
                    nextDesktopChange = now + (desktopShowing ? 9000 : 1750);
                }
                if (now - lastDesktopPause >= 5300)
                {
                    jobs[2].Pause(slots[2], now);
                    jobs[2].Resume(now + 75);
                    lastDesktopPause = now;
                    desktopPauses++;
                }
                for (int i = 0; i < jobs.Length; i++)
                {
                    if (!slots[i].Running) throw new InvalidOperationException($"Pointer {slots[i].Id}: {slots[i].Status}");
                    jobs[i].Tick(slots[i], now);
                }
                if (now >= nextSample)
                {
                    long memory = ManagedBytes();
                    if (baselineBytes == 0) baselineBytes = memory;
                    peakGrowth = Math.Max(peakGrowth, memory - baselineBytes);
                    nextSample += 12000;
                }
                if (now >= nextDesktopTrace)
                {
                    bool fixtureExposed = Native.WindowFromPoint(new Native.Pt(sampleX + 10, sampleY + 10)) == desktopWindow;
                    desktopTrace.Add(new { now, desktopShowing, clicks=slots[2].Sent, status=slots[2].Status,
                        secondClicks=slots[3].Sent, absentStatus=slots[4].Status, index=jobs[2].Index, phase=jobs[2].Phase,
                        fixtureExposed, fixtureScale=(int)Native.GetProp(desktopWindow, "Scale") });
                    nextDesktopTrace += 3000;
                }
                if (now >= 6000 && slots[2].Sent == 0)
                    throw new InvalidOperationException($"The desktop fixture has not received any clicks: {slots[2].Status}");
                if (!showing) expectedPulses = pulses;
                await Task.Delay(10);
            }
            foreach (var job in jobs) job.CancelSearch();
            await Task.Delay(200);
            int imageClicks = (int)Native.GetProp(window, "ImageClicks");
            int presses = (int)Native.GetProp(window, "Down");
            int releases = (int)Native.GetProp(window, "Up");
            bool captureTimeout = await stalled;
            bool repeatAccurate = presses == releases && presses == slots[0].Sent + slots[1].Sent && presses > 1000 &&
                imageClicks == slots[0].Sent && imageClicks <= pulses * 2 && imageClicks >= (expectedPulses - 2) * 2;
            long desktopClicks = slots[2].Sent + slots[3].Sent;
            long desktopPresses = (long)Native.GetProp(desktopWindow, "Down");
            long desktopReleases = (long)Native.GetProp(desktopWindow, "Up");
            bool desktopRepeatAccurate = desktopClicks > 120 && desktopClicks == desktopPresses &&
                desktopClicks == desktopReleases && slots[2].Sent > 0 && slots[3].Sent > 0 &&
                desktopPauses >= durationSeconds / 12 && desktopChanges >= durationSeconds / 12;
            bool missingImageStillWaiting = slots[4].Running && slots[4].Sent == 0 && jobs[4].Index == 0;
            long endingGrowth = ManagedBytes() - baselineBytes;
            return new { passed = captureTimeout && repeatAccurate && desktopRepeatAccurate && missingImageStillWaiting &&
                    endingGrowth < 12_000_000 && peakGrowth < 16_000_000,
                seconds = Math.Round(watch.Elapsed.TotalSeconds, 1), displayKeptAwake, captureTimeout, imageClicks, pulses,
                quickClicks = slots[1].Sent, presses, releases, pauses, repeatAccurate,
                desktopClicks, desktopPresses, desktopReleases, firstDesktopClicks=slots[2].Sent, secondDesktopClicks=slots[3].Sent,
                desktopPauses, desktopChanges, desktopRepeatAccurate, missingImageStillWaiting, missingImageStatus=slots[4].Status, desktopTrace,
                managedBaselineBytes = baselineBytes, managedPeakGrowthBytes = peakGrowth, managedEndingGrowthBytes = endingGrowth };
        }
        finally
        {
            CloseReceiver(desktopReceiver);
            CloseReceiver(blockedReceiver);
            CloseReceiver(receiver);
        }
    }

    static async Task<bool> CaptureTimesOut(nint window)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            using var frame = await WindowCapture.ReadAsync(window, CancellationToken.None);
            return false;
        }
        catch (InvalidOperationException ex)
        {
            if (ex.Message.Contains("응답하지 않습니다") && watch.Elapsed.TotalSeconds < 6) return true;
            throw new InvalidOperationException($"Unexpected capture result after {watch.Elapsed.TotalMilliseconds:0} ms: {ex.Message}", ex);
        }
    }
}
