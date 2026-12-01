using System.Drawing;
using System.Text.Json;
using System.Threading.Tasks;

namespace MouseLab5;

internal static class RepeatVerification
{
    internal static void Run(string path)
    {
        try { File.WriteAllText(path, JsonSerializer.Serialize(Check().GetAwaiter().GetResult())); }
        catch (Exception error) { File.WriteAllText(path, JsonSerializer.Serialize(new { passed = false, error = error.ToString() })); }
    }

    static async Task<object> Check()
    {
        string id = Guid.NewGuid().ToString("N");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("--receiver");
        start.ArgumentList.Add(id);
        using var receiver = Process.Start(start)!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        try
        {
            nint window;
            while ((window = Native.FindWindow(null, "MouseStudio.Check." + id)) == 0)
                await Task.Delay(20, deadline.Token);

            int[] cycle = [10,20,20,30,20,20,30,20,20,30,40];
            int[] expected = [..cycle, ..cycle];
            var finite = await Execute(2, expected, 0);
            var infinite = await Execute(0, expected, expected.Length);

            async Task<(bool Passed, int Clicks, long Cycles, bool PauseHeld)> Execute(int repeat, int[] trace, int baseline)
            {
                var job = new MacroJob { Repeat = repeat, Interval = 120 };
                foreach (int x in new[] { 10, 20, 30, 40 })
                {
                    var action = new MacroStep { DelayBefore = 10, DelayAfter = 10, ActionRepeat = x == 20 ? 2 : 1 };
                    if (!Routing.CaptureClient(action, window, x, 30)) throw new InvalidOperationException("Receiver unavailable");
                    job.Steps.Add(action);
                }
                if (!StudioWindow.SetRepeatRange(job.Steps, 1, 2, 3, out string error) ||
                    !MacroPreparation.TryPrepare(job, null, Point.Empty, out error))
                    throw new InvalidOperationException(error);

                var slot = new PointerSlot(2) { Running = true };
                var clock = Stopwatch.StartNew();
                job.Reset();
                bool green = false;
                while (slot.Running)
                {
                    job.Tick(slot, clock.ElapsedMilliseconds);
                    if (slot.Sent == 4 && !green)
                    {
                        job.Pause(slot, clock.ElapsedMilliseconds);
                        await Task.Delay(150, deadline.Token);
                        green = job.Index == 2 && slot.Sent == 4;
                        job.Resume(clock.ElapsedMilliseconds);
                    }
                    if (repeat == 0 && slot.Sent >= trace.Length) break;
                    await Task.Delay(4, deadline.Token);
                }
                bool status = repeat == 0 ? slot.Running && job.Completed >= 1 : !slot.Running && job.Completed == 2 && slot.Status == "매크로 완료";
                slot.Running = false;
                job.CancelSearch();
                job.Release(slot);
                await Task.Delay(75, deadline.Token);
                int down = (int)Native.GetProp(window,"Down"), up = (int)Native.GetProp(window,"Up");
                int[] actual = Enumerable.Range(baseline, trace.Length).Select(i=>(int)Native.GetProp(window,"RepeatTrace"+i)).ToArray();
                return (status && green && down == up && down == baseline+trace.Length && trace.SequenceEqual(actual),
                    down-baseline, job.Completed, green);
            }

            var ranges = new List<MacroStep> { new(), new(), new(), new() };
            StudioWindow.SetRepeatRange(ranges, 0, 2, 5, out _);
            string original = ranges[0].RepeatGroupId!;
            bool resize = StudioWindow.SetRepeatRange(ranges, 1, 2, 3, out _, original) &&
                ranges[0].RepeatGroupId == null && ranges[1].RepeatGroupCount == 3 && ranges[2].RepeatGroupId == ranges[1].RepeatGroupId;
            var broken = ranges.Select(step => step.Copy()).ToList();
            broken[2].RepeatGroupCount++;
            bool mismatched = !MacroPreparation.ExpandGroups(new() { Steps = broken }, out _);
            broken = ranges.Select(step => step.Copy()).ToList();
            broken[3].RepeatGroupId = broken[1].RepeatGroupId;
            broken[3].RepeatGroupCount = broken[1].RepeatGroupCount;
            broken[2].RepeatGroupId = null;
            bool disconnected = !MacroPreparation.ExpandGroups(new() { Steps = broken }, out _);
            StudioWindow.SetRepeatRange(ranges, 0, 2, 10000, out _);
            bool oversized = !MacroPreparation.ExpandGroups(new() { Steps = ranges }, out _, validateOnly:true);
            var timing = new MacroJob { Repeat = 2, Interval = 100,
                Steps = [new() { Action = "딜레이", Value = 20, DelayAfter = 0 }] };
            var timedSlot = new PointerSlot(3) { Running = true };
            timing.Tick(timedSlot, 0);
            timing.Tick(timedSlot, 20);
            timing.Pause(timedSlot, 35);
            timing.Resume(235);
            timing.Tick(timedSlot, 299);
            bool interval = timing.Completed == 1 && timing.Due == 300;
            timing.Tick(timedSlot, 300);
            timing.Tick(timedSlot, 320);
            interval &= !timedSlot.Running && timing.Completed == 2;
            return new { passed = finite.Passed && infinite.Passed && resize && mismatched && disconnected && oversized && interval,
                finite = new { finite.Passed, finite.Clicks, finite.Cycles, finite.PauseHeld },
                infinite = new { infinite.Passed, infinite.Clicks, infinite.Cycles, infinite.PauseHeld },
                expectedPerCycle = cycle, interval, resize, mismatched, disconnected, oversized };
        }
        finally { if (!receiver.HasExited) receiver.Kill(); }
    }
}
