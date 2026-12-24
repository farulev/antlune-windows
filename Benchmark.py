"""A single short, versioned prompt per run. No model grades itself."""
import json,re,time,os,sqlite3,statistics,sys
from datetime import datetime,date,timedelta,timezone
from pathlib import Path
from contextlib import closing
from urllib.parse import urlparse
if __name__=='__main__':
    sys.path.insert(0,str(Path(__file__).resolve().parent.parent/'modules-runtime'))
import api_hub,swarm_engine,openai_workspace as w
import NativeServer
ROOT=Path(os.environ['LOCALAPPDATA'])/'Terhon'/'Native'
ROOT.mkdir(exist_ok=True,parents=True)
DB=ROOT/'benchmarks.sqlite'
PROMPT="""Solve these 8 independent items. Return ONLY a JSON array of eight integers in the same order, no prose.
1. Compute 137 * 19.
2. Sum the positive even numbers strictly below 11.
3. Monday plus 45 days, where Monday=1, Sunday=7.
4. Python: len({i%3 for i in range(10)}).
5. If all A are B and no B are C, can any A be C? Answer 1=yes or 0=no.
6. Сколько минут в двух часах и трёх четвертях часа?
7. How many times does the lowercase letter r occur in strawberry?
8. Median of 17,3,11,100,6."""
EXPECT=[2603,30,4,3,0,165,3,11]
VERSION='8q-v1'
MSK=timezone(timedelta(hours=3))
WEEK=timedelta(days=7)

def monday(ts):
    d=datetime.fromtimestamp(ts,MSK).date()
    return d-timedelta(days=d.weekday())

def bounds(day):
    start=datetime.combine(day,datetime.min.time(),MSK)
    return (VERSION,start.timestamp(),(start+WEEK).timestamp())

def period(day):
    return day.strftime('%d.%m.%Y')+' – '+(day+timedelta(days=6)).strftime('%d.%m.%Y')
def providers():
    rows={'workspace':'OpenAI · Workspace'}
    for d in api_hub.list_profiles():
        base=urlparse(d['base']).hostname or ''
        if re.search('yandex|яндекс|yacloud|yandexcloud',base+' '+d['provider']+' '+d['name'],re.I):continue
        rows[d['id']]=d['name']
    return rows

def names(key):
    if key=='local':return swarm_engine.discover_local()
    if key=='server':return NativeServer.call({'op':'models'})['models']
    if key not in providers():raise ValueError('Профиль недоступен.')
    if key=='workspace':
        with closing(w.database()) as db:return w.models(db)
    return [x for x in api_hub.models(key) if not re.search('yandex|embed|whisper|transcribe|tts|image|audio|moderation',x,re.I)]

def score(s):
    s=re.sub(r'<think>.*?</think>','',s,flags=re.S)
    matches=re.findall(r'\[\s*[-0-9,\s"]+\]',s)
    try:values=json.loads(matches[-1]) if len(matches)==1 else [int(x) for x in re.split(r'[,\s]+',s.strip())]
    except (ValueError,TypeError):return 0
    return sum(str(x)==str(y) for x,y in zip(values,EXPECT)) if len(values)==8 else 0

def test(k,m):
    if re.search('yandex|яндекс',m,re.I):raise ValueError('Яндекс исключён из замеров.')
    messages=[{'role':'user','content':PROMPT}]
    payload={'model':m,'messages':messages,'temperature':0,'max_tokens':180,'stream':False,'chat_template_kwargs':{'enable_thinking':False}}
    start=time.monotonic()
    if k=='local':
        if m not in names(k):raise ValueError('Модель не подключена к ноутбуку.')
        start=time.monotonic()
        r=swarm_engine.local('/v1/chat/completions',payload,timeout=235)
        if r.get('model')!=m:raise ValueError('Ответила другая модель.')
        answer=r['choices'][0]['message']['content']
    elif k=='server':
        r=NativeServer.call({'op':'benchmark','payload':payload})
        if 'error' in r:raise ValueError('Модель на сервере не ответила.')
        answer=r['answer']
    elif k=='workspace':
        with w.request('responses',json={'model':m,'input':PROMPT,'max_output_tokens':500,'store':False}) as response:r=response.json()
        answer=''.join(c.get('text','') for x in r.get('output',[]) for c in x.get('content',[]))
    else:
        if k not in providers():raise ValueError('Профиль отключён.')
        r=api_hub.chat(k,m,messages);answer=r['text']
    elapsed=time.monotonic()-start
    if not answer or not answer.strip():raise ValueError('Нет ответа для оценки.')
    usage=r.get('usage') or {}
    a=usage.get('input_tokens',usage.get('prompt_tokens',usage.get('promptTokenCount')))
    b=usage.get('output_tokens',usage.get('completion_tokens',usage.get('candidatesTokenCount')))
    if 'thoughtsTokenCount' in usage and 'candidatesTokenCount' in usage:b+=usage.get('thoughtsTokenCount',0)
    cached=(usage.get('input_tokens_details') or usage.get('prompt_tokens_details') or {}).get('cached_tokens',0)
    return score(answer),elapsed,a,b,cached

def data(db,day,labels):
    agg={}
    for k,m,s,t,c in db.execute('select provider,model,correct,elapsed,cost from test where version=? and ts>=? and ts<?',bounds(day)):
        r=agg.setdefault((k,m),[[],[],[]]);r[0].append(s);r[1].append(t);r[2].append(c)
    result=[]
    for (k,m),(scores,seconds,costs) in agg.items():
        group=k if k in ('server','local') else 'api'
        cost=statistics.mean(costs) if None not in costs else None
        result.append(dict(group=group,model=m,provider=labels.get(k,k),key=k,accuracy=round(statistics.mean(scores)*12.5,2),
                           seconds=round(statistics.median(seconds),3),cost=cost,n=len(scores)))
    result.sort(key=lambda r:(-r['accuracy'],r['seconds'],float('inf') if r['cost'] is None else r['cost'],r['model'],r['key']))
    counts={}
    for r in result:
        group=r['group']
        r['rank']=counts[group]=counts.get(group,0)+1
    return result

def board(db,week=None):
    today=monday(time.time())
    day=date.fromisoformat(week) if week else today
    if day.weekday()!=0 or day>today:raise ValueError('Выберите прошедшую или текущую неделю.')
    days={today,today-WEEK,day}
    days.update(monday(ts) for ts, in db.execute('select ts from test where version=?',(VERSION,)))
    weeks=[]
    for d in sorted(days,reverse=True):
        prefix='Эта неделя' if d==today else 'Прошлая неделя' if d==today-WEEK else ''
        weeks.append(dict(id=d.isoformat(),label=(prefix+'   ' if prefix else '')+period(d)))
    profiles=providers()
    rows=data(db,day,profiles)
    prev={(r['key'],r['model']):r for r in data(db,day-WEEK,profiles)}
    for r in rows:
        old=prev.get((r['key'],r['model']))
        r['previousRank']=old['rank'] if old else None
        r['delta']=round(r['accuracy']-old['accuracy'],2) if old else None
    return dict(rows=rows,week=day.isoformat(),weeks=weeks,current=today.isoformat(),
                providers=[dict(id=k,label=v) for k,v in profiles.items()])

def database():
    db=sqlite3.connect(DB,timeout=12)
    db.execute('create table if not exists test(version,provider,model,correct,elapsed,cost,ts,input,output,cached)')
    db.execute('create index if not exists test_period on test(version,ts)')
    return db

def pending(db,day):
    return db.execute("""select distinct provider,model from test
        where version=? and provider in ('local','server') and ts<?
        except select provider,model from test where version=? and ts>=? and ts<?
        order by 1,2""",(VERSION,bounds(day)[1])+bounds(day)).fetchall()

def weekly(db):
    # Share a lock across the scheduled process and the app. Windows releases it on exit.
    import msvcrt
    with DB.with_suffix('.weekly.lock').open('a+b') as lock:
        lock.seek(0)
        try:msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
        except OSError:return dict(busy=True)
        day=monday(time.time())
        failed=[];saved=0
        for k,m in pending(db,day):
            if monday(time.time())!=day:break
            try:
                s,t,inp,out,cached=test(k,m)
                now=time.time()
                if monday(now)!=day:break
                with db:
                    db.execute('BEGIN IMMEDIATE')
                    if (k,m) in pending(db,day):
                        db.execute('insert into test values (?,?,?,?,?,?,?,?,?,?)',(VERSION,k,m,s,t,0,now,inp,out,cached))
                        saved+=1
            except Exception:
                failed.append(k+'/'+m)
        return dict(week=day.isoformat(),saved=saved,failed=failed)

def run(p):
    op=p.get('action','show');k=p.get('provider','');m=p.get('model','').strip()
    if op=='models':return {'models':names(k)}
    with closing(database()) as db:
        if op=='weekly':return weekly(db)
        if op=='run':
            if not m:raise ValueError('Выберите модель.')
            a,b=p.get('inRate'),p.get('outRate')
            s,t,inp,out,cached=test(k,m)
            cost=None
            if k in ('local','server'):cost=0
            elif inp is not None and out is not None:
                if k=='workspace' and m=='gpt-5.4-mini' and a is None and b is None:
                    cost=((inp-cached)*.75+cached*.075+out*4.5)/1e6
                elif a is not None and b is not None:cost=(inp*float(a)+out*float(b))/1e6
            with db:db.execute('insert into test values (?,?,?,?,?,?,?,?,?,?)',(VERSION,k,m,s,t,cost,time.time(),inp,out,cached))
        result=board(db,p.get('week') if op=='show' else None)
        result['pending']=len(pending(db,monday(time.time())))
        return result

if __name__=='__main__' and sys.argv[1:]==['--weekly']:
    print(json.dumps(run({'action':'weekly'})))
