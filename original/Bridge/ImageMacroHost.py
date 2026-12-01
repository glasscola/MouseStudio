"""Start the unchanged Image Macro editor and forward numbered workspace controls."""
import ctypes
from ctypes import wintypes
import os
from pathlib import Path
import sys
import traceback

from app import App


class InputTurn:
    def __init__(self):
        self.api = ctypes.WinDLL("kernel32", use_last_error=True)
        self.api.CreateMutexW.argtypes = (ctypes.c_void_p, wintypes.BOOL, wintypes.LPCWSTR)
        self.api.CreateMutexW.restype = wintypes.HANDLE
        for name in ("ReleaseMutex", "CloseHandle"):
            getattr(self.api, name).argtypes = (wintypes.HANDLE,)
        self.handle = None

    def enter(self):
        ctypes.set_last_error(0)
        handle = self.api.CreateMutexW(None, True, r"LocalMultiMouse.OriginalInput")
        error = ctypes.get_last_error()
        if not handle:
            raise ctypes.WinError(error)
        if error == 183:
            self.api.CloseHandle(handle)
            return False
        self.handle = handle
        return True

    def leave(self):
        if self.handle:
            self.api.ReleaseMutex(self.handle)
            self.api.CloseHandle(self.handle)
            self.handle = None


class NumberedImageMacro(App):
    def __init__(self, commands, storage, number):
        self.commands = commands
        self.storage = storage
        self.turn = InputTurn()
        self.current_status = None
        self.handled = 0
        self.workspace_error = ""
        self.project_path_file = storage / "project-path.txt"
        selected = self.project_path_file.read_text(encoding="utf-8") if self.project_path_file.is_file() else ""
        project = Path(selected) if selected else storage / "작업.imacro.json"
        super().__init__(str(project) if project.is_file() else None)
        if self.path is None:
            self.path = storage / "작업.imacro.json"
            self.update_header()
        self.title(f"{number}번 · {self.title()}")
        self.after(50,self.poll_workspace)

    def run(self, current_only=False):
        if self.runner is not None or not self.editable() or not self.runnable_tabs():
            return
        if not self.turn.enter():
            self.workspace_error = "다른 번호에서 원본 매크로 실행 중"
            self.status.configure(text=self.workspace_error)
            return
        self.workspace_error = ""
        try:
            super().run(current_only)
        finally:
            if self.runner is None:
                self.turn.leave()

    def event(self, kind, value):
        try:
            return super().event(kind,value)
        finally:
            if kind == "done":
                self.turn.leave()

    def destroy(self):
        self.turn.leave()
        super().destroy()

    def publish(self, status):
        ready = bool(self.runnable_tabs())
        message = " ".join(status.splitlines())
        state = f"{'1' if self.runner or self.recorder else '0'}\n{'1' if ready else '0'}\n{message}\n{self.handled}"
        if state == self.current_status:
            return
        pending = self.commands / "state.tmp"
        pending.write_text(state,encoding="utf-8")
        os.replace(pending,self.commands / "state.txt")
        self.current_status = state

    def poll_workspace(self):
        if self.destroying:
            return
        try:
            for command in sorted(self.commands.glob("*.cmd")):
                if not command.stem.isdecimal():
                    continue
                verb = command.read_text(encoding="utf-8")
                command.unlink()
                self.handled = int(command.stem)
                try:
                    self.handle_workspace(verb)
                except Exception as error:
                    self.workspace_error = f"실행 오류 · {error}"
                    self.status.configure(text=self.workspace_error)
                if self.destroying:
                    return
            if self.path is not None and not self.dirty and Path(self.path).is_file():
                selected = str(self.path)
                if getattr(self,"published_path",None) != selected:
                    self.project_path_file.write_text(selected,encoding="utf-8")
                    self.published_path = selected
            if self.runner:
                status = self.run_status or "실행 중"
            elif self.recorder:
                status = "녹화 중"
            elif self.workspace_error:
                status = self.workspace_error
            elif self.run_status == "오류":
                status = f"실행 오류 · {self.last_error}" if self.last_error else "실행 오류"
            else:
                status = self.run_status or ("작업 준비됨" if self.runnable_tabs() else "원본 편집기 열림")
            self.publish(status)
        except OSError:
            pass
        finally:
            if not self.destroying:
                self.after(80,self.poll_workspace)

    def handle_workspace(self, verb):
        if verb == "open":
            self.deiconify()
            self.lift()
            self.focus_force()
        elif verb == "capture" and self.editable():
            self.capture_target()
        elif verb == "paste" and self.editable():
            self.paste()
        elif verb.startswith("image-file\n") and self.editable():
            self.image_files([verb.split("\n", 1)[1]])
        elif verb == "run":
            if self.runnable_tabs():
                self.run()
            else:
                self.workspace_error = "원본 편집기에서 동작을 먼저 추가해 주세요."
                self.handle_workspace("open")
        elif verb == "stop":
            if self.recorder:
                self.toggle_record()
            else:
                self.stop("멀티 마우스에서 정지")
        elif verb == "pause":
            self.pause()
        elif verb == "close":
            self.close()


if __name__ == "__main__":
    if len(sys.argv) > 1 and sys.argv[1] == "--recognition-worker":
        import legacy_worker
        del sys.argv[1]
        legacy_worker.main()
    elif len(sys.argv) == 4:
        commands = Path(sys.argv[1])
        try:
            NumberedImageMacro(commands, Path(sys.argv[2]), int(sys.argv[3])).mainloop()
        except Exception as error:
            try:
                message = " ".join(str(error).splitlines())
                (commands / "error.txt").write_text(f"{message}\n{traceback.format_exc()}", encoding="utf-8")
            except OSError:
                pass
            raise
    else:
        App(sys.argv[1] if len(sys.argv)>1 else None).mainloop()
