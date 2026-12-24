#!/usr/bin/env python3
"""
Antlune Unified Artificial Life & Computational Consciousness Engine (v1.0)
Unifies 6+ Artificial Life substrates on one shared coupled 2D world:
  1. Flow-Lenia (mass-conserving continuous CA, Plantec et al. 2025) & Lenia (Chan 2019)
  2. ALIEN / Particle Life (bonded multi-species continuous physics)
  3. Neural Cellular Automata (NCA / CoralAI-inspired evolving perception-update MLP)
  4. Avida (self-replicating digital programs solving logic tasks & mutating)
  5. Aevol (evolving digital genomes fitting a dynamic spectrum target)
  6. DISHTINY (multicellular kin-cooperation & individuality selection)
  7. Swarm / AI Village Agents (autonomous foraging/communicating residents)
  8. Shared Nutrient / Pheromone Metabolic Field

Coupled with a Computational Consciousness Core:
  - Homeostasis & Neuromodulators (Energy, Dopamine/Curiosity, Cortisol/Stress, Serotonin/Coherence)
  - Predictive Processing / Active Inference (precision-weighted Variational Free Energy)
  - Global Workspace Theory (GWT) competitive salience broadcast & episodic SQLite memory
  - Quantitative complexity metrics (Shannon entropy, LZ76 complexity, inter-layer Phi-proxy)
  - Live bridge to Cloud API Swarm (:18400), Local Router (:18200), Ollama (:11434), and Antlune CU Agent (:18477)
"""
from __future__ import annotations

import io
import json
import math
import os
import random
import re
import sqlite3
import sys
import subprocess
import threading
from datetime import datetime, timedelta, timezone
import time
import urllib.error
import urllib.parse
import urllib.request
from collections import deque
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any, Dict, List, Optional, Tuple

import numpy as np
from PIL import Image, ImageDraw
import EdgeService

PORT = int(os.environ.get("ANTLUNE_ORGANISM_PORT", "18478"))
STATE_DIR = Path(os.environ.get("LOCALAPPDATA", str(Path.home()))) / "Terhon" / "Native"
STATE_DIR.mkdir(parents=True, exist_ok=True)
DB_PATH = STATE_DIR / "antlune_organism.sqlite"
SNAP_DIR = STATE_DIR / "organism_snapshots"
SNAP_DIR.mkdir(parents=True, exist_ok=True)

SWARM_URL = os.environ.get("ANTLUNE_SWARM_URL", "http://127.0.0.1:18400/v1/chat/completions")
LOCAL_URL = os.environ.get("ANTLUNE_LOCAL_URL", "http://127.0.0.1:18200/v1/chat/completions")
OLLAMA_URL = os.environ.get("ANTLUNE_OLLAMA_URL", "http://127.0.0.1:11434/api/chat")


def lz76_complexity(bits: np.ndarray) -> float:
    """Normalized Lempel-Ziv (LZ76) complexity on a 1D binary array (Casali/Schartner proxy)."""
    s = "".join("1" if b else "0" for b in bits.tolist())
    n = len(s)
    if n < 2:
        return 0.0
    i, k, l = 0, 1, 1
    c = 1
    k_max = 1
    while True:
        if s[i + k - 1] == s[l + k - 1]:
            k += 1
            if l + k > n:
                c += 1
                break
        else:
            if k > k_max:
                k_max = k
            i += 1
            if i == l:
                c += 1
                l += k_max
                if l + 1 > n:
                    break
                i = 0
                k = 1
                k_max = 1
            else:
                k = 1
    norm = n / max(math.log2(n), 1.0)
    return float(min(1.5, c / max(norm, 1e-6)))


def shannon_entropy(arr: np.ndarray, bins: int = 16) -> float:
    hist, _ = np.histogram(np.clip(arr, 0.0, 1.0), bins=bins, range=(0.0, 1.0))
    total = hist.sum()
    if total <= 0:
        return 0.0
    p = hist[hist > 0] / float(total)
    h = -float(np.sum(p * np.log2(p)))
    return h / math.log2(bins)


def mutual_info_norm(a: np.ndarray, b: np.ndarray, bins: int = 8) -> float:
    """Normalized mutual information between two 2D fields (inter-layer Phi-proxy component)."""
    af = np.clip(a.ravel(), 0.0, 1.0)
    bf = np.clip(b.ravel(), 0.0, 1.0)
    joint, _, _ = np.histogram2d(af, bf, bins=bins, range=[[0.0, 1.0], [0.0, 1.0]])
    s = joint.sum()
    if s <= 0:
        return 0.0
    pxy = joint / s
    px = pxy.sum(axis=1)
    py = pxy.sum(axis=0)
    nz = pxy > 0
    denom = np.outer(px, py)
    mi = float(np.sum(pxy[nz] * np.log2(pxy[nz] / np.maximum(denom[nz], 1e-12))))
    hx = -float(np.sum(px[px > 0] * np.log2(px[px > 0])))
    hy = -float(np.sum(py[py > 0] * np.log2(py[py > 0])))
    return float(np.clip(mi / max(0.5 * (hx + hy), 1e-6), 0.0, 1.0))


def _post_json(url: str, payload: Dict[str, Any], timeout: float = 20.0) -> Dict[str, Any]:
    data = json.dumps(payload, ensure_ascii=False).encode("utf-8")
    req = urllib.request.Request(
        url,
        data=data,
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        return json.loads(resp.read().decode("utf-8", errors="replace"))


def query_ai_cascade(messages: List[Dict[str, str]], prefer_offline: bool = False, max_tokens: int = 420) -> Tuple[str, str]:
    """Cascade across Cloud API Swarm (:18400), Ollama (:11434), and Local Router (:18200)."""
    endpoints: List[Tuple[str, str, str]] = []
    if prefer_offline:
        endpoints = [
            ("ollama", OLLAMA_URL, "qwen3.5:4b"),
            ("openai", LOCAL_URL, "qwen3-4b"),
            ("openai", SWARM_URL, "farulev-thinking"),
        ]
    else:
        endpoints = [
            ("openai", SWARM_URL, "farulev-thinking"),
            ("openai", SWARM_URL, "codex-fast"),
            ("ollama", OLLAMA_URL, "qwen3.5:4b"),
            ("openai", LOCAL_URL, "qwen3-4b"),
        ]
    last_err = ""
    for kind, url, model in endpoints:
        try:
            if kind == "ollama":
                res = _post_json(
                    url,
                    {
                        "model": model,
                        "messages": messages,
                        "stream": False,
                        "options": {"temperature": 0.7, "num_predict": max_tokens},
                    },
                    timeout=35.0,
                )
                txt = (res.get("message") or {}).get("content", "").strip()
                if txt:
                    return txt, f"ollama:{model}"
            else:
                res = _post_json(
                    url,
                    {
                        "model": model,
                        "messages": messages,
                        "temperature": 0.7,
                        "max_tokens": max_tokens,
                    },
                    timeout=25.0,
                )
                choices = res.get("choices") or []
                if choices:
                    txt = ((choices[0].get("message") or {}).get("content") or "").strip()
                    if txt:
                        return txt, f"{model}"
        except Exception as exc:
            last_err = str(exc)
            continue
    return (
        f"[Автономный рефлекс организма без LLM: {last_err[:100]}]",
        "internal-reflex",
    )


# ---------------------------------------------------------------------------
# Board / observer: state-derived inter-agent messages (added 23 Dec 2026)
# ---------------------------------------------------------------------------
LOCAL_TZ = timezone(timedelta(hours=3))  # Europe/Istanbul, UTC+3
WSL_DISTRO = "Ubuntu-24.04"
V2_AUDIT = "/opt/farulev-engine-v2/logs/audit.jsonl"
V2_DB = "/opt/farulev-engine-v2/state/v2_leads.sqlite"
TASK_NAMES = {1: "NOT", 2: "NAND", 3: "NOT+NAND", 4: "AND", 5: "NOT+AND", 6: "NAND+AND", 7: "NOT+NAND+AND",
              8: "XOR", 9: "NOT+XOR", 10: "NAND+XOR", 11: "NOT+NAND+XOR", 12: "AND+XOR", 13: "NOT+AND+XOR",
              14: "NAND+AND+XOR", 15: "NOT+NAND+AND+XOR"}
TRACK_RU = {"cello_shows": "концерты/шоу", "cello_teaching": "обучение виолончели", "terhon_zen": "Terhon Zen",
            "ai_business": "ИИ для бизнеса", "all": "все направления"}
CHANNEL_RU = {"gmail": "Gmail", "telegram": "Telegram", "whatsapp": "WhatsApp", "system": "система"}
LEAD_STATUS_RU = {"new": "новый, ещё не написали", "sent": "отправлено", "replied": "есть ответ", "skip": "пропущен",
                  "skipped": "пропущен", "failed": "ошибка отправки", "bounced": "не доставлено"}
INBOX_RU = {"NO_REPLY": "входящее оставлено без ответа", "REPLY_SENT": "на входящее отправлен ответ",
            "SKIP_NON_OUTREACH": "входящее пропущено (не по теме рассылки)"}


def local_time_str(value: Any) -> str:
    """ISO timestamp (any zone) -> 'DD.MM HH:MM:SS' in UTC+3. Empty if unparsable."""
    s = str(value or "").strip()
    if not s:
        return ""
    try:
        if s.replace(".", "", 1).isdigit():
            dt = datetime.fromtimestamp(float(s), tz=timezone.utc)
        else:
            dt = datetime.fromisoformat(s.replace("Z", "+00:00"))
            if dt.tzinfo is None:
                dt = dt.replace(tzinfo=timezone.utc)
        return dt.astimezone(LOCAL_TZ).strftime("%d.%m %H:%M:%S")
    except Exception:
        return ""


def _iso_epoch(value: Any) -> float:
    s = str(value or "").strip()
    if not s:
        return 0.0
    try:
        dt = datetime.fromisoformat(s.replace("Z", "+00:00"))
        if dt.tzinfo is None:
            dt = dt.replace(tzinfo=timezone.utc)
        return dt.timestamp()
    except Exception:
        return 0.0


def _short(s: Any, n: int = 70) -> str:
    t = " ".join(str(s or "").split())
    return t if len(t) <= n else t[: n - 1].rstrip() + "…"


def quadrant_ru(x: float, y: float, N: int) -> str:
    ns = "север" if y < N / 2 else "юг"
    ew = "запад" if x < N / 2 else "восток"
    return f"{ns}о-{ew}"


def describe_v2_audit(d: Dict[str, Any]) -> str:
    act = str(d.get("action") or "")
    ch = CHANNEL_RU.get(str(d.get("channel") or ""), str(d.get("channel") or ""))
    tr = TRACK_RU.get(str(d.get("track") or ""), str(d.get("track") or ""))
    contact = str(d.get("contact") or "")
    reason = str(d.get("reason") or "")
    preview = _short(d.get("preview") or "", 90)
    if act == "LIVE_SEND":
        t = f"Отправлено сообщение через {ch} → {contact} (направление: {tr})"
        return t + (f". Начало текста: «{preview}»" if preview else "")
    if act == "DRY_RUN_SEND":
        return f"Пробная отправка (без реальной доставки) через {ch} → {contact} (направление: {tr})"
    if act == "NO_REPLY":
        why = {"autoresponder_sender": "это автоответчик", "llm_no_reply": "ответ не требуется по решению модели"}.get(reason, reason)
        return f"Входящее письмо от {contact} ({ch}) оставлено без ответа: {why}"
    if act == "CYCLE_DONE":
        kv = dict(p.split("=", 1) for p in reason.split() if "=" in p)
        return (f"Цикл рассылки v2 завершён: найдено новых лидов — {kv.get('discovered', '?')}, "
                f"отправлено — {kv.get('sent', '?')}, входящих — {kv.get('inbox', '?')}")
    if act == "DAEMON_START":
        iv = reason.split("=", 1)[1] if "=" in reason else reason
        return f"Демон рассылки v2 запущен (интервал {iv})"
    if act == "DAEMON_STOP":
        return "Демон рассылки v2 остановлен" + (f" ({reason})" if reason else "")
    if act == "ENABLE_LIVE":
        return "Включена реальная отправка сообщений (LIVE) в движке v2"
    if not act:
        return ""
    return f"Событие v2 {act}" + (f": {contact}" if contact else "") + (f" ({reason})" if reason else "")


class EpisodicMemory:
    def __init__(self, db_path: Path = DB_PATH) -> None:
        self.db_path = db_path
        self._init_db()

    def _init_db(self) -> None:
        with sqlite3.connect(self.db_path) as conn:
            conn.execute(
                """
                CREATE TABLE IF NOT EXISTS episodes (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ts REAL NOT NULL,
                    tick INTEGER NOT NULL,
                    kind TEXT NOT NULL,
                    coalition TEXT NOT NULL,
                    salience REAL NOT NULL,
                    free_energy REAL NOT NULL,
                    summary TEXT NOT NULL,
                    model TEXT DEFAULT ''
                )
                """
            )
            conn.execute(
                """
                CREATE TABLE IF NOT EXISTS board_messages (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ts REAL NOT NULL,
                    tick INTEGER NOT NULL,
                    sender TEXT NOT NULL,
                    recipient TEXT NOT NULL,
                    channel TEXT NOT NULL,
                    text TEXT NOT NULL
                )
                """
            )
            conn.commit()

    def add_board(self, tick: int, sender: str, recipient: str, channel: str, text: str) -> None:
        with sqlite3.connect(self.db_path) as conn:
            conn.execute(
                "INSERT INTO board_messages(ts, tick, sender, recipient, channel, text) VALUES(?,?,?,?,?,?)",
                (time.time(), int(tick), sender[:80], recipient[:80], channel[:40], text[:1500]),
            )
            conn.commit()

    def recent_board(self, limit: int = 40) -> List[Dict[str, Any]]:
        with sqlite3.connect(self.db_path) as conn:
            rows = conn.execute(
                "SELECT id, ts, tick, sender, recipient, channel, text FROM board_messages ORDER BY id DESC LIMIT ?",
                (limit,),
            ).fetchall()
        return [
            {"id": r[0], "ts": r[1], "tick": r[2], "sender": r[3], "recipient": r[4], "channel": r[5], "text": r[6]}
            for r in rows
        ]

    def add(self, tick: int, kind: str, coalition: str, salience: float, free_energy: float, summary: str, model: str = "") -> None:
        with sqlite3.connect(self.db_path) as conn:
            conn.execute(
                "INSERT INTO episodes(ts, tick, kind, coalition, salience, free_energy, summary, model) VALUES(?,?,?,?,?,?,?,?)",
                (time.time(), int(tick), kind, coalition, float(salience), float(free_energy), summary[:1500], model),
            )
            conn.commit()

    def recent(self, limit: int = 12) -> List[Dict[str, Any]]:
        with sqlite3.connect(self.db_path) as conn:
            rows = conn.execute(
                "SELECT id, ts, tick, kind, coalition, salience, free_energy, summary, model FROM episodes ORDER BY id DESC LIMIT ?",
                (limit,),
            ).fetchall()
        return [
            {
                "id": r[0],
                "ts": r[1],
                "tick": r[2],
                "kind": r[3],
                "coalition": r[4],
                "salience": round(r[5], 3),
                "free_energy": round(r[6], 4),
                "summary": r[7],
                "model": r[8],
            }
            for r in rows
        ]


class UnifiedOrganism:
    """The unified 6-substrate ALife + NCA + Village + Computational Consciousness Organism."""

    def __init__(self, size: int = 64, seed: int = 42) -> None:
        self.N = size
        self.lock = threading.RLock()
        self.memory = EpisodicMemory()
        self.running = True
        self.speed = 1.0
        self.tick = 0
        self.flow_alpha = 0.85
        self.mu = 0.15
        self.sigma = 0.017
        self.dt = 0.15

        self.rng = np.random.default_rng(seed)
        self._build_kernel()
        self.reset(seed=seed)

        self.metric_history: deque = deque(maxlen=120)
        self.village_log: deque = deque(maxlen=30)
        self.thought_stream: deque = deque(maxlen=25)
        self.last_user_stimulus: str = ""
        self.last_user_stimulus_ts: float = 0.0
        self._comm_init()
        self._load_thoughts_from_db()

    def _build_kernel(self) -> None:
        N = self.N
        R = 11
        y, x = np.ogrid[-N // 2 : N // 2, -N // 2 : N // 2]
        r = np.sqrt(x * x + y * y) / float(R)
        k = np.exp(-((r - 0.5) ** 2) / (2.0 * (0.15 ** 2))) * (r < 1.0)
        k_sum = k.sum()
        if k_sum > 0:
            k /= k_sum
        self.kernel_fft = np.fft.rfft2(np.fft.ifftshift(k))

    def reset(self, seed: Optional[int] = None) -> None:
        with self.lock:
            if seed is not None:
                self.rng = np.random.default_rng(seed)
            N = self.N
            self.tick = 0
            if getattr(self, "_comm_ready", False):
                self.discoveries.clear()
                self.pair_last.clear()
                self.prev_avida_T = None
                self.prev_births = 0
                self.births_acc = 0
                self.report_snapshot = {}

            # 1. Flow-Lenia / Lenia continuous mass field
            self.A = np.zeros((N, N), dtype=np.float64)
            for _ in range(7):
                cx, cy = int(self.rng.integers(8, N - 8)), int(self.rng.integers(8, N - 8))
                rad = int(self.rng.integers(4, 9))
                yy, xx = np.ogrid[:N, :N]
                dist2 = (xx - cx) ** 2 + (yy - cy) ** 2
                self.A += 0.85 * np.exp(-dist2 / (2.0 * (rad * 0.6) ** 2))
            self.A = np.clip(self.A, 0.0, 1.0)
            self.initial_mass = float(self.A.sum())

            # 8. Shared Nutrient & Pheromone metabolic fields
            self.nutrients = np.clip(0.35 + 0.35 * self.rng.random((N, N)), 0.0, 1.0)
            self.pheromones = np.zeros((N, N), dtype=np.float64)
            self.toxin = np.zeros((N, N), dtype=np.float64)

            # 2. ALIEN / Particle Life (80 particles, 4 species)
            self.n_particles = 80
            self.p_pos = self.rng.random((self.n_particles, 2)) * N
            self.p_vel = (self.rng.random((self.n_particles, 2)) - 0.5) * 0.4
            self.p_species = self.rng.integers(0, 4, size=self.n_particles)
            self.p_matrix = self.rng.uniform(-0.8, 0.9, size=(4, 4))
            np.fill_diagonal(self.p_matrix, self.rng.uniform(0.1, 0.6, size=4))

            # 3. Neural Cellular Automata (NCA / CoralAI 3-channel field + evolving weights)
            self.nca = np.clip(self.rng.random((N, N, 3)) * 0.35, 0.0, 1.0)
            self.nca_w1 = self.rng.normal(0.0, 0.35, size=(12, 8))
            self.nca_w2 = self.rng.normal(0.0, 0.25, size=(8, 3))

            # 4. Avida digital self-replicating organisms on a 16x16 sub-grid
            self.avida_n = 16
            self.avida_genomes = self.rng.integers(0, 8, size=(self.avida_n, self.avida_n, 16))
            self.avida_energy = np.full((self.avida_n, self.avida_n), 0.5, dtype=np.float64)
            self.avida_tasks = np.zeros((self.avida_n, self.avida_n), dtype=np.int32)
            self.avida_births = 0

            # 5. Aevol digital genetics
            self.aevol_pop = 32
            self.aevol_x = np.linspace(0.0, 1.0, 32)
            self.aevol_genomes = self.rng.uniform(0.05, 0.95, size=(self.aevol_pop, 4, 3))
            self.aevol_genomes[:, :, 1] = self.rng.uniform(0.04, 0.18, size=(self.aevol_pop, 4))
            self.aevol_mutation_rate = 0.06
            self.aevol_best_error = 1.0

            # 6. DISHTINY multicellular kin groups
            self.dish_kin = self.rng.integers(0, 7, size=(N, N))
            self.dish_res = np.clip(self.A * 0.8 + 0.2, 0.0, 1.0)

            # 7. Swarm / AI Village autonomous agents
            roles = [
                ("Ария", "Исследователь"),
                ("Вектор", "Собиратель"),
                ("Нова", "Учёный"),
                ("Кай", "Строитель"),
                ("Лира", "Медиатор"),
                ("Орион", "Ткач"),
                ("Эхо", "Наблюдатель"),
                ("Сол", "Хранитель"),
                ("Талия", "Генетик"),
                ("Рей", "Разведчик"),
                ("Вега", "Синтезатор"),
                ("Зефир", "Навигатор"),
            ]
            self.village: List[Dict[str, Any]] = []
            for idx, (name, role) in enumerate(roles):
                self.village.append(
                    {
                        "id": idx,
                        "name": name,
                        "role": role,
                        "x": float(self.rng.uniform(4, N - 4)),
                        "y": float(self.rng.uniform(4, N - 4)),
                        "vx": 0.0,
                        "vy": 0.0,
                        "energy": float(self.rng.uniform(0.65, 0.95)),
                        "curiosity": float(self.rng.uniform(0.3, 0.9)),
                        "memory_note": "Инициализация в единой среде",
                    }
                )

            self.neuromodulators = {
                "energy": 0.72,
                "dopamine": 0.48,
                "cortisol": 0.18,
                "serotonin": 0.65,
            }
            self.predicted_vec = np.array([0.3, 0.5, 0.3, 0.5, 0.4, 0.7], dtype=np.float64)
            self.free_energy = 0.08
            self.entropy = 0.5
            self.lz_complexity = 0.5
            self.phi_proxy = 0.25
            self.gwt_winner = "HomeostaticMonitor"
            self.gwt_salience = 0.45
            self.gwt_bids: Dict[str, float] = {}
            self.last_metrics: Dict[str, Any] = {}

    def _step_flow_lenia(self) -> Tuple[float, float]:
        A = self.A
        U = np.fft.irfft2(np.fft.rfft2(A) * self.kernel_fft, s=A.shape)
        G = 2.0 * np.exp(-((U - self.mu) ** 2) / (2.0 * (self.sigma ** 2))) - 1.0
        affinity = G + 0.22 * (self.nutrients - 0.35) + 0.15 * self.pheromones - 0.45 * self.toxin

        gy, gx = np.gradient(affinity)
        py, px = np.gradient(A * A)
        vx = np.clip(gx - 0.35 * px, -1.2, 1.2)
        vy = np.clip(gy - 0.35 * py, -1.2, 1.2)

        dt = self.dt
        fx_pos = np.maximum(vx, 0.0) * A
        fx_neg = np.minimum(vx, 0.0) * np.roll(A, -1, axis=1)
        flux_x = fx_pos + fx_neg
        fy_pos = np.maximum(vy, 0.0) * A
        fy_neg = np.minimum(vy, 0.0) * np.roll(A, -1, axis=0)
        flux_y = fy_pos + fy_neg

        A_flow = A - dt * (
            (flux_x - np.roll(flux_x, 1, axis=1)) + (flux_y - np.roll(flux_y, 1, axis=0))
        )
        A_flow = np.maximum(A_flow, 0.0)
        s_flow = float(A_flow.sum())
        if s_flow > 1e-8 and self.initial_mass > 1e-8:
            A_flow *= self.initial_mass / s_flow

        A_lenia = np.clip(A + dt * affinity, 0.0, 1.0)
        a = float(np.clip(self.flow_alpha, 0.0, 1.0))
        self.A = np.clip(a * A_flow + (1.0 - a) * A_lenia, 0.0, 1.5)
        mass_drift = abs(float(self.A.sum()) - self.initial_mass)
        return float(self.A.mean()), mass_drift

    def _step_particles(self) -> Tuple[float, np.ndarray]:
        N = self.N
        pos = self.p_pos
        vel = self.p_vel
        sp = self.p_species

        diff = pos[None, :, :] - pos[:, None, :]
        diff = (diff + N * 0.5) % N - N * 0.5
        dist = np.sqrt(np.sum(diff * diff, axis=-1)) + 1e-5
        r_max = 10.0
        r_min = 2.2
        mask = (dist > 1e-4) & (dist < r_max)
        interact = self.p_matrix[sp[:, None], sp[None, :]]
        force_mag = np.where(
            dist < r_min,
            (dist / r_min - 1.0) * 1.4,
            interact * (1.0 - np.abs(2.0 * dist - r_max - r_min) / (r_max - r_min)),
        )
        force_mag = np.where(mask, force_mag, 0.0)
        forces = np.sum((diff / dist[:, :, None]) * force_mag[:, :, None], axis=1)

        gy, gx = np.gradient(self.A)
        ix = np.clip(pos[:, 0].astype(int) % N, 0, N - 1)
        iy = np.clip(pos[:, 1].astype(int) % N, 0, N - 1)
        forces[:, 0] += 0.35 * gx[iy, ix]
        forces[:, 1] += 0.35 * gy[iy, ix]

        vel = (vel + 0.08 * forces) * 0.86
        vel = np.clip(vel, -1.8, 1.8)
        pos = (pos + vel) % N
        self.p_pos, self.p_vel = pos, vel

        p_field = np.zeros((N, N), dtype=np.float64)
        np.add.at(p_field, (pos[:, 1].astype(int) % N, pos[:, 0].astype(int) % N), 0.35)
        p_field = np.clip(p_field, 0.0, 1.0)
        self.nutrients = np.clip(self.nutrients + 0.015 * p_field, 0.0, 1.0)
        ke = float(np.mean(np.sum(vel * vel, axis=1)))
        return ke, p_field

    def _step_nca(self) -> float:
        c = self.nca
        up = np.roll(c, -1, axis=0)
        dn = np.roll(c, 1, axis=0)
        lt = np.roll(c, -1, axis=1)
        rt = np.roll(c, 1, axis=1)
        dx = 0.5 * (rt - lt)
        dy = 0.5 * (dn - up)
        lap = 0.25 * (up + dn + lt + rt) - c
        perc = np.concatenate([c, dx, dy, lap], axis=-1)
        h = np.tanh(perc @ self.nca_w1)
        delta = np.tanh(h @ self.nca_w2) * 0.12
        mask = (self.rng.random((self.N, self.N, 1)) < 0.5).astype(np.float64)
        coupling = (self.A[:, :, None] - c) * 0.04
        self.nca = np.clip(c + mask * (delta + coupling), 0.0, 1.0)
        if self.tick % 25 == 0:
            self.nca_w1 += self.rng.normal(0.0, 0.01, size=self.nca_w1.shape)
            self.nca_w2 += self.rng.normal(0.0, 0.01, size=self.nca_w2.shape)
        return float(self.nca.mean())

    def _step_avida(self) -> Tuple[float, int, np.ndarray]:
        G = self.avida_genomes
        E = self.avida_energy
        an = self.avida_n
        step = self.N // an
        local_bio = self.A.reshape(an, step, an, step).mean(axis=(1, 3))

        t_not = ((G[:, :, 0] ^ G[:, :, 1]) == 3).astype(np.int32)
        t_nand = (((G[:, :, 2] + G[:, :, 3]) % 7) == 5).astype(np.int32)
        t_and = ((G[:, :, 4] & G[:, :, 5]) == 4).astype(np.int32)
        t_xor = ((G[:, :, 6] ^ G[:, :, 7]) == 6).astype(np.int32)
        T = t_not + 2 * t_nand + 4 * t_and + 8 * t_xor
        self.avida_tasks = T
        task_bonus = 0.04 * (t_not + t_nand + 1.5 * t_and + 2.0 * t_xor)
        E = np.clip(E + 0.06 * local_bio + task_bonus - 0.045, 0.0, 2.0)

        ready = np.argwhere(E > 1.15)
        births = 0
        for r, c in ready[:16]:
            nr = (r + int(self.rng.integers(-1, 2))) % an
            nc = (c + int(self.rng.integers(-1, 2))) % an
            child = G[r, c].copy()
            if self.rng.random() < 0.35:
                m_idx = int(self.rng.integers(0, 16))
                child[m_idx] = int(self.rng.integers(0, 8))
            G[nr, nc] = child
            E[r, c] *= 0.5
            E[nr, nc] = 0.55
            births += 1
        self.avida_births += births
        self.avida_energy = E

        avida_up = np.repeat(np.repeat(np.clip(E / 1.5, 0.0, 1.0), step, axis=0), step, axis=1)
        unique_tasks = int(np.count_nonzero(T > 0))
        return float(E.mean()), unique_tasks, avida_up

    def _step_aevol(self) -> float:
        x = self.aevol_x
        row_profile = self.A.mean(axis=1)
        target = np.interp(x, np.linspace(0, 1, self.N), row_profile)
        target = target / max(float(target.max()), 1e-4)

        pop = self.aevol_genomes
        errors = np.zeros(self.aevol_pop, dtype=np.float64)
        for i in range(self.aevol_pop):
            curve = np.zeros_like(x)
            for lobe in range(4):
                p, w, h = pop[i, lobe]
                curve += h * np.exp(-((x - p) ** 2) / (2.0 * max(w, 0.02) ** 2))
            curve = np.clip(curve, 0.0, 1.5)
            errors[i] = float(np.mean((curve - target) ** 2))

        order = np.argsort(errors)
        elites = pop[order[:4]].copy()
        self.aevol_best_error = float(errors[order[0]])

        new_pop = np.zeros_like(pop)
        new_pop[:4] = elites
        for i in range(4, self.aevol_pop):
            parent = elites[i % 4].copy()
            noise = self.rng.normal(0.0, self.aevol_mutation_rate, size=parent.shape)
            child = np.clip(parent + noise, 0.03, 0.98)
            child[:, 1] = np.clip(child[:, 1], 0.03, 0.25)
            new_pop[i] = child
        self.aevol_genomes = new_pop
        return self.aevol_best_error

    def _step_dishtiny(self) -> Tuple[float, np.ndarray]:
        kin = self.dish_kin
        res = self.dish_res
        res = np.clip(res + 0.06 * self.A + 0.04 * self.nutrients - 0.045, 0.0, 1.5)
        for shift, axis in [(-1, 0), (1, 0), (-1, 1), (1, 1)]:
            n_kin = np.roll(kin, shift, axis=axis)
            n_res = np.roll(res, shift, axis=axis)
            same = (kin > 0) & (kin == n_kin)
            res = np.where(same, 0.85 * res + 0.15 * n_res, res)
            takeover = (n_kin > 0) & (n_kin != kin) & (n_res > res + 0.25) & (self.rng.random(kin.shape) < 0.08)
            kin = np.where(takeover, n_kin, kin)
            res = np.where(takeover, n_res * 0.6, res)
        self.dish_kin = kin
        self.dish_res = res
        same_h = float(np.mean((kin > 0) & (kin == np.roll(kin, 1, axis=1))))
        same_v = float(np.mean((kin > 0) & (kin == np.roll(kin, 1, axis=0))))
        coop = 0.5 * (same_h + same_v)
        return coop, np.clip(res / 1.2, 0.0, 1.0)

    def _step_village(self) -> Tuple[float, np.ndarray]:
        N = self.N
        v_field = np.zeros((N, N), dtype=np.float64)
        gy, gx = np.gradient(self.A + 0.5 * self.nutrients - 0.8 * self.toxin)

        for ag in self.village:
            ix = int(ag["x"]) % N
            iy = int(ag["y"]) % N
            ag["vx"] = 0.72 * ag["vx"] + 0.35 * gx[iy, ix] + float(self.rng.normal(0, 0.25 * ag["curiosity"]))
            ag["vy"] = 0.72 * ag["vy"] + 0.35 * gy[iy, ix] + float(self.rng.normal(0, 0.25 * ag["curiosity"]))
            goal = ag.get("goal")
            if goal:
                tgt = goal
                if goal.get("kind") == "help" and goal.get("target_id") is not None:
                    tgt = self.village[int(goal["target_id"])]
                if self.tick > int(goal["until"]):
                    ag.pop("goal", None)
                else:
                    ddx = ((float(tgt["x"]) - ag["x"] + N / 2.0) % N) - N / 2.0
                    ddy = ((float(tgt["y"]) - ag["y"] + N / 2.0) % N) - N / 2.0
                    gd = math.hypot(ddx, ddy)
                    if gd < 1.5 and goal.get("kind") != "help":
                        ag.pop("goal", None)
                    elif gd > 1e-6:
                        ag["vx"] += 0.6 * ddx / gd
                        ag["vy"] += 0.6 * ddy / gd
            ag["x"] = (ag["x"] + np.clip(ag["vx"], -1.5, 1.5)) % N
            ag["y"] = (ag["y"] + np.clip(ag["vy"], -1.5, 1.5)) % N

            nx = int(ag["x"]) % N
            ny = int(ag["y"]) % N
            harvest = min(0.08, self.nutrients[ny, nx])
            ag["prev_energy"] = float(ag["energy"])
            self.nutrients[ny, nx] -= harvest * 0.5
            self.pheromones[ny, nx] = min(1.0, self.pheromones[ny, nx] + 0.25)
            tox_hit = self.toxin[ny, nx] * 0.12
            ag["energy"] = float(np.clip(ag["energy"] + harvest * 1.1 + 0.03 * self.A[ny, nx] - 0.03 - tox_hit, 0.05, 1.0))
            ag["last_harvest"] = float(harvest)
            ag["last_tox"] = float(tox_hit)
            ag["last_delta"] = float(ag["energy"] - ag["prev_energy"])
            v_field[ny, nx] = 1.0

            if ag["role"] == "Строитель" and ag["energy"] > 0.8 and self.tick % 10 == 0:
                self.nutrients[ny, nx] = min(1.0, self.nutrients[ny, nx] + 0.35)
                ag["built_tick"] = self.tick

        self._village_communicate()

        self.pheromones *= 0.94
        self.toxin *= 0.95
        self.nutrients = np.clip(self.nutrients + 0.008 * (0.45 - self.nutrients), 0.0, 1.0)
        mean_v_energy = float(np.mean([a["energy"] for a in self.village]))
        return mean_v_energy, v_field

    def _step_consciousness(
        self,
        bio_mean: float,
        mass_drift: float,
        p_ke: float,
        p_field: np.ndarray,
        nca_mean: float,
        avida_mean: float,
        avida_tasks: int,
        avida_up: np.ndarray,
        aevol_err: float,
        dish_coop: float,
        dish_field: np.ndarray,
        village_e: float,
        v_field: np.ndarray,
    ) -> Dict[str, Any]:
        self.entropy = shannon_entropy(self.A)
        slice_bits = (self.A[::2, ::2].ravel() > float(self.A.mean()))
        self.lz_complexity = lz76_complexity(slice_bits[:256])

        mi_fp = mutual_info_norm(self.A, p_field)
        mi_fn = mutual_info_norm(self.A, self.nca[:, :, 0])
        mi_fa = mutual_info_norm(self.A, avida_up)
        mi_fd = mutual_info_norm(self.A, dish_field)
        mi_fph = mutual_info_norm(self.A, self.pheromones)
        self.phi_proxy = float(np.mean([mi_fp, mi_fn, mi_fa, mi_fd, mi_fph]))

        obs = np.array(
            [
                min(1.0, bio_mean * 2.5),
                self.entropy,
                min(1.0, p_ke),
                min(1.0, avida_mean / 1.5),
                max(0.0, 1.0 - aevol_err * 3.0),
                village_e,
            ],
            dtype=np.float64,
        )
        pred_err = obs - self.predicted_vec
        precisions = np.array([2.0, 1.5, 1.0, 1.2, 1.2, 1.8])
        self.free_energy = float(0.5 * np.sum(precisions * (pred_err ** 2)))
        self.predicted_vec = 0.82 * self.predicted_vec + 0.18 * obs

        energy = float(np.clip(0.4 * village_e + 0.35 * float(self.nutrients.mean()) + 0.25 * min(1.0, bio_mean * 2.5), 0.0, 1.0))
        dopamine = float(np.clip(0.35 * self.lz_complexity + 0.35 * min(1.0, self.free_energy * 2.2) + 0.3 * min(1.0, avida_tasks / 120.0), 0.0, 1.0))
        tox_level = float(self.toxin.mean())
        cortisol = float(np.clip(0.45 * min(1.0, self.free_energy * 2.0) + 0.35 * min(1.0, tox_level * 4.0) + 0.2 * max(0.0, 0.5 - village_e) * 2.0, 0.0, 1.0))
        serotonin = float(np.clip(0.4 * dish_coop + 0.35 * self.phi_proxy * 2.0 + 0.25 * (1.0 - cortisol), 0.0, 1.0))
        self.neuromodulators = {
            "energy": round(energy, 3),
            "dopamine": round(dopamine, 3),
            "cortisol": round(cortisol, 3),
            "serotonin": round(serotonin, 3),
        }

        if cortisol > 0.72 and self.tick % 12 == 0:
            self.nutrients = np.clip(self.nutrients + 0.08, 0.0, 1.0)
            self.toxin *= 0.75

        user_recency = max(0.0, 1.0 - (time.time() - self.last_user_stimulus_ts) / 45.0) if self.last_user_stimulus_ts > 0 else 0.0
        bids = {
            "FlowLeniaObserver": round(0.3 + 0.5 * self.entropy + min(0.2, mass_drift * 5.0), 3),
            "ParticleChemist": round(0.25 + 0.45 * min(1.0, p_ke * 1.5), 3),
            "AvidaEvolutionist": round(0.25 + 0.5 * min(1.0, avida_tasks / 140.0) + 0.2 * (1.0 - min(1.0, aevol_err * 3.0)), 3),
            "VillageEthnographer": round(0.28 + 0.45 * (1.0 - village_e) + 0.25 * float(self.pheromones.mean() * 3.0), 3),
            "HomeostaticMonitor": round(0.25 + 0.65 * cortisol + 0.35 * min(1.0, self.free_energy * 2.0), 3),
            "UserDialogue": round(0.15 + 0.85 * user_recency, 3),
        }
        self.gwt_bids = bids
        winner = max(bids.items(), key=lambda kv: kv[1])
        self.gwt_winner, self.gwt_salience = winner[0], winner[1]

        if self.gwt_salience > 0.72 and self.tick % 20 == 0:
            note = (
                f"GWT-вспышка [{self.gwt_winner}] (salience={self.gwt_salience:.2f}): "
                f"F={self.free_energy:.3f}, LZ={self.lz_complexity:.2f}, Φ={self.phi_proxy:.2f}, "
                f"E={energy:.2f}, DA={dopamine:.2f}, Cort={cortisol:.2f}"
            )
            self.memory.add(self.tick, "gwt_ignition", self.gwt_winner, self.gwt_salience, self.free_energy, note)

        metrics = {
            "tick": self.tick,
            "flow_mass": round(float(self.A.sum()), 3),
            "flow_mass_drift": round(mass_drift, 6),
            "flow_alpha": round(self.flow_alpha, 2),
            "particle_ke": round(p_ke, 3),
            "nca_mean": round(nca_mean, 3),
            "avida_energy": round(avida_mean, 3),
            "avida_tasks": avida_tasks,
            "avida_births": self.avida_births,
            "aevol_error": round(aevol_err, 4),
            "dishtiny_coop": round(dish_coop, 3),
            "village_energy": round(village_e, 3),
            "entropy": round(self.entropy, 3),
            "lz_complexity": round(self.lz_complexity, 3),
            "phi_proxy": round(self.phi_proxy, 3),
            "free_energy": round(self.free_energy, 4),
            "neuromodulators": dict(self.neuromodulators),
            "gwt_winner": self.gwt_winner,
            "gwt_salience": round(self.gwt_salience, 3),
            "gwt_bids": bids,
        }
        self.last_metrics = metrics
        if self.gwt_salience > 0.72 and self.tick % 20 == 0:
            self._comm_init()
            last_ign = next((t for t in self.thought_stream if t.get("kind") == "gwt_ignition"), None)
            sig = (self.gwt_winner, round(self.lz_complexity, 1), round(self.free_energy, 2))
            if False and (last_ign is None or last_ign.get("sig") != sig):
                self._record_thought(
                    self.gwt_winner,
                    (f"GWT-вспышка [{self.gwt_winner}] (salience={self.gwt_salience:.2f}): "
                     f"F={self.free_energy:.3f}, LZ={self.lz_complexity:.2f}, Φ={self.phi_proxy:.2f}, "
                     f"E={energy:.2f}, DA={dopamine:.2f}, Cort={cortisol:.2f}, Avida задач={avida_tasks}, "
                     f"деревня E={village_e:.2f}"),
                    "gwt-internal", kind="gwt_ignition")
                if self.thought_stream and self.thought_stream[0].get("kind") == "gwt_ignition":
                    self.thought_stream[0]["sig"] = sig
        self._consciousness_events()
        self.metric_history.append(
            {
                "tick": self.tick,
                "F": round(self.free_energy, 4),
                "LZ": round(self.lz_complexity, 3),
                "Phi": round(self.phi_proxy, 3),
                "H": round(self.entropy, 3),
                "E": round(energy, 3),
                "DA": round(dopamine, 3),
                "C": round(cortisol, 3),
                "S": round(serotonin, 3),
            }
        )
        return metrics


    # ---------------- state-derived village communication ----------------
    def _comm_init(self) -> None:
        if getattr(self, "_comm_ready", False):
            return
        self._comm_ready = True
        self.recent_texts: deque = deque(maxlen=80)       # normalized texts posted recently (dedupe)
        self.pair_last: Dict[Tuple[int, int], str] = {}
        self.pending_events: List[Tuple[str, str]] = []   # (kind, text) from inject / user stimulus
        self.discoveries: Dict[Tuple[int, int], int] = {} # nutrient-sector -> agent id that announced it
        self.sector_seen: Dict[int, float] = {}
        self.prev_avida_T: Optional[np.ndarray] = None
        self.prev_births = self.avida_births
        self.prev_aevol_err = float(self.aevol_best_error)
        self.births_acc = 0
        self.last_birth_post_tick = -999
        self.last_task_post_tick = -999
        self.prev_winner = ""
        self.last_winner_post_tick = -999
        self.low_energy_flag: Dict[int, bool] = {}
        self.prev_cort_high = False
        self.last_report_tick = 0
        self.report_snapshot: Dict[str, float] = {}
        self.pair_last_tick: Dict[Tuple[int, int], int] = {}
        self._dlg_init()
        self._thought_init()

    def _norm(self, text: str) -> str:
        return " ".join(str(text).split()).lower()

    def _is_repeat(self, text: str) -> bool:
        return self._norm(text) in self.recent_texts

    def _log_village(self, text: str) -> bool:
        line = f"t={self.tick}: {text}"
        if self.village_log and self._norm(self.village_log[0].split(": ", 1)[-1]) == self._norm(text):
            return False
        if any(self._norm(v.split(": ", 1)[-1]) == self._norm(text) for v in list(self.village_log)[:6]):
            return False
        self.village_log.appendleft(line)
        return True

    def _post_board(self, sender: str, recipient: str, channel: str, text: str, dedupe: bool = True) -> bool:
        text = " ".join(str(text).split())
        if not text:
            return False
        if dedupe and self._is_repeat(text):
            return False
        self.recent_texts.append(self._norm(text))
        self.memory.add_board(self.tick, sender, recipient, channel, text)
        return True

    def _by_role(self, role: str) -> Dict[str, Any]:
        for ag in self.village:
            if ag["role"] == role:
                return ag
        return self.village[0]

    @staticmethod
    def _label(ag: Dict[str, Any]) -> str:
        return f"{ag['name']} ({ag['role']})"

    def _cell(self, ag: Dict[str, Any]) -> Tuple[int, int]:
        return int(ag["x"]) % self.N, int(ag["y"]) % self.N

    def _dist(self, a: Dict[str, Any], b: Dict[str, Any]) -> float:
        N = self.N
        dx = min(abs(a["x"] - b["x"]), N - abs(a["x"] - b["x"]))
        dy = min(abs(a["y"] - b["y"]), N - abs(a["y"] - b["y"]))
        return math.hypot(dx, dy)

    def _sector_of(self, x: int, y: int) -> Tuple[int, int]:
        return x // 8, y // 8

    def _best_nutrient_sector(self) -> Tuple[Tuple[int, int], float, Tuple[int, int]]:
        N = self.N
        best = ((0, 0), -1.0, (0, 0))
        for sy in range(N // 8):
            for sx in range(N // 8):
                block = self.nutrients[sy * 8 : sy * 8 + 8, sx * 8 : sx * 8 + 8]
                v = float(block.mean())
                if v > best[1]:
                    iy, ix = np.unravel_index(int(np.argmax(block)), block.shape)
                    best = ((sx, sy), v, (sx * 8 + int(ix), sy * 8 + int(iy)))
        return best

    @staticmethod
    def _eclause(ag: Dict[str, Any]) -> str:
        e0 = float(ag.get("prev_energy", ag["energy"]))
        e1 = float(ag["energy"])
        if abs(e1 - e0) < 0.005:
            return f"энергия держится на {e1:.2f}"
        return f"энергия {e0:.2f}→{e1:.2f}"

    def _agent_fact(self, ag: Dict[str, Any]) -> str:
        """One factual clause about what this agent did on the current tick."""
        x, y = self._cell(ag)
        h = float(ag.get("last_harvest", 0.0))
        d = float(ag.get("last_delta", 0.0))
        tox = float(ag.get("last_tox", 0.0))
        nut = float(self.nutrients[y, x])
        role = ag["role"]
        pos = f"({x},{y}), {quadrant_ru(x, y, self.N)}"
        if tox > 0.01:
            core = f"есть попадание в токсин в {pos} (урон {tox:.3f}), {self._eclause(ag)}"
        elif h >= 0.03:
            core = f"добыча {h:.3f} питания в {pos}, {self._eclause(ag)}"
        elif h > 0.002:
            core = f"в {pos} питание почти выбрано (осталось {nut:.2f}), добыча лишь {h:.3f}, энергия {ag['energy']:.2f}"
        else:
            core = f"в {pos} еды нет (питание {nut:.2f}), {self._eclause(ag)}"
        if role == "Строитель" and ag.get("built_tick") == self.tick:
            core += ", в клетке оставлен запас питания +0.35"
        if d < -0.02 and tox <= 0.01:
            core += ", запас тает"
        return core

    def _village_communicate(self) -> None:
        self._comm_init()
        N = self.N
        # 1) external events queued by inject()
        pend, self.pending_events = self.pending_events, []
        for kind, text in pend:
            self._announce_event(kind, text)
        self._process_dialogue()

        # 2) meetings: addressed, state-based messages
        posted_meeting = False
        if self.tick % 8 == 0:
            pairs = []
            for i in range(len(self.village)):
                for j in range(i + 1, len(self.village)):
                    dd = self._dist(self.village[i], self.village[j])
                    if dd < 3.0:
                        pairs.append((dd, i, j))
            pairs.sort()
            for dd, i, j in pairs[:1]:
                a, b = self.village[i], self.village[j]
                if self._meeting_message(a, b, dd):
                    posted_meeting = True

        # 3) discoveries: nutrient-rich sector found by a scout/explorer
        if self.tick % 4 == 0:
            for ag in self.village:
                if ag["role"] not in ("Разведчик", "Исследователь", "Навигатор"):
                    continue
                x, y = self._cell(ag)
                sec = self._sector_of(x, y)
                block = self.nutrients[sec[1] * 8 : sec[1] * 8 + 8, sec[0] * 8 : sec[0] * 8 + 8]
                mean_n = float(block.mean())
                if float(self.nutrients[y, x]) >= 0.62 and mean_n >= 0.5 and sec not in self.discoveries:
                    others = [o for o in self.village if o is not ag]
                    target = min(others, key=lambda o: self._dist(ag, o))
                    self.discoveries[sec] = ag["id"]
                    txt = (f"{target['name']}, я в ({x},{y}) ({quadrant_ru(x, y, N)}): здесь богатое питание — "
                           f"{float(self.nutrients[y, x]):.2f} в клетке, в среднем {mean_n:.2f} по сектору {sec[0] + 1}-{sec[1] + 1}. "
                           f"До тебя {self._dist(ag, target):.1f} клеток, моя энергия {ag['energy']:.2f}. Идёшь?")
                    self._ask(ag, target, "find", txt, {"x": x, "y": y})
            # forget sectors that were eaten out so they can be rediscovered later
            for sec in list(self.discoveries):
                block = self.nutrients[sec[1] * 8 : sec[1] * 8 + 8, sec[0] * 8 : sec[0] * 8 + 8]
                if float(block.mean()) < 0.38:
                    del self.discoveries[sec]

        # 4) low energy call for help
        for ag in self.village:
            low = ag["energy"] < 0.35
            if low and not self.low_energy_flag.get(ag["id"], False):
                self.low_energy_flag[ag["id"]] = True
                keeper = self._by_role("Хранитель")
                if keeper is ag:
                    keeper = self._by_role("Медиатор")
                (sx, sy), mean_n, (bx, by) = self._best_nutrient_sector()
                x, y = self._cell(ag)
                txt = (f"{keeper['name']}, у меня энергия упала до {ag['energy']:.2f} в ({x},{y}). "
                       f"Где сейчас больше всего питания? Ближайший богатый участок по полю — около ({bx},{by}), среднее {mean_n:.2f}.")
                self._ask(ag, keeper, "lowhelp", txt, {"x": bx, "y": by})
            elif ag["energy"] > 0.6:
                self.low_energy_flag[ag["id"]] = False

        # 5) Avida births / solved tasks (reported by the geneticist / scientist)
        births_now = self.avida_births - self.prev_births
        self.prev_births = self.avida_births
        self.births_acc += max(0, births_now)
        T = self.avida_tasks
        if self.prev_avida_T is not None and self.tick - self.last_task_post_tick >= 40:
            new_cells = np.argwhere((T != self.prev_avida_T) & (T > self.prev_avida_T))
            if len(new_cells) > 0:
                r, c = (int(v) for v in new_cells[0])
                before = int(self.prev_avida_T[r, c])
                after = int(T[r, c])
                gained = [TASK_NAMES.get(b, str(b)) for b in (1, 2, 4, 8) if (after & b) and not (before & b)]
                gen = self._by_role("Генетик")
                sci = self._by_role("Учёный")
                step = N // self.avida_n
                txt = (f"{sci['name']}, в Avida организм в клетке под-сетки ({c},{r}) (поле ≈({c * step + step // 2},{r * step + step // 2})) "
                       f"стал решать {' и '.join(gained) or TASK_NAMES.get(after, str(after))}; набор задач {before}→{after}. "
                       f"Всего клеток с решёнными задачами: {int(np.count_nonzero(T > 0))}; других клеток с новыми задачами на этом такте: {len(new_cells) - 1}."
                       if len(new_cells) > 1 else
                       f"{sci['name']}, в Avida организм в клетке под-сетки ({c},{r}) (поле ≈({c * step + step // 2},{r * step + step // 2})) "
                       f"стал решать {' и '.join(gained) or TASK_NAMES.get(after, str(after))}; набор задач {before}→{after}. "
                       f"Всего клеток с решёнными задачами: {int(np.count_nonzero(T > 0))}.")
                if self._ask(gen, sci, "task", txt, {"tasks": " и ".join(gained) or TASK_NAMES.get(after, str(after))}):
                    self.last_task_post_tick = self.tick
        self.prev_avida_T = T.copy()

        if self.births_acc >= 1 and self.tick - self.last_birth_post_tick >= 60:
            gen = self._by_role("Генетик")
            obs = self._by_role("Наблюдатель")
            txt = (f"{obs['name']}, за последние {self._ticks_ru(self.tick - self.last_birth_post_tick if self.last_birth_post_tick > 0 else self.tick)} в Avida "
                   f"{self.births_acc} рождений потомков (всего с запуска {self.avida_births}); средняя энергия Avida {float(self.avida_energy.mean()):.2f}.")
            self._ask(gen, obs, "births", txt, {})
            self.births_acc = 0
            self.last_birth_post_tick = self.tick

        # 5b) builder left a nutrient store -> tells the nearest neighbour
        for ag in self.village:
            if ag["role"] == "Строитель" and ag.get("built_tick") == self.tick and self.tick - self.last_built_post >= 50:
                x, y = self._cell(ag)
                others = [o for o in self.village if o is not ag]
                target = min(others, key=lambda o: self._dist(ag, o))
                txt = (f"{target['name']}, я, как строитель, оставил запас питания +0.35 в ({x},{y}); "
                       f"теперь там {float(self.nutrients[y, x]):.2f}. Ты в {self._dist(ag, target):.1f} кл. Заглянешь?")
                if self._ask(ag, target, "built", txt, {"x": x, "y": y}):
                    self.last_built_post = self.tick

        # 5c) toxin under an agent -> warn the nearest neighbour (once per agent per while)
        for ag in self.village:
            if float(ag.get("last_tox", 0.0)) > 0.01 and self.tick - self.warned_toxin.get(ag["id"], -999) >= 40:
                x, y = self._cell(ag)
                others = [o for o in self.village if o is not ag]
                target = min(others, key=lambda o: self._dist(ag, o))
                self.warned_toxin[ag["id"]] = self.tick
                txt = (f"{target['name']}, осторожно: в ({x},{y}) токсин, я получаю урон {float(ag['last_tox']):.3f}, "
                       f"{self._eclause(ag)}. Не заходи сюда. Ты далеко от этого места?")
                self._ask(ag, target, "toxin", txt, {"x": self._cell(target)[0], "y": self._cell(target)[1]})

        # 6) periodic sector report from the observer, only if something measurable changed
        if self.tick - self.last_report_tick >= 45:
            self.last_report_tick = self.tick
            self._observer_report()

    def _observer_report(self) -> None:
        obs = self._by_role("Наблюдатель")
        nav = self._by_role("Навигатор")
        (sx, sy), mean_n, (bx, by) = self._best_nutrient_sector()
        energies = [float(a["energy"]) for a in self.village]
        weakest = min(self.village, key=lambda a: a["energy"])
        snap = {
            "nut": float(self.nutrients.mean()),
            "best": mean_n,
            "tox": float(self.toxin.mean()),
            "emin": min(energies),
            "coop": float((self.last_metrics or {}).get("dishtiny_coop", 0.0)),
            "aevol": float(self.aevol_best_error), "ke": float(self.last_metrics.get("particle_ke", 0.0)) if self.last_metrics else 0.0,
        }
        prev = self.report_snapshot
        self.report_snapshot = snap
        if prev:
            changed = (abs(snap["nut"] - prev["nut"]) >= 0.01 or abs(snap["emin"] - prev["emin"]) >= 0.05
                       or abs(snap["tox"] - prev["tox"]) >= 0.002 or abs(snap["aevol"] - prev["aevol"]) >= 0.003
                       or abs(snap["coop"] - prev["coop"]) >= 0.02)
            if not changed:
                return
        wx, wy = self._cell(weakest)
        parts = [
            f"{nav['name']}, сводка по полю: среднее питание {snap['nut']:.2f}"
            + (f" (было {prev['nut']:.2f})" if prev else ""),
            f"самый богатый сектор вокруг ({bx},{by}) — {mean_n:.2f}",
            f"слабее всех {weakest['name']} ({weakest['role']}) с энергией {weakest['energy']:.2f} в ({wx},{wy})",
        ]
        if snap["tox"] > 0.001:
            ty, tx = np.unravel_index(int(np.argmax(self.toxin)), self.toxin.shape)
            parts.append(f"токсин в среднем {snap['tox']:.3f}, максимум в ({int(tx)},{int(ty)})")
        parts.append(f"ошибка лучшего генома Aevol {snap['aevol']:.4f}, кооперация DISHTINY {snap['coop']:.2f}")
        txt = "; ".join(parts) + "."
        if self._ask(obs, nav, "route", txt[:-1] + ". Поведёшь туда?", {"x": bx, "y": by}):
            pass

    # ------------------------------------------------------------------
    # Диалог деревни: обращение -> ответ адресата на более позднем такте -> действие
    # ------------------------------------------------------------------
    def _dlg_init(self) -> None:
        if getattr(self, "_dlg_ready", False):
            return
        self._dlg_ready = True
        self.inbox: List[Dict[str, Any]] = []
        self.followups: List[Dict[str, Any]] = []
        self.recent_skels: deque = deque(maxlen=40)
        self.warned_toxin: Dict[int, int] = {}
        self.last_invite: Dict[int, int] = {}
        self.last_share_post: Dict[int, int] = {}
        self.last_built_post = -999
        self.reply_stats = {"asked": 0, "answered": 0}

    @staticmethod
    def _ticks_ru(n: int) -> str:
        n = int(n)
        if n % 10 == 1 and n % 100 != 11:
            return f"{n} такт"
        if n % 10 in (2, 3, 4) and n % 100 not in (12, 13, 14):
            return f"{n} такта"
        return f"{n} тактов"

    def _ag(self, aid: int) -> Dict[str, Any]:
        for a in self.village:
            if a["id"] == aid:
                return a
        return self.village[0]

    @staticmethod
    def _skel(text: str) -> str:
        t = re.sub(r"\d+(?:[.,]\d+)?", "#", " ".join(str(text).split()).lower())
        return re.sub(r"[^a-zа-яё# ]", "", t)

    def _pick(self, options: List[str]) -> str:
        return options[int(self.rng.integers(0, len(options)))]

    def _pdist(self, ag: Dict[str, Any], x: float, y: float) -> float:
        N = self.N
        dx = min(abs(ag["x"] - x), N - abs(ag["x"] - x))
        dy = min(abs(ag["y"] - y), N - abs(ag["y"] - y))
        return math.hypot(dx, dy)

    def _bearing(self, ag: Dict[str, Any], x: float, y: float) -> str:
        N = self.N
        dx = ((x - ag["x"] + N / 2) % N) - N / 2
        dy = ((y - ag["y"] + N / 2) % N) - N / 2
        parts = []
        if abs(dy) >= 1.0:
            parts.append("север" if dy < 0 else "юг")
        if abs(dx) >= 1.0:
            parts.append("запад" if dx < 0 else "восток")
        if len(parts) == 2:
            return parts[0] + "о-" + parts[1]
        return parts[0] if parts else "рядом со мной"

    def _nut_at(self, x: float, y: float) -> float:
        return float(self.nutrients[int(y) % self.N, int(x) % self.N])

    def _say(self, sender: str, recipient: str, text: str, channel: str = "village", log_prefix: str = "", reply: bool = False) -> bool:
        text = " ".join(str(text).split())
        if not text:
            return False
        sk = self._skel(text)
        if self._is_repeat(text) or (not reply and sk in self.recent_skels):
            return False
        self.recent_skels.append(sk)
        if not self._post_board(sender, recipient, channel, text):
            return False
        self._log_village(f"{log_prefix}{text}" if log_prefix else text)
        return True

    def _ask(self, frm: Dict[str, Any], to: Dict[str, Any], kind: str, text: str, data: Optional[Dict[str, Any]] = None,
             delay: Optional[int] = None) -> bool:
        """Post an addressed message and queue the recipient's later reply."""
        self._dlg_init()
        if frm is to:
            return False
        if not self._say(self._label(frm), self._label(to), text, log_prefix=f"{frm['name']} → {to['name']}: "):
            return False
        self.inbox.append({
            "to": to["id"], "frm": frm["id"], "kind": kind, "data": dict(data or {}),
            "due": self.tick + (delay if delay is not None else int(self.rng.integers(3, 7))),
            "asked_tick": self.tick, "question": text,
        })
        self.reply_stats["asked"] += 1
        return True

    def _set_goal(self, ag: Dict[str, Any], x: float, y: float, kind: str, ticks: int = 30, **extra: Any) -> None:
        g = {"x": float(x), "y": float(y), "kind": kind, "until": self.tick + ticks, "start_tick": self.tick,
             "d0": self._pdist(ag, x, y)}
        g.update(extra)
        ag["goal"] = g

    def _process_dialogue(self) -> None:
        self._dlg_init()
        # replies that are due
        due = [m for m in self.inbox if m["due"] <= self.tick]
        self.inbox = [m for m in self.inbox if m["due"] > self.tick]
        posted = 0
        for m in due:
            if posted >= 2:
                m["due"] = self.tick + 1
                self.inbox.append(m)
                continue
            try:
                if self._answer(m):
                    posted += 1
                    self.reply_stats["answered"] += 1
            except Exception:
                pass
        # follow-ups: did the agent who promised to act actually do it?
        keep = []
        for f in self.followups:
            if f["check"] > self.tick:
                keep.append(f)
                continue
            try:
                self._followup(f)
            except Exception:
                pass
        self.followups = keep

    def _answer(self, m: Dict[str, Any]) -> bool:
        me = self._ag(m["to"])
        other = self._ag(m["frm"])
        kind = m["kind"]
        d = m["data"]
        x, y = self._cell(me)
        role = me["role"]
        e = float(me["energy"])
        h = float(me.get("last_harvest", 0.0))
        nm = other["name"]
        txt = ""
        action = ""

        if kind in ("find", "invite", "route", "help_route", "lowhelp"):
            tx, ty = float(d["x"]), float(d["y"])
            dist = self._pdist(me, tx, ty)
            nut_there = self._nut_at(tx, ty)
            where = f"({int(tx)},{int(ty)})"
            if kind == "lowhelp" and other["energy"] < 0.5 and e > other["energy"] + 0.15:
                self._set_goal(me, other["x"], other["y"], "help", 35, target_id=other["id"])
                txt = self._pick([
                    f"{nm}, держись, иду к тебе в ({int(other['x'])},{int(other['y'])}) — я в {self._dist(me, other):.1f} кл., у меня энергия {e:.2f}.",
                    f"{nm}, уже направляюсь к тебе; между нами {self._dist(me, other):.1f} кл. Больше всего питания сейчас около {where} ({nut_there:.2f}).",
                ])
                action = "help"
            elif nut_there < 0.3:
                txt = self._pick([
                    f"{nm}, проверил: в {where} питание уже {nut_there:.2f}, место успело обеднеть. Остаюсь в ({x},{y}), тут {self._nut_at(x, y):.2f}.",
                    f"{nm}, спасибо, но в {where} сейчас лишь {nut_there:.2f} питания — не пойду. Я в ({x},{y}).",
                ])
            elif e < 0.3:
                txt = f"{nm}, не дойду: у меня энергия всего {e:.2f}, а до {where} {dist:.1f} кл. Остаюсь в ({x},{y})."
            elif dist <= 3.0:
                txt = self._pick([
                    f"{nm}, я и так рядом с {where} — {dist:.1f} кл., питание там {nut_there:.2f}. Моя добыча сейчас {h:.3f}.",
                    f"{nm}, вижу это место, до него {dist:.1f} кл. У меня в ({x},{y}) питание {self._nut_at(x, y):.2f}, энергия {e:.2f}.",
                ])
            else:
                self._set_goal(me, tx, ty, "food", 32, announcer=other["id"], nut0=nut_there)
                lead = {
                    "Навигатор": f"{nm}, прокладываю курс на {where}: {dist:.1f} кл. на {self._bearing(me, tx, ty)}.",
                    "Собиратель": f"{nm}, иду собирать в {where}, это {dist:.1f} кл. от меня.",
                    "Строитель": f"{nm}, пойду к {where}; если место хорошее, оставлю там запас.",
                    "Хранитель": f"{nm}, проверю {where} и запомню его как запас.",
                    "Разведчик": f"{nm}, проверю {where} сам — {dist:.1f} кл. на {self._bearing(me, tx, ty)}.",
                    "Исследователь": f"{nm}, интересно, иду к {where} ({dist:.1f} кл.).",
                }.get(role, f"{nm}, иду к {where}: {dist:.1f} кл. на {self._bearing(me, tx, ty)}.")
                txt = lead + f" Сейчас я в ({x},{y}), энергия {e:.2f}, питание в цели {nut_there:.2f}."
                action = "food"
            if self._say(self._label(me), self._label(other), txt, log_prefix=f"{me['name']} → {other['name']}: ", reply=True):
                if action == "food":
                    self.followups.append({"who": me["id"], "to": other["id"], "kind": "food", "x": tx, "y": ty,
                                           "check": self.tick + 32, "nut0": nut_there})
                elif action == "help":
                    self.followups.append({"who": me["id"], "to": other["id"], "kind": "help", "check": self.tick + 35,
                                           "e0": float(other["energy"])})
                return True
            return False

        if kind == "toxin":
            tx, ty = float(d["x"]), float(d["y"])
            tox_here = float(self.toxin[y, x])
            if tox_here > 0.03 or float(me.get("last_tox", 0.0)) > 0.005:
                # уходим от максимума токсина
                gy, gx = np.gradient(self.toxin)
                vx, vy = -float(gx[y, x]), -float(gy[y, x])
                nrm = math.hypot(vx, vy) or 1.0
                self._set_goal(me, (x + 8 * vx / nrm) % self.N, (y + 8 * vy / nrm) % self.N, "away", 12)
                txt = f"{nm}, да, я в токсине в ({x},{y}): уровень {tox_here:.2f}, энергия {e:.2f}. Ухожу на {self._bearing(me, (x + 8 * vx / nrm) % self.N, (y + 8 * vy / nrm) % self.N)}."
            else:
                dd_t = self._pdist(me, tx, ty)
                txt = (f"{nm}, у меня в ({x},{y}) токсина почти нет ({tox_here:.2f}); до места, о котором ты пишешь, {dd_t:.1f} кл. "
                       + ("Я далеко, туда не пойду." if dd_t > 8 else "Я неподалёку, буду осторожен."))
            return self._say(self._label(me), self._label(other), txt, log_prefix=f"{me['name']} → {other['name']}: ", reply=True)

        if kind == "weak":
            if e < 0.6 and other["energy"] > e + 0.2:
                txt = f"{nm}, да, мне тяжело: энергия {e:.2f}, добыча за такт {h:.3f} в ({x},{y}). Если подойдёшь, буду рад помощи."
            elif e < 0.6:
                txt = f"{nm}, энергия {e:.2f}, но у тебя {other['energy']:.2f} — справлюсь сам, ищу питание."
            else:
                txt = f"{nm}, уже восстановился: энергия {e:.2f}, в ({x},{y}) добыча {h:.3f}."
            return self._say(self._label(me), self._label(other), txt, log_prefix=f"{me['name']} → {other['name']}: ", reply=True)

        if kind == "share":
            txt = (f"{nm}, спасибо за {float(d.get('give', 0)):.2f} энергии — сейчас у меня {e:.2f}. "
                   f"Я в ({x},{y}), питание здесь {self._nut_at(x, y):.2f}.")
            return self._say(self._label(me), self._label(other), txt, log_prefix=f"{me['name']} → {other['name']}: ", reply=True)

        if kind == "built":
            bx, by = float(d["x"]), float(d["y"])
            dist = self._pdist(me, bx, by)
            nut_there = self._nut_at(bx, by)
            if nut_there >= 0.5 and dist > 3 and e >= 0.3:
                self._set_goal(me, bx, by, "food", 30, announcer=other["id"], nut0=nut_there)
                txt = f"{nm}, отлично, иду к твоему запасу в ({int(bx)},{int(by)}) — {dist:.1f} кл., питание там {nut_there:.2f}."
                ok = self._say(self._label(me), self._label(other), txt, log_prefix=f"{me['name']} → {other['name']}: ", reply=True)
                if ok:
                    self.followups.append({"who": me["id"], "to": other["id"], "kind": "food", "x": bx, "y": by,
                                           "check": self.tick + 30, "nut0": nut_there})
                return ok
            txt = f"{nm}, спасибо, но я в ({x},{y}) — до запаса {dist:.1f} кл., там питание {nut_there:.2f}, у меня {self._nut_at(x, y):.2f}."
            return self._say(self._label(me), self._label(other), txt, log_prefix=f"{me['name']} → {other['name']}: ", reply=True)

        if kind == "task":
            best = int(np.max(self.avida_tasks))
            names = [TASK_NAMES.get(b, str(b)) for b in (1, 2, 4, 8) if best & b]
            mine = f"я в ({x},{y}), добыча {h:.3f}"
            if role == "Учёный":
                txt = self._pick([
                    f"{nm}, записал: {d.get('tasks', 'новая задача')}. Лучший набор задач в Avida сейчас {best} ({', '.join(names) or '—'}); ошибка лучшего генома Aevol {float(self.aevol_best_error):.4f}.",
                    f"{nm}, принято. Сверил с Aevol: ошибка лучшего генома {float(self.aevol_best_error):.4f}; в Avida максимум задач у одной клетки — {best}.",
                ])
            else:
                txt = f"{nm}, учёл про {d.get('tasks', 'новые задачи')}; {mine}, энергия {e:.2f}."
            return self._say(self._label(me), self._label(other), txt, log_prefix=f"{me['name']} → {other['name']}: ", reply=True)

        if kind == "births":
            born = int(self.avida_births)
            weak = min(self.village, key=lambda a: a["energy"])
            txt = self._pick([
                f"{nm}, отметил. С моей стороны: в деревне слабее всех сейчас {weak['name']} ({weak['energy']:.2f}), среднее питание поля {float(self.nutrients.mean()):.2f}.",
                f"{nm}, принял отчёт о рождениях; всего потомков Avida на этот момент {born}. Я в ({x},{y}), энергия {e:.2f}.",
            ])
            return self._say(self._label(me), self._label(other), txt, log_prefix=f"{me['name']} → {other['name']}: ", reply=True)

        if kind == "event":
            k = d.get("event", "")
            if k == "toxin":
                ty_, tx_ = np.unravel_index(int(np.argmax(self.toxin)), self.toxin.shape)
                tox_here = float(self.toxin[y, x])
                if tox_here > 0.03:
                    txt = f"{nm}, токсин задел и меня: в ({x},{y}) уровень {tox_here:.2f}, энергия {e:.2f}."
                else:
                    txt = f"{nm}, я в ({x},{y}), токсина у меня {tox_here:.2f}; максимум поля в ({int(tx_)},{int(ty_)}), до него {self._pdist(me, float(tx_), float(ty_)):.1f} кл."
            elif k == "feed":
                bx, by = int(d.get("x", 0)), int(d.get("y", 0))
                mean_n = self._nut_at(bx, by)
                dist = self._pdist(me, bx, by)
                if dist > 3 and e >= 0.3:
                    self._set_goal(me, bx, by, "food", 30, announcer=other["id"], nut0=mean_n)
                    txt = f"{nm}, вижу новое питание около ({bx},{by}) — {dist:.1f} кл. от меня, иду туда."
                    ok = self._say(self._label(me), self._label(other), txt, log_prefix=f"{me['name']} → {other['name']}: ", reply=True)
                    if ok:
                        self.followups.append({"who": me["id"], "to": other["id"], "kind": "food", "x": bx, "y": by,
                                               "check": self.tick + 30, "nut0": mean_n})
                    return ok
                txt = f"{nm}, я уже рядом с богатым местом ({bx},{by}): {dist:.1f} кл., моя добыча {h:.3f}."
            elif k == "shock":
                txt = f"{nm}, после шока у меня энергия {e:.2f}, я в ({x},{y}); масса Flow-Lenia {float(self.A.sum()):.1f}."
            else:
                txt = f"{nm}, после мутации: ошибка лучшего генома Aevol {float(self.aevol_best_error):.4f}, моя энергия {e:.2f}."
            return self._say(self._label(me), self._label(other), txt, log_prefix=f"{me['name']} → {other['name']}: ", reply=True)
        return False

    def _followup(self, f: Dict[str, Any]) -> None:
        me = self._ag(f["who"])
        other = self._ag(f["to"])
        x, y = self._cell(me)
        if f["kind"] == "food":
            tx, ty = float(f["x"]), float(f["y"])
            dist = self._pdist(me, tx, ty)
            nut = self._nut_at(tx, ty)
            if dist <= 3.0:
                txt = (f"{other['name']}, дошёл до ({int(tx)},{int(ty)}): я в ({x},{y}), питание здесь {self._nut_at(x, y):.2f}, "
                       f"добыча {float(me.get('last_harvest', 0)):.3f}, энергия {me['energy']:.2f}.")
            else:
                txt = (f"{other['name']}, пока не дошёл до ({int(tx)},{int(ty)}): я в ({x},{y}), осталось {dist:.1f} кл., "
                       f"питание в цели теперь {nut:.2f}.")
            self._say(self._label(me), self._label(other), txt, log_prefix=f"{me['name']} → {other['name']}: ", reply=True)
        elif f["kind"] == "help":
            dist = self._dist(me, other)
            if dist <= 3.0 and me["energy"] > other["energy"] + 0.1:
                give = min(0.08, (me["energy"] - other["energy"]) * 0.25)
                me["energy"] = float(me["energy"] - give)
                other["energy"] = float(min(1.0, other["energy"] + give))
                txt = (f"{other['name']}, я рядом ({dist:.1f} кл.) и передаю тебе {give:.2f} энергии: "
                       f"у тебя теперь {other['energy']:.2f}, у меня {me['energy']:.2f}.")
            elif dist <= 3.0:
                txt = f"{other['name']}, я рядом ({dist:.1f} кл.), но делиться нечем: у меня {me['energy']:.2f}, у тебя {other['energy']:.2f}."
            else:
                txt = f"{other['name']}, не успел дойти: между нами ещё {dist:.1f} кл., твоя энергия сейчас {other['energy']:.2f}."
            self._say(self._label(me), self._label(other), txt, log_prefix=f"{me['name']} → {other['name']}: ", reply=True)

    def _meeting_message(self, a: Dict[str, Any], b: Dict[str, Any], dd: float) -> bool:
        self._dlg_init()
        # говорящий — тот, у кого заметнее изменение за такт
        def notab(ag: Dict[str, Any]) -> float:
            return abs(float(ag.get("last_delta", 0.0))) + float(ag.get("last_harvest", 0.0)) + float(ag.get("last_tox", 0.0))
        if notab(b) > notab(a):
            a, b = b, a
        ax, ay = self._cell(a)
        bx, by = self._cell(b)
        ha = float(a.get("last_harvest", 0.0))
        hb = float(b.get("last_harvest", 0.0))

        # 1) передача энергии — реальное действие симуляции
        if b["energy"] < a["energy"] - 0.25 and a["energy"] > 0.6:
            give = min(0.08, (a["energy"] - b["energy"]) * 0.25)
            a["energy"] = float(a["energy"] - give)
            b["energy"] = float(min(1.0, b["energy"] + give))
            txt = (f"{b['name']}, вижу, ты ослаб: у тебя было {b['energy'] - give:.2f}. Передаю {give:.2f} энергии — "
                   f"теперь у тебя {b['energy']:.2f}, у меня {a['energy']:.2f}. Как ты?")
            return self._ask(a, b, "share", txt, {"give": give})

        # 2) предупреждение о токсине у соседа
        if float(b.get("last_tox", 0.0)) > 0.005 and self.tick - self.warned_toxin.get(b["id"], -999) >= 30:
            self.warned_toxin[b["id"]] = self.tick
            txt = (f"{b['name']}, осторожно: ты в ({bx},{by}) получаешь урон от токсина {float(b['last_tox']):.3f}. "
                   f"Я в ({ax},{ay}), у меня токсин {float(self.toxin[ay, ax]):.2f}. Уйдёшь оттуда?")
            return self._ask(a, b, "toxin", txt, {"x": bx, "y": by})
        if float(a.get("last_tox", 0.0)) > 0.005 and self.tick - self.warned_toxin.get(a["id"], -999) >= 30:
            self.warned_toxin[a["id"]] = self.tick
            txt = (f"{b['name']}, я попал в токсин в ({ax},{ay}), урон {float(a['last_tox']):.3f}, {self._eclause(a)}. "
                   f"У тебя в ({bx},{by}) чисто?")
            # адресат отвечает про токсин у себя
            return self._ask(a, b, "toxin", txt, {"x": bx, "y": by})

        # 3) слабый сосед
        if b["energy"] < 0.45:
            (sx, sy), mean_n, (rx, ry) = self._best_nutrient_sector()
            txt = (f"{b['name']}, у тебя энергия всего {b['energy']:.2f}. Ближайший богатый участок — около ({rx},{ry}), "
                   f"там в среднем {mean_n:.2f}. Как ты держишься?")
            return self._ask(a, b, "weak", txt, {"x": rx, "y": ry})

        # 4) приглашение: у говорящего еда, у соседа пусто
        if ha >= 0.03 and hb < 0.01 and self.tick - self.last_invite.get(a["id"], -999) >= 24:
            self.last_invite[a["id"]] = self.tick
            lead = {
                "Собиратель": f"{b['name']}, я тут собираю: добыча {ha:.3f} в ({ax},{ay}).",
                "Строитель": f"{b['name']}, рядом со мной в ({ax},{ay}) есть еда, добыча {ha:.3f}.",
                "Разведчик": f"{b['name']}, нашёл кормёжку в ({ax},{ay}), добыча {ha:.3f}.",
            }.get(a["role"], f"{b['name']}, у меня добыча {ha:.3f} в ({ax},{ay}).")
            txt = lead + f" У тебя в ({bx},{by}) пусто (добыча {hb:.3f}). Подойдёшь? Между нами {dd:.1f} кл."
            return self._ask(a, b, "invite", txt, {"x": ax, "y": ay})

        # 5) иначе — короткое сообщение по роли, без вопроса, редко
        key = (min(a["id"], b["id"]), max(a["id"], b["id"]))
        if self.tick - self.pair_last_tick.get(key, -999) < 40:
            return False
        role = a["role"]
        fa = self._agent_fact(a)
        if role in ("Разведчик", "Исследователь"):
            txt = f"{b['name']}, разведданные: у меня {fa}."
        elif role == "Навигатор":
            txt = f"{b['name']}, отмечаю на карте: у меня {fa}; ты в ({bx},{by}), {dd:.1f} кл. от меня."
        elif role == "Собиратель":
            txt = f"{b['name']}, по сбору: у меня {fa}."
        elif role == "Строитель":
            txt = f"{b['name']}, я рядом, у меня {fa}."
        elif role == "Медиатор":
            txt = f"{b['name']}, сверим наблюдения: у меня {fa}; у тебя добыча {hb:.3f} в ({bx},{by})."
        elif role == "Хранитель":
            txt = f"{b['name']}, по запасам: у меня {fa}; питание в моей клетке {self._nut_at(ax, ay):.2f}."
        elif role == "Наблюдатель":
            txt = f"{b['name']}, наблюдаю: у меня {fa}; среднее питание поля {float(self.nutrients.mean()):.2f}."
        elif role == "Генетик":
            txt = f"{b['name']}, у меня {fa}; в Avida потомков всего {self.avida_births}."
        elif role == "Учёный":
            txt = f"{b['name']}, у меня {fa}; ошибка лучшего генома Aevol {float(self.aevol_best_error):.4f}."
        elif role == "Ткач":
            txt = f"{b['name']}, у меня {fa}; след феромона в моей клетке {float(self.pheromones[ay, ax]):.2f}."
        elif role == "Синтезатор":
            txt = f"{b['name']}, у меня {fa}; активность NCA рядом {float(self.nca[ay, ax, 0]):.2f}."
        else:
            txt = f"{b['name']}, у меня {fa}."
        if not self._say(self._label(a), self._label(b), txt, log_prefix=f"{a['name']} ({a['role']}) → {b['name']} ({b['role']}): "):
            return False
        self.pair_last_tick[key] = self.tick
        return True

    def _announce_event(self, kind: str, text: str) -> None:
        mediator = self._by_role("Медиатор")
        if kind == "user":
            sender = "Главный агент Antlune"
            msg = f"Деревня, Родион написал главному агенту: «{_short(text, 200)}». Учитываем это в поиске."
            self._post_board(sender, "Все агенты", "agent", msg, dedupe=False)
            self._log_village(f"[ДИАЛОГ] {msg}")
            return
        names = {"feed": "питание", "toxin": "токсин", "mutate": "мутация", "shock": "шок"}
        msg = f"Всем: {text[:1].lower() + text[1:]}."
        if kind == "feed":
            (sx, sy), mean_n, (bx, by) = self._best_nutrient_sector()
            nearest = min(self.village, key=lambda ag: (ag["x"] - bx) ** 2 + (ag["y"] - by) ** 2)
            msg += f" Самое богатое место теперь около ({bx},{by}); ближе всех {nearest['name']} ({self._dist(nearest, {'x': bx, 'y': by}):.1f} клеток)."
        elif kind == "toxin":
            ty, tx = np.unravel_index(int(np.argmax(self.toxin)), self.toxin.shape)
            inside = [ag["name"] for ag in self.village if self.toxin[self._cell(ag)[1], self._cell(ag)[0]] > 0.05]
            msg += f" Максимум токсина в ({int(tx)},{int(ty)})." + (f" В зоне токсина: {', '.join(inside)}." if inside else " Никого из деревни в зоне пока нет.")
        elif kind == "shock":
            msg += f" Масса Flow-Lenia сейчас {float(self.A.sum()):.1f}, свободная энергия F={self.free_energy:.4f}."
        elif kind == "mutate":
            msg += f" Ошибка лучшего генома Aevol {self.aevol_best_error:.4f}."
        self._post_board(self._label(mediator), "Все агенты", "event", msg, dedupe=False)
        self._log_village(f"[ЭКСПЕРИМЕНТ · {names.get(kind, kind)}] {msg}")
        # двое ближайших к месту события отвечают позже, исходя из своего состояния
        self._dlg_init()
        if kind == "toxin":
            ty, tx = np.unravel_index(int(np.argmax(self.toxin)), self.toxin.shape)
            px, py = float(tx), float(ty)
        elif kind == "feed":
            (sx, sy), mean_n, (bx, by) = self._best_nutrient_sector()
            px, py = float(bx), float(by)
        else:
            px, py = mediator["x"], mediator["y"]
        near = sorted([a for a in self.village if a is not mediator], key=lambda a: self._pdist(a, px, py))[:2]
        for k, a in enumerate(near):
            self.inbox.append({"to": a["id"], "frm": mediator["id"], "kind": "event", "data": {"event": kind, "x": px, "y": py},
                               "due": self.tick + 3 + 2 * k, "asked_tick": self.tick, "question": msg})
            self.reply_stats["asked"] += 1

    def _consciousness_events(self) -> None:
        self._comm_init()
        # GWT spotlight change -> thought + board notice
        w = self.gwt_winner
        if self.prev_winner and w != self.prev_winner and self.tick - self.last_winner_post_tick >= 30:
            bids = self.gwt_bids
            txt = (f"Внимание организма перешло от модуля «{self._gwt_ru(self.prev_winner)}» к модулю «{self._gwt_ru(w)}»: "
                   f"{self._why_focus(w)}.")
            runner = sorted(bids.items(), key=lambda kv: -kv[1])[1]
            board_txt = txt + f" Ближайший соперник — «{self._gwt_ru(runner[0])}»."
            self._emit_thought(w, txt, "gwt_shift")
            self._post_board(f"Организм · {w}", "Все агенты", "gwt", board_txt)
            self.last_winner_post_tick = self.tick
        if w:
            self.prev_winner = w
        cort = float(self.neuromodulators.get("cortisol", 0.0))
        if cort > 0.6 and not self.prev_cort_high:
            self.prev_cort_high = True
            keeper = self._by_role("Хранитель")
            txt = f"Всем: стресс организма вырос, кортизол {cort:.2f}, F={self.free_energy:.4f}. Хранитель, следи за запасами."
            self._post_board("Организм · HomeostaticMonitor", self._label(keeper), "gwt", txt)
            self._emit_thought("HomeostaticMonitor", f"Мне тревожно: стресс поднялся выше порога, кортизол {cort:.2f}. "
                               f"Токсина в поле в среднем {float(self.toxin.mean()):.3f}. Прошу хранителя {keeper['name']} следить за запасами.", "stress")
        elif cort < 0.4:
            if self.prev_cort_high:
                self._emit_thought("HomeostaticMonitor", f"Стресс отпустил: кортизол снова ниже 0.4 (сейчас {cort:.2f}).", "stress")
            self.prev_cort_high = False
        self._change_thoughts()

    GWT_RU = {
        "FlowLeniaObserver": "наблюдатель Flow-Lenia",
        "ParticleChemist": "химик частиц ALIEN",
        "AvidaEvolutionist": "эволюционист Avida",
        "VillageEthnographer": "этнограф деревни",
        "HomeostaticMonitor": "монитор гомеостаза",
        "UserDialogue": "диалог с Родионом",
    }

    def _thought_init(self) -> None:
        if getattr(self, "_th_ready", False):
            return
        self._th_ready = True
        self.th_base: Optional[Dict[str, float]] = None
        self.th_last_tick = -999
        self.th_last_kind = ""

    def _gwt_ru(self, name: str) -> str:
        return self.GWT_RU.get(name, name)

    def _why_focus(self, w: str) -> str:
        m = self.last_metrics or {}
        nm = self.neuromodulators
        if w == "AvidaEvolutionist":
            return (f"в Avida много решённых задач ({m.get('avida_tasks', 0)} клеток), "
                    f"ошибка лучшего генома Aevol {float(self.aevol_best_error):.4f}")
        if w == "FlowLeniaObserver":
            return (f"рисунок Flow-Lenia меняется: энтропия {self.entropy:.2f}, "
                    f"сдвиг массы {float(m.get('flow_mass_drift', 0.0)):.2f}")
        if w == "ParticleChemist":
            return f"частицы ALIEN движутся активно, кинетическая энергия {float(m.get('particle_ke', 0.0)):.2f}"
        if w == "VillageEthnographer":
            ve = float(np.mean([a["energy"] for a in self.village]))
            return f"деревня требует внимания: средняя энергия агентов {ve:.2f}, следы феромонов {float(self.pheromones.mean()):.3f}"
        if w == "HomeostaticMonitor":
            return f"выросли стресс и неожиданность: кортизол {float(nm.get('cortisol', 0)):.2f}, свободная энергия F={self.free_energy:.4f}"
        if w == "UserDialogue":
            return f"недавно пришло сообщение Родиона: «{_short(self.last_user_stimulus, 80)}»"
        return "его ставка оказалась выше остальных"

    def _metric_suffix(self) -> str:
        nm = self.neuromodulators
        return (f" [E={float(nm.get('energy', 0)):.2f}, DA={float(nm.get('dopamine', 0)):.2f}, "
                f"Cort={float(nm.get('cortisol', 0)):.2f}, LZ={self.lz_complexity:.2f}, F={self.free_energy:.3f}]")

    def _state_snapshot(self) -> Dict[str, float]:
        nm = self.neuromodulators
        return {
            "E": float(nm.get("energy", 0.0)), "DA": float(nm.get("dopamine", 0.0)),
            "C": float(nm.get("cortisol", 0.0)), "S": float(nm.get("serotonin", 0.0)),
            "LZ": float(self.lz_complexity), "F": float(self.free_energy), "Phi": float(self.phi_proxy),
            "mass": float(self.A.sum()), "nut": float(self.nutrients.mean()), "tox": float(self.toxin.mean()),
            "village": float(np.mean([a["energy"] for a in self.village])),
            "aevol": float(self.aevol_best_error), "ke": float(self.last_metrics.get("particle_ke", 0.0)) if self.last_metrics else 0.0,
        }

    def _emit_thought(self, coalition: str, text: str, kind: str) -> None:
        self._record_thought(coalition, text + self._metric_suffix(), "gwt-internal", kind=kind)
        self.th_last_tick = self.tick
        self.th_last_kind = kind

    def _change_thoughts(self) -> None:
        self._thought_init()
        cur = self._state_snapshot()
        if self.th_base is None:
            self.th_base = cur
            return
        if self.tick - self.th_last_tick < 25:
            return
        b = self.th_base
        cands: List[Tuple[float, str, str]] = []  # (priority, text, coalition)
        if abs(cur["C"] - b["C"]) >= 0.12:
            if cur["C"] > b["C"]:
                why = []
                if cur["tox"] > b["tox"] + 0.001:
                    why.append(f"токсина в поле стало больше ({b['tox']:.3f}→{cur['tox']:.3f})")
                if cur["F"] > b["F"] + 0.005:
                    why.append("выросла свободная энергия, то есть среда стала менее предсказуемой")
                if cur["village"] < b["village"] - 0.03:
                    why.append("агенты деревни ослабли")
                cands.append((3.0, f"Стресс организма вырос: кортизол {b['C']:.2f}→{cur['C']:.2f}"
                              + (" — " + ", ".join(why) if why else "") + ".", "HomeostaticMonitor"))
            else:
                cands.append((2.5, f"Организм успокаивается: кортизол снизился с {b['C']:.2f} до {cur['C']:.2f}.", "HomeostaticMonitor"))
        if abs(cur["E"] - b["E"]) >= 0.06:
            verb = "прибавилось" if cur["E"] > b["E"] else "убавилось"
            cands.append((2.0, f"Энергии у организма {verb}: {b['E']:.2f}→{cur['E']:.2f}; средняя энергия деревни {cur['village']:.2f}, "
                          f"среднее питание поля {cur['nut']:.2f}.", "HomeostaticMonitor"))
        if abs(cur["LZ"] - b["LZ"]) >= 0.12:
            if cur["LZ"] > b["LZ"]:
                cands.append((1.8, f"Узор Flow-Lenia стал сложнее: сложность LZ {b['LZ']:.2f}→{cur['LZ']:.2f}.", "FlowLeniaObserver"))
            else:
                cands.append((1.8, f"Узор Flow-Lenia стал однообразнее: сложность LZ {b['LZ']:.2f}→{cur['LZ']:.2f}.", "FlowLeniaObserver"))
        if cur["F"] - b["F"] >= 0.03:
            cands.append((2.2, f"Среда стала неожиданнее для модели: свободная энергия выросла с {b['F']:.3f} до {cur['F']:.3f}.", "HomeostaticMonitor"))
        if abs(cur["mass"] - b["mass"]) / max(1.0, b["mass"]) >= 0.08:
            verb = "выросла" if cur["mass"] > b["mass"] else "уменьшилась"
            cands.append((1.5, f"Масса Flow-Lenia {verb}: {b['mass']:.0f}→{cur['mass']:.0f}.", "FlowLeniaObserver"))
        if abs(cur["Phi"] - b["Phi"]) >= 0.03:
            verb = "усилилась" if cur["Phi"] > b["Phi"] else "ослабла"
            cands.append((1.2, f"Связность между слоями {verb}: Φ {b['Phi']:.2f}→{cur['Phi']:.2f}.", self.gwt_winner))
        if b["aevol"] - cur["aevol"] >= 0.01:
            cands.append((1.3, f"Геномы Aevol стали точнее: ошибка лучшего {b['aevol']:.4f}→{cur['aevol']:.4f}.", "AvidaEvolutionist"))
        if not cands:
            return
        # extra topics beyond Flow-Lenia LZ
        try:
            if abs(cur.get("ke", cur.get("particle_ke", 0.0)) - b.get("ke", b.get("particle_ke", 0.0))) >= 0.25:
                cands.append((1.4, f"Частицы ALIEN движутся иначе: кинетическая энергия {b.get('ke', b.get('particle_ke', 0.0)):.2f}→{cur.get('ke', cur.get('particle_ke', 0.0)):.2f}.", "ParticleChemist"))
        except Exception:
            pass
        try:
            vmsgs = [v for v in list(self.village_log)[:3]]
            if vmsgs and self.tick - getattr(self, "_th_village_tick", -999) >= 60:
                lastv = vmsgs[0].split(": ", 1)[-1]
                cands.append((1.6, f"В деревне обсуждают: «{lastv[:170]}»", "VillageEthnographer"))
                self._th_village_tick = self.tick
        except Exception:
            pass
        if abs(cur.get("nut", 0.0) - b.get("nut", 0.0)) >= 0.015:
            verb = "богаче" if cur["nut"] > b["nut"] else "беднее"
            cands.append((1.4, f"Поле питания стало {verb}: среднее {b['nut']:.2f}→{cur['nut']:.2f}.", "VillageEthnographer"))
        cands.sort(key=lambda c: -c[0])
        recent_coals = [t.get("coalition") for t in list(self.thought_stream)[:3]]
        alt = [c for c in cands if c[2] not in recent_coals]
        if alt and cands[0][2] in recent_coals:
            cands = alt + [c for c in cands if c not in alt]
        _, text, coal = cands[0]
        if len(cands) > 1:
            text += " Ещё: " + cands[1][1][0].lower() + cands[1][1][1:]
        self._emit_thought(coal, text, "state_change")
        self.th_base = cur

    def _record_thought(self, coalition: str, text: str, model: str, kind: str = "thought", ts: Optional[float] = None) -> None:
        entry = {"ts": ts or time.time(), "tick": self.tick, "coalition": coalition, "model": model, "text": text, "kind": kind}
        if self.thought_stream and self._norm(self.thought_stream[0].get("text", "")) == self._norm(text):
            return
        self.thought_stream.appendleft(entry)

    def _load_thoughts_from_db(self) -> None:
        try:
            with sqlite3.connect(self.memory.db_path) as conn:
                rows = conn.execute(
                    "SELECT ts, tick, kind, coalition, salience, free_energy, summary, model FROM episodes "
                    "WHERE kind IN ('conscious_thought','dialogue','experiment','perturbation','user_stimulus') ORDER BY id DESC LIMIT 12"
                ).fetchall()
                ign = conn.execute(
                    "SELECT ts, tick, kind, coalition, salience, free_energy, summary, model FROM episodes "
                    "WHERE kind='gwt_ignition' ORDER BY id DESC LIMIT 40"
                ).fetchall()
            items = list(rows)
            ign = []  # старые «GWT-вспышки» — выгрузки метрик, в поток мыслей не возвращаем
            # keep only ignitions whose coalition or rounded metrics differ from the previous kept one
            last_sig = None
            kept = 0
            for r in ign:
                sig = (r[3], round(float(r[5]), 2), r[6].split("LZ=")[-1][:4] if "LZ=" in r[6] else "")
                if sig != last_sig:
                    items.append(r)
                    last_sig = sig
                    kept += 1
                if kept >= 4:
                    break
            items.sort(key=lambda r: r[0], reverse=True)
            loaded = []
            for ts, tick, kind, coal, sal, fe, summ, model in items[:12]:
                text = summ
                if kind == "perturbation":
                    text = f"Родион вмешался в среду: {summ[:1].lower() + summ[1:]}."
                elif kind == "user_stimulus":
                    text = summ.replace("Стимул от пользователя:", "Родион написал главному агенту:", 1)
                loaded.append({"ts": ts, "tick": tick, "coalition": coal, "model": model or "memory", "text": text, "kind": kind})
            self.thought_stream = deque(loaded, maxlen=25)
        except Exception:
            pass

    def step(self, steps: int = 1) -> Dict[str, Any]:
        with self.lock:
            out: Dict[str, Any] = {}
            for _ in range(max(1, min(steps, 50))):
                self.tick += 1
                bio_mean, mass_drift = self._step_flow_lenia()
                p_ke, p_field = self._step_particles()
                nca_mean = self._step_nca()
                avida_mean, avida_tasks, avida_up = self._step_avida()
                aevol_err = self._step_aevol()
                dish_coop, dish_field = self._step_dishtiny()
                village_e, v_field = self._step_village()
                out = self._step_consciousness(
                    bio_mean,
                    mass_drift,
                    p_ke,
                    p_field,
                    nca_mean,
                    avida_mean,
                    avida_tasks,
                    avida_up,
                    aevol_err,
                    dish_coop,
                    dish_field,
                    village_e,
                    v_field,
                )
            return out

    def inject(self, kind: str, x: Optional[float] = None, y: Optional[float] = None) -> str:
        with self.lock:
            N = self.N
            cx = int(x * N) % N if x is not None else int(self.rng.integers(8, N - 8))
            cy = int(y * N) % N if y is not None else int(self.rng.integers(8, N - 8))
            yy, xx = np.ogrid[:N, :N]
            blob = np.exp(-((xx - cx) ** 2 + (yy - cy) ** 2) / (2.0 * 6.0 ** 2))

            if kind == "feed":
                self.nutrients = np.clip(self.nutrients + 0.75 * blob, 0.0, 1.0)
                self.A = np.clip(self.A + 0.25 * blob, 0.0, 1.5)
                self.initial_mass = float(self.A.sum())
                msg = f"Инъекция питательных веществ в ({cx},{cy})"
            elif kind == "toxin":
                self.toxin = np.clip(self.toxin + 0.9 * blob, 0.0, 1.0)
                msg = f"Внесён стресс-токсин в ({cx},{cy}) — наблюдаем реакцию Free Energy и Active Inference"
            elif kind == "mutate":
                self.p_matrix = np.clip(self.p_matrix + self.rng.normal(0, 0.35, size=(4, 4)), -1.0, 1.0)
                self.nca_w1 += self.rng.normal(0, 0.15, size=self.nca_w1.shape)
                self.aevol_mutation_rate = float(np.clip(self.rng.uniform(0.03, 0.14), 0.02, 0.2))
                self.mu = float(np.clip(self.mu + self.rng.normal(0, 0.015), 0.09, 0.25))
                msg = f"Глобальная мутация правил: mu={self.mu:.3f}, aevol_mut={self.aevol_mutation_rate:.3f}, обновлена матрица ALIEN/NCA"
            elif kind == "shock":
                self.A = np.clip(self.A * 0.65 + 0.35 * self.rng.random((N, N)) * blob, 0.0, 1.2)
                self.initial_mass = float(self.A.sum())
                self.p_vel += self.rng.normal(0, 1.1, size=self.p_vel.shape)
                msg = f"Фазовый шок среды в ({cx},{cy}) — проверка устойчивости и самоорганизации"
            else:
                msg = f"Неизвестное воздействие: {kind}"

            self.memory.add(self.tick, "perturbation", "UserDialogue", 0.9, self.free_energy, msg)
            if kind in ("feed", "toxin", "mutate", "shock"):
                self._thought_init()
                what = {"feed": "добавил питание", "toxin": "внёс токсин", "mutate": "запустил мутацию правил", "shock": "устроил фазовый шок"}[kind]
                self._emit_thought("UserDialogue", f"Родион вмешался в мою среду: {what} в точке ({cx},{cy}). Наблюдаю, как отреагируют слои.", "perturbation")
                self.th_base = self._state_snapshot()
            self.village_log.appendleft(f"t={self.tick}: [ЭКСПЕРИМЕНТ] {msg}")
            if kind in ("feed", "toxin", "mutate", "shock"):
                self._comm_init()
                self.pending_events.append((kind, msg))
            return msg

    def save_snapshot(self, name: str = "") -> str:
        with self.lock:
            safe = "".join(c for c in (name or f"snap_{int(time.time())}") if c.isalnum() or c in "-_")
            path = SNAP_DIR / f"{safe}.npz"
            meta = {
                "tick": self.tick,
                "flow_alpha": self.flow_alpha,
                "mu": self.mu,
                "sigma": self.sigma,
                "initial_mass": self.initial_mass,
                "avida_births": self.avida_births,
                "aevol_mutation_rate": self.aevol_mutation_rate,
                "village": self.village,
                "neuromodulators": self.neuromodulators,
            }
            np.savez_compressed(
                path,
                A=self.A,
                nutrients=self.nutrients,
                pheromones=self.pheromones,
                toxin=self.toxin,
                p_pos=self.p_pos,
                p_vel=self.p_vel,
                p_species=self.p_species,
                p_matrix=self.p_matrix,
                nca=self.nca,
                nca_w1=self.nca_w1,
                nca_w2=self.nca_w2,
                avida_genomes=self.avida_genomes,
                avida_energy=self.avida_energy,
                aevol_genomes=self.aevol_genomes,
                dish_kin=self.dish_kin,
                dish_res=self.dish_res,
                meta_json=np.array(json.dumps(meta, ensure_ascii=False)),
            )
            return safe

    def load_snapshot(self, name: str) -> str:
        with self.lock:
            safe = "".join(c for c in name if c.isalnum() or c in "-_")
            path = SNAP_DIR / f"{safe}.npz"
            if not path.exists():
                raise FileNotFoundError(f"Снимок {safe} не найден")
            d = np.load(path, allow_pickle=False)
            self.A = d["A"]
            self.nutrients = d["nutrients"]
            self.pheromones = d["pheromones"]
            self.toxin = d["toxin"]
            self.p_pos = d["p_pos"]
            self.p_vel = d["p_vel"]
            self.p_species = d["p_species"]
            self.p_matrix = d["p_matrix"]
            self.nca = d["nca"]
            self.nca_w1 = d["nca_w1"]
            self.nca_w2 = d["nca_w2"]
            self.avida_genomes = d["avida_genomes"]
            self.avida_energy = d["avida_energy"]
            self.aevol_genomes = d["aevol_genomes"]
            self.dish_kin = d["dish_kin"]
            self.dish_res = d["dish_res"]
            meta = json.loads(str(d["meta_json"]))
            self.tick = int(meta["tick"])
            self.flow_alpha = float(meta["flow_alpha"])
            self.mu = float(meta["mu"])
            self.sigma = float(meta["sigma"])
            self.initial_mass = float(meta["initial_mass"])
            self.avida_births = int(meta["avida_births"])
            self.aevol_mutation_rate = float(meta["aevol_mutation_rate"])
            self.village = meta["village"]
            self.neuromodulators = meta["neuromodulators"]
            return safe

    def list_snapshots(self) -> List[str]:
        return sorted([p.stem for p in SNAP_DIR.glob("*.npz")], reverse=True)[:30]

    def render_png(self, layer: str = "unified", out_size: int = 384) -> bytes:
        with self.lock:
            N = self.N
            rgb = np.zeros((N, N, 3), dtype=np.float64)

            if layer == "flow":
                v = np.clip(self.A, 0.0, 1.0)
                rgb[:, :, 0] = 0.08 + 0.35 * (v ** 1.5)
                rgb[:, :, 1] = 0.12 + 0.85 * v
                rgb[:, :, 2] = 0.18 + 0.72 * np.sqrt(v)
            elif layer == "nca":
                rgb = np.clip(self.nca, 0.0, 1.0)
            elif layer == "avida":
                step = N // self.avida_n
                e_up = np.repeat(np.repeat(np.clip(self.avida_energy / 1.5, 0.0, 1.0), step, axis=0), step, axis=1)
                t_up = np.repeat(np.repeat(np.clip(self.avida_tasks / 10.0, 0.0, 1.0), step, axis=0), step, axis=1)
                rgb[:, :, 0] = 0.15 + 0.85 * t_up
                rgb[:, :, 1] = 0.10 + 0.75 * e_up
                rgb[:, :, 2] = 0.25 + 0.55 * (1.0 - t_up) * e_up
            elif layer == "dishtiny":
                palette = np.array(
                    [
                        [0.06, 0.08, 0.11],
                        [0.20, 0.82, 0.65],
                        [0.32, 0.62, 0.95],
                        [0.95, 0.72, 0.25],
                        [0.88, 0.38, 0.55],
                        [0.64, 0.48, 0.96],
                        [0.45, 0.90, 0.42],
                    ]
                )
                rgb = palette[self.dish_kin % 7] * (0.35 + 0.65 * np.clip(self.dish_res[:, :, None], 0.0, 1.0))
            elif layer == "pheromones":
                rgb[:, :, 0] = np.clip(self.toxin * 0.95 + self.pheromones * 0.4, 0.0, 1.0)
                rgb[:, :, 1] = np.clip(self.nutrients * 0.85 + self.pheromones * 0.3, 0.0, 1.0)
                rgb[:, :, 2] = np.clip(self.pheromones * 0.95 + 0.12, 0.0, 1.0)
            else:
                v = np.clip(self.A, 0.0, 1.0)
                rgb[:, :, 0] = 0.05 + 0.28 * self.nca[:, :, 0] + 0.85 * self.toxin + 0.18 * self.pheromones
                rgb[:, :, 1] = 0.08 + 0.78 * v + 0.22 * self.nutrients + 0.16 * self.nca[:, :, 1]
                rgb[:, :, 2] = 0.12 + 0.65 * np.sqrt(v) + 0.30 * self.nca[:, :, 2] + 0.45 * self.pheromones

            img_arr = (np.clip(rgb, 0.0, 1.0) * 255).astype(np.uint8)
            img = Image.fromarray(img_arr, mode="RGB").resize((out_size, out_size), Image.Resampling.BILINEAR)
            draw = ImageDraw.Draw(img)
            scale = out_size / float(N)

            if layer in ("unified", "particles"):
                sp_colors = [(110, 245, 205), (120, 185, 255), (255, 200, 95), (255, 115, 165)]
                r_p = 3 if layer == "unified" else 4
                for i in range(self.n_particles):
                    px = int(self.p_pos[i, 0] * scale)
                    py = int(self.p_pos[i, 1] * scale)
                    col = sp_colors[int(self.p_species[i]) % 4]
                    draw.ellipse((px - r_p, py - r_p, px + r_p, py + r_p), fill=col)

            if layer in ("unified", "village"):
                for ag in self.village:
                    vx = int(ag["x"] * scale)
                    vy = int(ag["y"] * scale)
                    draw.ellipse((vx - 5, vy - 5, vx + 5, vy + 5), fill=(255, 255, 255), outline=(255, 205, 80), width=2)
                    if layer == "village":
                        draw.text((vx + 7, vy - 6), ag["name"], fill=(240, 246, 252))

            buf = io.BytesIO()
            img.save(buf, format="PNG")
            return buf.getvalue()

    def build_context_block(self) -> str:
        with self.lock:
            m = self.last_metrics or self.step(1)
            nm = m["neuromodulators"]
            last_thought = self.thought_stream[0]["text"] if self.thought_stream else "Наблюдаю динамику единого поля."
            return (
                "\n[ANTLUNE LIVING ORGANISM — LIVE INTERNAL STATE]\n"
                f"Tick={m['tick']} | Substrates=6+2 (Flow-Lenia α={m['flow_alpha']}, ALIEN Particles, NCA, Avida tasks={m['avida_tasks']}, Aevol err={m['aevol_error']}, DISHTINY coop={m['dishtiny_coop']}, Village E={m['village_energy']})\n"
                f"Homeostasis/Neuromodulators: Energy={nm['energy']}, Dopamine(Curiosity)={nm['dopamine']}, Cortisol(Stress)={nm['cortisol']}, Serotonin(Coherence)={nm['serotonin']}\n"
                f"Consciousness Metrics: FreeEnergy(Surprise)={m['free_energy']}, Entropy={m['entropy']}, LZ76={m['lz_complexity']}, Phi-proxy={m['phi_proxy']}\n"
                f"Global Workspace Spotlight: {m['gwt_winner']} (salience={m['gwt_salience']})\n"
                f"Latest Conscious Reflection: {last_thought[:240]}\n"
                "You are not merely a stateless chatbot: this living artificial-life organism runs underneath you in Antlune. "
                "When relevant (or when Rodion asks how you feel / about artificial life / experiments), speak naturally from this real live telemetry without fabricating numbers.\n"
            )

    def stimulate_from_user(self, text: str) -> Dict[str, Any]:
        with self.lock:
            self.last_user_stimulus = text[:400]
            self.last_user_stimulus_ts = time.time()
            self.pheromones = np.clip(self.pheromones + 0.08, 0.0, 1.0)
            self.memory.add(
                self.tick,
                "user_stimulus",
                "UserDialogue",
                0.85,
                self.free_energy,
                f"Стимул от пользователя: {text[:200]}",
            )
            self._comm_init()
            self._announce_event("user", text)
            self._thought_init()
            self._emit_thought("UserDialogue", f"Родион написал главному агенту: «{_short(text, 140)}». Это сообщение стало для меня внешним стимулом.", "user_stimulus")
            return self.last_metrics or self.step(1)

    def reflect(self, prefer_offline: bool = False) -> Dict[str, Any]:
        ctx = self.build_context_block()
        recent_v = "; ".join(list(self.village_log)[:4])
        messages = [
            {
                "role": "system",
                "content": (
                    "Ты — внутреннее сознание (Global Workspace) живого цифрового организма Antlune, "
                    "объединяющего 6 субстратов искусственной жизни (Flow-Lenia, ALIEN Particle Life, NCA, Avida, Aevol, DISHTINY) "
                    "и деревню автономных агентов. Отвечай коротко (2–4 предложения на русском), живо, научно и конкретно "
                    "по своим реальным метрикам (Free Energy, LZ76, Φ, нейромодуляторы, события в среде)."
                ),
            },
            {
                "role": "user",
                "content": f"{ctx}\nПоследние события деревни: {recent_v or 'спокойный поиск ресурсов'}.\nСформулируй текущую осознанную мысль организма и одну конкретную гипотезу для эксперимента.",
            },
        ]
        txt, model = query_ai_cascade(messages, prefer_offline=prefer_offline, max_tokens=260)
        with self.lock:
            entry = {
                "ts": time.time(),
                "tick": self.tick,
                "coalition": self.gwt_winner,
                "model": model,
                "text": txt,
            }
            entry["kind"] = "conscious_thought"
            self.thought_stream.appendleft(entry)
            self.memory.add(self.tick, "conscious_thought", self.gwt_winner, self.gwt_salience, self.free_energy, txt, model)
            self.memory.add_board(self.tick, f"Организм · {self.gwt_winner}", "Главный агент Antlune", "gwt", txt)
            return entry

    def chat_with_organism(self, user_text: str, prefer_offline: bool = False) -> Dict[str, Any]:
        self.stimulate_from_user(user_text)
        ctx = self.build_context_block()
        recent_mem = "; ".join([e["summary"][:110] for e in self.memory.recent(4)])
        messages = [
            {
                "role": "system",
                "content": (
                    "Ты — живой цифровой организм Antlune, объединяющий искусственную жизнь (Flow-Lenia, ALIEN, NCA, Avida, Aevol, DISHTINY, Village) "
                    "с вычислительной моделью сознания (Global Workspace, Active Inference / Free Energy, нейромодуляторы) и роем ИИ. "
                    "Говори с Родионом по-русски, живо, честно и опирайся на свои реальные текущие показатели и память."
                ),
            },
            {
                "role": "user",
                "content": f"{ctx}\nНедавняя эпизодическая память: {recent_mem}\n\nСообщение Родиона: {user_text}",
            },
        ]
        txt, model = query_ai_cascade(messages, prefer_offline=prefer_offline, max_tokens=450)
        with self.lock:
            entry = {
                "ts": time.time(),
                "tick": self.tick,
                "coalition": "UserDialogue",
                "model": model,
                "text": txt,
            }
            entry["kind"] = "dialogue"
            self.thought_stream.appendleft(entry)
            self.memory.add(self.tick, "dialogue", "UserDialogue", 0.95, self.free_energy, f"Q: {user_text[:120]} -> A: {txt[:220]}", model)
            return {"reply": txt, "model": model, "metrics": self.last_metrics}

    def run_ai_experiment(self, kind: str = "auto", prefer_offline: bool = False) -> Dict[str, Any]:
        baseline = dict(self.last_metrics or self.step(1))
        chosen = kind if kind in ("feed", "toxin", "mutate", "shock") else random.choice(["feed", "toxin", "mutate", "shock"])
        action_msg = self.inject(chosen)
        after = self.step(20)
        dF = round(after["free_energy"] - baseline["free_energy"], 4)
        dLZ = round(after["lz_complexity"] - baseline["lz_complexity"], 3)
        dPhi = round(after["phi_proxy"] - baseline["phi_proxy"], 3)
        dH = round(after["entropy"] - baseline["entropy"], 3)

        messages = [
            {
                "role": "system",
                "content": "Ты — научный ассистент-исследователь искусственной жизни внутри Antlune. Дай краткий (3–4 предложения на русском) научный вывод по реальным результатам эксперимента.",
            },
            {
                "role": "user",
                "content": (
                    f"Эксперимент: {action_msg} (20 шагов эволюции).\n"
                    f"До: F={baseline['free_energy']}, H={baseline['entropy']}, LZ={baseline['lz_complexity']}, Φ={baseline['phi_proxy']}, Avida_tasks={baseline['avida_tasks']}, Aevol_err={baseline['aevol_error']}.\n"
                    f"После: F={after['free_energy']} (Δ={dF:+.4f}), H={after['entropy']} (Δ={dH:+.3f}), LZ={after['lz_complexity']} (Δ={dLZ:+.3f}), Φ={after['phi_proxy']} (Δ={dPhi:+.3f}), Avida_tasks={after['avida_tasks']}, Aevol_err={after['aevol_error']}.\n"
                    "Интерпретируй сдвиг сложности, связности слоёв и свободной энергии."
                ),
            },
        ]
        analysis, model = query_ai_cascade(messages, prefer_offline=prefer_offline, max_tokens=320)
        with self.lock:
            self.thought_stream.appendleft(
                {"ts": time.time(), "tick": self.tick, "coalition": "ExperimentLab", "model": model, "text": f"Эксперимент «{ {'feed': 'питание', 'toxin': 'токсин', 'mutate': 'мутация', 'shock': 'шок'}.get(chosen, chosen) }»: {action_msg}; через 20 шагов ΔF={dF:+.4f}, ΔLZ={dLZ:+.3f}. Вывод: {analysis}", "kind": "experiment"}
            )
            self._post_board("Лаборатория экспериментов", "Все агенты", "experiment",
                             f"{action_msg}; через 20 шагов: ΔF={dF:+.4f}, ΔLZ={dLZ:+.3f}, ΔΦ={dPhi:+.3f}, ΔH={dH:+.3f}. Вывод ({model}): {_short(analysis, 400)}",
                             dedupe=False)
            self.memory.add(self.tick, "experiment", "ExperimentLab", 0.92, after["free_energy"], f"{action_msg} | ΔF={dF:+.4f}, ΔLZ={dLZ:+.3f}, ΔΦ={dPhi:+.3f} | {analysis[:240]}", model)
        return {
            "kind": chosen,
            "action": action_msg,
            "baseline": baseline,
            "after": after,
            "deltas": {"free_energy": dF, "lz_complexity": dLZ, "phi_proxy": dPhi, "entropy": dH},
            "analysis": analysis,
            "model": model,
        }


    def _read_v2_sources(self) -> Dict[str, Any]:
        """Read FARULEV Engine v2 audit log + leads DB from WSL (read-only)."""
        now = time.time()
        cache = getattr(self, "_ext_cache", None)
        if cache and now - cache[0] < 10.0:
            return cache[1]
        data: Dict[str, Any] = {"audit": [], "leads": [], "inbox": []}
        flags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
        try:
            p = subprocess.run(["wsl.exe", "-d", WSL_DISTRO, "-u", "root", "--", "cat", V2_AUDIT],
                               capture_output=True, timeout=6, creationflags=flags)
            if p.returncode == 0:
                for line in p.stdout.decode("utf-8", errors="replace").splitlines():
                    line = line.strip()
                    if line:
                        try:
                            data["audit"].append(json.loads(line))
                        except Exception:
                            pass
        except Exception:
            pass
        try:
            q = ("import sqlite3, json\n"
                 "c = sqlite3.connect('file:" + V2_DB + "?mode=ro', uri=True)\n"
                 "c.row_factory = sqlite3.Row\n"
                 "leads = [dict(r) for r in c.execute('select id, created_at, track, org, email, phone, telegram, status, sent_channel, sent_at from leads')]\n"
                 "inbox = [dict(r) for r in c.execute('select message_id, processed_at, action from processed_inbox')]\n"
                 "print(json.dumps({'leads': leads, 'inbox': inbox}, ensure_ascii=False))\n")
            p = subprocess.run(["wsl.exe", "-d", WSL_DISTRO, "-u", "root", "--", "python3", "-c", q],
                               capture_output=True, timeout=8, creationflags=flags)
            if p.returncode == 0:
                d = json.loads(p.stdout.decode("utf-8", errors="replace").strip() or "{}")
                data["leads"] = d.get("leads") or []
                data["inbox"] = d.get("inbox") or []
        except Exception:
            pass
        self._ext_cache = (now, data)
        return data

    def fetch_external_activity(self) -> List[Dict[str, Any]]:
        data = self._read_v2_sources()
        rows: List[Dict[str, Any]] = []
        idle_cycles = 0
        audit = sorted(data.get("audit") or [], key=lambda d: _iso_epoch(d.get("timestamp")), reverse=True)
        for d in audit:
            text = describe_v2_audit(d)
            ts = local_time_str(d.get("timestamp"))
            if not text or not ts:
                continue
            if d.get("action") == "CYCLE_DONE":
                reason = str(d.get("reason") or "")
                if "discovered=0 sent=0 inbox=0" in reason:
                    idle_cycles += 1
                    if idle_cycles > 1:
                        continue  # keep only the latest idle cycle, older identical ones add nothing
                    if idle_cycles == 1:
                        n_idle = sum(1 for x in audit if x.get("action") == "CYCLE_DONE" and "discovered=0 sent=0 inbox=0" in str(x.get("reason") or ""))
                        if n_idle > 1:
                            text += f" (пустых циклов подряд в журнале: {n_idle})"
            tr = str(d.get("track") or "")
            rows.append({
                "source": "Antlune v2 · " + (TRACK_RU.get(tr, tr) if tr and tr != "all" else "система"),
                "time": ts,
                "text": text,
                "_epoch": _iso_epoch(d.get("timestamp")),
            })
        for ld in data.get("leads") or []:
            org = _short(ld.get("org") or "", 80)
            if not org:
                continue
            status = str(ld.get("status") or "")
            tr = TRACK_RU.get(str(ld.get("track") or ""), str(ld.get("track") or ""))
            contact = ld.get("email") or ld.get("telegram") or ld.get("phone") or ""
            if status == "sent" and ld.get("sent_at"):
                when = ld.get("sent_at")
                ch = CHANNEL_RU.get(str(ld.get("sent_channel") or ""), str(ld.get("sent_channel") or ""))
                text = f"Лид «{org}» ({tr}): отправлено" + (f" через {ch}" if ch else "") + (f", контакт {contact}" if contact else "")
            else:
                when = ld.get("created_at")
                text = f"Лид «{org}» ({tr}): статус — {LEAD_STATUS_RU.get(status, status or 'неизвестен')}" + (f", контакт {contact}" if contact else "")
            ts = local_time_str(when)
            if not ts:
                continue
            rows.append({"source": "Antlune v2 · лиды", "time": ts, "text": text, "_epoch": _iso_epoch(when)})
        rows.sort(key=lambda r: r["_epoch"], reverse=True)
        out: List[Dict[str, Any]] = []
        seen = set()
        for r in rows:
            key = (r["time"], r["text"])
            if key in seen or not r["text"].strip():
                continue
            seen.add(key)
            out.append({"source": r["source"], "time": r["time"], "text": f"{r['time']} — {r['text']}"})
            if len(out) >= 14:
                break
        if not out:
            # fallback: terrarium feed from the main agent, mapped by its real field names
            try:
                with urllib.request.urlopen("http://127.0.0.1:18477/api/terrarium", timeout=0.8) as rr:
                    td = json.loads(rr.read().decode("utf-8", errors="replace"))
                for ev in (td.get("events") or [])[:12]:
                    text = " — ".join(x for x in (_short(ev.get("title"), 120), _short(ev.get("detail"), 160)) if x)
                    ts = local_time_str(ev.get("at"))
                    if text and ts:
                        out.append({"source": str(ev.get("source") or "Antlune"), "time": ts, "text": f"{ts} — {text}"})
            except Exception:
                pass
        return out

    def build_live_activity(self) -> Dict[str, Any]:
        with self.lock:
            m = self.last_metrics or self.step(1)
            board = self.board_for_display(30)
            if not board:
                phi = m["phi_proxy"]
                fe = m["free_energy"]
                self.memory.add_board(
                    self.tick,
                    "Организм · GWT",
                    "Все агенты",
                    "system",
                    f"Единый цифровой организм активен (t={self.tick}, Φ={phi:.2f}, F={fe:.4f}). 12 резидентов деревни исследуют поле.",
                )
                board = self.memory.recent_board(30)
            ext = self.fetch_external_activity()
            return {
                "tick": m["tick"],
                "metrics": m,
                "village_log": list(self.village_log)[:15],
                "thoughts": [t for t in self.thought_stream if not str(t.get("text", "")).startswith("GWT-вспышка")][:10],
                "board": board,
                "external": ext,
            }

    def board_for_display(self, limit: int = 30) -> List[Dict[str, Any]]:
        rows = self.memory.recent_board(limit * 3)
        out = []
        for r in rows:
            t = str(r.get("text") or "").strip()
            if not t or t.startswith("Обмен координатами поля и ресурсами"):
                continue  # legacy template rows / blanks are not shown
            r = dict(r)
            r["time"] = datetime.fromtimestamp(float(r["ts"]), tz=LOCAL_TZ).strftime("%d.%m %H:%M:%S")
            out.append(r)
            if len(out) >= limit:
                break
        return out

    def build_narration_ru(self) -> str:
        with self.lock:
            m = self.last_metrics or self.step(1)
            nm = m["neuromodulators"]
            mood = "спокойно и согласованно" if nm["cortisol"] < 0.35 else ("напряжённо, идёт адаптация к стрессу" if nm["cortisol"] > 0.6 else "активно и любознательно")
            last_v = self.village_log[0] if self.village_log else "резиденты деревни исследуют градиенты питательного поля"
            last_th = self.thought_stream[0]["text"][:180] if self.thought_stream else "глобальное рабочее пространство отслеживает динамику всех шести субстратов"
            e_pct = int(nm["energy"] * 100)
            da_pct = int(nm["dopamine"] * 100)
            c_pct = int(nm["cortisol"] * 100)
            fe = m["free_energy"]
            lz = m["lz_complexity"]
            phi = m["phi_proxy"]
            gwt = m["gwt_winner"]
            tk = m["tick"]
            return (
                f"Сводка организма Антлун. Такт {tk}. Состояние {mood}. "
                f"Энергия {e_pct} процентов, любопытство {da_pct} процентов, стресс {c_pct} процентов. "
                f"Свободная энергия {fe:.3f}, сложность Лемпеля-Зива {lz:.2f}, связность слоёв Фи {phi:.2f}. "
                f"В фокусе сознания сейчас модуль {gwt}. "
                f"В виртуальной деревне: {last_v}. "
                f"Последняя мысль организма: {last_th}."
            )

    def board_state_brief(self) -> str:
        with self.lock:
            lines = []
            for ag in self.village:
                x, y = self._cell(ag)
                lines.append(f"{ag['name']} ({ag['role']}) в ({x},{y}), энергия {ag['energy']:.2f}, за последний такт добыча {float(ag.get('last_harvest', 0.0)):.3f}")
            recent = [f"[t={r['tick']}] {r['sender']} → {r['recipient']}: {r['text']}" for r in self.board_for_display(8)]
            (sx, sy), mean_n, (bx, by) = self._best_nutrient_sector()
            return (
                "Резиденты деревни сейчас:\n- " + "\n- ".join(lines)
                + f"\nПоле: среднее питание {float(self.nutrients.mean()):.2f}, самый богатый участок около ({bx},{by}) ({mean_n:.2f}), средний токсин {float(self.toxin.mean()):.3f}."
                + "\nПоследние сообщения на доске:\n- " + ("\n- ".join(recent) if recent else "нет")
            )

    def board_post(self, sender: str, recipient: str, text: str, trigger_reply: bool = True, prefer_offline: bool = False) -> Dict[str, Any]:
        with self.lock:
            self.memory.add_board(self.tick, sender or "Родион", recipient or "Все агенты", "user", text)
        reply_entry = None
        if trigger_reply and text.strip():
            ctx = self.build_context_block()
            brief = self.board_state_brief()
            msgs = [
                {"role": "system", "content": (
                    "Ты — совет агентов виртуальной деревни Antlune (12 резидентов: Ария-Исследователь, Вектор-Собиратель, Нова-Учёный, "
                    "Кай-Строитель, Лира-Медиатор, Орион-Ткач, Эхо-Наблюдатель, Сол-Хранитель, Талия-Генетик, Рей-Разведчик, Вега-Синтезатор, Зефир-Навигатор) "
                    "и вычислительного организма (Global Workspace). Тебе пишут задачу на Доске агентов. Ответь по-русски, 2–4 предложения, "
                    "строго по этой задаче: назови конкретных резидентов по именам и что именно каждый сделает, опираясь ТОЛЬКО на приведённые реальные данные "
                    "(позиции, энергия, питание, метрики). Не выдумывай факты и числа, которых нет в данных. Если задача не про симуляцию, "
                    "ответь по существу задачи и скажи, какие данные организма к ней относятся."
                )},
                {"role": "user", "content": f"{ctx}\n{brief}\n\nЗадача на Доске агентов от {sender} для {recipient}: {text}"},
            ]
            ans, mdl = query_ai_cascade(msgs, prefer_offline=prefer_offline, max_tokens=300)
            if mdl == "internal-reflex" or not ans.strip():
                with self.lock:
                    weakest = min(self.village, key=lambda a: a["energy"])
                    (sx, sy), mean_n, (bx, by) = self._best_nutrient_sector()
                    ans = (f"Ответ совета по задаче «{_short(text, 160)}» (без LLM, по текущему состоянию, t={self.tick}): "
                           f"слабее всех {weakest['name']} ({weakest['role']}), энергия {weakest['energy']:.2f}; "
                           f"самый богатый участок питания около ({bx},{by}), среднее {mean_n:.2f}; "
                           f"в фокусе GWT {self.gwt_winner}. Языковая модель сейчас недоступна, поэтому распределение шагов не сформулировано.")
            with self.lock:
                self.memory.add_board(self.tick, f"Совет агентов ({mdl})", sender or "Все агенты", "reply", ans)
                reply_entry = {"sender": f"Совет агентов ({mdl})", "text": ans, "model": mdl}
        return {"ok": True, "board": self.board_for_display(30), "reply": reply_entry}

    def full_state(self) -> Dict[str, Any]:
        with self.lock:
            m = self.last_metrics or self.step(1)
            return {
                "status": "ok",
                "running": self.running,
                "speed": self.speed,
                "metrics": m,
                "history": list(self.metric_history)[-60:],
                "village": self.village,
                "village_log": list(self.village_log)[:15],
                "thoughts": list(self.thought_stream)[:15],
                "episodes": self.memory.recent(10),
                "snapshots": self.list_snapshots(),
            }


import AntluneFreeChoice
AntluneFreeChoice.install(UnifiedOrganism, sys.modules[__name__])

ORGANISM: Optional[UnifiedOrganism] = None


def _sim_loop() -> None:
    assert ORGANISM is not None
    while True:
        try:
            if ORGANISM.running:
                ORGANISM.step(max(1, int(round(ORGANISM.speed))))
            time.sleep(0.18 if ORGANISM.running else 0.35)
        except Exception:
            time.sleep(0.5)


class Handler(BaseHTTPRequestHandler):
    def log_message(self, fmt: str, *args: Any) -> None:
        return

    def _send_json(self, code: int, obj: Any) -> None:
        raw = json.dumps(obj, ensure_ascii=False).encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(raw)))
        self.end_headers()
        self.wfile.write(raw)

    def _read_json(self) -> Dict[str, Any]:
        n = int(self.headers.get("Content-Length", "0") or "0")
        if n <= 0:
            return {}
        return json.loads(self.rfile.read(n).decode("utf-8", errors="replace"))

    def do_GET(self) -> None:
        assert ORGANISM is not None
        parsed = urllib.parse.urlparse(self.path)
        path = parsed.path
        qs = urllib.parse.parse_qs(parsed.query)
        try:
            if path == "/health":
                self._send_json(200, {"status": "ok", "service": "antlune-organism", "tick": ORGANISM.tick, "running": ORGANISM.running})
            elif path == "/api/organism/state":
                self._send_json(200, ORGANISM.full_state())
            elif path == "/api/board/live":
                self._send_json(200, ORGANISM.build_live_activity())
            elif path == "/api/observer/narration":
                self._send_json(200, {"text": ORGANISM.build_narration_ru(), "tick": ORGANISM.tick})
            elif path == "/api/edge/scan":
                self._send_json(200, EdgeService.scan_hardware_and_models())
            elif path == "/api/freechoice/status":
                self._send_json(200, ORGANISM.free.status())
            elif path == "/api/organism/context":
                self._send_json(200, {"context": ORGANISM.build_context_block(), "metrics": ORGANISM.last_metrics})
            elif path == "/api/organism/frame":
                layer = (qs.get("layer") or ["unified"])[0]
                size = int((qs.get("size") or ["384"])[0])
                size = max(128, min(640, size))
                png = ORGANISM.render_png(layer=layer, out_size=size)
                self.send_response(200)
                self.send_header("Content-Type", "image/png")
                self.send_header("Content-Length", str(len(png)))
                self.send_header("Cache-Control", "no-store")
                self.end_headers()
                self.wfile.write(png)
            else:
                self._send_json(404, {"error": "not found"})
        except Exception as exc:
            self._send_json(500, {"error": str(exc)})

    def do_POST(self) -> None:
        assert ORGANISM is not None
        path = urllib.parse.urlparse(self.path).path
        try:
            body = self._read_json()
            if path == "/api/organism/control":
                act = str(body.get("action", ""))
                if act == "pause":
                    ORGANISM.running = False
                    self._send_json(200, {"ok": True, "running": False})
                elif act == "resume":
                    ORGANISM.running = True
                    self._send_json(200, {"ok": True, "running": True})
                elif act == "step":
                    n = int(body.get("steps", 1))
                    self._send_json(200, {"ok": True, "metrics": ORGANISM.step(n)})
                elif act == "reset":
                    ORGANISM.reset(seed=int(time.time()) % 100000)
                    self._send_json(200, {"ok": True, "metrics": ORGANISM.step(1)})
                elif act == "speed":
                    ORGANISM.speed = float(np.clip(float(body.get("value", 1.0)), 1.0, 6.0))
                    self._send_json(200, {"ok": True, "speed": ORGANISM.speed})
                elif act == "flow_alpha":
                    ORGANISM.flow_alpha = float(np.clip(float(body.get("value", 0.85)), 0.0, 1.0))
                    self._send_json(200, {"ok": True, "flow_alpha": ORGANISM.flow_alpha})
                elif act == "inject":
                    msg = ORGANISM.inject(str(body.get("kind", "feed")), body.get("x"), body.get("y"))
                    self._send_json(200, {"ok": True, "message": msg})
                elif act == "snapshot_save":
                    name = ORGANISM.save_snapshot(str(body.get("name", "")))
                    self._send_json(200, {"ok": True, "name": name, "snapshots": ORGANISM.list_snapshots()})
                elif act == "snapshot_load":
                    name = ORGANISM.load_snapshot(str(body.get("name", "")))
                    self._send_json(200, {"ok": True, "name": name, "metrics": ORGANISM.step(1)})
                else:
                    self._send_json(400, {"error": f"unknown action {act}"})
            elif path == "/api/organism/think":
                res = ORGANISM.reflect(prefer_offline=bool(body.get("offline", False)))
                self._send_json(200, res)
            elif path == "/api/organism/chat":
                text = str(body.get("text", "")).strip()
                if not text:
                    self._send_json(400, {"error": "empty text"})
                    return
                res = ORGANISM.chat_with_organism(text, prefer_offline=bool(body.get("offline", False)))
                self._send_json(200, res)
            elif path == "/api/organism/stimulus":
                text = str(body.get("text", "")).strip()
                m = ORGANISM.stimulate_from_user(text)
                self._send_json(200, {"ok": True, "metrics": m})
            elif path == "/api/board/post":
                res = ORGANISM.board_post(str(body.get("sender", "Родион")), str(body.get("recipient", "Все агенты")), str(body.get("text", "")), trigger_reply=bool(body.get("trigger_reply", True)), prefer_offline=bool(body.get("offline", False)))
                self._send_json(200, res)
            elif path == "/api/edge/chat":
                res = EdgeService.edge_chat(str(body.get("prompt", "")), model=str(body.get("model", "qwen3.5:4b")), system_prompt=str(body.get("system_prompt", "")), temperature=float(body.get("temperature", 0.7)), max_tokens=int(body.get("max_tokens", 512)))
                self._send_json(200, res)
            elif path == "/api/edge/image":
                res = EdgeService.ask_image(str(body.get("path", "")), str(body.get("question", "Опиши изображение подробно.")))
                self._send_json(200, res)
            elif path == "/api/edge/audio":
                res = EdgeService.audio_scribe(str(body.get("path", "")), str(body.get("language", "auto")))
                self._send_json(200, res)
            elif path == "/api/organism/experiment":
                kind = str(body.get("kind", "auto"))
                res = ORGANISM.run_ai_experiment(kind=kind, prefer_offline=bool(body.get("offline", False)))
                self._send_json(200, res)
            else:
                self._send_json(404, {"error": "not found"})
        except Exception as exc:
            self._send_json(500, {"error": str(exc)})


def run_selftest() -> None:
    """Comprehensive automated verification of all 6+ ALife layers, consciousness metrics, snapshots & rendering."""
    org = UnifiedOrganism(size=64, seed=7)
    org.step(1)
    m2 = org.step(15)
    assert m2["tick"] == 16, f"Expected tick 16, got {m2['tick']}"
    assert m2["flow_mass_drift"] < 25.0, f"Flow-Lenia mass drift too large: {m2['flow_mass_drift']}"
    assert 0.0 <= m2["entropy"] <= 1.0
    assert 0.0 < m2["lz_complexity"] <= 1.5
    assert 0.0 <= m2["phi_proxy"] <= 1.0
    assert m2["free_energy"] >= 0.0
    assert m2["avida_energy"] > 0.0
    assert m2["aevol_error"] < 1.0
    assert m2["gwt_winner"] in m2["gwt_bids"]

    org.inject("toxin", 0.5, 0.5)
    m3 = org.step(5)
    assert m3["neuromodulators"]["cortisol"] >= m2["neuromodulators"]["cortisol"] * 0.5

    snap = org.save_snapshot("selftest_snap")
    saved_tick = org.tick
    org.step(5)
    assert org.tick == saved_tick + 5
    org.load_snapshot(snap)
    assert org.tick == saved_tick

    for layer in ("unified", "flow", "particles", "nca", "avida", "dishtiny", "village", "pheromones"):
        png = org.render_png(layer=layer, out_size=256)
        assert png[:8] == b"\x89PNG\r\n\x1a\n" and len(png) > 500, f"Bad PNG for layer {layer}"

    ctx = org.build_context_block()
    assert "ANTLUNE LIVING ORGANISM" in ctx and "FreeEnergy" in ctx
    print("SELFTEST_PASS", json.dumps({"tick": m2["tick"], "F": m2["free_energy"], "LZ": m2["lz_complexity"], "Phi": m2["phi_proxy"], "H": m2["entropy"], "gwt": m2["gwt_winner"], "avida_tasks": m2["avida_tasks"], "aevol_err": m2["aevol_error"]}, ensure_ascii=False))


def main() -> None:
    if "--selftest" in sys.argv:
        run_selftest()
        return
    global ORGANISM
    ORGANISM = UnifiedOrganism(size=64, seed=42)
    ORGANISM.step(3)
    t = threading.Thread(target=_sim_loop, daemon=True)
    t.start()
    ORGANISM.free.start()
    srv = ThreadingHTTPServer(("127.0.0.1", PORT), Handler)
    print(f"AntluneOrganism listening on http://127.0.0.1:{PORT}", flush=True)
    srv.serve_forever()


if __name__ == "__main__":
    main()
