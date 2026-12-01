using System.Text.Json;
using System.Threading.Tasks;

namespace MouseLab5;

internal static class OriginalBridgeVerification
{
    internal static void Run(string path)
    {
        try
        {
            var report = Test(Path.GetDirectoryName(Path.GetFullPath(path))!).GetAwaiter().GetResult();
            File.WriteAllText(path, JsonSerializer.Serialize(report));
        }
        catch (Exception ex)
        {
            File.WriteAllText(path, JsonSerializer.Serialize(new { passed = false, error = ex.ToString() }));
        }
    }

    static async Task<object> Test(string workspace)
    {
        string work = Path.Combine(workspace, "original-check-" + Guid.NewGuid().ToString("N"));
        string imageHome = Path.Combine(work, "image");
        string autoHome = Path.Combine(work, "click");
        Directory.CreateDirectory(imageHome);
        Directory.CreateDirectory(autoHome);
        File.WriteAllText(Path.Combine(imageHome, "작업.imacro.json"), """
            {"format":"ImageMacro","version":1,"images":{},"steps":[{"id":"wait","kind":"delay","seconds":15}]}
            """);
        File.WriteAllText(Path.Combine(autoHome, "library.json"), """
            {"SelectedMacro":"wait","Emergency":"Ctrl+Alt+Esc","Macros":[{"Id":"wait","Name":"통합 검증 대기",
            "Input":"Both","Keys":["","","",""],"Repeats":1,"Speed":1,"Process":"","Schedule":"",
            "Steps":[{"Kind":"Wait","Delay":15000,"Timeout":5000,"Value":""}]}]}
            """);
        using var image = OriginalSession.Launch(OriginalSession.Image, 2, imageHome);
        using var auto = OriginalSession.Launch(OriginalSession.Auto, 3, autoHome);
        try
        {
            await Until(image, s => s.Ready, "Image Macro original project");
            await Until(auto, s => s.Ready, "Auto Macro original profile");
            image.Request("run");
            await Until(image, s => s.Running && s.State == "실행 중", "Image Macro run");
            auto.Request("run");
            await Until(auto, s => !s.Running && s.State.Contains("다른 번호"), "second original refused overlapping input");
            image.Request("pause");
            await Until(image, s => s.State == "일시정지", "Image Macro pause");
            image.Request("stop");
            await Until(image, s => !s.Running, "Image Macro stop");
            auto.Request("run");
            await Until(auto, s => s.Running && s.State == "실행 중", "Auto Macro run");
            auto.Request("pause");
            await Until(auto, s => s.State == "일시정지", "Auto Macro pause");
            auto.Request("stop");
            await Until(auto, s => !s.Running, "Auto Macro stop");
            const int fastRestarts = 12;
            for (int index = 0; index < fastRestarts; index++)
            {
                var session = index % 2 == 0 ? image : auto;
                session.Request("run");
                if (!session.Running) throw new InvalidOperationException("Queued start was not marked active");
                session.Request("stop");
                await Until(session, s => !s.Running, "rapid start and stop " + index);
            }
            image.Request("run");
            await Until(image, s => s.Running && s.State == "실행 중", "Image Macro restart after rapid stops");
            image.Request("stop");
            await Until(image, s => !s.Running, "Image Macro stop after restart");
            auto.Request("run");
            await Until(auto, s => s.Running && s.State == "실행 중", "Auto Macro restart after rapid stops");
            auto.Request("stop");
            await Until(auto, s => !s.Running, "Auto Macro stop after restart");
            string broken = Path.Combine(work, "broken");
            Directory.CreateDirectory(broken);
            File.WriteAllBytes(Path.Combine(broken, "project-path.txt"), [0xFF]);
            using var brokenImage = OriginalSession.Launch(OriginalSession.Image, 4, broken);
            if (!await WaitForExit(brokenImage) || brokenImage.ExitFailure is not { Length: > 0 })
                throw new InvalidOperationException("Original startup failure was not reported");
            return new { passed=true, originalImageStartPauseStop=true,
                originalAutoStartPauseStop=true, separateNumberedProfiles=true, secondOriginalDidNotTakeInput=true,
                fastRestarts, startupFailureReported=true };
        }
        finally
        {
            foreach (var session in new[] { image, auto })
            {
                session.Request("stop");
                session.Request("close");
            }
            for (int i=0;i<40 && (!image.Exited || !auto.Exited);i++) await Task.Delay(50);
        }
    }

    static async Task<bool> WaitForExit(OriginalSession session)
    {
        for (int i=0;i<150 && !session.Exited;i++) await Task.Delay(40);
        return session.Exited;
    }

    static async Task Until(OriginalSession session, Func<OriginalSession,bool> predicate, string operation)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 9000)
        {
            if (session.Exited) throw new InvalidOperationException(operation + ": original program exited");
            session.Poll();
            if (predicate(session)) return;
            await Task.Delay(35);
        }
        throw new TimeoutException(operation + ": " + session.State);
    }
}
