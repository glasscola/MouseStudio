"""Recognition bridge for Multi Mouse Macro. This process only captures and matches."""
import base64
import ctypes
import io
import json
import os
import sys
import threading
import time
from collections import OrderedDict

from PIL import Image

import desktop
from runtime_capture import RuntimeCapture
from concurrent.futures import ThreadPoolExecutor
from core import Runner, Halt, CaptureError, project, step as original_step


class RecognitionBridge:
    def __init__(self):
        self.assets = OrderedDict()
        self.pending = {}
        self.pool = ThreadPoolExecutor(max_workers=5, thread_name_prefix="Image Macro")

    def options(self, request):
        key = request["asset"]
        if key not in self.assets and request.get("image"):
            p = project()
            p["images"][key] = {"data": request["image"]}
            original = Runner(p, lambda *_: None, output=lambda *_: None, validated=True)
            self.assets[key] = original.templates[key]
            if len(self.assets) > 24:
                self.assets.popitem(last=False)
        if key not in self.assets:
            return None, None
        self.assets.move_to_end(key)
        p = project()
        p["images"][key] = {"dpi": request.get("dpi")}
        p["workflow_repeats"] = 0 if request.get("continuous") else 1
        s = original_step("image")
        s.update(image=key, roi=request.get("roi"), threshold=request["threshold"],
                 stable=request.get("stable", 1), wait_forever=True,
                 repeat_while_visible=request.get("repeatVisible", False))
        if request.get("scales"):
            s["scales"] = request["scales"]
        if request.get("offset"):
            s["offset"] = request["offset"]
        p["steps"] = [s]
        # Use the standalone runner for capture and recognition only.
        runner = Runner(project(), lambda *_: None, output=lambda *_: None, validated=True)
        runner.p = p
        runner.templates[key] = self.assets[key]
        runner.continuous = p["workflow_repeats"] == 0
        runner.init_flow()
        runner.output = None
        return runner, s

    @staticmethod
    def run(runner, image, request):
        clock = time.perf_counter()
        runner.runtime_capture = RuntimeCapture()
        try:
            if request.get("wait"):
                result = runner.wait_image(image)
            else:
                result = runner.probe(image, quick=request["quick"], budget=request.get("budget", 1),
                                      runtime_capture=runner.runtime_capture)
            if result["found"] and not request.get("preview"):
                point = runner.confirm_target(image, result)
                if point is None:
                    return dict(status="incomplete", ms=(time.perf_counter()-clock)*1000)
                px, py = result["point"]
                x, y, w, h = result["box"]
                result = dict(result, point=point, box=(x+point[0]-px, y+point[1]-py,w,h))
            return dict(status=result["status"], reason=result.get("reason"),
                        point=[int(v) for v in result["point"]] if result["point"] else None,
                        box=[int(v) for v in result["box"]] if result["box"] else None,
                        ms=(time.perf_counter()-clock)*1000)
        except Halt:
            return dict(status="cancelled")
        except CaptureError as error:
            return dict(status="incomplete", reason=str(error))
        finally:
            runner.runtime_capture.close()

    def request(self, request):
        ticket = request.get("ticket")
        if request.get("cancel"):
            entry = self.pending.pop(ticket, None)
            if entry:
                runner, future = entry
                runner.cancel.set()
                future.cancel()
            return dict(status="cancelled")
        if request.get("poll"):
            entry = self.pending.get(ticket)
            if entry is None:
                return dict(status="cancelled")
            _, future = entry
            if not future.done():
                return dict(status="pending")
            self.pending.pop(ticket)
            return future.result()
        runner, image = self.options(request)
        if runner is None:
            return dict(status="need_image")
        if ticket:
            self.pending[ticket] = (runner, self.pool.submit(self.run, runner, image, request))
            return dict(status="pending")
        return self.run(runner, image, request)

    def close(self):
        for runner, future in self.pending.values():
            runner.cancel.set()
            future.cancel()
        self.pool.shutdown(wait=True, cancel_futures=True)


def monitor_parent(pid):
    from ctypes import wintypes
    dll = ctypes.WinDLL("kernel32")
    dll.OpenProcess.argtypes = (wintypes.DWORD, wintypes.BOOL, wintypes.DWORD)
    dll.OpenProcess.restype = wintypes.HANDLE
    dll.WaitForSingleObject.argtypes = (wintypes.HANDLE, wintypes.DWORD)
    parent = dll.OpenProcess(0x00100000, False, pid)
    if parent:
        dll.WaitForSingleObject(parent, 0xffffffff)
        os._exit(0)


def enable_dpi():
    try:
        aware = ctypes.windll.user32.SetProcessDpiAwarenessContext
        aware.argtypes = (ctypes.c_void_p,)
        aware(ctypes.c_void_p(-4))
    except AttributeError:
        pass


def select(mode):
    import tkinter as tk
    from screen_ui import select_screen, user, win

    def encode(image):
        output = io.BytesIO()
        image.save(output, "PNG")
        return base64.b64encode(output.getvalue()).decode("ascii")

    class Selector(tk.Tk):
        def deiconify(self):
            self.after_idle(lambda: finish(dict(status="cancelled")))

    completed = False
    app = Selector()
    app.withdraw()

    def finish(result):
        nonlocal completed
        if completed:
            return
        completed = True
        print(json.dumps(result, ensure_ascii=True), flush=True)
        app.quit()

    def picked(image, *args):
        if mode == "image":
            rect = args[0]
            dpi = desktop.capture_metadata(rect).get("dpi", 96)
            finish(dict(status="selected", rect=rect, dpi=dpi, image=encode(image)))
            return
        origin, points = args
        x, y = points[0]
        lx, ly = x-origin[0], y-origin[1]
        patch = image.crop((max(0,lx-76), max(0,ly-42), min(image.width,lx+77), min(image.height,ly+43)))
        hwnd = user.WindowFromPoint(win.POINT(x, y))
        finish(dict(status="selected", point=[x,y], hwnd=int(hwnd or 0), image=encode(patch)))

    select_screen(app, mode, picked)
    app.mainloop()
    app.destroy()


def main():
    enable_dpi()
    if len(sys.argv) == 4 and sys.argv[1] == "--select" and sys.argv[2] in ("image","point"):
        threading.Thread(target=monitor_parent, args=(int(sys.argv[3]),), daemon=True).start()
        select(sys.argv[2])
        return
    import cv2
    cv2.setNumThreads(2)
    if len(sys.argv) > 1:
        threading.Thread(target=monitor_parent, args=(int(sys.argv[1]),), daemon=True).start()
    engine = RecognitionBridge()
    try:
        for raw in sys.stdin.buffer:
            try:
                request = json.loads(raw)
                response = dict(status="ready") if request.get("warmup") else engine.request(request)
            except Exception as error:
                response = dict(status="error", reason=str(error))
            print(json.dumps(response, ensure_ascii=True), flush=True)
    finally:
        engine.close()


if __name__ == "__main__":
    main()
