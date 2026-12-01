using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace LoopDesk {
    internal sealed partial class Desk {
        internal static string WorkspaceCommands;
        Mutex workspaceTurn;
        string workspaceLastState;
        string workspaceError;
        long workspaceHandled;
        DispatcherTimer workspaceTimer;
        bool workspaceClosed;

        bool EnterWorkspaceTurn() {
            if (WorkspaceCommands == null) return true;
            bool first;
            var turn = new Mutex(true, @"LocalMultiMouse.OriginalInput", out first);
            if (!first) {
                turn.Dispose();
                Note("다른 번호에서 원본 매크로가 입력 중입니다.", true);
                return false;
            }
            workspaceTurn = turn;
            return true;
        }

        void LeaveWorkspaceTurn() {
            if (workspaceTurn == null) return;
            workspaceTurn.ReleaseMutex();
            workspaceTurn.Dispose();
            workspaceTurn = null;
        }

        internal void StartWorkspaceBridge(int number) {
            Title = number+"번 · "+Title;
            workspaceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            workspaceTimer.Tick += (_, args) => {
                workspaceTimer.Stop();
                try { PollWorkspace(); }
                finally { if (!workspaceClosed) workspaceTimer.Start(); }
            };
            Closed += (_, args) => {
                workspaceClosed=true;
                workspaceTimer.Stop();
                LeaveWorkspaceTurn();
            };
            workspaceTimer.Start();
        }

        void PollWorkspace() {
            try {
                foreach (var file in Directory.EnumerateFiles(WorkspaceCommands, "*.cmd").OrderBy(commandPath=>commandPath)) {
                    long id;
                    if (!Int64.TryParse(Path.GetFileNameWithoutExtension(file),out id)) continue;
                    string command = File.ReadAllText(file);
                    File.Delete(file);
                    workspaceHandled=id;
                    try { HandleWorkspace(command); }
                    catch (Exception error) { Note(error.Message,true); }
                    if (workspaceClosed) return;
                }
                bool canRun=current!=null&&current.Steps.Count>0;
                string status=Busy || String.IsNullOrWhiteSpace(workspaceError) ? BusyLabel : "실행 오류 · "+workspaceError;
                string state=(Busy?"1":"0")+"\n"+(canRun?"1":"0")+"\n"+status+"\n"+workspaceHandled;
                if (state==workspaceLastState) return;
                var pending=Path.Combine(WorkspaceCommands,"state.tmp");
                var path=Path.Combine(WorkspaceCommands,"state.txt");
                File.WriteAllText(pending,state,new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(pending,path,null);
                else File.Move(pending,path);
                workspaceLastState=state;
            } catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        void HandleWorkspace(string command) {
            if (command == "open") ShowDesk();
            else if (command == "input" && !Busy) { ShowDesk(); BeginInput(null,null); }
            else if (command == "record") {
                workspaceError=null;
                StartRecording(current,false,-1,-1);
            }
            else if (command == "run") {
                workspaceError=null;
                if (current.Steps.Count>0) StartPlay(current,false,-1,-1);
                else { ShowDesk(); Note("원본 편집기에서 동작을 먼저 추가해 주세요.",true); }
            }
            else if (command == "stop") Stop(false);
            else if (command == "pause") TogglePause();
            else if (command == "close") { closing=true; Close(); }
        }
    }
}
