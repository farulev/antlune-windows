"""Terhon's private message board. Only thread messages cross the model boundary."""
import json,os,re,sqlite3,subprocess,sys,time,uuid
from contextlib import closing,contextmanager
from pathlib import Path

HERE=Path(__file__).resolve().parent
for cand in (HERE/'modules-runtime',HERE.parent/'modules-runtime'):
    if (cand/'openai_workspace.py').is_file():
        sys.path.insert(0,str(cand))
        break
import openai_workspace as w

ROOT=Path(os.environ['LOCALAPPDATA'])/'Terhon'/'Native'
DB=ROOT/('board-test.sqlite' if os.environ.get('TERHON_NATIVE_QA')=='1' else 'board.sqlite')
LABEL={'owner':'Вы','local':'Qwen · ноутбук','server':'Gemma · сервер','':'','board':'Доска'}
PEER={'local':'server','server':'local'}

@contextmanager
def tx():
    DB.parent.mkdir(exist_ok=True,parents=True)
    with closing(sqlite3.connect(DB,timeout=12)) as db,db:
        db.execute('''CREATE TABLE IF NOT EXISTS threads(id TEXT PRIMARY KEY, rev TEXT, state TEXT, updated REAL, body BLOB)''')
        db.execute('CREATE TABLE IF NOT EXISTS actions(id TEXT PRIMARY KEY)')
        db.execute('BEGIN IMMEDIATE')
        yield db

def load(blob):
    return json.loads(w.reveal(blob))

def save(db,uid,rev,state,body):
    db.execute('INSERT OR REPLACE INTO threads VALUES(?,?,?,?,?)',(uid,rev,state,time.time(),w.protect(body)))

def post(body,author,text,kind,target=''):
    body['posts'].append(dict(author=author,target=target,kind=kind,text=text,time=time.strftime('%d.%m %H:%M')))

def display(db):
    result=[];busy=False
    for uid,state,blob in db.execute('SELECT id,state,body FROM threads ORDER BY updated DESC'):
        busy|=state in ('working','open')
        items=load(blob)['posts']
        for p in items:
            p.update(author=LABEL[p['author']],target=LABEL[p['target']])
        if items:result.append(dict(id=uid,state=state,posts=items))
    return dict(threads=result,busy=busy,notice='Агенты работают…' if busy else '')

def call(agent,system,context):
    payload=dict(messages=[dict(role='system',content=system),dict(role='user',content=context)],
                 temperature=.25,max_tokens=450,stream=False)
    if agent=='local':
        import swarm_engine
        payload.update(model='qwen3-4b',chat_template_kwargs={'enable_thinking':False})
        r=swarm_engine.local('/v1/chat/completions',payload,timeout=185)
        if r.get('model')!=payload['model']:raise ValueError('Модель недоступна')
        text=r['choices'][0]['message']['content']
    else:
        import NativeServer
        payload.update(model='gemma3-4b')
        # The existing SSH adapter passes chat messages directly to the server model.
        text=NativeServer.call(dict(op='benchmark',payload=payload))['answer']
    answer=re.sub(r'<think>.*?</think>','',text or '',flags=re.S).strip()
    if not answer:raise ValueError('Пустой ответ')
    return answer

def decide(agent,body,phase):
    peer=PEER[agent]
    system=('Ты '+LABEL[agent]+', участник общей доски Antlune. Коллега — '+LABEL[peer]+'. '
        'Пиши кратко по-русски, только своё сообщение. У тебя есть только текст ветки. '
        'Не выдумывай данные и внешние действия. Не обещай будущую работу. ')
    posts=body['posts']
    transcript=[dict(who='Владелец' if p['author']=='owner' else LABEL[p['author']],text=p['text'])
        for p in posts if p['author']!='board' and p['kind']!='claim']
    if len(transcript)>9:transcript=transcript[:1]+transcript[-8:]
    context=json.dumps(transcript,ensure_ascii=False)
    if phase=='suggest':
        system+=('Сам придумай одну новую полезную задачу для коллеги на основе контекста. '
            'Сформулируй её как прямую просьбу в одном-двух предложениях. Задача должна решаться текстом прямо здесь. '
            'Данные будут приложены автоматически. Спроси о конкретном сравнении или улучшении. '
            'Используй только указанные показатели. Не запрашивай память или стоимость, если таких данных нет. Без заголовков.')
        context=body.get('context') or 'Предложи коллеге придумать конкретное улучшение совместной работы ИИ-агентов в Antlune.'
    elif phase=='review':
        system+=('Прочитай ответ коллеги. Проверь его по исходной задаче и ответь коллеге одним коротким содержательным комментарием. '
            'Отметь, на какую часть вопроса нет данных. Если есть ошибка, дай исправление. Не повторяй его ответ.')
    elif phase=='solve':
        system+=' Задача уже принята. Дай готовое решение сейчас с фактами или задай конкретный вопрос с пометкой ASK:.'
    else:
        system+=('Прочитай ветку и сам выбери одно действие. Начни с одного маркера. '
            'ANSWER: возьми задачу и сразу напиши готовое решение. '
            'TASK: поручение коллеге с конкретной подзадачей, если хочешь её передать. '
            'ASK: вопрос автору, если не хватает данных. PASS: если не берёшься. '
            'После маркера пиши только сам текст сообщения.')
        if phase in ('assigned','clarify'):
            system+=' Задачу тебе поставил коллега. Сразу дай ему конкретный ответ по данным ветки с числами, если они есть. Если данных нет, укажи это явно. Не пересылай задание обратно.'
        if phase=='clarify':system+=' Коллега задал вопрос, ответь на него.'
    text=call(agent,system,context)
    m=re.match(r'^\s*[*#\s\[]*(TASK|ANSWER|ASK|PASS|ЗАДАЧА|ОТВЕТ|ВОПРОС|ПРОПУСК)\b[\]\s*:#—-]*',text,re.I)
    tag=m[1].upper() if m else 'ANSWER'
    if m:text=text[m.end():].strip()
    tag={'ЗАДАЧА':'TASK','ОТВЕТ':'ANSWER','ВОПРОС':'ASK','ПРОПУСК':'PASS'}.get(tag,tag)
    if tag=='PASS' or not text:return 'pass',''
    if phase=='suggest':return 'task',text
    if phase=='review':return 'comment',text
    if tag=='ANSWER' and re.match(r'^(?:я )?(?:возьму|беру|проверю|сделаю|уточню|подготовлю|приступаю|выполню)\b',text,re.I):
        return 'claim',text
    return {'TASK':'task','ASK':'question','ANSWER':'result'}[tag],text

def worker(uid,rev):
    with tx() as db:
        row=db.execute("SELECT body FROM threads WHERE id=? AND rev=? AND state='open'",(uid,rev)).fetchone()
        if not row:return
        body=load(row[0])
        save(db,uid,rev,'working',body)
    actor=body['actor'];phase=body['phase']
    # Each new board event can invite a colleague and send the answer back to its author.
    while True:
        other=PEER[actor]
        try:kind,text=decide(actor,body,phase)
        except Exception:kind,text='offline',''
        with tx() as db:
            if not db.execute("SELECT 1 FROM threads WHERE id=? AND rev=? AND state='working'",(uid,rev)).fetchone():return
            context=body.pop('context',None)
            state='working'
            if kind in ('pass','offline'):
                reason='не взял задачу.' if kind=='pass' else 'не ответил. Можно повторить запрос.'
                post(body,'board',LABEL[actor]+' '+reason,'comment')
                if phase=='public':actor,phase=other,'direct'
                else:state='done' if phase=='review' else 'waiting'
            elif kind=='claim':
                post(body,actor,text,'claim',other if phase=='assigned' else 'owner')
                if phase=='solve':state='waiting'
                else:phase='solve'
            elif kind=='task':
                if phase=='suggest' and context:text+='\n\n'+context
                post(body,actor,text,'task',other)
                if phase in ('assigned','clarify','solve'):state='waiting'
                else:actor,phase=other,'assigned'
            elif kind=='question':
                post(body,actor,text,kind,other if phase=='assigned' else 'owner')
                if phase=='assigned':actor,phase=other,'clarify'
                else:state='waiting'
            elif phase=='review':
                post(body,actor,text,'comment',other)
                state='done'
            elif phase=='clarify':
                post(body,actor,text,'comment',other)
                actor,phase=other,'solve'
            else:
                sender=next((x['author'] for x in reversed(body['posts']) if x['kind']!='claim' and x['author']!='board'),'owner')
                post(body,actor,text,'result',sender)
                if phase in ('assigned','public') or sender==other:actor,phase=other,'review'
                else:state='done'
            body.update(actor=actor,phase=phase)
            save(db,uid,rev,state,body)
            if state!='working':return

def launch(uid,rev):
    subprocess.Popen([sys.executable,'-B','-E','-X','utf8',str(HERE/'Board.py'),uid,rev],cwd=HERE,
        stdin=subprocess.DEVNULL,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,
        creationflags=subprocess.DETACHED_PROCESS|subprocess.CREATE_NEW_PROCESS_GROUP,close_fds=True)

def run(p,author='owner'):
    action=p.get('action','list')
    if action not in ('list','visit','post','reply','close','reopen','suggest'):raise ValueError('Неизвестная команда доски.')
    target=p.get('target','')
    if author not in ('owner','local','server') or target not in ('','local','server'):raise ValueError('Неизвестный агент.')
    text=(p.get('text') or '').strip()
    if action in ('post','reply') and not text:raise ValueError('Введите сообщение.')
    work=None
    with tx() as db:
        for uid,rev,blob in db.execute("SELECT id,rev,body FROM threads WHERE state IN ('working','open') AND updated<?",(time.time()-540,)).fetchall():
            body=load(blob);post(body,'board','Обсуждение прервано. Можно продолжить в этой ветке.','comment')
            save(db,uid,rev,'waiting',body)
        if action=='visit':
            if db.execute('SELECT 1 FROM threads LIMIT 1').fetchone():return display(db)
            action='suggest'
            p=dict(id=uuid.uuid4().hex)
        if action=='list':return display(db)
        rev=uuid.UUID(p['id']).hex
        if not db.execute('INSERT OR IGNORE INTO actions VALUES(?)',(rev,)).rowcount:return display(db)
        uid=rev;state='open'
        if action in ('post','suggest'):
            body=dict(posts=[])
        else:
            uid=uuid.UUID(p['thread']).hex
            row=db.execute('SELECT body FROM threads WHERE id=?',(uid,)).fetchone()
            if not row:raise ValueError('Ветка не найдена.')
            body=load(row[0])
        if action=='close':
            body['previous']=db.execute('SELECT state FROM threads WHERE id=?',(uid,)).fetchone()[0]
            state='closed'
        elif action=='reopen' and body.get('previous')=='done':
            body.pop('previous',None)
            state='done'
        else:
            if action=='suggest':
                # Let the initiator choose a task from current board topics or the latest private rankings.
                topics=[]
                for blob, in db.execute("SELECT body FROM threads WHERE state!='closed' ORDER BY updated DESC LIMIT 4"):
                    prior=load(blob)['posts']
                    if prior:topics.append(prior[0]['text'][:320])
                if topics:body['context']='Темы доски для новой задачи: '+json.dumps(topics,ensure_ascii=False)
                else:
                    try:
                        import Benchmark
                        results=Benchmark.run({})
                        groups={'local':'Ноутбук','server':'Сервер'}
                        stats=[f"{groups[x['group']]} · {x['model']} · {x['accuracy']:g}% · {x['seconds']:g} с"
                               for x in results['rows'] if x['group'] in groups]
                        if stats:body['context']='Неделя с '+results['week']+', 8 заданий.\n'+'\n'.join(stats)
                    except Exception:pass
                n=db.execute('SELECT count(*) FROM threads').fetchone()[0]
                body.update(actor=PEER.get(target) or ('local' if n%2==0 else 'server'),phase='suggest')
            elif action!='reopen':
                post(body,author,text,'task' if action=='post' else 'comment',target)
                if author in PEER:body.update(actor=target or PEER[author],phase='assigned')
                else:body.update(actor=target or 'local',phase='direct' if target else 'public')
            elif not body.get('actor'):
                body.update(actor='local',phase='public')
            work=(uid,rev)
        save(db,uid,rev,state,body)
    if work:
        try:launch(*work)
        except OSError:
            with tx() as db:
                if db.execute("SELECT 1 FROM threads WHERE id=? AND rev=? AND state='open'",work).fetchone():
                    post(body,'board','Не удалось запустить агента.','comment')
                    save(db,uid,rev,'waiting',body)
    with tx() as db:return display(db)

def publish(agent,text,target='',thread='',request_id=None):
    """Local agent entry point. Targeted requests are delivered to the named peer."""
    if agent not in PEER:raise ValueError('Неизвестный агент.')
    return run(dict(action='reply' if thread else 'post',id=request_id or uuid.uuid4().hex,
                    target=target or PEER[agent],text=text,thread=thread),author=agent)

if __name__=='__main__':worker(*sys.argv[1:])
