"""Bridge from antlune-organism to the genuine original scientific engines.

- Avida C++ (devosoft/avida) and Aevol 9.4.0 C++ run in WSL Ubuntu-24.04 under
  /opt/antlune-original, supervised by wsl_engines.py.
- FlowLenia (JAX/Equinox) and pymdp run on Windows in D:/FARULEV/ArtificialLife/.venv,
  supervised by jax_engines.py.
Both supervisors read control.json (paused, heartbeat) and write telemetry JSON.
"""
import json
import os
import subprocess
import threading
import time
from pathlib import Path

LIVE = Path("D:/FARULEV/ArtificialLife/organism-orig-live")
CTRL = LIVE / "control.json"
WSL_OUT = LIVE / "wsl_engines.json"
JAX_OUT = LIVE / "jax_engines.json"
VENV_PYW = Path("D:/FARULEV/ArtificialLife/.venv/Scripts/pythonw.exe")
WSL_SCRIPT = "/mnt/d/FARULEV/ArtificialLife/organism-orig-live/wsl_engines.py"
CREATE_NO_WINDOW = 0x08000000


class OriginalEngines:
    def __init__(self) -> None:
        self.lock = threading.Lock()
        self.paused = False
        self.autopause = True
        self.paused_by = ""
        self.procs = {}
        self.started = time.time()
        LIVE.mkdir(parents=True, exist_ok=True)
        self._write_ctrl()
        self._launch_all()
        threading.Thread(target=self._watchdog, daemon=True).start()

    # ---------- control file ----------
    def _write_ctrl(self) -> None:
        data = {"paused": self.paused, "heartbeat": time.time(), "owner_pid": os.getpid(),
                "autopause": self.autopause}
        tmp = CTRL.with_suffix(".tmp")
        tmp.write_text(json.dumps(data), encoding="utf-8")
        os.replace(tmp, CTRL)

    def set_paused(self, paused: bool, by: str = "api") -> None:
        with self.lock:
            self.paused = bool(paused)
            self.paused_by = by if paused else ""
            self._write_ctrl()

    def set_autopause(self, on: bool) -> None:
        with self.lock:
            self.autopause = bool(on)
            self._write_ctrl()

    # ---------- processes ----------
    def _spawn(self, name: str) -> None:
        flags = CREATE_NO_WINDOW if os.name == "nt" else 0
        if name == "wsl":
            args = ["wsl.exe", "-d", "Ubuntu-24.04", "-u", "root", "--", "python3", WSL_SCRIPT]
            log = open(LIVE / "wsl_launch.log", "a")
        else:
            args = [str(VENV_PYW), str(LIVE / "jax_engines.py")]
            log = open(LIVE / "jax_launch.log", "a")
        si = None
        if os.name == "nt":
            si = subprocess.STARTUPINFO()
            si.dwFlags |= subprocess.STARTF_USESHOWWINDOW
            si.wShowWindow = 0
        p = subprocess.Popen(args, stdout=log, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL,
                             creationflags=flags, startupinfo=si, cwd=str(LIVE))
        self.procs[name] = p

    def _launch_all(self) -> None:
        for n in ("wsl", "jax"):
            try:
                self._spawn(n)
            except Exception as e:
                (LIVE / "bridge_error.log").open("a").write(f"{time.ctime()} spawn {n}: {e}\n")

    def _watchdog(self) -> None:
        while True:
            try:
                with self.lock:
                    self._write_ctrl()
                    for n, p in list(self.procs.items()):
                        if p.poll() is not None:
                            self._spawn(n)
            except Exception:
                pass
            time.sleep(3.0)

    def shutdown(self) -> None:
        try:
            data = {"paused": True, "heartbeat": time.time(), "stop_wsl": True, "stop_jax": True}
            CTRL.write_text(json.dumps(data), encoding="utf-8")
        except Exception:
            pass

    # ---------- telemetry ----------
    @staticmethod
    def _read(path: Path):
        try:
            return json.loads(path.read_text(encoding="utf-8"))
        except Exception:
            return None

    def snapshot(self) -> dict:
        w = self._read(WSL_OUT) or {}
        j = self._read(JAX_OUT) or {}
        now = time.time()
        av = dict(w.get("avida") or {"engine": "Avida C++ (devosoft/avida 2.14.0)", "status": "starting"})
        ae = dict(w.get("aevol") or {"engine": "Aevol 9.4.0 C++", "status": "starting"})
        fl = dict(j.get("flowlenia") or {"engine": "FlowLenia (JAX/Equinox)", "status": "starting"})
        pm = dict(j.get("pymdp") or {"engine": "pymdp 1.0.5 (Active Inference)", "status": "starting"})
        for m, src in ((av, w), (ae, w), (fl, j), (pm, j)):
            m["telemetry_age_s"] = round(now - src["ts"], 1) if src.get("ts") else None
            m.setdefault("status", "ok" if src else "starting")
        return {
            "paused": self.paused,
            "autopause": self.autopause,
            "paused_by": self.paused_by,
            "engines": {"avida": av, "aevol": ae, "flowlenia": fl, "pymdp": pm},
        }

    def preview_png(self):
        p = LIVE / "flowlenia_preview.png"
        try:
            return p.read_bytes()
        except Exception:
            return None
