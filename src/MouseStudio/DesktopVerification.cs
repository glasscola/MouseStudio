using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MouseLab5;

internal static class DesktopVerification
{
    const int RenderScaled = 0x8061;
    internal const int RenderExact = 0x8062;
    internal const int HideMarker = 0x8063;
    const int CoverMarker = 0x8064;
    const int CoverWithSameMarker = 0x8066;
    const int UncoverMarker = 0x8065;
    internal static readonly Rectangle Marker = new(110, 65, 96, 38);

    internal static void RunFixture(string title) => Application.Run(new Fixture(title));

    static Bitmap CreateTemplate()
    {
        var image = new Bitmap(Marker.Width, Marker.Height);
        using var graphics = Graphics.FromImage(image);
        graphics.Clear(Color.FromArgb(25, 67, 128));
        graphics.FillRectangle(Brushes.Orange, 5, 6, 20, 25);
        graphics.FillEllipse(Brushes.Cyan, 33, 8, 18, 18);
        graphics.DrawLines(Pens.White, [new Point(56, 22), new Point(63, 28), new Point(74, 10), new Point(87, 24)]);
        graphics.DrawRectangle(Pens.White, 2, 2, 91, 32);
        return image;
    }

    sealed class Fixture : Form
    {
        readonly Bitmap marker = CreateTemplate();
        bool scaled, hidden;
        Form? cover;
        bool sameMarker;
        int presses, releases, keyPresses, keyReleases;
        internal Fixture(string title)
        {
            Text = title;
            TopMost = true;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            var screen = Screen.PrimaryScreen!.WorkingArea;
            Location = new Point(screen.Left + 40, screen.Top + 40);
            ClientSize = new Size(340, 200);
            BackColor = Color.SteelBlue;
            Shown += (_, _) =>
            {
                Native.SetWindowPos(Handle, -1, Left, Top, Width, Height, 0x0050);
                Native.SetProp(Handle, "FixtureReady", 1);
            };
        }
        protected override bool ShowWithoutActivation => true;
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (hidden) return;
            if (scaled) e.Graphics.DrawImage(marker, new Rectangle(Marker.X, Marker.Y, 120, 48));
            else e.Graphics.DrawImageUnscaled(marker, Marker.Location);
        }
        protected override void WndProc(ref Message message)
        {
            if (message.Msg is CoverMarker or CoverWithSameMarker)
            {
                var position = PointToScreen(new Point(Marker.X - 5, Marker.Y - 5));
                cover ??= new Form { FormBorderStyle = FormBorderStyle.None, BackColor = Color.Black,
                    ShowInTaskbar = false, TopMost = true, StartPosition = FormStartPosition.Manual,
                    Location = position, Size = new Size(Marker.Width + 10, Marker.Height + 10) };
                if (cover.Tag == null)
                {
                    cover.Tag = true;
                    cover.Paint += (_, e) =>
                    {
                        if (sameMarker) e.Graphics.DrawImageUnscaled(marker, 5, 5);
                    };
                }
                sameMarker = message.Msg == CoverWithSameMarker;
                cover.Show(this);
                cover.Refresh();
                Native.SetProp(Handle, "MarkerCovered", cover.Handle);
                return;
            }
            if (message.Msg == UncoverMarker)
            {
                cover?.Hide();
                Native.RemoveProp(Handle, "MarkerCovered");
                return;
            }
            if (message.Msg is RenderScaled or RenderExact or HideMarker)
            {
                scaled = message.Msg == RenderScaled;
                hidden = message.Msg == HideMarker;
                Refresh();
                Native.SetProp(Handle, "Scale", hidden ? 3 : scaled ? 2 : 1);
                return;
            }
            if (message.Msg is 0x201 or 0x203) Native.SetProp(Handle, "Down", ++presses);
            if (message.Msg == 0x202) Native.SetProp(Handle, "Up", ++releases);
            if (message.Msg == 0x100 && message.WParam == 65) Native.SetProp(Handle, "KeyDown", ++keyPresses);
            if (message.Msg == 0x101 && message.WParam == 65) Native.SetProp(Handle, "KeyUp", ++keyReleases);
            base.WndProc(ref message);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { cover?.Dispose(); marker.Dispose(); }
            base.Dispose(disposing);
        }
    }

    internal static void Verify(string path)
    {
        try { File.WriteAllText(path, JsonSerializer.Serialize(Check().GetAwaiter().GetResult())); }
        catch (Exception ex) { File.WriteAllText(path, JsonSerializer.Serialize(new { passed = false, error = ex.ToString() })); }
        finally { DesktopRecognition.Shutdown(); }
    }

    static async Task<object> Check()
    {
        string name = "MultiMouse.DesktopVerification." + Guid.NewGuid().ToString("N");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("--visible-test-target");
        start.ArgumentList.Add(name);
        using var receiver = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        nint window = 0;
        try
        {
            while ((window = Native.FindWindow(null, name)) == 0) await Task.Delay(25, timeout.Token);
            while (Native.GetProp(window, "FixtureReady") == 0) await Task.Delay(25, timeout.Token);
            Native.ShowWindow(window, 8);
            Native.SetWindowPos(window, -1, 0, 0, 0, 0, 0x0053);
            var origin = new Native.Pt(0, 0);
            Native.ClientToScreen(window, ref origin);
            var image = new MacroStep { Action = "이미지 기다리기", DesktopSearch = true, Threshold = 90,
                WaitWithoutLimit = true, DelayAfter = 0, RegionX = origin.X + 75, RegionY = origin.Y + 40,
                RegionWidth = 190, RegionHeight = 100 };
            await DesktopRecognition.WarmAsync();
            await SetScale(window, false, timeout.Token);
            int sampleX = origin.X + Marker.X, sampleY = origin.Y + Marker.Y;
            var hit = Native.WindowFromPoint(new Native.Pt(sampleX + 10, sampleY + 10));
            if (hit != window) throw new InvalidOperationException($"Test fixture covered: hit {hit} expected {window}");
            using (var template = new Bitmap(Marker.Width, Marker.Height))
            using (var graphics = Graphics.FromImage(template))
            using (var bytes = new MemoryStream())
            {
                graphics.CopyFromScreen(sampleX, sampleY, 0, 0, template.Size);
                var color = template.GetPixel(10, 10);
                if (color.ToArgb() != Color.Orange.ToArgb())
                    throw new InvalidOperationException($"Test fixture pixels differ. Expected orange, got {color} from {sampleX},{sampleY}.");
                template.Save(bytes,System.Drawing.Imaging.ImageFormat.Png);
                image.Template = Convert.ToBase64String(bytes.ToArray());
            }
            var exact = await DesktopRecognition.FindAsync(image, true, false, timeout.Token);
            var samples = new List<double>();
            for (int i = 0; i < 10; i++)
            {
                var time = Stopwatch.StartNew();
                var measurement = await DesktopRecognition.FindAsync(image, true, false, timeout.Token);
                if (measurement.Status != "found") throw new InvalidOperationException($"Expected match: {measurement.Status} {measurement.Reason}");
                samples.Add(time.Elapsed.TotalMilliseconds);
            }
            var desktop = new MacroStep { Template = image.Template, Threshold = 90, DesktopSearch = true };
            var full = await DesktopRecognition.FindAsync(desktop, true, false, timeout.Token);
            await SetScale(window, true, timeout.Token);
            var scaled = await DesktopRecognition.FindAsync(image, true, false, timeout.Token);
            if (scaled.Status != "found") scaled = await DesktopRecognition.FindAsync(image, false, false, timeout.Token);
            await SetScale(window, false, timeout.Token);

            var first = StudioWindow.CreateImageClickJob(image, "왼쪽", false);
            first.Steps.Add(new MacroStep { Action = "키 입력", Keys = [65], UseFoundTarget = true, DelayAfter = 0 });
            var picked = StudioWindow.ConvertPickedInput(new PickerStep { Kind = "MouseTap", Code = 1, RepeatCount = 5, Delay = 40 });
            if (!Routing.CaptureClient(picked, window, 38, 45)) throw new InvalidOperationException("Input fixture unavailable");
            var second = new MacroJob { Steps = [picked] };
            foreach (var job in new[] { first, second })
                if (!MacroPreparation.TryPrepare(job,null,Point.Empty,out var error)) throw new InvalidOperationException(error);
            uint receiverId = (uint)receiver.Id;
            first.Protected = target => { Native.GetWindowThreadProcessId(target, out uint pid); return pid != receiverId; };
            var two = new PointerSlot(2) { Running = true };
            var three = new PointerSlot(3) { Running = true };
            var clickTime = Stopwatch.StartNew();
            long? imageClickMs = null;
            while (two.Running || three.Running)
            {
                if (two.Running) first.Tick(two,clickTime.ElapsedMilliseconds);
                if (three.Running) second.Tick(three,clickTime.ElapsedMilliseconds);
                if (two.Sent > 0) imageClickMs ??= clickTime.ElapsedMilliseconds;
                if (clickTime.ElapsedMilliseconds > 5000) break;
                await Task.Delay(10, timeout.Token);
            }
            first.CancelSearch();
            await Task.Delay(80, timeout.Token);
            int down = (int)Native.GetProp(window,"Down"), up = (int)Native.GetProp(window,"Up");
            bool matched = exact.Status == "found" && scaled.Status == "found";
            bool keyReceived = Native.GetProp(window, "KeyDown") == 1 && Native.GetProp(window, "KeyUp") == 1;
            bool independent = two.Sent == 1 && three.Sent == 5 && down == 6 && up == 6 && keyReceived;
            var hold = new MacroStep { Action = "마우스 버튼 누름", RecordedKind = "Down", InputCode = 1, DelayAfter = 2000 };
            if (!Routing.CaptureClient(hold, window, 40, 45)) throw new InvalidOperationException("Recorded input fixture unavailable");
            var recorded = new MacroJob { Steps = [hold] };
            if (!MacroPreparation.TryPrepare(recorded, null, Point.Empty, out var recordingError))
                throw new InvalidOperationException(recordingError);
            recorded.Tick(three, 0);
            recorded.Release(three);
            await Task.Delay(120, timeout.Token);
            bool recordingReleasedOnStop = Native.GetProp(window, "Down") == down + 1 &&
                Native.GetProp(window, "Up") == up + 1;
            var capture = StudioWindow.ConvertRecording([
                new LoopDesk.Step { Kind = "Down", Code = 1, CapturedWindow = window, CapturedClientX = 40, CapturedClientY = 45 },
                new LoopDesk.Step { Kind = "Up", Code = 1, CapturedWindow = window, CapturedClientX = 40, CapturedClientY = 45, Delay = 25 },
                new LoopDesk.Step { Kind = "KeyDown", Code = 65, CapturedWindow = window, Delay = 40 },
                new LoopDesk.Step { Kind = "KeyUp", Code = 65, CapturedWindow = window, Delay = 20 }
            ]);
            var captureJob = new MacroJob { Steps = capture };
            bool captureConverted = capture.Count == 4 && capture[1].DelayBefore == 25 && capture[2].TargetHandle == window &&
                MacroPreparation.TryPrepare(captureJob, null, Point.Empty, out _);
            if (captureConverted)
            {
                var slot = new PointerSlot(2) { Running = true };
                for (long tick = 0; tick <= 200 && slot.Running; tick += 5) captureJob.Tick(slot, tick);
                await Task.Delay(80, timeout.Token);
                captureConverted = Native.GetProp(window, "Down") == down + 2 && Native.GetProp(window, "Up") == up + 2 &&
                    Native.GetProp(window, "KeyDown") == 2 && Native.GetProp(window, "KeyUp") == 2;
            }
            bool coverRecovered = await CheckCoveredInput(image, window, timeout.Token);
            var waiting = new MacroJob { Steps = [new MacroStep
                {
                    Action = "이미지 기다리기", DesktopSearch = true, Template = image.Template,
                    Value = 100, SkipOnTimeout = true, DelayAfter = 0
                }, new MacroStep { Action = "찾은 위치 클릭", UseFoundTarget = true, ImageCardAction = true },
                new MacroStep { Action = "클릭", ImageCardAction = true, DelayAfter = 0 },
                new MacroStep { Action = "딜레이", Value = 50, DelayAfter = 0, ImageTab = 1 }] };
            var expired = new PointerSlot(4) { Running = true };
            // Advance the clock past the deadline before collecting the search result.
            var deadlineTrace = new List<object>();
            bool continuedAtNextTab = false;
            foreach (int tick in new[] { 0, 101, 102, 130, 160 })
            {
                if (expired.Running) waiting.Tick(expired, tick);
                continuedAtNextTab |= waiting.Index == 3 && waiting.Phase == 3;
                deadlineTrace.Add(new { tick, expired.Status, expired.Running, expired.Sent, waiting.Index, waiting.Phase, waiting.Due });
            }
            bool timeoutContinued = continuedAtNextTab && !expired.Running && expired.Status == "매크로 완료" && expired.Sent == 0;
            var repeat = StudioWindow.CreateImageClickJob(image, "왼쪽", false);
            repeat.Steps[0].RepeatWhileVisible = true;
            repeat.Steps[1].ImageCardAction = true;
            repeat.Steps.Add(new MacroStep { Action = "키 입력", Keys = [65], UseFoundTarget = true, DelayAfter = 0, ImageCardAction = true });
            repeat.Steps.Add(new MacroStep { Action = "딜레이", DelayAfter = 0, ImageTab = 1 });
            if (!MacroPreparation.TryPrepare(repeat, null, Point.Empty, out var repeatError))
                throw new InvalidOperationException(repeatError);
            var looping = new PointerSlot(3) { Running = true };
            var repeatClock = Stopwatch.StartNew();
            bool hidden = false;
            while (looping.Running && repeatClock.ElapsedMilliseconds < 8000)
            {
                repeat.Tick(looping, repeatClock.ElapsedMilliseconds);
                if (!hidden && looping.Sent >= 2)
                {
                    Native.PostMessage(window, HideMarker, 0, 0);
                    while (Native.GetProp(window, "Scale") != 3) await Task.Delay(15,timeout.Token);
                    hidden = true;
                }
                await Task.Delay(15, timeout.Token);
            }
            repeat.CancelSearch();
            bool visibleRepeat = hidden && !looping.Running && looping.Sent == 2 && looping.Status == "매크로 완료";
            await SetScale(window, false, timeout.Token);
            bool repeatStaysInOriginalWindow = await CheckRepeatWindowIdentity(image, window, timeout.Token);
            receiver.Kill();
            await receiver.WaitForExitAsync(timeout.Token);
            var vanished = new PointerSlot(5) { Running = true };
            var unavailable = new MacroJob { Steps = [picked] };
            unavailable.Reset();
            unavailable.Resolver = Routing.Resolve;
            unavailable.Tick(vanished, 100);
            unavailable.Tick(vanished, 200);
            bool closedTargetStopped = !vanished.Running && vanished.Sent == 0;
            return new { passed = matched && independent && recordingReleasedOnStop && captureConverted && timeoutContinued && visibleRepeat && coverRecovered && repeatStaysInOriginalWindow && closedTargetStopped,
                exact=exact.Status, scaled=scaled.Status,
                scaledTimeMs=scaled.Milliseconds, fullDesktop=full.Status, fullDesktopMs=full.Milliseconds,
                warmRegionSamplesMs=samples, imageClickMs, imageClicks=two.Sent, inputClicks=three.Sent, down, up, keyReceived,
                recordingReleasedOnStop, captureConverted, timeoutContinued, deadlineTrace, visibleRepeat, visibleRepeatStatus=looping.Status, coverRecovered, repeatStaysInOriginalWindow, closedTargetStopped,
                exactReason=exact.Reason, scaledReason=scaled.Reason, status2=two.Status, status3=three.Status };
        }
        finally { if (!receiver.HasExited) receiver.Kill(); }
    }

    static async Task<bool> CheckRepeatWindowIdentity(MacroStep image, nint window, CancellationToken token)
    {
        var job = StudioWindow.CreateImageClickJob(image.Copy(), "왼쪽", false);
        job.Steps[0].RepeatWhileVisible = true;
        job.Steps[1].DelayAfter = 200;
        job.Steps.Add(new MacroStep { Action = "딜레이", DelayAfter = 0, ImageTab = 1 });
        if (!MacroPreparation.TryPrepare(job, null, Point.Empty, out _)) return false;
        var slot = new PointerSlot(4) { Running = true };
        var clock = Stopwatch.StartNew();
        bool replacementIsRecognized = false;
        nint replacement = 0;
        try
        {
            while (slot.Running && clock.ElapsedMilliseconds < 6500)
            {
                job.Tick(slot, clock.ElapsedMilliseconds);
                if (replacement == 0 && slot.Sent == 1)
                {
                    Native.PostMessage(window, CoverWithSameMarker, 0, 0);
                    while ((replacement = Native.GetProp(window, "MarkerCovered")) == 0)
                        await Task.Delay(15, token);
                    await Task.Delay(100, token);
                    var result = await DesktopRecognition.FindAsync(image, false, false, token);
                    replacementIsRecognized = result is { Status: "found", Point: [int x, int y] } &&
                        Native.WindowFromPoint(new Native.Pt(x, y)) == replacement;
                }
                await Task.Delay(15, token);
            }
            return replacementIsRecognized && !slot.Running && slot.Sent == 1 && slot.Status == "매크로 완료";
        }
        finally
        {
            job.CancelSearch();
            Native.PostMessage(window, UncoverMarker, 0, 0);
        }
    }

    static async Task<bool> CheckCoveredInput(MacroStep image, nint window, CancellationToken token)
    {
        var job = StudioWindow.CreateImageClickJob(image.Copy(), "왼쪽", false);
        job.Steps[0].DelayAfter = 150;
        job.Steps[1].DelayAfter = 0;
        if (!MacroPreparation.TryPrepare(job, null, Point.Empty, out _)) return false;
        var slot = new PointerSlot(4) { Running = true };
        var time = Stopwatch.StartNew();
        bool covered = false, sawRecovery = false, uncovered = false;
        while (slot.Running && time.ElapsedMilliseconds < 6000)
        {
            job.Tick(slot, time.ElapsedMilliseconds);
            if (!covered && job.Index == 0 && job.Phase == 3)
            {
                Native.PostMessage(window, CoverMarker, 0, 0);
                while (Native.GetProp(window, "MarkerCovered") == 0) await Task.Delay(15, token);
                covered = true;
            }
            if (covered && !uncovered && slot.Status.Contains("다시 찾는 중"))
            {
                sawRecovery = true;
                if (slot.Sent != 0) return false;
                Native.PostMessage(window, UncoverMarker, 0, 0);
                while (Native.GetProp(window, "MarkerCovered") != 0) await Task.Delay(15, token);
                uncovered = true;
            }
            await Task.Delay(15, token);
        }
        job.CancelSearch();
        return sawRecovery && uncovered && !slot.Running && slot.Sent == 1 && slot.Status == "매크로 완료";
    }

    static async Task SetScale(nint window, bool scaled, CancellationToken token)
    {
        Native.PostMessage(window, scaled ? RenderScaled : RenderExact, 0, 0);
        while (Native.GetProp(window,"Scale") != (scaled ? 2 : 1)) await Task.Delay(15, token);
        await Task.Delay(60, token);
    }
}
