#!/usr/bin/env python3
"""
Antlune Edge Offline AI Service (Google AI Edge Gallery inspired)
Provides 100% offline-capable local AI capabilities on Windows PC:
  - Hardware & Local Model Scanner (GPU/VRAM/eGPU, Ollama, Local Router, GGUF, Whisper, Kiwix ZIM)
  - Offline Chat (Ollama / Local Router)
  - Ask Image (local vision model or Cloud API Swarm vision fallback)
  - Audio Scribe (local whisper-cli.exe + ggml-large-v3-turbo-q5_0.bin / ggml-small.bin)
  - Prompt Lab (custom system prompt, temperature, max_tokens, latency & tok/s)
"""
from __future__ import annotations

import base64
import json
import os
import subprocess
import time
import urllib.request
from pathlib import Path
from typing import Any, Dict, List

OLLAMA_BASE = os.environ.get("ANTLUNE_OLLAMA_BASE", "http://127.0.0.1:11434")
LOCAL_ROUTER = os.environ.get("ANTLUNE_LOCAL_URL", "http://127.0.0.1:18200/v1/chat/completions")
SWARM_URL = os.environ.get("ANTLUNE_SWARM_URL", "http://127.0.0.1:18400/v1/chat/completions")
MODELS_DIR = Path(r"D:\FARULEV\models")
WHISPER_CLI = Path(r"D:\FARULEV\speech\whisper-b5907\Release\whisper-cli.exe")
WHISPER_MODELS = [
    Path(r"D:\FARULEV\speech\models\ggml-large-v3-turbo-q5_0.bin"),
    Path(r"D:\FARULEV\speech\models\ggml-small.bin"),
]


def _http_json(url: str, payload: Dict[str, Any] | None = None, timeout: float = 30.0) -> Dict[str, Any]:
    if payload is None:
        req = urllib.request.Request(url, method="GET")
    else:
        data = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        req = urllib.request.Request(url, data=data, headers={"Content-Type": "application/json"}, method="POST")
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        return json.loads(resp.read().decode("utf-8", errors="replace"))


def scan_hardware_and_models() -> Dict[str, Any]:
    gpus: List[Dict[str, Any]] = []
    try:
        out = subprocess.check_output(
            ["powershell", "-NoProfile", "-Command", "Get-CimInstance Win32_VideoController | ForEach-Object { $_.Name + '|' + [math]::Round($_.AdapterRAM/1MB) }"],
            timeout=5,
            text=True,
            encoding="utf-8",
            errors="replace",
        )
        for line in out.splitlines():
            if "|" in line:
                name, vram = line.split("|", 1)
                gpus.append({"name": name.strip(), "vram_mb": int(vram.strip() or 0)})
    except Exception:
        pass

    ollama_models: List[str] = []
    ollama_ok = False
    try:
        tags = _http_json(f"{OLLAMA_BASE}/api/tags", timeout=2.5)
        ollama_ok = True
        for m in tags.get("models") or []:
            if m.get("name"):
                ollama_models.append(str(m["name"]))
    except Exception:
        pass

    local_router_ok = False
    try:
        _http_json("http://127.0.0.1:18200/v1/models", timeout=2.0)
        local_router_ok = True
    except Exception:
        pass

    gguf_files: List[Dict[str, Any]] = []
    if MODELS_DIR.exists():
        for p in sorted(MODELS_DIR.glob("*.gguf")):
            gguf_files.append({"name": p.name, "size_mb": round(p.stat().st_size / (1024 * 1024), 1), "path": str(p)})

    whisper_model = next((str(m) for m in WHISPER_MODELS if m.exists()), "")
    whisper_ok = WHISPER_CLI.exists() and bool(whisper_model)

    zim_files: List[str] = []
    for root in [Path(r"D:\FARULEV"), Path(r"E:\FARULEV-AI-USER"), Path(r"F:\Farulev AI")]:
        if root.exists():
            try:
                for z in root.glob("*.zim"):
                    zim_files.append(str(z))
            except Exception:
                pass

    egpu_note = (
        "Обнаружена дискретная/внешняя GPU — готово к ускорению локальных моделей!"
        if any(g["vram_mb"] >= 6000 for g in gpus)
        else "Готово к подключению внешней GPU (eGPU): сейчас активна встроенная/GTX 1650 (4 ГБ VRAM)."
    )

    return {
        "gpus": gpus,
        "egpu_note": egpu_note,
        "ollama_ok": ollama_ok,
        "ollama_models": ollama_models,
        "local_router_ok": local_router_ok,
        "gguf_files": gguf_files,
        "whisper_ok": whisper_ok,
        "whisper_model": Path(whisper_model).name if whisper_model else "",
        "zim_files": zim_files,
    }


def edge_chat(prompt: str, model: str = "qwen3.5:4b", system_prompt: str = "", temperature: float = 0.7, max_tokens: int = 512) -> Dict[str, Any]:
    t0 = time.perf_counter()
    msgs: List[Dict[str, str]] = []
    if system_prompt.strip():
        msgs.append({"role": "system", "content": system_prompt.strip()})
    msgs.append({"role": "user", "content": prompt})

    # Prefer local Ollama first
    if not model.startswith("router:") and not model.startswith("swarm:"):
        try:
            res = _http_json(
                f"{OLLAMA_BASE}/api/chat",
                {
                    "model": model,
                    "messages": msgs,
                    "stream": False, "think": False,
                    "options": {"temperature": float(temperature), "num_predict": int(max_tokens)},
                },
                timeout=90.0,
            )
            msg = res.get("message") or {}; txt = (msg.get("content") or msg.get("thinking") or "").strip()
            dt = round(time.perf_counter() - t0, 2)
            ev = int(res.get("eval_count") or max(1, len(txt) // 4))
            return {"reply": txt, "model": f"ollama:{model}", "mode": "offline", "latency_s": dt, "tok_s": round(ev / max(dt, 0.05), 1)}
        except Exception as e1:
            err_ollama = str(e1)
    else:
        err_ollama = ""

    # Fallback to local router :18200
    if not model.startswith("swarm:"):
        try:
            m_name = model.split(":", 1)[1] if model.startswith("router:") else "qwen3-4b"
            res = _http_json(
                LOCAL_ROUTER,
                {"model": m_name, "messages": msgs, "temperature": float(temperature), "max_tokens": int(max_tokens)},
                timeout=90.0,
            )
            txt = (((res.get("choices") or [{}])[0].get("message") or {}).get("content") or "").strip()
            dt = round(time.perf_counter() - t0, 2)
            return {"reply": txt, "model": f"local:{m_name}", "mode": "offline", "latency_s": dt, "tok_s": round((len(txt) / 4.0) / max(dt, 0.05), 1)}
        except Exception as e2:
            err_local = str(e2)
    else:
        err_local = ""

    # Last fallback: Cloud API Swarm (if online)
    try:
        res = _http_json(
            SWARM_URL,
            {"model": "farulev-thinking", "messages": msgs, "temperature": float(temperature), "max_tokens": int(max_tokens)},
            timeout=45.0,
        )
        txt = (((res.get("choices") or [{}])[0].get("message") or {}).get("content") or "").strip()
        dt = round(time.perf_counter() - t0, 2)
        return {"reply": txt, "model": "swarm:farulev-thinking", "mode": "swarm-fallback", "latency_s": dt, "tok_s": round((len(txt) / 4.0) / max(dt, 0.05), 1)}
    except Exception as e3:
        raise RuntimeError(f"Edge chat failed (ollama={err_ollama}, local={err_local}, swarm={e3})")


def ask_image(image_path: str, question: str = "Опиши подробно, что на этом изображении.") -> Dict[str, Any]:
    p = Path(image_path)
    if not p.exists():
        raise FileNotFoundError(f"Файл не найден: {image_path}")
    raw = p.read_bytes()
    b64 = base64.b64encode(raw).decode("ascii")
    mime = "image/png" if p.suffix.lower() == ".png" else "image/jpeg"
    t0 = time.perf_counter()

    # Check if Ollama has any vision-capable model (llava, qwen2.5vl, qwen3-vl, moondream, minicpm-v)
    try:
        tags = _http_json(f"{OLLAMA_BASE}/api/tags", timeout=2.0)
        v_model = next(
            (
                str(m["name"])
                for m in (tags.get("models") or [])
                if any(k in str(m.get("name", "")).lower() for k in ("vl", "llava", "vision", "moondream", "gemma3", "qwen3.5"))
            ),
            "",
        )
        if v_model:
            res = _http_json(
                f"{OLLAMA_BASE}/api/chat",
                {
                    "model": v_model,
                    "messages": [{"role": "user", "content": question, "images": [b64]}],
                    "stream": False, "think": False,
                },
                timeout=90.0,
            )
            msg = res.get("message") or {}; txt = (msg.get("content") or msg.get("thinking") or "").strip()
            if txt:
                return {"reply": txt, "model": f"ollama:{v_model}", "mode": "offline", "latency_s": round(time.perf_counter() - t0, 2)}
    except Exception:
        pass

    # Fallback to Cloud API Swarm vision
    res = _http_json(
        SWARM_URL,
        {
            "model": "farulev-thinking",
            "messages": [
                {
                    "role": "user",
                    "content": [
                        {"type": "text", "text": question},
                        {"type": "image_url", "image_url": {"url": f"data:{mime};base64,{b64}"}},
                    ],
                }
            ],
            "max_tokens": 500,
        },
        timeout=45.0,
    )
    txt = (((res.get("choices") or [{}])[0].get("message") or {}).get("content") or "").strip()
    return {"reply": txt, "model": "swarm:vision", "mode": "swarm-fallback", "latency_s": round(time.perf_counter() - t0, 2)}


def audio_scribe(audio_path: str, language: str = "auto") -> Dict[str, Any]:
    p = Path(audio_path)
    if not p.exists():
        raise FileNotFoundError(f"Аудиофайл не найден: {audio_path}")
    model = next((m for m in WHISPER_MODELS if m.exists()), None)
    if not WHISPER_CLI.exists() or model is None:
        raise RuntimeError("Локальный whisper-cli.exe или модель ggml не найдены в D:\\FARULEV\\speech")
    t0 = time.perf_counter()
    cmd = [str(WHISPER_CLI), "-m", str(model), "-f", str(p), "-l", language, "-nt"]
    proc = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=180)
    if proc.returncode != 0 and not proc.stdout.strip():
        raise RuntimeError(f"Whisper error: {proc.stderr[:300]}")
    text = proc.stdout.strip()
    return {
        "text": text,
        "model": f"whisper-local:{model.name}",
        "mode": "offline",
        "latency_s": round(time.perf_counter() - t0, 2),
    }


if __name__ == "__main__":
    print(json.dumps(scan_hardware_and_models(), ensure_ascii=False, indent=2))
