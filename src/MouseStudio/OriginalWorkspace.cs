using System.Windows;

namespace MouseLab5;

public partial class StudioWindow
{
    readonly Dictionary<(int Number, string Kind), OriginalSession> originalSessions = [];
    readonly Dictionary<(int Number, string Kind), string> originalFailures = [];

    string? OriginalSelection(int id) => presetStore.OriginalSelections[id - 1];

    string OriginalStorage(int id, string kind) =>
        Path.Combine(SettingsDirectory, "번호별 원본 작업", id.ToString(), kind);

    bool HasSavedOriginalWork(int id, string kind)
    {
        var storage = OriginalStorage(id, kind);
        if (kind == OriginalSession.Auto)
            return File.Exists(Path.Combine(storage, "library.json")) ||
                File.Exists(Path.Combine(storage, "library.json.bak"));
        return File.Exists(Path.Combine(storage, "작업.imacro.json")) ||
            File.Exists(Path.Combine(storage, "project-path.txt"));
    }

    bool OriginalBusy(int id) =>
        originalSessions.Any(entry => entry.Key.Number == id && entry.Value.Running && !entry.Value.Exited);

    void OpenOriginal(int id, string kind, string action)
    {
        if (Busy(id) && OriginalSelection(id) != kind)
        {
            Notify($"{id}번 실행을 멈춘 뒤 다른 매크로를 선택해 주세요", true);
            return;
        }
        try
        {
            var key = (id, kind);
            originalFailures.Remove(key);
            if (!originalSessions.TryGetValue(key, out var session) || session.Exited)
            {
                originalSessions.Remove(key);
                session?.Dispose();
                var storage = OriginalStorage(id, kind);
                session = OriginalSession.Launch(kind, id, storage);
                originalSessions[key] = session;
            }
            if (!session.Request(action))
                throw new InvalidOperationException(session.ExitFailure ?? "원본 편집기가 먼저 닫혔습니다.");
            if (action is "capture" or "record" or "run") WindowState = WindowState.Minimized;
            if (OriginalSelection(id) != kind)
            {
                string? previous = OriginalSelection(id);
                presetStore.OriginalSelections[id - 1] = kind;
                if (!SavePresetStore()) presetStore.OriginalSelections[id - 1] = previous;
            }
            workspaceNumber = id;
            RenderWorkspace();
        }
        catch (Exception ex) { Notify("원본 실행 · " + ex.Message, true); }
    }

    static string OriginalTitle(string kind) => kind == OriginalSession.Image ? "Image Macro" : "오토 매크로";

    void PauseOriginal(int id, string kind)
    {
        if (!originalSessions.TryGetValue((id, kind), out var live) || !live.Running || live.Exited) return;
        try { live.Request("pause"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Notify(ex.Message, true); }
    }

    void CloseOriginalSessions()
    {
        foreach (var session in originalSessions.Values)
        {
            try
            {
                if (session.Exited) continue;
                session.Request("stop");
                session.Request("close");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            finally { session.Dispose(); }
        }
        originalSessions.Clear();
    }

    string OriginalStatus(int id, string kind) =>
        originalSessions.TryGetValue((id, kind), out var session) && !session.Exited ? session.State :
        originalFailures.GetValueOrDefault((id, kind), "원본 작업");

    void PollOriginalSessions()
    {
        foreach (var (key, session) in originalSessions.ToArray())
        {
            if (!session.Exited) { session.Poll(); continue; }
            if (session.ExitFailure is { } failure)
            {
                originalFailures[key] = failure;
                Notify($"{key.Number}번 · {failure}", true);
            }
            session.Dispose();
            originalSessions.Remove(key);
        }
    }

    void RequestOriginalStop(int id)
    {
        foreach (var pair in originalSessions)
        {
            if (pair.Key.Number != id || pair.Value.Exited) continue;
            try { pair.Value.Request("stop"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Notify(ex.Message, true); }
        }
    }

    void RequestOriginalToggle(int id, string kind)
    {
        if (OriginalBusy(id)) { RequestOriginalStop(id); return; }
        if (originalSessions.TryGetValue((id, kind), out var live) && !live.Exited && !live.Ready)
        {
            Notify($"{id}번 원본 편집기에서 작업을 먼저 만들어 주세요", true);
            return;
        }
        OpenOriginal(id, kind, "run");
    }
}
