"""Durable per-channel queue. Only the user's imperative can authorize delivery."""
import json, os, re, sqlite3, subprocess, sys, time, uuid
from contextlib import closing
from pathlib import Path

HERE = Path(__file__).resolve().parent
for cand in (HERE / 'modules-runtime', HERE.parent / 'modules-runtime'):
    if (cand / 'openai_workspace.py').is_file():
        sys.path.insert(0, str(cand))
        break
import openai_workspace as w

ROOT = Path(os.environ['LOCALAPPDATA'])/'Terhon'/'Native'
DB = ROOT/('agents-test.sqlite' if os.environ.get('TERHON_NATIVE_QA') == '1' else 'agents.sqlite')
UNCERTAIN = 'Отправка не подтверждена. Проверьте чат перед повтором.'
SEARCH = r'(?:найди|поищи|разыщи|собери|подбери|узнай|проверь|найдите|поищите)'
SEND = r'(?:отправь(?:те)?|отошли|пришли|перешли|напиши(?:те)?|сообщи(?:те)?|пошли|send)'
DENY = r'\b(?:не|нет|ни|без|нельзя|только|или|если|когда|пока|после|перед|сначала|чернов\w*|пример\w*|образец|цитат\w*|отмен\w*|запрет\w*|завтра|позже|вместо|кроме|draft|never|not|unless|if)\b'
TARGET = {'telegram':r'@[a-zA-Z0-9_]{5,32}', 'whatsapp':r'\+[1-9](?:[ ()-]*[0-9]){6,14}'}


def parse(channel, text):
    s = re.sub(r'^(?:пожалуйста|сначала)[, ]+\s*', '', text.strip(), flags=re.I)
    addr = r'(?:на\s+)?(?P<target>'+TARGET[channel]+r')'
    job = dict(task=text, query='', outgoing=False, target='', literal='')
    search = re.fullmatch(SEARCH+r'\s+(.+)', s, re.I|re.S)
    if search:
        s = re.sub(r'\s+(?:и затем|а затем|а потом|затем|потом)\s+(?='+SEND+r'\b)',' и ',s,flags=re.I)
        search = re.fullmatch(SEARCH+r'\s+(.+)', s, re.I|re.S)
        job['query'] = re.split(r'\s+(?:и\s+)?(?:не\s+)?'+SEND+r'\b', search[1], 1, flags=re.I)[0].strip(' ,')
        job['query']=re.sub(r'(?<!\w)@[\w]+|\+[1-9](?:[ ()-]*[0-9]){6,14}','',job['query']).strip(' ,')
        job['query']=re.sub(r'(?:,\s*|\s+и\s+)(?:дай|покажи|укажи|приведи|пришли)\s+ссылк[уи][.!]?$','',job['query'],flags=re.I)
    direct = re.fullmatch(SEND+r'\s+(?:сообщение\s+)?'+addr+r'\s*[:：]\s*(?P<body>.+)',s,re.I|re.S)
    if not direct:
        direct = re.fullmatch(SEND+r'\s+«(?P<body>[^«»]+)»\s+'+addr+r'[.!]?',s,re.I)
    if direct:
        body = direct['body'].strip()
        if not body or body.lower() in ('черновик','draft'):return job
        job['literal'] = body
        match = direct
    else:
        if re.search(DENY,s,re.I) or s.count('@')+s.count('+') != 1:return job
        match = re.fullmatch(SEARCH+r'\s+([^?!;\r\n]+?)(?:,?\s+и\s+|,\s*)'+SEND+
                             r'\s+(?:(?:результат(?:ы)?|ответ|их|его|это)\s+)?'+addr+r'[.!]?',s,re.I)
        if not match or not match[1].strip() or re.search(r'\b'+SEND+r'\b',match[1],re.I):return job
        job.update(task=s[:match.end(1)])
    job.update(outgoing=True,target=re.sub(r'[ ()-]','',match['target']))
    return job


def connect():
    DB.parent.mkdir(parents=True,exist_ok=True)
    db=sqlite3.connect(DB,timeout=12)
    db.executescript("""
    CREATE TABLE IF NOT EXISTS jobs(uid TEXT PRIMARY KEY,channel TEXT,host TEXT,state TEXT,updated REAL,data BLOB);
    CREATE TABLE IF NOT EXISTS requests(uid TEXT PRIMARY KEY);
    CREATE INDEX IF NOT EXISTS jobs_status ON jobs(channel,host,state);
    """)
    return db


def unpack(blob):
    return json.loads(w.reveal(blob))


def change(db,uid,old,state,result):
    with db:
        return db.execute('UPDATE jobs SET state=?,updated=?,data=? WHERE uid=? AND state=?',
            (state,time.time(),w.protect(dict(unpack(db.execute('SELECT data FROM jobs WHERE uid=?',(uid,)).fetchone()[0]),
                result=result)),uid,old)).rowcount


def execute(db,uid,channel,host,text):
    job=parse(channel,text)
    remote=host=='server'
    state='running'
    answer=''
    try:
        if remote:
            from NativeServer import call
            try:
                prepared=call(dict(job,op='prepare',id=uid,channel=channel))
            except Exception:
                from AgentWork import prepare
                prepared=prepare(job,False)
        else:
            from AgentWork import prepare
            prepared=prepare(job,False)
        if prepared.get('error'):
            change(db,uid,state,'failed',str(prepared['error']))
            return
        body=(job['literal'] or prepared.get('answer') or '').strip()
        if not body or body.startswith('NO_DATA'):raise ValueError('Нет данных для ответа.')
        sources=prepared.get('sources') or []
        answer=body+('\n\nИсточники\n'+'\n'.join(sources) if sources else '')
        if not job['outgoing']:
            change(db,uid,state,'done',answer)
            return
        def mark():
            nonlocal state
            if not change(db,uid,'running','sending',answer):raise RuntimeError('cancelled')
            state='sending'
        if not db.execute("SELECT 1 FROM jobs WHERE uid=? AND state='running'",(uid,)).fetchone():return
        if remote:
            mark()
            out=call(dict(op='deliver',id=uid,channel=channel,target=job['target'],body=body))
            final=out.get('state')
            detail=out.get('result') or ''
        else:
            from BotCommands import talk
            final,detail=talk(channel,job['target'],body,mark)
            if final=='reply':final='sent'
        if final not in ('sent','failed'):final,detail='unknown',UNCERTAIN
        change(db,uid,state,final,answer+('\n\n'+detail if detail else ''))
    except Exception as exc:
        problem=str(exc) if isinstance(exc,ValueError) else 'Не удалось выполнить задание. Проверьте подключение агента.'
        if state=='sending':change(db,uid,state,'unknown',answer+'\n\n'+UNCERTAIN)
        else:change(db,uid,state,'failed',(answer+'\n\n'+problem).strip())


def drain(channel,host):
    with closing(connect()) as db:
        while True:
            # One running job per channel/host. Competing launchers exit without resending.
            with db:
                db.execute('BEGIN IMMEDIATE')
                if db.execute("SELECT 1 FROM jobs WHERE channel=? AND host=? AND state IN ('running','sending')",
                              (channel,host)).fetchone():return
                row=db.execute("SELECT uid,data FROM jobs WHERE channel=? AND host=? AND state='queued' ORDER BY rowid LIMIT 1",
                               (channel,host)).fetchone()
                if not row:return
                uid,blob=row
                db.execute("UPDATE jobs SET state='running',updated=? WHERE uid=?",(time.time(),uid))
            execute(db,uid,channel,host,unpack(blob)['text'])


def launch(channel,host):
    subprocess.Popen([sys.executable,'-B','-E','-X','utf8',str(Path(__file__).resolve()),channel,host],
        cwd=HERE,stdin=subprocess.DEVNULL,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,
        creationflags=subprocess.DETACHED_PROCESS|subprocess.CREATE_NEW_PROCESS_GROUP,close_fds=True)


def run(p):
    channel,action=p.get('channel'),p.get('action')
    if channel not in TARGET or action not in ('history','submit','cancel'):raise ValueError('Неизвестная команда.')
    with closing(connect()) as db:
        with db:
            db.execute("UPDATE jobs SET state=CASE state WHEN 'sending' THEN 'unknown' ELSE 'failed' END "
                       "WHERE state IN ('running','sending') AND updated<?",(time.time()-1800,))
        if action!='history':uid=uuid.UUID(p['id']).hex
        if action=='submit':
            host,text=p['host'],p['text'].strip()
            if host not in ('local','server') or not text:raise ValueError('Укажите агента и задание.')
            start=False
            with db:
                db.execute('BEGIN IMMEDIATE')
                if db.execute('INSERT OR IGNORE INTO requests VALUES(?)',(uid,)).rowcount:
                    recent=db.execute("SELECT data FROM jobs WHERE channel=? AND host=? AND state NOT IN ('failed','cancelled') "
                        "AND (updated>? OR state IN ('queued','running','sending'))",(channel,host,time.time()-90))
                    if not any(unpack(blob)['text']==text for blob, in recent):
                        data=w.protect(dict(text=text,time=time.strftime('%d.%m %H:%M'),result=''))
                        db.execute("INSERT INTO jobs VALUES(?,?,?,'queued',?,?)",(uid,channel,host,time.time(),data))
                        start=True
            if start:
                try:launch(channel,host)
                except OSError:change(db,uid,'queued','failed','Не удалось запустить агент.')
        elif action=='cancel':
            with db:
                db.execute("UPDATE jobs SET state='cancelled',updated=? WHERE channel=? AND uid=? AND state IN ('queued','running')",
                           (time.time(),channel,uid))
        entries=[]
        for uid,host,state,blob in db.execute('SELECT uid,host,state,data FROM jobs WHERE channel=? ORDER BY rowid DESC LIMIT 100',(channel,)):
            item=unpack(blob)
            if state=='unknown' and UNCERTAIN not in item['result']:item['result']+='\n'+UNCERTAIN
            if state=='failed' and not item['result']:item['result']='Агент не завершил задание вовремя.'
            entries.append(dict(item,id=uid,host=host,state=state))
        return dict(entries=entries)


if __name__=='__main__':
    drain(sys.argv[1],sys.argv[2])
