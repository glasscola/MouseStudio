using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Point = System.Drawing.Point;

namespace MouseLab5;

public partial class StudioWindow
{
    sealed record IndependentSession(int Number, string DeviceKey, IndependentMouseTarget Target, CancellationTokenSource Stop)
    {
        internal volatile bool Routed;
        internal volatile bool ReceivedInput;
    }
    IndependentSession? independentMouse;
    Task<string?>? independentWorker;
    readonly Dictionary<int, string> independentMessages = [];
    bool installingIndependentDriver, independentRestartRequired;
    bool? independentPackagePresent;

    bool IndependentPackagePresent => independentPackagePresent ??=
        File.Exists(IndependentMousePackage.LibraryPath) && IndependentMousePackage.DriverFilesPresent();

    void StartIndependentDriverInstall(object sender, RoutedEventArgs e) => PromptIndependentInstallation();

    void PromptIndependentInstallation()
    {
        if (installingIndependentDriver || independentMouse != null) return;
        if (recording || Enumerable.Range(1, 5).Any(Busy))
        {
            Notify("매크로와 녹화를 멈춘 뒤 드라이버를 설치하세요", true);
            return;
        }
        if (independentRestartRequired)
        {
            AskStudio("Windows 다시 시작 필요", "재시작한 뒤 등록된 마우스에서 독립 조종을 다시 켜세요.");
            return;
        }
        var details = new System.Windows.Controls.TextBlock
        {
            Text = "이 기능은 Interception 입력 드라이버가 필요합니다. 앱에서 공식 설치 파일을 준비하고 Windows 관리자 승인을 요청합니다. 시스템의 마우스·키보드 입력에 적용되며 재시작이 필요할 수 있습니다.",
            TextWrapping = TextWrapping.Wrap
        };
        if (Form("독립 조종 드라이버 필요", details, () => true, applyLabel: "드라이버 설치").ShowDialog() == true)
            InstallIndependentDriver();
    }

    async void InstallIndependentDriver()
    {
        installingIndependentDriver = true;
        RefreshDevicePanel();
        try
        {
            Notify("독립 조종 드라이버 준비 중");
            bool wasInstalled = IndependentMousePackage.DriverFilesPresent();
            bool installed = await IndependentMousePackage.InstallAsync();
            if (closed) return;
            independentPackagePresent = null;
            independentRestartRequired = installed && !wasInstalled;
            Notify(independentRestartRequired ? "드라이버 설치됨 · Windows 다시 시작 필요" :
                installed ? "드라이버 구성 완료 · 독립 조종을 다시 켜세요" : "Windows에서 드라이버 설치를 확인하지 못했습니다", !installed);
        }
        catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode == 1223)
        {
            if (!closed) Notify("드라이버 설치 취소", true);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or
            System.ComponentModel.Win32Exception or System.Net.Http.HttpRequestException or OperationCanceledException)
        {
            if (!closed) Notify("드라이버 설치 실패 · " + error.Message, true);
        }
        finally
        {
            installingIndependentDriver = false;
            if (!closed) RefreshDevicePanel();
        }
    }

    Point? IndependentPosition(int number) =>
        independentMouse is { Routed: true } session && session.Number == number && !session.Stop.IsCancellationRequested
            ? session.Target.Screen : null;

    void StopIndependentMouse() => independentMouse?.Stop.Cancel();

    string? IndependentStatus(int number)
    {
        if (independentMouse is { } session && session.Number == number)
            return session.Stop.IsCancellationRequested ? "독립 조종 종료 중" : !session.Routed ? "드라이버 연결 중" :
                session.ReceivedInput ? "독립 조종 중" : $"{number}번에 등록한 마우스를 움직여 주세요";
        return independentMessages.GetValueOrDefault(number);
    }

    void CloseIndependentMouse()
    {
        StopIndependentMouse();
        try { independentWorker?.Wait(200); }
        catch (AggregateException) { }
    }

    async void ToggleIndependentMouse(object sender, RoutedEventArgs e)
    {
        if (installingIndependentDriver) return;
        if (independentMouse is { } active)
        {
            if (active.Number == workspaceNumber) StopIndependentMouse();
            else Notify($"{active.Number}번 독립 조종을 먼저 끄세요", true);
            return;
        }
        int number = workspaceNumber;
        if (Busy(number) || recording)
        {
            SetIndependentMessage(number, "해당 번호의 매크로와 녹화를 멈춘 뒤 독립 조종을 켜세요");
            return;
        }
        if (DeviceKey(number) is not { } key || !connectedMouseKeys.Contains(key))
        {
            SetIndependentMessage(number, "등록한 마우스 연결을 확인하세요");
            return;
        }
        if (selected == number && !Enumerable.Range(1, 5).Any(id => id != number && !Busy(id)))
        {
            SetIndependentMessage(number, "기본 포인터에 사용할 다른 번호의 매크로를 먼저 멈춰 주세요");
            return;
        }
        string product = IndependentMouseDriver.Product(key);
        if (product.Length == 0 || connectedMouseKeys.Count(item => IndependentMouseDriver.Product(item) == product) != 1)
        {
            AskStudio("마우스를 구분할 수 없음", "이 모드는 Windows에서 제품 ID가 하나로 구분되는 USB 마우스를 지원합니다.");
            return;
        }
        var driver = IndependentMouseDriver.TryOpen(product, out string error);
        if (driver == null)
        {
            if (!IndependentPackagePresent || independentRestartRequired) PromptIndependentInstallation();
            else AskStudio("독립 조종을 시작하지 못했습니다", error);
            return;
        }
        if (closed || !connectedMouseKeys.Contains(key))
        {
            driver.Dispose();
            return;
        }
        var target = new IndependentMouseTarget(bank.Positions[number - 1]);
        bool InputBlocked(nint root) => IsProtected(root) || jobs.Values.Any(job => job.HoldsInputAt(root));
        using var stop = new CancellationTokenSource();
        var session = new IndependentSession(number, key, target, stop);
        independentMessages.Remove(number);
        independentMouse = session;
        RefreshWorkspaceStatus();
        try
        {
            independentWorker = Task.Run(() =>
            {
                using (driver)
                {
                    if (stop.IsCancellationRequested) return null;
                    try
                    {
                        if (driver.Enable() is { } activationError) return activationError;
                        bool ready = false;
                        Dispatcher.Invoke(() =>
                        {
                            if (selected == number)
                            {
                                int fallback = Enumerable.Range(1, 5).FirstOrDefault(id => id != number && !Busy(id));
                                if (fallback == 0) return;
                                SelectPointer(fallback, false);
                            }
                            ready = true;
                            session.Routed = true;
                            RefreshWorkspaceStatus();
                        }, DispatcherPriority.Input, stop.Token);
                        if (!ready) return "기본 포인터에 사용할 빈 번호가 없습니다";
                        var inputWait = Stopwatch.StartNew();
                        var batch = new IndependentMouseBatch();
                        while (!stop.IsCancellationRequested)
                        {
                            if (driver.Read(out var stroke))
                            {
                                batch.Clear();
                                batch.Add(stroke);
                                // Buttons and wheel events bypass the movement collection interval.
                                long started = Stopwatch.GetTimestamp();
                                for (int count = 1; stroke.Buttons == 0 && count < 128 && !stop.IsCancellationRequested; count++)
                                {
                                    int remaining = 8 - (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                                    if (remaining <= 0 || !driver.Read(out stroke, (uint)remaining)) break;
                                    batch.Add(stroke);
                                }
                                if (batch.Strokes.Count > 0)
                                {
                                    session.ReceivedInput = true;
                                    Dispatcher.Invoke(() =>
                                    {
                                        int speed = PointerSpeed(number);
                                        foreach (var entry in batch.Strokes) target.Deliver(entry, InputBlocked, speed);
                                        bank.Positions[number - 1] = target.Screen;
                                        pointers[number - 1].Place(target.Screen, false);
                                    }, DispatcherPriority.Input, stop.Token);
                                }
                            }
                            if (!session.ReceivedInput && inputWait.ElapsedMilliseconds >= 8000)
                                return $"8초 동안 {number}번 마우스 입력이 없어 독립 조종이 꺼졌습니다. 등록한 마우스를 확인하세요";
                        }
                        return null;
                    }
                    catch (OperationCanceledException) when (stop.IsCancellationRequested)
                    {
                        return null;
                    }
                    finally
                    {
                        session.Routed = false;
                        target.Release();
                    }
                }
            });
            var failure = await independentWorker;
            if (!closed && failure != null) SetIndependentMessage(number, failure);
        }
        catch (Exception errorDuringControl)
        {
            Program.WriteFailureLog(errorDuringControl);
            if (!closed) SetIndependentMessage(number, $"{number}번 독립 조종을 계속할 수 없습니다");
        }
        finally
        {
            independentMouse = null;
            independentWorker = null;
            if (!closed) RefreshWorkspaceStatus();
        }
    }

    void SetIndependentMessage(int number, string message)
    {
        independentMessages[number] = message;
        Notify(message, true);
        RefreshWorkspaceStatus();
    }
}
