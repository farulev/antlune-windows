"""Reliable chat routing: OpenAI Workspace with live API Swarm (:18400) & local llama-server (:18200) fallback."""
import json, re, urllib.request
import openai_workspace as w

SWARM_AUTO = "swarm:codex-deep"
SWARM_FAST = "swarm:codex-fast"
LOCAL = "local:qwen3-4b"


def _post_compat(url, model, messages, timeout=90):
    body = dict(model=model, messages=messages, stream=False, max_tokens=1100, temperature=0.2)
    if "18200" in url:
        body["chat_template_kwargs"] = {"enable_thinking": False}
    req = urllib.request.Request(url, data=json.dumps(body).encode("utf-8"), headers={"Content-Type": "application/json"})
    with urllib.request.build_opener(urllib.request.ProxyHandler({})).open(req, timeout=timeout) as res:
        up = res.headers.get("x-terhon-upstream") or model
        data = json.load(res)
    answer = data["choices"][0]["message"]["content"]
    answer = re.sub(r"<think>.*?</think>", "", answer or "", flags=re.S).strip()
    return answer, up


def local_chat(p):
    text = str(p.get("text", "")).strip()
    if not text or len(text) > 80000 or p.get("files") or p.get("plugins") or p.get("localCommand"):
        raise w.Problem("Чат Роя/Локальный: только текст; вложения и инструменты доступны на вкладке Codex Агент.")
    req_model = str(p.get("model", "")).strip()
    db = w.database()
    try:
        messages = [{"role": "system", "content": "You are Antlune, a digital life and autonomous AI agent system. Reply clearly in the user's language."}]
        for blob, in reversed(db.execute("SELECT conversation FROM turns ORDER BY id DESC LIMIT 10").fetchall()):
            try:
                for t in json.loads(w.reveal(blob)):
                    if t.get("role") in ("user", "assistant") and isinstance(t.get("text"), str):
                        messages.append({"role": t["role"], "content": t["text"][:2500]})
            except Exception:
                continue
        messages.append({"role": "user", "content": text})

        answer = ""
        used = req_model or SWARM_AUTO
        chain = []
        if req_model.startswith("local:"):
            chain = [("http://127.0.0.1:18200/v1/chat/completions", "qwen3-4b", 120)]
        else:
            shim_m = req_model.split(":", 1)[1] if req_model.startswith("swarm:") else "codex-deep"
            chain = [
                ("http://127.0.0.1:18400/v1/chat/completions", shim_m, 45),
                ("http://127.0.0.1:18400/v1/chat/completions", "codex-fast", 35),
                ("http://127.0.0.1:18200/v1/chat/completions", "qwen3-4b", 120),
            ]
        last_err = None
        for url, m, tout in chain:
            try:
                ans, up = _post_compat(url, m, messages, timeout=tout)
                if ans:
                    answer, used = ans, up
                    break
            except Exception as exc:
                last_err = exc
        if not answer:
            raise w.Problem(f"Модели роя и локальная модель не ответили: {last_err}")
        with db:
            db.execute(
                "INSERT INTO turns(conversation) VALUES(?)",
                (w.protect([{"role": "user", "text": text, "files": []}, {"role": "assistant", "text": answer, "tools": [], "model": used}]),),
            )
        return {"text": answer, "tools": [], "model": used}
    finally:
        db.close()


def run(op, p):
    if op == "models":
        try:
            r = w.run(op, p)
        except (w.Problem, w.requests.RequestException):
            r = {"model": SWARM_AUTO, "models": []}
        r["models"] = list(dict.fromkeys([SWARM_AUTO, SWARM_FAST] + r.get("models", []) + [LOCAL]))
        return r
    req_m = str(p.get("model", ""))
    if req_m.startswith("local:") or req_m.startswith("swarm:"):
        return local_chat(p)
    if p.get("files") or p.get("plugins") or p.get("localCommand"):
        return w.run(op, p)
    req, out, stream = w.request, w.output, w.stream
    state = {"failed": False, "started": False}

    def safe_request(*a, **kw):
        try:
            return req(*a, **kw)
        except (w.Problem, w.requests.RequestException):
            state["failed"] = True
            raise

    def safe_output(event):
        state["started"] = True
        return out(event)

    def safe_stream(body):
        try:
            items = stream(body)
        except w.requests.RequestException:
            state["failed"] = True
            raise
        if any(x.get("type") == "function_call" for x in items):
            state["started"] = True
        return items

    w.request, w.output, w.stream = safe_request, safe_output, safe_stream
    try:
        return w.run(op, p)
    except (w.Problem, w.requests.RequestException):
        if not state["failed"] or state["started"]:
            raise
        return local_chat(p)
    finally:
        w.request, w.output, w.stream = req, out, stream
