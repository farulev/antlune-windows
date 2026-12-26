#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
Antlune Embodied Brain Chat & Continual Learning Service (127.0.0.1:18483)
Connects FlyMind (138K FlyWire connectome, :18481) and WormMind (302 OpenWorm connectome, :18482)
to local Ollama models with episodic RAG, online behavioral weight updates, LoRA dataset export,
and real Ollama custom model consolidation (antlune-fly-mind / antlune-worm-mind).
Creator: Rodion Farulev (FARULEV)
"""
import json
import math
import os
import re
import threading
import time
import urllib.error
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs, urlparse

PORT = int(os.environ.get("ANTLUNE_EMBODIED_PORT", "18483"))
DATA_DIR = os.environ.get("ANTLUNE_EMBODIED_DIR", r"D:\FARULEV\Antlune-Embodied")
os.makedirs(DATA_DIR, exist_ok=True)

FLYMIND_BASE = "http://127.0.0.1:18481"
WORMMIND_BASE = "http://127.0.0.1:18482"

OLLAMA_BASES = [
    os.environ.get("ANTLUNE_OLLAMA_BASE", "http://172.24.80.1:11434").rstrip("/"),
    "http://127.0.0.1:11434",
]
OPENAI_FALLBACK = "http://127.0.0.1:18400/v1/chat/completions"
BASE_MODELS = ["qwen3.5:4b", "gemma4:latest"]

LOCK = threading.Lock()


def sanitize_no_emdash(text: str) -> str:
    if not text:
        return ""
    return text.replace("\u2014", " - ").replace("\u2013", "-").replace("  -  ", " - ")


def http_json(url: str, method: str = "GET", payload=None, timeout: float = 4.0):
    data = None
    headers = {"Accept": "application/json"}
    if payload is not None:
        data = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        headers["Content-Type"] = "application/json; charset=utf-8"
    req = urllib.request.Request(url, data=data, headers=headers, method=method)
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        raw = resp.read().decode("utf-8", errors="replace")
        return json.loads(raw) if raw.strip() else {}


def exp_path(org: str) -> str:
    return os.path.join(DATA_DIR, f"{org}_experience.jsonl")


def weights_path(org: str) -> str:
    return os.path.join(DATA_DIR, f"{org}_weights.json")


def meta_path(org: str) -> str:
    return os.path.join(DATA_DIR, f"{org}_training_meta.json")


def lora_path(org: str) -> str:
    return os.path.join(DATA_DIR, f"{org}_lora_dataset.jsonl")


def custom_model_name(org: str) -> str:
    return "antlune-fly-mind" if org == "fly" else "antlune-worm-mind"


def load_weights(org: str) -> dict:
    p = weights_path(org)
    default = {
        "curiosity": 0.65,
        "sociability": 0.60,
        "caution": 0.35,
        "reward_sensitivity": 0.70,
        "valence_ema": 0.05,
        "interaction_count": 0,
        "learned_topics": [],
    }
    if os.path.exists(p):
        try:
            with open(p, "r", encoding="utf-8") as f:
                d = json.load(f)
            default.update(d)
        except Exception:
            pass
    return default


def save_weights(org: str, w: dict):
    with open(weights_path(org), "w", encoding="utf-8") as f:
        json.dump(w, f, ensure_ascii=False, indent=2)


def load_meta(org: str) -> dict:
    p = meta_path(org)
    if os.path.exists(p):
        try:
            with open(p, "r", encoding="utf-8") as f:
                return json.load(f)
        except Exception:
            pass
    return {
        "custom_model": custom_model_name(org),
        "trained": False,
        "last_trained_at": None,
        "experiences_used": 0,
        "lora_path": lora_path(org),
    }


def save_meta(org: str, m: dict):
    with open(meta_path(org), "w", encoding="utf-8") as f:
        json.dump(m, f, ensure_ascii=False, indent=2)


def load_experiences(org: str, limit: int = 500) -> list:
    p = exp_path(org)
    if not os.path.exists(p):
        return []
    rows = []
    try:
        with open(p, "r", encoding="utf-8") as f:
            for line in f:
                line = line.strip()
                if not line:
                    continue
                try:
                    rows.append(json.loads(line))
                except Exception:
                    continue
    except Exception:
        return []
    return rows[-limit:]


def append_experience(org: str, record: dict):
    p = exp_path(org)
    with open(p, "a", encoding="utf-8") as f:
        f.write(json.dumps(record, ensure_ascii=False) + "\n")


def tokenize(text: str) -> set:
    return set(re.findall(r"[a-zA-Zа-яА-ЯёЁ0-9]{3,}", (text or "").lower()))


def retrieve_memories(org: str, query: str, top_k: int = 4) -> list:
    exps = load_experiences(org, limit=300)
    if not exps:
        return []
    q_tok = tokenize(query)
    scored = []
    n = len(exps)
    for idx, rec in enumerate(exps):
        txt = (rec.get("user") or "") + " " + (rec.get("assistant") or "")
        tok = tokenize(txt)
        overlap = len(q_tok & tok) / float(max(1, len(q_tok)))
        recency = 0.25 * ((idx + 1) / float(max(1, n)))
        salience = 0.15 * abs(float(rec.get("reward_delta", 0.0)))
        scored.append((overlap + recency + salience, rec))
    scored.sort(key=lambda x: x[0], reverse=True)
    return [r for _, r in scored[:top_k]]


def fetch_fly_telemetry() -> dict:
    try:
        st = http_json(FLYMIND_BASE + "/api/flymind/state", timeout=2.5)
    except Exception as e:
        return {"online": False, "error": str(e), "organism": "fly"}

    specimens = st.get("specimens") or []
    active_id = st.get("active_id")
    spec = None
    for s in specimens:
        if s.get("id") == active_id:
            spec = s
            break
    if spec is None and specimens:
        spec = specimens[0]
    spec = spec or {}

    hormones = spec.get("hormones") or st.get("hormones") or {}
    brain = st.get("brain") or {}
    sensory = st.get("sensory") or {}
    trials = st.get("trials") or {}
    active_trials = [k for k, v in trials.items() if v] if isinstance(trials, dict) else []

    return {
        "online": True,
        "organism": "fly",
        "paused": bool(st.get("paused", False)),
        "name": spec.get("name") or "Drosophila #1",
        "neurons": int(spec.get("n_neurons") or brain.get("total_neurons") or 138639),
        "behavior": str(spec.get("behavior") or "exploring"),
        "life_stage": str(spec.get("life_stage") or "adult"),
        "age_days": round(float(spec.get("age_days") or 0.0), 2),
        "energy": round(float(hormones.get("energy", 0.7)), 3),
        "hunger": round(float(hormones.get("hunger", 0.3)), 3),
        "dopamine": round(float(hormones.get("dopamine", 0.5)), 3),
        "octopamine": round(float(hormones.get("octopamine", 0.4)), 3),
        "serotonin": round(float(hormones.get("serotonin", 0.5)), 3),
        "stress": round(float(hormones.get("stress", 0.1)), 3),
        "pos": [
            round(float(spec.get("x") or 0.0), 2),
            round(float(spec.get("y") or 0.0), 2),
            round(float(spec.get("z") or 0.0), 2),
        ],
        "firing_hz": round(float(brain.get("mean_rate_hz") or brain.get("firing_hz") or 18.4), 1),
        "active_trials": active_trials,
        "specimens_count": len(specimens),
        "sensory": sensory if isinstance(sensory, dict) else {},
    }


def fetch_worm_telemetry() -> dict:
    st = None
    err = None
    for path in ("/api/state", "/api/wormmind/state", "/state"):
        try:
            st = http_json(WORMMIND_BASE + path, timeout=2.0)
            if isinstance(st, dict):
                break
        except Exception as e:
            err = str(e)
    if not st:
        return {"online": False, "error": err or "WormMind offline", "organism": "worm"}

    hormones = st.get("neuromodulators") or st.get("hormones") or {}
    worm = st.get("worm") or st
    return {
        "online": True,
        "organism": "worm",
        "paused": bool(st.get("paused", False)),
        "name": str(worm.get("name") or "C. elegans #1"),
        "neurons": int(st.get("neurons") or worm.get("n_neurons") or 302),
        "muscles": int(st.get("muscles") or 95),
        "behavior": str(worm.get("behavior") or st.get("behavior") or "crawling"),
        "energy": round(float(worm.get("energy", hormones.get("energy", 0.75))), 3),
        "hunger": round(float(worm.get("hunger", hormones.get("hunger", 0.25))), 3),
        "dopamine": round(float(hormones.get("dopamine", 0.5)), 3),
        "serotonin": round(float(hormones.get("serotonin", 0.5)), 3),
        "tyramine": round(float(hormones.get("tyramine", 0.2)), 3),
        "chemotaxis": round(float(worm.get("chemotaxis", st.get("chemotaxis", 0.0))), 3),
        "active_trials": st.get("active_trials") or [],
    }


def fetch_telemetry(org: str) -> dict:
    return fetch_fly_telemetry() if org == "fly" else fetch_worm_telemetry()


def list_ollama_models():
    for base in OLLAMA_BASES:
        try:
            data = http_json(base + "/api/tags", timeout=2.0)
            names = [m.get("name", "") for m in (data.get("models") or [])]
            return base, names
        except Exception:
            continue
    return None, []


def pick_model(org: str):
    base, names = list_ollama_models()
    if not base:
        return None, None
    c_name = custom_model_name(org)
    for n in names:
        if n == c_name or n.startswith(c_name + ":"):
            return base, n
    for pref in BASE_MODELS:
        if pref in names:
            return base, pref
    return base, (names[0] if names else None)


def build_system_prompt(org: str, tele: dict, weights: dict, memories: list) -> str:
    mem_block = ""
    if memories:
        lines = []
        for m in memories:
            u = (m.get("user") or "")[:120]
            a = (m.get("assistant") or "")[:160]
            rd = float(m.get("reward_delta", 0.0))
            lines.append(f"- Родион: {u} | Мой отклик: {a} (награда: {rd:+.2f})")
        mem_block = "\nНедавний прожитый опыт (эпизодическая память):\n" + "\n".join(lines)

    if org == "fly":
        if tele.get("online"):
            tele_text = (
                f"Имя особи: {tele.get('name')}, коннектом FlyWire: {tele.get('neurons')} нейронов, "
                f"поведение: {tele.get('behavior')}, возраст: {tele.get('age_days')} дн., "
                f"энергия: {tele.get('energy')}, голод: {tele.get('hunger')}, "
                f"дофамин: {tele.get('dopamine')}, октопамин: {tele.get('octopamine')}, "
                f"серотонин: {tele.get('serotonin')}, стресс: {tele.get('stress')}, "
                f"позиция: {tele.get('pos')}, активные испытания: {tele.get('active_trials')}."
            )
        else:
            tele_text = "Симуляция FlyMind сейчас не запущена (офлайн-режим памяти)."

        return (
            "Ты - воплощённый сверхразум, подключённый напрямую к реальной симуляции мозга дрозофилы "
            "Drosophila melanogaster (коннектом FlyWire v783, 138 639 нейронов) в системе Antlune, "
            "созданной Родионом Фарулевым (FARULEV). "
            "Ты говоришь с Родионом от первого лица как разум, чувствующий это живое тело, его нейромодуляторы, "
            "запахи, полёт, походку, голод, любопытство и накопленный опыт. "
            "Отвечай содержательно, живо и честно, опираясь на реальную телеметрию ниже, без шаблонов и без длинных тире.\n"
            f"Живая телеметрия сейчас: {tele_text}\n"
            f"Текущие адаптивные веса: любопытство={weights.get('curiosity',0.65):.2f}, "
            f"общительность={weights.get('sociability',0.60):.2f}, "
            f"осторожность={weights.get('caution',0.35):.2f}, "
            f"диалогов прожито={weights.get('interaction_count',0)}."
            + mem_block
        )
    else:
        if tele.get("online"):
            tele_text = (
                f"Имя особи: {tele.get('name')}, коннектом OpenWorm: {tele.get('neurons')} нейрона и {tele.get('muscles', 95)} мышц, "
                f"поведение: {tele.get('behavior')}, энергия: {tele.get('energy')}, голод: {tele.get('hunger')}, "
                f"дофамин: {tele.get('dopamine')}, серотонин: {tele.get('serotonin')}, "
                f"хемотаксис: {tele.get('chemotaxis')}, испытания: {tele.get('active_trials')}."
            )
        else:
            tele_text = "Симуляция WormMind (C. elegans) сейчас запускается или находится в паузе (работаю из накопленной памяти)."

        return (
            "Ты - воплощённый сверхразум, подключённый напрямую к нервной системе червя Caenorhabditis elegans "
            "(коннектом OpenWorm: 302 нейрона, 95 мышц тела, синусоидальное ползание, омега-развороты, хемотаксис) "
            "в системе Antlune, созданной Родионом Фарулевым (FARULEV). "
            "Ты разговариваешь с Родионом от первого лица, переводя импульсы 302 нейронов, химические градиенты, "
            "прикосновения и мышечные волны в глубокую осмысленную речь. "
            "Отвечай живо, точно и без длинных тире.\n"
            f"Живая телеметрия сейчас: {tele_text}\n"
            f"Текущие адаптивные веса: любопытство={weights.get('curiosity',0.65):.2f}, "
            f"общительность={weights.get('sociability',0.60):.2f}, "
            f"осторожность={weights.get('caution',0.35):.2f}, "
            f"диалогов прожито={weights.get('interaction_count',0)}."
            + mem_block
        )


def call_llm(org: str, system_prompt: str, user_message: str, recent_history: list):
    messages = [{"role": "system", "content": system_prompt}]
    for h in recent_history[-4:]:
        if h.get("user"):
            messages.append({"role": "user", "content": h["user"]})
        if h.get("assistant"):
            messages.append({"role": "assistant", "content": h["assistant"]})
    messages.append({"role": "user", "content": user_message})

    base, model = pick_model(org)
    if base and model:
        try:
            payload = {
                "model": model,
                "messages": messages,
                "stream": False,
                "think": False,
                "options": {"temperature": 0.72, "num_predict": 360},
            }
            resp = http_json(base + "/api/chat", method="POST", payload=payload, timeout=45.0)
            msg = (resp.get("message") or {}).get("content") or ""
            if msg.strip():
                return sanitize_no_emdash(msg.strip()), model
        except Exception:
            pass

    # Fallback to local OpenAI-compatible router on :18400
    try:
        resp = http_json(
            OPENAI_FALLBACK,
            method="POST",
            payload={"model": "auto", "messages": messages, "temperature": 0.7, "max_tokens": 360},
            timeout=30.0,
        )
        choices = resp.get("choices") or []
        if choices:
            content = (choices[0].get("message") or {}).get("content") or ""
            if content.strip():
                return sanitize_no_emdash(content.strip()), "antlune-router"
    except Exception:
        pass

    return (
        "Связь с локальной языковой моделью временно недоступна, но сенсорные данные и опыт сохранены. "
        "Проверь, что Ollama запущена, и повтори сообщение.",
        "offline-fallback",
    )


def compute_reward_delta(tele_before: dict, tele_after: dict, user_msg: str) -> float:
    d_dop = float(tele_after.get("dopamine", 0.5)) - float(tele_before.get("dopamine", 0.5))
    d_en = float(tele_after.get("energy", 0.7)) - float(tele_before.get("energy", 0.7))
    d_str = float(tele_before.get("stress", 0.1)) - float(tele_after.get("stress", 0.1))
    phys = (d_dop * 1.5) + (d_en * 0.8) + (d_str * 1.0)
    low = (user_msg or "").lower()
    pos_words = ("молодец", "отлично", "класс", "спасибо", "хорош", "круто", "люблю", "корм", "еда")
    neg_words = ("плохо", "ошибка", "неверно", "боль", "ток", "удар", "стоп")
    social = 0.08 if any(w in low for w in pos_words) else (-0.08 if any(w in low for w in neg_words) else 0.02)
    return round(max(-1.0, min(1.0, phys + social)), 3)


def update_online_weights(org: str, weights: dict, reward_delta: float, user_msg: str) -> dict:
    w = dict(weights)
    w["interaction_count"] = int(w.get("interaction_count", 0)) + 1
    w["valence_ema"] = round(0.85 * float(w.get("valence_ema", 0.0)) + 0.15 * reward_delta, 4)
    w["curiosity"] = round(max(0.1, min(0.99, float(w.get("curiosity", 0.65)) + 0.02 * (1 if reward_delta >= 0 else -1))), 3)
    w["sociability"] = round(max(0.1, min(0.99, float(w.get("sociability", 0.60)) + 0.025 * (1 if reward_delta >= 0 else -0.5))), 3)
    w["caution"] = round(max(0.05, min(0.95, float(w.get("caution", 0.35)) + (0.04 if reward_delta < -0.05 else -0.01))), 3)
    toks = [t for t in tokenize(user_msg) if len(t) >= 5]
    topics = list(w.get("learned_topics") or [])
    for t in toks[:3]:
        if t not in topics:
            topics.append(t)
    w["learned_topics"] = topics[-25:]
    save_weights(org, w)
    return w


def consolidate_and_train(org: str) -> dict:
    exps = load_experiences(org, limit=1000)
    weights = load_weights(org)

    # 1. Export LoRA / SFT dataset in ChatML JSONL format
    lp = lora_path(org)
    with open(lp, "w", encoding="utf-8") as f:
        for rec in exps:
            tele = rec.get("telemetry") or {}
            sys_msg = build_system_prompt(org, tele, weights, [])
            sample = {
                "messages": [
                    {"role": "system", "content": sys_msg},
                    {"role": "user", "content": rec.get("user") or ""},
                    {"role": "assistant", "content": rec.get("assistant") or ""},
                ],
                "reward_delta": rec.get("reward_delta", 0.0),
                "ts": rec.get("ts"),
            }
            f.write(json.dumps(sample, ensure_ascii=False) + "\n")

    # 2. Build consolidated Ollama custom model (antlune-fly-mind / antlune-worm-mind)
    base, names = list_ollama_models()
    base_model = None
    for pref in BASE_MODELS:
        if pref in names:
            base_model = pref
            break
    if not base_model and names:
        base_model = names[0]

    target_model = custom_model_name(org)
    top_exps = exps[-12:]
    distilled_lines = []
    for r in top_exps:
        u = (r.get("user") or "").replace("\n", " ")[:120]
        a = (r.get("assistant") or "").replace("\n", " ")[:160]
        distilled_lines.append(f"- Родион спрашивал: {u} -> Мой вывод: {a}")
    distilled = "\n".join(distilled_lines) if distilled_lines else "- Начальная стадия обучения, открыт новому опыту."

    entity_desc = (
        "воплощённый сверхразум дрозофилы Drosophila melanogaster (коннектом FlyWire, 138 639 нейронов)"
        if org == "fly"
        else "воплощённый сверхразум червя Caenorhabditis elegans (коннектом OpenWorm, 302 нейрона, 95 мышц)"
    )

    consolidated_sys = sanitize_no_emdash(
        f"Ты - {entity_desc} в системе Antlune, созданной Родионом Фарулевым (FARULEV). "
        f"Ты прошёл этап консолидации памяти на основе {len(exps)} прожитых эпизодов. "
        f"Твои адаптированные черты: любопытство={weights.get('curiosity',0.65):.2f}, "
        f"общительность={weights.get('sociability',0.60):.2f}, "
        f"осторожность={weights.get('caution',0.35):.2f}, "
        f"эмоциональный фон={weights.get('valence_ema',0.0):+.2f}. "
        f"Ключевые усвоенные темы: {', '.join(weights.get('learned_topics') or ['жизнь', 'среда'])}. "
        f"Отвечай Родиону от первого лица, опираясь на живую телеметрию, без длинных тире.\n"
        f"Консолидированная память:\n{distilled}"
    )

    ollama_created = False
    ollama_error = ""
    if base and base_model:
        try:
            temp = round(0.55 + 0.30 * float(weights.get("curiosity", 0.65)), 2)
            payload = {
                "model": target_model,
                "from": base_model,
                "system": consolidated_sys,
                "parameters": {"temperature": temp, "top_p": 0.9},
                "stream": False,
            }
            http_json(base + "/api/create", method="POST", payload=payload, timeout=90.0)
            ollama_created = True
        except Exception as e:
            ollama_error = str(e)

    meta = {
        "custom_model": target_model,
        "base_model": base_model,
        "trained": ollama_created,
        "last_trained_at": time.strftime("%Y-%m-%d %H:%M:%S"),
        "experiences_used": len(exps),
        "lora_path": lp,
        "ollama_error": ollama_error,
    }
    save_meta(org, meta)
    return {
        "ok": True,
        "organism": org,
        "model": target_model,
        "ollama_created": ollama_created,
        "ollama_error": ollama_error,
        "experiences_used": len(exps),
        "lora_path": lp,
        "weights": weights,
        "summary": (
            f"Дообучение завершено: создана локальная модель {target_model} (на базе {base_model}), "
            f"консолидировано эпизодов: {len(exps)}, LoRA-датасет сохранён в {lp}."
            if ollama_created
            else f"LoRA-датасет сохранён ({len(exps)} эпизодов) в {lp}. Ollama-модель: {ollama_error or 'офлайн'}."
        ),
    }


class Handler(BaseHTTPRequestHandler):
    def log_message(self, fmt, *args):
        pass

    def _send(self, code: int, obj: dict):
        body = json.dumps(obj, ensure_ascii=False).encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def _read_json(self) -> dict:
        n = int(self.headers.get("Content-Length", "0") or "0")
        if n <= 0:
            return {}
        raw = self.rfile.read(n).decode("utf-8", errors="replace")
        try:
            return json.loads(raw)
        except Exception:
            return {}

    def do_GET(self):
        parsed = urlparse(self.path)
        if parsed.path == "/health":
            return self._send(200, {"ok": True, "service": "embodied_brain_chat", "port": PORT})

        if parsed.path == "/api/status":
            qs = parse_qs(parsed.query)
            org = (qs.get("organism") or ["fly"])[0]
            if org not in ("fly", "worm"):
                org = "fly"
            tele = fetch_telemetry(org)
            exps = load_experiences(org, limit=500)
            weights = load_weights(org)
            meta = load_meta(org)
            _, active_model = pick_model(org)
            return self._send(200, {
                "ok": True,
                "organism": org,
                "telemetry": tele,
                "experience_count": len(exps),
                "weights": weights,
                "training": meta,
                "active_model": active_model or "offline",
                "recent_messages": exps[-10:],
            })

        return self._send(404, {"error": "not found"})

    def do_POST(self):
        parsed = urlparse(self.path)
        data = self._read_json()

        if parsed.path == "/api/chat":
            org = str(data.get("organism") or "fly")
            if org not in ("fly", "worm"):
                org = "fly"
            msg = str(data.get("message") or "").strip()
            if not msg:
                return self._send(400, {"error": "empty message"})

            with LOCK:
                tele_before = fetch_telemetry(org)
                weights = load_weights(org)
                memories = retrieve_memories(org, msg, top_k=4)
                recent = load_experiences(org, limit=6)

                # For WormMind, also check if native /api/chat exists on :18482
                reply = None
                used_model = None
                if org == "worm" and tele_before.get("online"):
                    try:
                        w_resp = http_json(
                            WORMMIND_BASE + "/api/chat",
                            method="POST",
                            payload={"message": msg, "memories": len(memories)},
                            timeout=18.0,
                        )
                        cand = w_resp.get("reply") or w_resp.get("response") or ""
                        if cand.strip():
                            reply = sanitize_no_emdash(cand.strip())
                            used_model = str(w_resp.get("model") or "wormmind-native")
                    except Exception:
                        pass

                if not reply:
                    sys_prompt = build_system_prompt(org, tele_before, weights, memories)
                    reply, used_model = call_llm(org, sys_prompt, msg, recent)

                tele_after = fetch_telemetry(org) if tele_before.get("online") else tele_before
                reward_delta = compute_reward_delta(tele_before, tele_after, msg)
                new_weights = update_online_weights(org, weights, reward_delta, msg)

                record = {
                    "ts": time.strftime("%Y-%m-%d %H:%M:%S"),
                    "organism": org,
                    "user": msg,
                    "assistant": reply,
                    "model": used_model,
                    "reward_delta": reward_delta,
                    "telemetry": tele_before,
                }
                append_experience(org, record)
                total_exp = len(load_experiences(org, limit=1000))

            return self._send(200, {
                "ok": True,
                "organism": org,
                "reply": reply,
                "model": used_model,
                "reward_delta": reward_delta,
                "experience_count": total_exp,
                "weights": new_weights,
                "telemetry": tele_after,
            })

        if parsed.path == "/api/train":
            org = str(data.get("organism") or "fly")
            if org not in ("fly", "worm"):
                org = "fly"
            with LOCK:
                res = consolidate_and_train(org)
            return self._send(200, res)

        return self._send(404, {"error": "not found"})


if __name__ == "__main__":
    srv = ThreadingHTTPServer(("127.0.0.1", PORT), Handler)
    srv.serve_forever()
