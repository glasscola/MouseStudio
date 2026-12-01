using System.Drawing;
using System.Threading;
using System.Threading.Tasks;

namespace MouseLab5;

internal sealed partial class MacroJob
{
    internal Func<nint, bool>? Protected;
    internal Func<nint, bool>? WaitForInput;
    internal bool HoldsInputAt(nint root) => root != 0 &&
        (Held && Native.GetAncestor(heldWindow, 2) == root ||
         recordedHeld.Values.Any(input => Native.GetAncestor(input.Window, 2) == root));
    Task<Point?>? search;
    CancellationTokenSource? cancellation;
    long searchUntil, cycleStarted;
    int windowCaptureFailures;
    nint imageWindow;
    Point imagePoint;
    readonly HashSet<MacroStep> consumedImages = [];

    internal void CancelSearch()
    {
        CancelDesktopSearch();
        cancellation?.Cancel();
        cancellation?.Dispose();
        cancellation = null;
        if (search != null)
            _ = search.ContinueWith(task => { _ = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        search = null;
    }

    internal static bool IsImage(MacroStep step) => step.Action is "이미지 기다리기" or "이미지 사라짐";

    bool HandleSpecial(PointerSlot slot, MacroStep step, long now)
    {
        if (Protected?.Invoke(slot.Target) == true)
        {
            Fail(slot, "보호한 창에는 자동 입력을 보낼 수 없습니다");
            return true;
        }
        if (IsImage(step))
        {
            ResetDesktopTarget();
            imageWindow = 0;
            skipMissingImageInput = false;
            windowCaptureFailures = 0;
            searchUntil = now + Math.Max(100, step.Value);
            Phase = 4;
            Watch(slot, step, now);
            return true;
        }
        ReleaseRecordedOutside(slot.Target);
        if (WaitForInput?.Invoke(slot.Target) == true)
        {
            slot.Status = "같은 창의 입력 대기";
            Due = now + 30;
            return true;
        }
        if (!string.IsNullOrEmpty(step.RecordedKind))
        {
            slot.UpdateScreen();
            if (SendRecorded(slot, step)) After(now);
            else Fail(slot, "녹화한 입력을 전달하지 못했습니다");
            return true;
        }
        if (step.Action is "키 입력" or "문자 입력")
        {
            if (!SendKeys(slot, step)) Fail(slot, "키보드 입력 전달 실패");
            else if (Held) { Phase = 2; Due = now + step.Value; }
            else After(now);
            return true;
        }
        if (step.Action == "찾은 위치 클릭" && !step.UseFoundTarget)
        {
            if (imageWindow == 0 || imageWindow != slot.Target)
            {
                Fail(slot, "최근 이미지 검색 결과가 없습니다");
                return true;
            }
            slot.Client = imagePoint;
        }
        slot.Status = "실행 중";
        return false;
    }

    void Watch(PointerSlot slot, MacroStep step, long now)
    {
        if (!slot.Valid() || Protected?.Invoke(slot.Target) == true)
        {
            Fail(slot, "이미지 대상 창을 사용할 수 없습니다");
            return;
        }
        if (!step.WaitWithoutLimit && now >= searchUntil)
        {
            CancelSearch();
            if (step.SkipOnTimeout)
            {
                skipMissingImageInput = true;
                int end = EndOfImageCard(Index);
                if (HasCardActions(Index, end))
                    LeaveDesktopCard(slot, step, end, now);
                else if (step.SkipNextOnTimeout)
                    LeaveDesktopCard(slot, step, Math.Min(Steps.Count, Index + 2), now);
                else After(now);
            }
            else Fail(slot, "이미지 대기 시간 초과");
            return;
        }
        if (search == null)
        {
            cancellation = new();
            search = ImageSearch.SearchAsync(slot.Target,
                new Rectangle(step.RegionX, step.RegionY, step.RegionWidth, step.RegionHeight),
                step.Template, step.Threshold, cancellation.Token);
            slot.Status = "이미지 대기 중";
        }
        if (!search.IsCompleted) { Due = now + 40; return; }
        try
        {
            var point = search.GetAwaiter().GetResult();
            CancelSearch();
            windowCaptureFailures = 0;
            if (step.Action == "이미지 기다리기" && step.RearmOnDisappearance && consumedImages.Contains(step))
            {
                if (!point.HasValue) consumedImages.Remove(step);
                slot.Status = point.HasValue ? "이미지가 사라지길 대기 중" : "이미지 대기 중";
                Due = now + 250;
                return;
            }
            if (step.Action == "이미지 사라짐" ? !point.HasValue : point.HasValue)
            {
                imageWindow = point.HasValue ? slot.Target : 0;
                if (point.HasValue)
                {
                    consumedImages.Add(step);
                    imagePoint = point.Value;
                    slot.Client = imagePoint;
                    slot.UpdateScreen();
                }
                slot.Status = "실행 중";
                After(now);
                return;
            }
            Due = now + 250;
        }
        catch (WindowCapture.UnavailableException) when (++windowCaptureFailures <= 5)
        {
            CancelSearch();
            slot.Status = "대상 화면 다시 읽는 중";
            Due = now + Math.Min(1500, 250 * windowCaptureFailures);
        }
        catch (InvalidOperationException exception) { Fail(slot, exception.Message); }
        catch (Exception) { Fail(slot, "이미지를 읽을 수 없습니다"); }
    }

}
