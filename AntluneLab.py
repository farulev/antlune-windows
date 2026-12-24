#!/usr/bin/env python3
"""
Antlune Lab — отдельный движок экспериментов для лаборатории искусственной жизни.

Запускает СОБСТВЕННЫЕ экземпляры единого мира Antlune (UnifiedOrganism из AntluneOrganism.py)
и не трогает живой организм агентов на :18478. Состояние хранится в
%LOCALAPPDATA%\Antlune\Lab (через LOCALAPPDATA, заданный до импорта движка).

Возможности: настройка эксперимента (зерно, параметры Flow-Lenia, начальные условия,
запланированные воздействия), пуск/пауза/шаг/сброс/прогон до N шагов, несколько прогонов
для сравнения, сохранение/загрузка экспериментов, экспорт CSV/JSON/PNG, поле высот для 3D-вида.
"""
from __future__ import annotations

import base64
import csv
import io
import json
import os
import re
import sys
import threading
import time
import traceback
import urllib.parse
import zipfile
from datetime import datetime
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any, Dict, List, Optional

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))

_BASE_LOCAL = Path(os.environ.get("LOCALAPPDATA", str(Path.home())))
LAB_DIR = Path(os.environ.get("ANTLUNE_LAB_DIR", str(_BASE_LOCAL / "Antlune" / "Lab")))
LAB_DIR.mkdir(parents=True, exist_ok=True)
# Изолируем sqlite/снимки движка от живого организма (:18478, %LOCALAPPDATA%\Terhon\Native).
os.environ["LOCALAPPDATA"] = str(LAB_DIR / "_engine_state")
Path(os.environ["LOCALAPPDATA"]).mkdir(parents=True, exist_ok=True)

import numpy as np  # noqa: E402
import AntluneOrganism as engine  # noqa: E402

EXP_DIR = LAB_DIR / "experiments"
EXP_DIR.mkdir(parents=True, exist_ok=True)
EXPORT_DIR = LAB_DIR / "exports"
EXPORT_DIR.mkdir(parents=True, exist_ok=True)

PORT = int(os.environ.get("ANTLUNE_LAB_PORT", "18479"))
VERSION = "1.0"

DEFAULT_CONFIG: Dict[str, Any] = {
    "name": "Прогон",
    "seed": 42,
    "size": 64,
    "flow_alpha": 0.85,
    "mu": 0.15,
    "sigma": 0.017,
    "dt": 0.15,
    "init": "blobs",
    "nutrients": "normal",
    "toxin_spots": 0,
    "events": [],
    "max_steps": 600,
}

INIT_RU = {
    "blobs": "Случайные пятна (как в живом мире)",
    "center": "Одно пятно в центре",
    "ring": "Кольцо",
    "sparse": "Разреженная случайная масса",
    "dense": "Плотная случайная масса",
}
NUTR_RU = {"poor": "Бедная среда", "normal": "Обычная среда", "rich": "Богатая среда"}
EVENT_RU = {"feed": "Питание", "toxin": "Токсин", "mutate": "Мутация", "shock": "Шок"}

METRICS = [
    ("flow_mass", "Масса Flow-Lenia"),
    ("flow_mass_drift", "Дрейф массы"),
    ("entropy", "Энтропия H"),
    ("lz_complexity", "Сложность LZ76"),
    ("phi_proxy", "Интеграция Φ"),
    ("free_energy", "Свободная энергия F"),
    ("particle_ke", "Энергия частиц ALIEN"),
    ("nca_mean", "Активность Neural CA"),
    ("avida_energy", "Энергия Avida"),
    ("avida_tasks", "Решённые задачи Avida"),
    ("avida_births", "Рождения Avida"),
    ("aevol_error", "Ошибка Aevol"),
    ("dishtiny_coop", "Кооперация DISHTINY"),
    ("village_energy", "Энергия деревни"),
    ("energy", "Энергия организма"),
    ("dopamine", "Дофамин"),
    ("cortisol", "Кортизол"),
    ("serotonin", "Серотонин"),
]


def safe_name(s: str, fallback: str = "experiment") -> str:
    s = re.sub(r"[^\w\- .]+", "_", str(s or ""), flags=re.U).strip(" ._")
    return s[:80] or fallback


def now_str() -> str:
    return datetime.now().strftime("%Y-%m-%d %H:%M:%S")


def clamp(v: float, lo: float, hi: float) -> float:
    return max(lo, min(hi, v))


def normalize_config(raw: Dict[str, Any]) -> Dict[str, Any]:
    cfg = dict(DEFAULT_CONFIG)
    raw = raw or {}
    cfg["name"] = str(raw.get("name") or DEFAULT_CONFIG["name"])[:80]
    cfg["seed"] = int(raw.get("seed", cfg["seed"])) % 2_147_483_647
    size = int(raw.get("size", cfg["size"]))
    cfg["size"] = size if size in (32, 48, 64, 96, 128) else 64
    cfg["flow_alpha"] = round(clamp(float(raw.get("flow_alpha", cfg["flow_alpha"])), 0.0, 1.0), 3)
    cfg["mu"] = round(clamp(float(raw.get("mu", cfg["mu"])), 0.05, 0.35), 4)
    cfg["sigma"] = round(clamp(float(raw.get("sigma", cfg["sigma"])), 0.005, 0.06), 4)
    cfg["dt"] = round(clamp(float(raw.get("dt", cfg["dt"])), 0.02, 0.4), 3)
    cfg["init"] = raw.get("init") if raw.get("init") in INIT_RU else "blobs"
    cfg["nutrients"] = raw.get("nutrients") if raw.get("nutrients") in NUTR_RU else "normal"
    cfg["toxin_spots"] = int(clamp(int(raw.get("toxin_spots", 0) or 0), 0, 8))
    cfg["max_steps"] = int(clamp(int(raw.get("max_steps", 600) or 600), 10, 20000))
    events = []
    for ev in raw.get("events") or []:
        try:
            kind = str(ev.get("kind", "feed"))
            if kind not in EVENT_RU:
                continue
            events.append({
                "tick": int(clamp(int(ev.get("tick", 0)), 0, 100000)),
                "kind": kind,
                "x": None if ev.get("x") is None else clamp(float(ev["x"]), 0.0, 1.0),
                "y": None if ev.get("y") is None else clamp(float(ev["y"]), 0.0, 1.0),
            })
        except Exception:
            continue
    cfg["events"] = sorted(events, key=lambda e: e["tick"])
    return cfg


def flatten(m: Dict[str, Any]) -> Dict[str, Any]:
    out: Dict[str, Any] = {"tick": int(m.get("tick", 0))}
    for key, _ in METRICS:
        if key in m:
            out[key] = m[key]
    nm = m.get("neuromodulators") or {}
    for key in ("energy", "dopamine", "cortisol", "serotonin"):
        if key in nm:
            out[key] = nm[key]
    out["gwt_winner"] = m.get("gwt_winner", "")
    return out


class Run:
    def __init__(self, run_id: int, cfg: Dict[str, Any]) -> None:
        self.id = run_id
        self.cfg = cfg
        self.lock = threading.RLock()
        self.org: Any = None
        self.history: List[Dict[str, Any]] = []
        self.events_done: List[Dict[str, Any]] = []
        self.running = False
        self.speed = 1
        self.status = "готов"
        self.created = now_str()
        self.target: Optional[int] = None
        self.build()

    # ---------- world construction ----------
    def build(self) -> None:
        cfg = self.cfg
        org = engine.UnifiedOrganism(size=int(cfg["size"]), seed=int(cfg["seed"]))
        try:
            fr = getattr(org, "free", None)
            if fr is not None:
                fr.active = False
        except Exception:
            pass
        self.org = org
        self.apply_conditions()
        org.step(1)
        self.history = [flatten(org.last_metrics)]
        self.events_done = []
        self.running = False
        self.target = None
        self.status = "готов"

    def apply_conditions(self) -> None:
        cfg = self.cfg
        org = self.org
        with org.lock:
            org.flow_alpha = float(cfg["flow_alpha"])
            org.mu = float(cfg["mu"])
            org.sigma = float(cfg["sigma"])
            org.dt = float(cfg["dt"])
            N = org.N
            rng = np.random.default_rng(int(cfg["seed"]) + 7919)
            yy, xx = np.mgrid[:N, :N]
            init = cfg["init"]
            if init == "center":
                r = N * 0.11
                org.A = np.clip(0.95 * np.exp(-(((xx - N / 2) ** 2 + (yy - N / 2) ** 2) / (2 * r * r))), 0, 1)
            elif init == "ring":
                d = np.sqrt((xx - N / 2) ** 2 + (yy - N / 2) ** 2)
                org.A = np.clip(0.9 * np.exp(-((d - N * 0.25) ** 2) / (2 * (N * 0.035) ** 2)), 0, 1)
            elif init == "sparse":
                org.A = np.clip(rng.random((N, N)) * 0.25 * (rng.random((N, N)) < 0.35), 0, 1)
            elif init == "dense":
                org.A = np.clip(0.45 + 0.5 * rng.random((N, N)), 0, 1)
            # blobs: leave engine default
            if init != "blobs":
                org.initial_mass = float(org.A.sum())
                org.dish_res = np.clip(org.A * 0.8 + 0.2, 0.0, 1.0)
            nutr = cfg["nutrients"]
            if nutr == "poor":
                org.nutrients = np.clip(org.nutrients * 0.35, 0, 1)
            elif nutr == "rich":
                org.nutrients = np.clip(0.55 + org.nutrients * 0.45, 0, 1)
            for _ in range(int(cfg["toxin_spots"])):
                cx, cy = rng.uniform(0.1, 0.9) * N, rng.uniform(0.1, 0.9) * N
                blob = np.exp(-(((xx - cx) ** 2 + (yy - cy) ** 2) / (2 * (N * 0.07) ** 2)))
                org.toxin = np.clip(org.toxin + 0.9 * blob, 0, 1)

    # ---------- dynamics ----------
    def advance(self, n: int) -> None:
        org = self.org
        for _ in range(max(1, n)):
            if self.target is not None and org.tick >= self.target:
                self.running = False
                self.target = None
                self.status = "завершён"
                break
            if org.tick >= 20000:
                self.running = False
                self.status = "завершён"
                break
            nxt = org.tick + 1
            for ev in self.cfg["events"]:
                if ev["tick"] == nxt:
                    msg = org.inject(ev["kind"], ev["x"], ev["y"])
                    self.events_done.append({"tick": nxt, "kind": ev["kind"], "message": msg, "planned": True})
            m = org.step(1)
            self.history.append(flatten(m))
        if len(self.history) > 25000:
            self.history = self.history[-25000:]

    def summary(self) -> Dict[str, Any]:
        last = self.history[-1] if self.history else {}
        return {
            "id": self.id,
            "name": self.cfg["name"],
            "seed": self.cfg["seed"],
            "tick": int(getattr(self.org, "tick", 0)),
            "running": self.running,
            "speed": self.speed,
            "status": "идёт" if self.running else self.status,
            "created": self.created,
            "config": self.cfg,
            "metrics": last,
            "events_done": self.events_done[-20:],
        }

    def arrays_state(self) -> Dict[str, Any]:
        o = self.org
        names = ["A", "nutrients", "pheromones", "toxin", "p_pos", "p_vel", "p_species", "p_matrix", "nca", "nca_w1",
                 "nca_w2", "avida_genomes", "avida_energy", "avida_tasks", "aevol_genomes", "dish_kin", "dish_res"]
        out = {n: np.array(getattr(o, n)) for n in names if hasattr(o, n)}
        meta = {k: getattr(o, k) for k in ("tick", "flow_alpha", "mu", "sigma", "dt", "initial_mass", "avida_births",
                                           "aevol_mutation_rate") if hasattr(o, k)}
        meta["village"] = o.village
        meta["neuromodulators"] = o.neuromodulators
        out["meta_json"] = np.array(json.dumps(meta, ensure_ascii=False))
        out["rng_json"] = np.array(json.dumps(o.rng.bit_generator.state))
        return out

    def restore_arrays(self, data: Dict[str, Any]) -> None:
        o = self.org
        for n, v in data.items():
            if n in ("meta_json", "rng_json"):
                continue
            if hasattr(o, n):
                setattr(o, n, np.array(v))
        meta = json.loads(str(data["meta_json"]))
        for k, v in meta.items():
            setattr(o, k, v)
        if "rng_json" in data:
            o.rng.bit_generator.state = json.loads(str(data["rng_json"]))


class Lab:
    def __init__(self) -> None:
        self.lock = threading.RLock()
        self.runs: Dict[int, Run] = {}
        self.next_id = 1
        self.active: Optional[int] = None
        self.experiment_name = "Новый эксперимент"
        self.notes = ""

    def create(self, cfg: Dict[str, Any]) -> Run:
        with self.lock:
            r = Run(self.next_id, normalize_config(cfg))
            self.runs[r.id] = r
            self.next_id += 1
            self.active = r.id
            return r

    def get(self, run_id: Optional[int]) -> Run:
        with self.lock:
            if run_id is None:
                run_id = self.active
            if run_id is None or int(run_id) not in self.runs:
                raise KeyError("Прогон не найден")
            return self.runs[int(run_id)]

    def state(self) -> Dict[str, Any]:
        with self.lock:
            return {
                "ok": True,
                "version": VERSION,
                "experiment_name": self.experiment_name,
                "notes": self.notes,
                "active": self.active,
                "runs": [self.runs[k].summary() for k in sorted(self.runs)],
                "saved": self.list_saved(),
                "lab_dir": str(LAB_DIR),
                "export_dir": str(EXPORT_DIR),
                "metrics": [{"key": k, "label": v} for k, v in METRICS],
                "init_options": INIT_RU,
                "nutrient_options": NUTR_RU,
            }

    def list_saved(self) -> List[Dict[str, Any]]:
        items = []
        for p in sorted(EXP_DIR.glob("*.alab"), key=lambda q: q.stat().st_mtime, reverse=True)[:60]:
            items.append({"file": p.name, "name": p.stem, "saved": datetime.fromtimestamp(p.stat().st_mtime).strftime("%Y-%m-%d %H:%M")})
        return items

    # ---------- persistence ----------
    def save(self, name: str) -> str:
        name = safe_name(name or self.experiment_name)
        path = EXP_DIR / f"{name}.alab"
        with self.lock:
            manifest = {
                "format": "antlune-lab", "version": VERSION, "saved": now_str(),
                "experiment_name": self.experiment_name, "notes": self.notes, "active": self.active,
                "runs": [],
            }
            buf = io.BytesIO()
            with zipfile.ZipFile(buf, "w", zipfile.ZIP_DEFLATED) as z:
                for k in sorted(self.runs):
                    r = self.runs[k]
                    r.running = False
                    manifest["runs"].append({
                        "id": r.id, "cfg": r.cfg, "history": r.history, "events_done": r.events_done,
                        "created": r.created, "status": r.status, "speed": r.speed,
                    })
                    s = io.BytesIO()
                    np.savez_compressed(s, **r.arrays_state())
                    z.writestr(f"run_{r.id}.npz", s.getvalue())
                z.writestr("manifest.json", json.dumps(manifest, ensure_ascii=False))
            path.write_bytes(buf.getvalue())
        return str(path)

    def load(self, file: str) -> None:
        path = EXP_DIR / Path(file).name
        if not path.exists():
            path = EXP_DIR / (safe_name(file) + ".alab")
        if not path.exists():
            raise FileNotFoundError("Эксперимент не найден: " + str(file))
        with self.lock, zipfile.ZipFile(path) as z:
            manifest = json.loads(z.read("manifest.json").decode("utf-8"))
            self.runs = {}
            for item in manifest["runs"]:
                r = Run.__new__(Run)
                r.id = int(item["id"])
                r.cfg = normalize_config(item["cfg"])
                r.lock = threading.RLock()
                r.org = engine.UnifiedOrganism(size=int(r.cfg["size"]), seed=int(r.cfg["seed"]))
                data = dict(np.load(io.BytesIO(z.read(f"run_{r.id}.npz")), allow_pickle=False))
                r.restore_arrays(data)
                r.history = item["history"]
                r.events_done = item.get("events_done", [])
                r.created = item.get("created", now_str())
                r.status = "загружен"
                r.speed = int(item.get("speed", 1))
                r.running = False
                r.target = None
                self.runs[r.id] = r
            self.next_id = max(self.runs) + 1 if self.runs else 1
            self.active = manifest.get("active") if manifest.get("active") in self.runs else (min(self.runs) if self.runs else None)
            self.experiment_name = manifest.get("experiment_name", path.stem)
            self.notes = manifest.get("notes", "")

    def export(self, fmt: str, run_ids: Optional[List[int]]) -> Dict[str, Any]:
        stamp = datetime.now().strftime("%Y%m%d-%H%M%S")
        base = safe_name(self.experiment_name, "antlune") + "-" + stamp
        with self.lock:
            ids = [int(i) for i in (run_ids or sorted(self.runs)) if int(i) in self.runs]
            files: List[str] = []
            if fmt in ("csv", "all"):
                p = EXPORT_DIR / f"{base}.csv"
                with open(p, "w", newline="", encoding="utf-8-sig") as f:
                    w = csv.writer(f, delimiter=";")
                    w.writerow(["run_id", "run_name", "seed"] + ["tick"] + [k for k, _ in METRICS] + ["gwt_winner"])
                    for i in ids:
                        r = self.runs[i]
                        for h in r.history:
                            w.writerow([r.id, r.cfg["name"], r.cfg["seed"], h.get("tick")] +
                                       [str(h.get(k, "")).replace(".", ",") if isinstance(h.get(k), float) else h.get(k, "") for k, _ in METRICS] +
                                       [h.get("gwt_winner", "")])
                files.append(str(p))
            if fmt in ("json", "all"):
                p = EXPORT_DIR / f"{base}.json"
                doc = {"experiment_name": self.experiment_name, "notes": self.notes, "exported": now_str(),
                       "metric_labels": dict(METRICS),
                       "runs": [{"id": i, "config": self.runs[i].cfg, "events_done": self.runs[i].events_done,
                                 "history": self.runs[i].history} for i in ids]}
                p.write_text(json.dumps(doc, ensure_ascii=False, indent=1), encoding="utf-8")
                files.append(str(p))
            if fmt in ("png", "all"):
                for i in ids:
                    r = self.runs[i]
                    p = EXPORT_DIR / f"{base}-run{i}.png"
                    p.write_bytes(r.org.render_png("unified", 512))
                    files.append(str(p))
        return {"files": files, "dir": str(EXPORT_DIR)}


LAB = Lab()


def loop() -> None:
    while True:
        try:
            with LAB.lock:
                runs = list(LAB.runs.values())
            any_running = False
            for r in runs:
                if r.running:
                    any_running = True
                    with r.lock:
                        if r.running:
                            r.advance(max(1, int(r.speed)))
                            if r.target is None and r.org.tick >= int(r.cfg["max_steps"]) and r.status != "завершён":
                                r.running = False
                                r.status = "завершён"
            time.sleep(0.12 if any_running else 0.3)
        except Exception:
            traceback.print_exc()
            time.sleep(0.5)


class Handler(BaseHTTPRequestHandler):
    def log_message(self, fmt: str, *args: Any) -> None:
        return

    def _json(self, code: int, obj: Any) -> None:
        raw = json.dumps(obj, ensure_ascii=False, default=lambda o: o.item() if hasattr(o, "item") else str(o)).encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(raw)))
        self.end_headers()
        self.wfile.write(raw)

    def _png(self, data: bytes) -> None:
        self.send_response(200)
        self.send_header("Content-Type", "image/png")
        self.send_header("Content-Length", str(len(data)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(data)

    def _body(self) -> Dict[str, Any]:
        n = int(self.headers.get("Content-Length", "0") or "0")
        if n <= 0:
            return {}
        return json.loads(self.rfile.read(n).decode("utf-8", errors="replace") or "{}")

    def do_GET(self) -> None:
        u = urllib.parse.urlparse(self.path)
        q = urllib.parse.parse_qs(u.query)
        try:
            if u.path == "/health":
                self._json(200, {"status": "ok", "service": "antlune-lab", "version": VERSION})
            elif u.path == "/api/lab/state":
                self._json(200, LAB.state())
            elif u.path == "/api/lab/history":
                ids = [int(x) for x in (q.get("ids", [""])[0].split(",")) if x.strip().isdigit()]
                since = int(q.get("since", ["0"])[0])
                out = {}
                with LAB.lock:
                    for i in ids or sorted(LAB.runs):
                        if i in LAB.runs:
                            h = LAB.runs[i].history
                            out[str(i)] = h[since:] if since > 0 else h
                self._json(200, {"ok": True, "history": out})
            elif u.path == "/api/lab/frame":
                r = LAB.get(int(q["id"][0]) if "id" in q else None)
                layer = q.get("layer", ["unified"])[0]
                size = max(128, min(768, int(q.get("size", ["480"])[0])))
                self._png(r.org.render_png(layer, size))
            elif u.path == "/api/lab/field":
                r = LAB.get(int(q["id"][0]) if "id" in q else None)
                layer = q.get("layer", ["unified"])[0]
                o = r.org
                with o.lock:
                    if layer == "flow":
                        h = np.clip(o.A, 0, 1.2)
                    elif layer == "pheromones":
                        h = np.clip(o.nutrients * 0.6 + o.pheromones - o.toxin * 0.5, 0, 1.5)
                    elif layer == "nca":
                        h = np.clip(o.nca.mean(axis=2), 0, 1)
                    else:
                        h = np.clip(o.A, 0, 1.2) + 0.25 * np.clip(o.nutrients - 0.35, 0, 1)
                    png = o.render_png("flow" if layer == "flow" else ("pheromones" if layer == "pheromones" else "unified"), o.N)
                    from PIL import Image
                    img = Image.open(io.BytesIO(png)).convert("RGB").resize((o.N, o.N))
                    col = np.asarray(img, dtype=np.uint8)
                self._json(200, {"ok": True, "n": int(o.N), "tick": int(o.tick),
                                 "height": np.round(h.astype(float), 3).ravel().tolist(),
                                 "color": base64.b64encode(col.tobytes()).decode("ascii")})
            else:
                self._json(404, {"error": "not found"})
        except KeyError as exc:
            self._json(404, {"error": str(exc)})
        except Exception as exc:
            self._json(500, {"error": str(exc), "trace": traceback.format_exc()[-800:]})

    def do_POST(self) -> None:
        u = urllib.parse.urlparse(self.path)
        try:
            b = self._body()
            p = u.path
            if p == "/api/lab/create":
                r = LAB.create(b.get("config") or b)
                self._json(200, {"ok": True, "id": r.id, "state": LAB.state()})
            elif p == "/api/lab/control":
                r = LAB.get(b.get("id"))
                act = str(b.get("action", ""))
                with r.lock:
                    if act == "run":
                        r.running = True
                        r.status = "идёт"
                        r.target = None
                    elif act == "pause":
                        r.running = False
                        r.status = "пауза"
                    elif act == "step":
                        r.running = False
                        r.advance(int(b.get("steps", 1)))
                        r.status = "пауза"
                    elif act == "run_until":
                        r.target = int(b.get("steps", r.cfg["max_steps"]))
                        r.running = True
                        r.status = "идёт"
                    elif act == "reset":
                        if "config" in b and b["config"]:
                            new = dict(r.cfg)
                            new.update(b["config"])
                            r.cfg = normalize_config(new)
                        r.build()
                    elif act == "speed":
                        r.speed = int(clamp(int(b.get("value", 1)), 1, 20))
                    elif act == "select":
                        LAB.active = r.id
                    elif act == "inject":
                        msg = r.org.inject(str(b.get("kind", "feed")), b.get("x"), b.get("y"))
                        r.events_done.append({"tick": int(r.org.tick), "kind": b.get("kind", "feed"), "message": msg, "planned": False})
                    elif act == "rename":
                        r.cfg["name"] = str(b.get("name") or r.cfg["name"])[:80]
                    elif act == "delete":
                        with LAB.lock:
                            LAB.runs.pop(r.id, None)
                            if LAB.active == r.id:
                                LAB.active = min(LAB.runs) if LAB.runs else None
                    elif act == "params":
                        c = b.get("config") or {}
                        with r.org.lock:
                            if "flow_alpha" in c:
                                r.org.flow_alpha = clamp(float(c["flow_alpha"]), 0, 1); r.cfg["flow_alpha"] = r.org.flow_alpha
                            if "mu" in c:
                                r.org.mu = clamp(float(c["mu"]), 0.05, 0.35); r.cfg["mu"] = r.org.mu
                            if "sigma" in c:
                                r.org.sigma = clamp(float(c["sigma"]), 0.005, 0.06); r.cfg["sigma"] = r.org.sigma
                    else:
                        self._json(400, {"error": "unknown action " + act})
                        return
                self._json(200, {"ok": True, "state": LAB.state()})
            elif p == "/api/lab/meta":
                if "experiment_name" in b:
                    LAB.experiment_name = str(b["experiment_name"])[:80]
                if "notes" in b:
                    LAB.notes = str(b["notes"])[:4000]
                self._json(200, {"ok": True})
            elif p == "/api/lab/clear":
                with LAB.lock:
                    for r in LAB.runs.values():
                        r.running = False
                    LAB.runs = {}
                    LAB.active = None
                    LAB.next_id = 1
                self._json(200, {"ok": True, "state": LAB.state()})
            elif p == "/api/lab/save":
                path = LAB.save(str(b.get("name", "")))
                self._json(200, {"ok": True, "path": path, "state": LAB.state()})
            elif p == "/api/lab/load":
                LAB.load(str(b.get("file", "")))
                self._json(200, {"ok": True, "state": LAB.state()})
            elif p == "/api/lab/export":
                res = LAB.export(str(b.get("format", "all")), b.get("ids"))
                res["ok"] = True
                self._json(200, res)
            else:
                self._json(404, {"error": "not found"})
        except KeyError as exc:
            self._json(404, {"error": str(exc)})
        except Exception as exc:
            self._json(500, {"error": str(exc), "trace": traceback.format_exc()[-800:]})


def selftest() -> None:
    a = LAB.create({"name": "A", "seed": 5, "flow_alpha": 0.2, "init": "center", "events": [{"tick": 10, "kind": "toxin", "x": 0.5, "y": 0.5}]})
    b = LAB.create({"name": "B", "seed": 5, "flow_alpha": 1.0, "init": "center"})
    a.advance(60)
    b.advance(60)
    assert a.org.tick == 61, a.org.tick
    assert any(e["tick"] == 10 for e in a.events_done)
    assert abs(a.history[-1]["flow_mass"] - b.history[-1]["flow_mass"]) > 1e-6
    p = LAB.save("selftest")
    ticks = (a.org.tick, b.org.tick)
    LAB.load(Path(p).name)
    assert len(LAB.runs) == 2
    assert tuple(LAB.runs[k].org.tick for k in sorted(LAB.runs)) == ticks
    ex = LAB.export("all", None)
    assert len(ex["files"]) == 4, ex
    print("LAB_SELFTEST_PASS", json.dumps({"ticks": ticks, "saved": p, "export": ex["files"]}, ensure_ascii=False))


def main() -> None:
    if "--selftest" in sys.argv:
        selftest()
        return
    threading.Thread(target=loop, daemon=True).start()
    srv = ThreadingHTTPServer(("127.0.0.1", PORT), Handler)
    print(f"AntluneLab listening on http://127.0.0.1:{PORT}", flush=True)
    srv.serve_forever()


if __name__ == "__main__":
    main()
