# -*- coding: utf-8 -*-
import argparse
import asyncio
import json
import os
import re
import sys
import wave

BASE_DIR = os.path.dirname(os.path.abspath(__file__))
MODELS_DIR = os.path.join(BASE_DIR, "tts_models")
SETTINGS_PATH = os.path.join(BASE_DIR, "voice_settings.json")

DEFAULT_ROLE_VOICES = {
    "organism": "silero_xenia",
    "terrarium": "piper_dmitri",
}

PIPER_VOICES = {
    "piper_irina": "ru_RU-irina-medium.onnx",
    "piper_natasha": "ru_RU-natasha-medium.onnx",
    "piper_dmitri": "ru_RU-dmitri-medium.onnx",
    "piper_ruslan": "ru_RU-ruslan-medium.onnx",
    "piper_denis": "ru_RU-denis-medium.onnx",
    "piper_en_lessac": "en_US-lessac-medium.onnx",
    "piper_en_amy": "en_US-amy-medium.onnx",
    "piper_en_kristin": "en_US-kristin-medium.onnx",
    "piper_en_alba": "en_GB-alba-medium.onnx",
    "piper_en_cori": "en_GB-cori-medium.onnx",
    "piper_en_ryan": "en_US-ryan-medium.onnx",
    "piper_en_joe": "en_US-joe-medium.onnx",
    "piper_en_bryce": "en_US-bryce-medium.onnx",
    "piper_en_john": "en_US-john-medium.onnx",
    "piper_en_alan": "en_GB-alan-medium.onnx",
}

SILERO_RU_VOICES = {
    "silero_xenia": "xenia",
    "silero_baya": "baya",
    "silero_kseniya": "kseniya",
    "silero_eugene": "eugene",
    "silero_aidar": "aidar",
}

EDGE_VOICES = {
    "edge_ko_sunhi": "ko-KR-SunHiNeural",
    "edge_ko_injoon": "ko-KR-InJoonNeural",
}


def resolve_role_voice(role: str) -> str:
    try:
        if os.path.exists(SETTINGS_PATH):
            with open(SETTINGS_PATH, "r", encoding="utf-8") as f:
                data = json.load(f)
            vid = data.get(role)
            if isinstance(vid, str) and vid.strip():
                return vid.strip()
    except Exception:
        pass
    return DEFAULT_ROLE_VOICES.get(role, "silero_xenia")


def prepare_ru_for_silero(text: str) -> str:
    repl = [
        ("Antlune", "Антлун"), ("Terrarium", "Террариум"), ("OpenClaw", "ОпенКло"),
        ("Edge AI", "Эдж ИИ"), ("Ollama", "Оллама"), ("Piper", "Пайпер"),
        ("ONNX", "ОННКС"), ("Flow-Lenia", "Флоу Ления"), ("Lenia", "Ления"),
        ("Avida", "Авида"), ("API", "АПИ"),
    ]
    t = text
    for a, b in repl:
        t = re.sub(re.escape(a), b, t, flags=re.IGNORECASE)
    # Replace digits with words or remove unsupported characters so Silero RU never fails
    t = re.sub(r"[A-Za-z]+", " ", t)
    t = re.sub(r"[^А-Яа-яЁё0-9.,!?:;\-\s]", " ", t)
    t = " ".join(t.split()).strip()
    if not re.search(r"[А-Яа-яЁё]", t):
        t = "Система Антлун работает стабильно."
    return t


def synth_piper(text: str, model_file: str, out_path: str) -> bool:
    try:
        from piper_tts.voice import PiperVoice
    except ImportError:
        from piper.voice import PiperVoice
    model_path = os.path.join(MODELS_DIR, model_file)
    if not os.path.exists(model_path):
        return False
    voice = PiperVoice.load(model_path)
    with wave.open(out_path, "wb") as wav_file:
        voice.synthesize_wav(text, wav_file)
    return os.path.exists(out_path) and os.path.getsize(out_path) > 512


def synth_silero_ru(text: str, speaker: str, out_path: str) -> bool:
    import numpy as np
    import torch
    model_path = os.path.join(MODELS_DIR, "v4_ru.pt")
    if not os.path.exists(model_path):
        return False
    clean = prepare_ru_for_silero(text)
    m = torch.package.PackageImporter(model_path).load_pickle("tts_models", "model")
    m.to("cpu")
    audio = m.apply_tts(text=clean, speaker=speaker, sample_rate=48000)
    pcm = (audio.numpy() * 32767.0).clip(-32768, 32767).astype(np.int16)
    with wave.open(out_path, "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(48000)
        wf.writeframes(pcm.tobytes())
    return os.path.exists(out_path) and os.path.getsize(out_path) > 512


async def synth_edge(text: str, voice: str, out_path: str) -> bool:
    import edge_tts
    proxy = os.environ.get("HTTPS_PROXY") or os.environ.get("HTTP_PROXY")
    comm = edge_tts.Communicate(text, voice, rate="+0%", proxy=proxy)
    await asyncio.wait_for(comm.save(out_path), timeout=8.0)
    return os.path.exists(out_path) and os.path.getsize(out_path) > 512


def hangul_to_roman(text: str) -> str:
    L = ["g","kk","n","d","tt","r","m","b","pp","s","ss","","j","jj","ch","k","t","p","h"]
    V = ["a","ae","ya","yae","eo","e","yeo","ye","o","wa","wae","oe","yo","u","wo","we","wi","yu","eu","ui","i"]
    T = ["","k","k","k","n","n","n","t","l","l","l","l","l","l","l","l","m","p","p","t","t","ng","t","t","k","t","p","t"]
    out = []
    for ch in text:
        code = ord(ch)
        if 0xAC00 <= code <= 0xD7A3:
            s = code - 0xAC00
            out.append(L[s // 588] + V[(s % 588) // 28] + T[s % 28])
        elif ch.isascii():
            out.append(ch)
        else:
            out.append(" ")
    res = " ".join("".join(out).split()).strip()
    return res or "annyeonghaseyo"


def synth_mms_kor_offline(text: str, out_path: str) -> bool:
    import numpy as np
    import torch
    from transformers import AutoTokenizer, VitsModel
    ko_dir = os.path.join(MODELS_DIR, "mms-tts-kor")
    if not os.path.exists(ko_dir):
        return False
    tok = AutoTokenizer.from_pretrained(ko_dir)
    mod = VitsModel.from_pretrained(ko_dir)
    roman = hangul_to_roman(text)
    inp = tok(roman, return_tensors="pt")
    with torch.no_grad():
        wav = mod(**inp).waveform[0].numpy()
    pcm = (wav * 32767.0).clip(-32768, 32767).astype(np.int16)
    with wave.open(out_path, "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(mod.config.sampling_rate)
        wf.writeframes(pcm.tobytes())
    return os.path.exists(out_path) and os.path.getsize(out_path) > 512


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--role", choices=["organism", "terrarium"], default="organism")
    ap.add_argument("--voice", default="")
    ap.add_argument("--text-file", required=True)
    ap.add_argument("--out-base", required=True)
    args = ap.parse_args()

    with open(args.text_file, "r", encoding="utf-8") as f:
        text = " ".join(f.read().split()).strip()
    if not text:
        return 2
    if len(text) > 900:
        text = text[:900]

    vid = args.voice.strip() if args.voice else resolve_role_voice(args.role)
    mp3_path = args.out_base + ".mp3"
    wav_path = args.out_base + ".wav"

    # 1. Piper ONNX (15 offline voices: 5 RU + 10 EN)
    if vid in PIPER_VOICES:
        try:
            if synth_piper(text, PIPER_VOICES[vid], wav_path):
                print("OK:piper:" + wav_path)
                return 0
        except Exception as e:
            sys.stderr.write("piper_err:" + str(e) + "\n")

    # 2. Silero v4 RU (5 offline Russian voices)
    if vid in SILERO_RU_VOICES:
        try:
            if synth_silero_ru(text, SILERO_RU_VOICES[vid], wav_path):
                print("OK:silero:" + wav_path)
                return 0
        except Exception as e:
            sys.stderr.write("silero_err:" + str(e) + "\n")

    # 3. Edge-TTS Neural (2 Korean voices + offline MMS-TTS-KOR fallback)
    if vid in EDGE_VOICES:
        try:
            if asyncio.run(synth_edge(text, EDGE_VOICES[vid], mp3_path)):
                print("OK:edge:" + mp3_path)
                return 0
        except Exception as e:
            sys.stderr.write("edge_err:" + str(e) + "\n")
        try:
            if synth_mms_kor_offline(text, wav_path):
                print("OK:mms_kor:" + wav_path)
                return 0
        except Exception as e:
            sys.stderr.write("mms_err:" + str(e) + "\n")

    # Universal offline neural fallback (Piper Irina / Dmitri)
    fallback_model = "ru_RU-irina-medium.onnx" if args.role == "organism" else "ru_RU-dmitri-medium.onnx"
    try:
        if synth_piper(text, fallback_model, wav_path):
            print("OK:piper:" + wav_path)
            return 0
    except Exception:
        pass

    return 1


if __name__ == "__main__":
    raise SystemExit(main())
