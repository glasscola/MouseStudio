using System.Text.Json;
using System.Windows.Interop;
using System.Windows.Media;
using Point = System.Drawing.Point;

namespace MouseLab5;

internal static class IndependentMouseVerification
{
    internal static void RunLive(string report, string registeredProduct)
    {
        try
        {
            using var driver = IndependentMouseDriver.TryOpen(registeredProduct, out string driverStatus);
            if (driver == null)
            {
                File.WriteAllText(report, JsonSerializer.Serialize(new { passed = false, driverStatus }));
                return;
            }
            var area = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
            var firstEvents = new List<int>();
            var secondEvents = new List<int>();
            using var first = Fixture(area.Left + 20, area.Top + 50, firstEvents);
            using var second = Fixture(area.Left + 275, area.Top + 50, secondEvents);
            Label(first, "A", "2번 포인터로 클릭");
            Label(second, "B", "2번 포인터로 클릭·휠");
            var start = new Point(area.Left + 95, area.Top + 130);
            var pointer = new IndependentMouseTarget(start);
            using var overlay = new PointerOverlay(2, Palette.Colors[1]);
            overlay.Prepare();
            overlay.Place(start, false);
            overlay.Show();
            if (driver.Enable() is { } error)
            {
                File.WriteAllText(report, JsonSerializer.Serialize(new { passed = false, driverStatus = error }));
                return;
            }

            int positions = 0, buttons = 0, wheels = 0;
            bool primaryMoved = false, checkedPrimary = false;
            Native.Pt primaryOrigin = default;
            var elapsed = Stopwatch.StartNew();
            File.WriteAllText(report + ".ready", "ready");
            try
            {
                while (elapsed.Elapsed < TimeSpan.FromSeconds(60) && !primaryMoved)
                {
                    if (driver.Read(out var stroke))
                    {
                        if (stroke.X != 0 || stroke.Y != 0) positions++;
                        if ((stroke.Buttons & 0x03ff) != 0) buttons++;
                        if ((stroke.Buttons & 0x0c00) != 0) wheels++;
                        pointer.Deliver(stroke, root => root != first.Handle && root != second.Handle);
                        overlay.Place(pointer.Screen, false);
                    }
                    System.Windows.Forms.Application.DoEvents();
                    if (!checkedPrimary && firstEvents.Contains(0x202) && secondEvents.Contains(0x202) && secondEvents.Contains(0x20a))
                    {
                        checkedPrimary = true;
                        Native.GetCursorPos(out primaryOrigin);
                        Label(first, "A", "2번 입력 확인 완료");
                        Label(second, "B", "이제 1번 마우스만 움직이기");
                    }
                    if (checkedPrimary && Native.GetCursorPos(out var current))
                        primaryMoved = Math.Abs(current.X - primaryOrigin.X) + Math.Abs(current.Y - primaryOrigin.Y) >= 8;
                }
            }
            finally { pointer.Release(); }
            bool firstClick = firstEvents.Contains(0x201) && firstEvents.Contains(0x202);
            bool secondClick = secondEvents.Contains(0x201) && secondEvents.Contains(0x202);
            bool secondWheel = secondEvents.Contains(0x20a);
            File.WriteAllText(report, JsonSerializer.Serialize(new
            {
                passed = positions > 0 && firstClick && secondClick && secondWheel && primaryMoved,
                driverActive = true, positions, buttons, wheels, firstClick, secondClick, secondWheel, primaryMoved
            }));
        }
        catch (Exception error)
        {
            File.WriteAllText(report, JsonSerializer.Serialize(new { passed = false, error = error.ToString() }));
        }
    }

    static void Label(HwndSource fixture, string title, string instruction)
    {
        fixture.RootVisual = new System.Windows.Controls.TextBlock
        {
            Text = $"{title}\n{instruction}", TextWrapping = System.Windows.TextWrapping.Wrap,
            FontSize = 19, Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromRgb(31, 71, 168)),
            Padding = new System.Windows.Thickness(13)
        };
    }

    internal static void VerifyPackage(string report, string? archive)
    {
        try
        {
            byte[] bytes = archive == null ? IndependentMousePackage.ReadPackageAsync().GetAwaiter().GetResult() :
                File.ReadAllBytes(archive);
            var files = IndependentMousePackage.VerifyPackage(bytes);
            bytes[0] ^= 1;
            bool rejectsChangedFile = false;
            try { IndependentMousePackage.VerifyPackage(bytes); }
            catch (InvalidDataException) { rejectsChangedFile = true; }
            File.WriteAllText(report, JsonSerializer.Serialize(new { passed = rejectsChangedFile, rejectsChangedFile,
                installerBytes = files.Installer.Length, libraryBytes = files.Library.Length,
                driverInstalled = IndependentMousePackage.DriverFilesPresent() }));
        }
        catch (Exception error)
        {
            File.WriteAllText(report, JsonSerializer.Serialize(new { passed = false, error = error.ToString() }));
        }
    }

    internal static void Run(string report, string? registeredProduct = null)
    {
        try
        {
            var area = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
            var receivedFirst = new List<int>();
            var receivedSecond = new List<int>();
            using var first = Fixture(area.Left + 20, area.Top + 50, receivedFirst);
            using var second = Fixture(area.Left + 310, area.Top + 50, receivedSecond);
            var start = new Point(area.Left + 95, area.Top + 115);
            var pointer = new IndependentMouseTarget(start);
            using var overlay = new PointerOverlay(2, Palette.Colors[1]);
            overlay.Prepare();
            overlay.Place(start, false);
            overlay.Show();
            var focus = Native.GetForegroundWindow();
            Native.GetCursorPos(out var systemStart);
            bool firstHit = Native.WindowFromPoint(new(start.X, start.Y)) == first.Handle;
            bool secondHit = Native.WindowFromPoint(new(start.X + 290, start.Y)) == second.Handle;
            pointer.Deliver(new() { Buttons = 1 });
            pointer.Deliver(new() { X = 290 });
            overlay.Place(pointer.Screen, false);
            bool dragCrossedWindow = pointer.HoldsInputAt(first.Handle) && !pointer.HoldsInputAt(second.Handle);
            pointer.Deliver(new() { Buttons = 2 });
            pointer.Deliver(new() { Buttons = 1 });
            pointer.Release();
            pointer.Deliver(new() { Buttons = 0x400, Wheel = 120 });
            pointer.Deliver(new() { Buttons = 1 }, root => root == second.Handle);
            pointer.Deliver(new() { Buttons = 2 }, root => root == second.Handle);
            System.Windows.Forms.Application.DoEvents();
            bool receivedAcrossWindows = receivedFirst.SequenceEqual(new[] { 0x201, 0x200, 0x202 }) &&
                receivedSecond.SequenceEqual(new[] { 0x201, 0x202, 0x20a });
            second.Dispose();
            pointer.Deliver(new() { X = -290 });
            pointer.Deliver(new() { Buttons = 1 });
            pointer.Release();
            System.Windows.Forms.Application.DoEvents();
            bool worksAfterSecondCloses = receivedFirst.Skip(3).SequenceEqual(new[] { 0x200, 0x201, 0x202 });
            Native.GetCursorPos(out var systemEnd);
            bool cursorUnchanged = systemStart.X == systemEnd.X && systemStart.Y == systemEnd.Y;
            bool focusUnchanged = focus == Native.GetForegroundWindow();
            string product = registeredProduct ?? MouseDevices.List().Values.Select(IndependentMouseDriver.Product)
                .FirstOrDefault(id => id.Length > 0) ?? "";
            using var driver = IndependentMouseDriver.TryOpen(product, out string driverStatus);
            var batch = new IndependentMouseBatch();
            for (int i = 0; i < 8; i++) batch.Add(new() { X = 2, Y = 1 });
            batch.Add(new() { Buttons = 1 });
            for (int i = 0; i < 8; i++) batch.Add(new() { X = 2, Y = 1 });
            batch.Add(new() { Buttons = 2 });
            batch.Add(new() { Buttons = 0x400, Wheel = 120 });
            batch.Add(new() { X = 4 });
            batch.Add(new() { X = -4 });
            var events = batch.Strokes;
            bool batchedMovement = events.Count == 7 && events[0].X == 16 && events[0].Y == 8 &&
                events[2].X == 16 && events[2].Y == 8 && events[5].X == 4 && events[6].X == -4;
            bool buttonsKeptInOrder = events.Select(stroke => stroke.Buttons)
                .SequenceEqual(new ushort[] { 0, 1, 0, 2, 0x400, 0, 0 }) && events[4].Wheel == 120;
            var adjustable = new IndependentMouseTarget(start);
            for (int i = 0; i < 3; i++) adjustable.Deliver(new() { X = 1, Y = -1 }, speedPercent: 25);
            bool fractionsPreserved = adjustable.Screen == start;
            adjustable.Deliver(new() { X = 1, Y = -1 }, speedPercent: 25);
            fractionsPreserved &= adjustable.Screen == new Point(start.X + 1, start.Y - 1);
            adjustable.Deliver(new() { X = 3, Y = 2 }, speedPercent: 300);
            bool speedChangesDistance = adjustable.Screen == new Point(start.X + 10, start.Y + 5);
            System.Windows.Forms.Application.DoEvents();
            int countBefore = receivedFirst.Count;
            adjustable.Deliver(new() { Buttons = 1 }, speedPercent: 300);
            adjustable.Deliver(new() { Buttons = 2 }, speedPercent: 300);
            adjustable.Deliver(new() { Buttons = 0x400, Wheel = 120 }, speedPercent: 300);
            System.Windows.Forms.Application.DoEvents();
            bool actionsAtCustomSpeed = receivedFirst.Skip(countBefore).SequenceEqual(new[] { 0x201, 0x202, 0x20a });
            bool passed = firstHit && secondHit && dragCrossedWindow && receivedAcrossWindows &&
                worksAfterSecondCloses && cursorUnchanged && focusUnchanged && batchedMovement && buttonsKeptInOrder &&
                fractionsPreserved && speedChangesDistance && actionsAtCustomSpeed;
            File.WriteAllText(report, JsonSerializer.Serialize(new
                { passed, firstHit, secondHit, dragCrossedWindow, receivedAcrossWindows, worksAfterSecondCloses,
                    cursorUnchanged, focusUnchanged, batchedMovement, buttonsKeptInOrder, receivedFirst, receivedSecond,
                    fractionsPreserved, speedChangesDistance, actionsAtCustomSpeed, driverAvailable = driver != null, driverStatus }));
        }
        catch (Exception error)
        {
            File.WriteAllText(report, JsonSerializer.Serialize(new { passed = false, error = error.ToString() }));
        }
    }

    static HwndSource Fixture(int x, int y, List<int> received)
    {
        var receiver = new HwndSource(new HwndSourceParameters("MouseStudio input fixture")
            { PositionX = x, PositionY = y, Width = 240, Height = 165, ExtendedWindowStyle = 0x08000008 });
        Native.ShowWindow(receiver.Handle, 4);
        if (!Native.IsWindowVisible(receiver.Handle)) Native.ShowWindow(receiver.Handle, 4);
        receiver.AddHook((nint window, int message, nint wparam, nint lparam, ref bool handled) =>
        {
            if (message is >= 0x200 and <= 0x20e) received.Add(message);
            return 0;
        });
        return receiver;
    }
}
