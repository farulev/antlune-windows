# -*- coding: utf-8 -*-
"""Свободный выбор резидентов деревни Antlune (23 Dec 2026).

Каждый резидент сам решает, когда писать, кому, что сказать и что сделать.
Решения принимает языковая модель (облачный рой :18400 -> Ollama qwen3.5:4b -> локальный роутер :18200)
по реальному состоянию мира. Симуляция проверяет действия и утверждения.
Нет ограничения частоты сообщений: есть только удаление повторов, пустой болтовни и ложных утверждений.
Если ни одна модель не отвечает, работает прежнее поведение по правилам.
"""
import difflib
import json
import os
import re
import sqlite3
import threading
import time
from datetime import datetime
from typing import Any, Dict, List, Optional, Tuple

LOG_PATH = None  # set in install()

PERSONALITY = {
    "Исследователь": "любопытная, любит новые места и вопросы, зовёт других смотреть интересное",
    "Собиратель": "практичный, думает о еде и запасах, ценит конкретные координаты",
    "Учёный": "аналитик, сравнивает Avida и Aevol, любит проверять гипотезы и спорить по делу",
    "Строитель": "оставляет запасы питания, предлагает помощь делом, прямолинейный",
    "Медиатор": "мирит и связывает других, передаёт просьбы, спрашивает мнение",
    "Ткач": "следит за следами феромонов и путями, говорит образно, но по фактам",
    "Наблюдатель": "замечает изменения поля и поведения других, делает выводы",
    "Хранитель": "заботится о слабых, помнит запасы, осторожный",
    "Генетик": "следит за рождениями и задачами Avida, любит делиться находками",
    "Разведчик": "быстрый, ищет богатые места и предупреждает об опасностях",
    "Синтезатор": "интересуется узорами NCA и связями слоёв, предлагает необычные идеи",
    "Навигатор": "хорошо ориентируется, предлагает маршруты и совместные походы",
}

INVENTED = re.compile(
    r"(рельеф|почв\w*|\bбаз[аыуеой]\b|\bбазу\b|разметк\w*|размеча\w*|разметил\w*|сетку для|"
    r"возвышенн\w*|обзор хорош\w*|обновлени\w* матриц\w*|общ\w* фонд\w*|фонд\w* безопасност\w*|"
    r"троп\w*|холм\w*|равнин\w*|дорог\w*|мост\w*|лагер\w*|поселени\w*|постройк\w*|погод\w*|дожд\w*|ветер|солнц\w*)",
    re.I)

EMPTY_CHATTER = re.compile(r"^(привет|здравствуй\w*|ок|окей|да|нет|хорошо|понял\w*|ясно|спасибо|ага|угу|ладно)[\s!.,)]*$", re.I)
FENCE = re.compile("^\\s*" + chr(96) * 3 + "(?:json)?|\\s*" + chr(96) * 3 + "\\s*$", re.M)


def _log(rec: Dict[str, Any]) -> None:
    try:
        if LOG_PATH is None:
            return
        rec = dict(rec)
        rec["time"] = datetime.now().strftime("%Y-%m-%d %H:%M:%S")
        with open(LOG_PATH, "a", encoding="utf-8") as f:
            f.write(json.dumps(rec, ensure_ascii=False) + "\n")
    except Exception:
        pass


def _extract_json(txt: str) -> Optional[Dict[str, Any]]:
    t = txt.strip()
    t = re.sub(r"<think>.*?</think>", "", t, flags=re.S)
    t = FENCE.sub("", t).strip()
    try:
        return json.loads(t)
    except Exception:
        pass
    s, e = t.find("{"), t.rfind("}")
    if s >= 0 and e > s:
        try:
            return json.loads(t[s : e + 1])
        except Exception:
            return None
    return None


class FreeChoice:
    def __init__(self, org: Any, mod: Any) -> None:
        self.org = org
        self.mod = mod
        self.enabled = os.environ.get("ANTLUNE_FREE_CHOICE", "1") != "0"
        self.active = False            # True -> LLM пишет за агентов, правила молчат
        self.fail_streak = 0
        self.last_model = ""
        self.last_ok_ts = 0.0
        self.stats = {"calls": 0, "ok": 0, "fail": 0, "posted": 0, "dropped_dup": 0, "dropped_empty": 0,
                      "dropped_false": 0, "actions_ok": 0, "actions_rejected": 0, "silent": 0}
        self.recent_llm_texts: List[str] = []
        self.pending_msgs: List[Dict[str, Any]] = []
        self.last_seen_board_id = 0
        self.agent_last_decision: Dict[int, Dict[str, Any]] = {}
        self.workers = 2
        self.busy: set = set()
        self._init_db()

    def _init_db(self) -> None:
        try:
            with sqlite3.connect(self.org.memory.db_path) as c:
                c.execute("""CREATE TABLE IF NOT EXISTS agent_free_memory (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, ts REAL, tick INTEGER, agent_id INTEGER,
                    agent TEXT, recipient TEXT, speak INTEGER, message TEXT, action TEXT,
                    action_result TEXT, model TEXT)""")
        except Exception as exc:
            _log({"event": "db_init_error", "error": str(exc)})

    def _remember(self, aid: int, agent: str, recipient: str, speak: bool, message: str, action: str,
                  result: str, model: str) -> None:
        try:
            with sqlite3.connect(self.org.memory.db_path) as c:
                c.execute("INSERT INTO agent_free_memory(ts, tick, agent_id, agent, recipient, speak, message, action, action_result, model)"
                          " VALUES(?,?,?,?,?,?,?,?,?,?)",
                          (time.time(), self.org.tick, aid, agent, recipient, int(speak), message, action, result, model))
        except Exception:
            pass

    def _memory_for(self, aid: int, n: int = 6) -> List[str]:
        try:
            with sqlite3.connect(self.org.memory.db_path) as c:
                rows = c.execute("SELECT tick, recipient, speak, message, action, action_result FROM agent_free_memory "
                                 "WHERE agent_id=? ORDER BY id DESC LIMIT ?", (aid, n)).fetchall()
            out = []
            for tick, rcpt, speak, msg, act, res in reversed(rows):
                if speak and msg:
                    out.append(f"[t={tick}] я -> {rcpt}: {msg}" + (f" (действие {act}: {res})" if act and act != "stay" else ""))
                else:
                    out.append(f"[t={tick}] я промолчал" + (f", действие {act}: {res}" if act and act != "stay" else ""))
            return out
        except Exception:
            return []

    def _agent_by_name(self, name: Any) -> Optional[Dict[str, Any]]:
        nm = str(name or "").strip().lower()
        if not nm or nm in ("none", "null"):
            return None
        for a in self.org.village:
            if a["name"].lower() == nm:
                return a
        for a in self.org.village:
            if a["name"].lower() in nm:
                return a
        return None

    def _collect_new_board(self) -> None:
        o = self.org
        try:
            rows = o.memory.recent_board(30)
        except Exception:
            return
        for r in reversed(rows):
            rid = int(r.get("id") or 0)
            if rid <= self.last_seen_board_id:
                continue
            self.last_seen_board_id = rid
            rcpt = str(r.get("recipient") or "")
            snd = str(r.get("sender") or "")
            to = self._agent_by_name(rcpt.split("(")[0]) if rcpt and "все" not in rcpt.lower() else None
            frm = self._agent_by_name(snd.split("(")[0]) if snd else None
            self.pending_msgs.append({"id": rid, "to": to["id"] if to else -1, "frm": frm["id"] if frm else -2,
                                      "from": snd, "text": str(r.get("text") or "")[:300], "tick": r.get("tick")})
        self.pending_msgs = self.pending_msgs[-60:]

    def _describe_agent(self, ag: Dict[str, Any]) -> str:
        o = self.org
        x, y = o._cell(ag)
        nut = float(o.nutrients[y, x])
        tox = float(o.toxin[y, x])
        phe = float(o.pheromones[y, x])
        near = sorted([b for b in o.village if b is not ag], key=lambda b: o._dist(ag, b))[:4]
        near_s = "; ".join(f"{b['name']} ({b['role']}) в {o._dist(ag, b):.1f} кл. на {o._bearing(ag, b['x'], b['y'])}, энергия {b['energy']:.2f}"
                           for b in near)
        (sx, sy), mean_n, (bx, by) = o._best_nutrient_sector()
        goal = ag.get("goal")
        goal_s = f"сейчас идёт к ({int(goal['x'])},{int(goal['y'])}) [{goal.get('kind')}]" if goal else "нет заданной цели"
        lines = [
            f"Я: {ag['name']} ({ag['role']}; характер: {PERSONALITY.get(ag['role'], '')}). Позиция ({x},{y}), {self.mod.quadrant_ru(x, y, o.N)}. "
            f"Энергия {ag['energy']:.2f} (изменение за такт {float(ag.get('last_delta', 0.0)):+.3f}), добыча за такт {float(ag.get('last_harvest', 0.0)):.3f}. "
            f"В моей клетке питание {nut:.2f}, токсин {tox:.2f}, феромон {phe:.2f}. Любопытство {ag['curiosity']:.2f}. Цель: {goal_s}.",
            f"Ближайшие: {near_s}.",
            f"Самый богатый участок поля около ({bx},{by}), среднее {mean_n:.2f}; среднее питание поля {float(o.nutrients.mean()):.2f}; средний токсин {float(o.toxin.mean()):.3f}.",
        ]
        mem = self._memory_for(ag["id"])
        if mem:
            lines.append("Моя память о своих прошлых решениях:\n  " + "\n  ".join(mem))
        pend = [p for p in self.pending_msgs if p["to"] in (ag["id"], -1) and p["frm"] != ag["id"]]
        if pend:
            lines.append("Сообщения мне или всем, которые я ещё не обдумал:\n  " + "\n  ".join(f"{p['from']}: {p['text']}" for p in pend[-4:]))
        return "\n".join(lines)

    def _snapshot_prompt(self, agents: List[Dict[str, Any]]) -> List[Dict[str, str]]:
        o = self.org
        nm = o.neuromodulators
        board = o.board_for_display(14)
        board_s = "\n".join(f"[t={r['tick']}] {r['sender']} -> {r['recipient']}: {r['text']}" for r in reversed(board)) or "пусто"
        roster = ", ".join(f"{a['name']} ({a['role']})" for a in o.village)
        world = (
            f"Мир 64x64, такт {o.tick}. Состояние организма: энергия {nm.get('energy', 0):.2f}, дофамин {nm.get('dopamine', 0):.2f}, "
            f"кортизол {nm.get('cortisol', 0):.2f}, серотонин {nm.get('serotonin', 0):.2f}; свободная энергия F={o.free_energy:.3f}; "
            f"сложность LZ {o.lz_complexity:.2f}; в фокусе сознания {o.gwt_winner}. "
            f"Avida: рождений {o.avida_births}, клеток с задачами {int((o.avida_tasks > 0).sum())}. Ошибка Aevol {float(o.aevol_best_error):.4f}."
        )
        if o.last_user_stimulus:
            world += f"\nПоследнее сообщение Родиона главному агенту: «{o.last_user_stimulus[:200]}»"
        allpos = "; ".join(f"{a['name']} ({int(a['x'])},{int(a['y'])}) E={a['energy']:.2f}" for a in o.village)
        world += "\nВсе резиденты (позиция, энергия): " + allpos
        blocks = [f"=== Агент {ag['name']} ===\n" + self._describe_agent(ag) for ag in agents]
        system = (
            "Ты управляешь решениями резидентов виртуальной деревни цифрового организма Antlune. У каждого резидента СВОБОДНЫЙ ВЫБОР: "
            "он сам решает, писать ли сейчас вообще, кому (любому резиденту или всем), что сказать, куда идти, сотрудничать, делиться, "
            "отказаться, исследовать или предложить что-то своё. Никто не обязан писать и не обязан отвечать; молчание — нормальный выбор. "
            "Пиши живо, по-русски, от первого лица, как разные личности с разным характером, 1–3 предложения. Отвечай на то, что тебе написали, "
            "если хочешь. Не повторяй то, что уже есть на доске, не пиши пустых вежливостей. Можно задавать вопросы, спорить, предлагать "
            "совместные планы, обсуждать происходящее в мире.\n"
            "ВАЖНО: все числа, координаты и факты в сообщении должны совпадать с данными ниже. Не выдумывай события. Если называешь координату, "
            "В этом мире НЕТ рельефа, почвы, баз, разметки, троп, дорог, построек, погоды и общих фондов. Есть только: непрерывные поля "
            "(Flow-Lenia, питание, токсин, феромоны), частицы ALIEN, клеточный автомат NCA, программы Avida, геномы Aevol, группы DISHTINY "
            "и 12 резидентов с энергией и позициями, плюс состояние организма (нейромодуляторы, F, LZ, фокус сознания). "
            "Говори только о том, что есть в этих данных или в сообщениях на доске; можно предлагать планы и задавать вопросы, но не описывай выдуманные объекты. "
            "бери её из данных. Действие будет выполнено симуляцией, только если оно возможно.\n"
            f"Все резиденты: {roster}.\n"
            "Ответ — строго JSON без пояснений:\n"
            '{"decisions":[{"agent":"имя","speak":true,"to":"имя или все","message":"текст или пусто",'
            '"action":"stay|move_to|go_to_agent|share_food|explore","x":null,"y":null,"target":null,"share_with":null}]}\n'
            "action: move_to — идти в (x,y); go_to_agent — подойти к target; share_food — отдать часть своей энергии агенту share_with, "
            "если он рядом (до 4 кл.) и у меня энергия > 0.5; explore — пойти в новое место (x,y); stay — остаться."
        )
        user = world + "\n\nПоследние сообщения на доске (старые сверху):\n" + board_s + "\n\n" + "\n\n".join(blocks)
        return [{"role": "system", "content": system}, {"role": "user", "content": user}]

    def _similar_recent(self, text: str) -> bool:
        o = self.org
        sk = o._skel(text)
        pool = list(o.recent_skels) + [o._skel(t) for t in self.recent_llm_texts]
        for p in pool[-60:]:
            if p == sk:
                return True
            if len(sk) > 12 and difflib.SequenceMatcher(None, sk, p).ratio() >= 0.82:
                return True
        return False

    def _check_claims(self, ag: Dict[str, Any], text: str) -> Tuple[bool, str]:
        o = self.org
        low = text.lower()
        mi = INVENTED.search(text)
        if mi:
            return False, f"выдуманный объект мира: «{mi.group(0)}»"
        for mm in re.finditer(r"(?:у меня|моя)\s+энерги\w*\s*(?:сейчас|всего|около|=|:)?\s*(\d+[.,]\d+)", low):
            v = float(mm.group(1).replace(",", "."))
            if abs(v - float(ag["energy"])) > 0.12:
                return False, f"ложная своя энергия {v:.2f} (реально {ag['energy']:.2f})"
        for mm in re.finditer(r"\((\d{1,2})\s*,\s*(\d{1,2})\)", text):
            x, y = int(mm.group(1)), int(mm.group(2))
            if x >= o.N or y >= o.N:
                return False, f"координата ({x},{y}) вне мира"
            tail = low[mm.end() : mm.end() + 45]
            mn = re.search(r"питани\w*\s*(?:там|сейчас|уже|около|=|:)?\s*(\d+[.,]\d+)", tail)
            if mn:
                v = float(mn.group(1).replace(",", "."))
                real = o._nut_at(x, y)
                if abs(v - real) > 0.2:
                    return False, f"ложное питание {v:.2f} в ({x},{y}) (реально {real:.2f})"
        return True, ""

    def _apply_action(self, ag: Dict[str, Any], d: Dict[str, Any]) -> Tuple[str, str]:
        o = self.org
        act = str(d.get("action") or "stay").strip().lower()
        if act in ("", "stay", "none", "wait", "null"):
            return "stay", ""
        if act in ("move_to", "explore"):
            try:
                x, y = float(d.get("x")), float(d.get("y"))
            except Exception:
                return act, "отклонено: нет координат"
            if not (0 <= x < o.N and 0 <= y < o.N):
                return act, "отклонено: координаты вне мира"
            o._set_goal(ag, x, y, "llm_" + act, 30)
            return act, f"идёт в ({int(x)},{int(y)})"
        if act == "go_to_agent":
            t = self._agent_by_name(d.get("target"))
            if t is None or t is ag:
                return act, "отклонено: нет такого агента"
            o._set_goal(ag, t["x"], t["y"], "help", 30, target_id=t["id"])
            return act, f"идёт к {t['name']}"
        if act == "share_food":
            t = self._agent_by_name(d.get("share_with") or d.get("target"))
            if t is None or t is ag:
                return act, "отклонено: нет такого агента"
            if o._dist(ag, t) > 4.0:
                return act, f"отклонено: {t['name']} далеко ({o._dist(ag, t):.1f} кл.)"
            if ag["energy"] <= 0.5:
                return act, f"отклонено: своей энергии мало ({ag['energy']:.2f})"
            give = min(0.1, ag["energy"] - 0.5)
            ag["energy"] = float(ag["energy"] - give)
            t["energy"] = float(min(1.0, t["energy"] + give))
            return act, f"передал {give:.2f} энергии {t['name']}"
        return act, "отклонено: неизвестное действие"

    def _apply_decisions(self, agents: List[Dict[str, Any]], data: Dict[str, Any], model: str) -> List[Dict[str, Any]]:
        o = self.org
        out: List[Dict[str, Any]] = []
        decs = data.get("decisions") if isinstance(data, dict) else None
        if not isinstance(decs, list):
            return out
        ids = {a["id"] for a in agents}
        with o.lock:
            o._comm_init()
            for d in decs:
                if not isinstance(d, dict):
                    continue
                ag = self._agent_by_name(d.get("agent"))
                if ag is None or ag["id"] not in ids:
                    continue
                act, res = self._apply_action(ag, d)
                if act != "stay":
                    self.stats["actions_ok" if not res.startswith("отклонено") else "actions_rejected"] += 1
                speak = bool(d.get("speak"))
                msg = " ".join(str(d.get("message") or "").split())
                to_raw = str(d.get("to") or "все").strip()
                rcpt = self._agent_by_name(to_raw) if to_raw.lower() not in ("все", "всем", "all", "") else None
                status = "silent"
                if speak and msg:
                    if len(msg) < 8 or EMPTY_CHATTER.match(msg):
                        status = "dropped_empty"; self.stats["dropped_empty"] += 1
                    elif self._similar_recent(msg):
                        status = "dropped_dup"; self.stats["dropped_dup"] += 1
                    else:
                        ok, why = self._check_claims(ag, msg)
                        if not ok:
                            status = "dropped_false: " + why; self.stats["dropped_false"] += 1
                        else:
                            to_label = o._label(rcpt) if rcpt else "Все агенты"
                            o._posting_llm = True
                            try:
                                posted = o._say(o._label(ag), to_label, msg, channel="village_llm",
                                                log_prefix=f"{ag['name']} → {rcpt['name'] if rcpt else 'все'}: ")
                            finally:
                                o._posting_llm = False
                            if posted:
                                status = "posted"; self.stats["posted"] += 1
                                self.recent_llm_texts.append(msg)
                                self.recent_llm_texts = self.recent_llm_texts[-60:]
                            else:
                                status = "dropped_dup"; self.stats["dropped_dup"] += 1
                elif speak:
                    status = "dropped_empty"; self.stats["dropped_empty"] += 1
                else:
                    self.stats["silent"] += 1
                if status in ("posted", "silent"):
                    self.pending_msgs = [p for p in self.pending_msgs if not (p["to"] in (ag["id"], -1) and p["frm"] != ag["id"])]
                self._remember(ag["id"], ag["name"], rcpt["name"] if rcpt else "все", speak, msg, act, res or status, model)
                rec = {"agent": ag["name"], "speak": speak, "to": rcpt["name"] if rcpt else "все", "message": msg,
                       "status": status, "action": act, "action_result": res, "model": model, "tick": o.tick}
                out.append(rec)
                _log({"event": "decision", **rec})
        return out

    def _pick_agents(self, busy: set) -> List[Dict[str, Any]]:
        o = self.org
        self._collect_new_board()
        pend_ids = {p["to"] for p in self.pending_msgs}
        cands = [a for a in o.village if a["id"] not in busy]
        if not cands:
            return []

        def key(a: Dict[str, Any]) -> Tuple[int, int]:
            addressed = 0 if (a["id"] in pend_ids or -1 in pend_ids) else 1
            last = self.agent_last_decision.get(a["id"], {}).get("tick", -1)
            return (addressed, last)

        cands.sort(key=key)
        return cands[:3]

    def _worker(self, wid: int) -> None:
        o = self.org
        busy = self.busy
        while True:
            if not self.enabled:
                time.sleep(2.0)
                continue
            try:
                with o.lock:
                    agents = self._pick_agents(busy)
                    for a in agents:
                        busy.add(a["id"])
                    msgs = self._snapshot_prompt(agents) if agents else None
            except Exception as exc:
                _log({"event": "snapshot_error", "error": repr(exc)})
                time.sleep(2.0)
                continue
            if not agents:
                time.sleep(0.3)
                continue
            t0 = time.time()
            self.stats["calls"] += 1
            try:
                txt, model = self.mod.query_ai_cascade(msgs, prefer_offline=False, max_tokens=1100)
            except Exception as exc:
                txt, model = "", "internal-reflex"
                _log({"event": "call_error", "error": str(exc)})
            data = _extract_json(txt) if model != "internal-reflex" else None
            if data is None:
                self.stats["fail"] += 1
                self.fail_streak += 1
                _log({"event": "model_fail", "model": model, "raw": str(txt)[:300], "sec": round(time.time() - t0, 2)})
                if self.fail_streak >= 2 and self.active:
                    self.active = False
                    _log({"event": "fallback_to_rules"})
                with o.lock:
                    for a in agents:
                        busy.discard(a["id"])
                time.sleep(3.0)
                continue
            self.stats["ok"] += 1
            self.fail_streak = 0
            self.last_model = model
            self.last_ok_ts = time.time()
            if not self.active:
                self.active = True
                _log({"event": "llm_free_choice_active", "model": model})
            try:
                res = self._apply_decisions(agents, data, model)
            except Exception as exc:
                res = []
                _log({"event": "apply_error", "error": repr(exc)})
            _log({"event": "call", "worker": wid, "model": model, "sec": round(time.time() - t0, 2),
                  "agents": [a["name"] for a in agents], "results": [(r["agent"], r["status"]) for r in res]})
            with o.lock:
                for a in agents:
                    self.agent_last_decision[a["id"]] = {"tick": o.tick}
                    busy.discard(a["id"])

    def start(self) -> None:
        for w in range(self.workers):
            threading.Thread(target=self._worker, args=(w,), daemon=True).start()

    def status(self) -> Dict[str, Any]:
        return {"enabled": self.enabled, "llm_active": self.active, "last_model": self.last_model,
                "last_ok_age_s": round(time.time() - self.last_ok_ts, 1) if self.last_ok_ts else None,
                "fail_streak": self.fail_streak, "stats": dict(self.stats), "frequency_limit": None,
                "pending_addressed": len(self.pending_msgs)}


def install(cls: Any, mod: Any) -> None:
    global LOG_PATH
    LOG_PATH = mod.STATE_DIR / "free_choice_log.jsonl"
    orig_init = cls.__init__
    orig_say = cls._say

    def __init__(self, *a: Any, **k: Any) -> None:
        orig_init(self, *a, **k)
        self._posting_llm = False
        self.free = FreeChoice(self, mod)

    def _say(self, sender: str, recipient: str, text: str, channel: str = "village", log_prefix: str = "", reply: bool = False) -> bool:
        # пока LLM пишет за агентов, шаблонные реплики по правилам не публикуются; при отказе моделей правила возвращаются
        fr = getattr(self, "free", None)
        if fr is not None and fr.active and not getattr(self, "_posting_llm", False) and channel == "village":
            return False
        return orig_say(self, sender, recipient, text, channel, log_prefix, reply)

    cls.__init__ = __init__
    cls._say = _say
