using System.Threading.Tasks;

namespace MouseLab5;

internal sealed partial class MacroJob
{
    const int VisibleAbsenceMs = 750;
    const int MaxRecognitionFailures = 5;
    MacroStep? desktopTarget;
    nint desktopRoot;
    int desktopConditionIndex = -1;
    bool retryingFoundInput;
    bool skipMissingImageInput;
    CancellationTokenSource? desktopCancellation;
    Task<DesktopRecognition.Result>? desktopSearch;
    int recognitionFailures, desktopBudget = 1;

    void ResetDesktopTarget()
    {
        desktopTarget = null;
        desktopRoot = 0;
        desktopConditionIndex = -1;
        retryingFoundInput = false;
        recognitionFailures = 0;
        desktopBudget = 1;
    }

    void CancelDesktopSearch()
    {
        desktopCancellation?.Cancel();
        desktopCancellation?.Dispose();
        desktopCancellation = null;
        if (desktopSearch != null)
            _ = desktopSearch.ContinueWith(task => { _ = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        desktopSearch = null;
    }

    void StartDesktopWatch(PointerSlot slot, MacroStep step, long now)
    {
        if (checkingVisibleRepeat) { recognitionFailures = 0; desktopBudget = 1; }
        else ResetDesktopTarget();
        desktopConditionIndex = Index;
        skipMissingImageInput = false;
        searchUntil = now + Math.Max(100, step.Value);
        Phase = 4;
        slot.Status = checkingVisibleRepeat ? "이미지가 계속 보이는지 확인 중" : "이미지 대기 중";
        WatchDesktop(slot, step, now);
    }

    bool ResolveDesktopInput(PointerSlot slot, long now)
    {
        if (DesktopRecognition.Selecting) { Due = now + 40; return false; }
        if (desktopTarget == null || desktopConditionIndex < 0)
        {
            Fail(slot, "앞 단계의 이미지 검색 결과가 없습니다");
            return false;
        }
        if (Routing.Resolve(slot, desktopTarget) && slot.Target == (nint)desktopTarget.TargetHandle &&
            !Native.IsIconic(desktopRoot) && Native.WindowFromPoint(new Native.Pt(slot.Screen.X, slot.Screen.Y)) == slot.Target)
            return true;

        retryingFoundInput = true;
        imageMissingSince = -1;
        recognitionFailures = 0;
        desktopBudget = 1;
        var condition = Steps[desktopConditionIndex];
        searchUntil = now + Math.Max(100, condition.Value);
        Phase = 4;
        Due = now;
        slot.Status = "이미지가 가려졌거나 움직여 다시 찾는 중";
        return false;
    }

    int EndOfImageCard(int start)
    {
        int end = start + 1;
        while (end < Steps.Count && Steps[end].ImageTab == Steps[start].ImageTab && !IsImage(Steps[end])) end++;
        return end;
    }

    bool HasCardActions(int start, int end)
    {
        for (int i = start + 1; i < end; i++)
            if (Steps[i].ImageCardAction) return true;
        return false;
    }

    void LeaveDesktopCard(PointerSlot slot, MacroStep condition, int nextIndex, long now)
    {
        ResetDesktopTarget();
        Release(slot);
        skipMissingImageInput = true;
        repeatingCard = -1;
        checkingVisibleRepeat = false;
        imageMissingSince = -1;
        Index = nextIndex;
        actionIteration = 0;
        Phase = 0;
        Due = now + Math.Max(0, condition.DelayAfter);
        slot.Status = "이미지 없음 · 다음 단계로 이동";
    }

    void WatchDesktop(PointerSlot slot, MacroStep step, long now)
    {
        bool leavingWhenAbsent = checkingVisibleRepeat || retryingFoundInput && step.RepeatWhileVisible;
        if (!leavingWhenAbsent && !step.WaitWithoutLimit && now >= searchUntil)
        {
            CancelDesktopSearch();
            if (!step.SkipOnTimeout) { Fail(slot, "이미지 대기 시간 초과"); return; }
            int end = EndOfImageCard(desktopConditionIndex);
            if (retryingFoundInput || HasCardActions(desktopConditionIndex, end))
                LeaveDesktopCard(slot, step, end, now);
            else if (step.SkipNextOnTimeout)
                LeaveDesktopCard(slot, step, Math.Min(Steps.Count, Index + 2), now);
            else
            {
                skipMissingImageInput = true;
                After(now);
            }
            return;
        }
        if (DesktopRecognition.Selecting) { CancelDesktopSearch(); Due = now + 50; return; }
        if (desktopSearch == null)
        {
            desktopCancellation = new();
            bool wait = step.Action == "이미지 기다리기" && !checkingVisibleRepeat && !retryingFoundInput &&
                (!step.RearmOnDisappearance || !consumedImages.Contains(step));
            var token = desktopCancellation.Token;
            bool continuous = Repeat == 0;
            int budget = desktopBudget;
            desktopSearch = Task.Run(() => DesktopRecognition.FindAsync(step, quick: false, preview: false, token,
                wait, continuous, budget, background: true), token);
        }
        if (!desktopSearch.IsCompleted) { Due = now + 12; return; }
        try
        {
            var result = desktopSearch.GetAwaiter().GetResult();
            CancelDesktopSearch();
            recognitionFailures = 0;
            desktopBudget = result.Status == "incomplete" ? Math.Min(8, desktopBudget * 2) : 1;
            if (result.Status == "ambiguous")
            {
                imageMissingSince = -1;
                slot.Status = "비슷한 이미지가 여러 곳에 있습니다";
                Due = now + 100;
                return;
            }
            if (result.Status is not ("found" or "not_found"))
            {
                slot.Status = "화면에서 이미지 찾는 중";
                Due = now + 35;
                return;
            }
            bool found = result.Status == "found" && result.Point is [_, _];
            if (!found && leavingWhenAbsent)
            {
                if (imageMissingSince < 0) imageMissingSince = now;
                if (now - imageMissingSince >= VisibleAbsenceMs)
                    LeaveDesktopCard(slot, step, EndOfImageCard(desktopConditionIndex), now);
                else Due = now + 60;
                return;
            }

            if (step.Action == "이미지 사라짐" && !found) { After(now); return; }
            if (!retryingFoundInput && !checkingVisibleRepeat && !step.RepeatWhileVisible &&
                step.RearmOnDisappearance && consumedImages.Contains(step))
            {
                if (!found) consumedImages.Remove(step);
                slot.Status = found ? "이미지가 사라지길 기다리는 중" : "이미지 대기 중";
            }
            else if (step.Action == "이미지 기다리기" && found && result.Point is [int x, int y])
            {
                var target = new MacroStep();
                if (!Routing.Capture(target, x, y))
                {
                    Due = now + 100;
                    return;
                }
                var root = Native.GetAncestor((nint)target.TargetHandle, 2);
                if ((retryingFoundInput || checkingVisibleRepeat) && desktopTarget is { } original &&
                    (root != desktopRoot || target.TargetPid != original.TargetPid || target.TargetStart != original.TargetStart))
                {
                    if (leavingWhenAbsent)
                    {
                        if (imageMissingSince < 0) imageMissingSince = now;
                        if (now - imageMissingSince >= VisibleAbsenceMs)
                        {
                            LeaveDesktopCard(slot, step, EndOfImageCard(desktopConditionIndex), now);
                            return;
                        }
                    }
                    slot.Status = "처음 찾은 창에서 이미지가 다시 보이길 대기 중";
                    Due = now + 100;
                    return;
                }
                if (Protected?.Invoke((nint)target.TargetHandle) == true) { Fail(slot, "보호 중인 창에서 이미지를 찾았습니다"); return; }
                desktopRoot = root;
                desktopTarget = target;
                imageMissingSince = -1;
                consumedImages.Add(step);
                slot.Screen = new(x, y);
                slot.Status = $"이미지 발견 · {result.Milliseconds:0}ms";
                if (retryingFoundInput)
                {
                    retryingFoundInput = false;
                    Phase = 1;
                    Due = now;
                    return;
                }
                checkingVisibleRepeat = false;
                if (step.RepeatWhileVisible)
                {
                    int end = EndOfImageCard(Index);
                    if (end > Index + 1) { repeatingCard = Index; repeatingCardEnd = end; }
                }
                After(now);
                return;
            }
            Due = now + 45;
        }
        catch (DesktopRecognition.UnavailableException) when (++recognitionFailures <= MaxRecognitionFailures)
        {
            CancelDesktopSearch();
            slot.Status = $"이미지 인식 다시 연결 중 · {recognitionFailures}/{MaxRecognitionFailures}";
            Due = now + Math.Min(2000, 250 * recognitionFailures);
        }
        catch (Exception ex) { Fail(slot, "화면 인식 · " + ex.Message); }
    }
}
