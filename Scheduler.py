"""Time triggers use Windows Task Scheduler. Terhon emits its own launch event."""
import os,sqlite3,sys,uuid,subprocess
from contextlib import closing
from datetime import datetime,timedelta
from pathlib import Path

if __name__=='__main__' and '--qa' in sys.argv:
    os.environ['TERHON_NATIVE_QA']='1'
import Board
from Board import w

QA=os.environ.get('TERHON_NATIVE_QA')=='1'
DB=Board.ROOT/('schedule-test.sqlite' if QA else 'schedule.sqlite')
PREFIX='Terhon.Native.'+('Test.' if QA else 'Task.')
GAPS=(10,1440,4320,10080,20160,43200)

def duration(minutes):
    if not minutes%1440:return str(minutes//1440)+' дн.'
    if not minutes%60:return str(minutes//60)+' ч'
    return str(minutes)+' мин'

def remind(uid):
    if QA:return
    app=Path(__file__).with_name('Terhon.Native.exe')
    subprocess.Popen([str(app),'--review',uid],cwd=app.parent,close_fds=True)

def connect():
    DB.parent.mkdir(parents=True,exist_ok=True)
    db=sqlite3.connect(DB,timeout=12)
    db.row_factory=sqlite3.Row
    db.execute('''CREATE TABLE IF NOT EXISTS jobs(id TEXT PRIMARY KEY,trigger TEXT,starts TEXT,
               target TEXT,body BLOB,occurrence TEXT DEFAULT '',last TEXT DEFAULT '',error TEXT DEFAULT '')''')
    return db

def register(uid,trigger='',starts=None,minutes=0):
    if trigger=='startup':return
    import win32com.client,pywintypes
    service=win32com.client.Dispatch('Schedule.Service')
    service.Connect()
    folder=service.GetFolder('\\')
    name=PREFIX+uuid.UUID(uid).hex
    if not trigger:
        try:folder.DeleteTask(name,0)
        except pywintypes.com_error as e:
            code=e.excepinfo[-1] if e.excepinfo else e.hresult
            if code not in (-2147024894,-2147024893):raise
        return
    task=service.NewTask(0)
    task.RegistrationInfo.Description='Terhon Native · Доска агентов'
    task.Settings.StartWhenAvailable=True
    task.Settings.DisallowStartIfOnBatteries=False
    task.Settings.StopIfGoingOnBatteries=False
    task.Settings.ExecutionTimeLimit='PT5M'
    import win32api,win32security
    token=win32security.OpenProcessToken(win32api.GetCurrentProcess(),8)
    try:
        user=win32security.ConvertSidToStringSid(win32security.GetTokenInformation(token,win32security.TokenUser)[0])
    finally:token.Close()
    task.Principal.UserId=user
    task.Principal.LogonType=3
    event=task.Triggers.Create(2 if trigger=='daily' else 1)
    event.StartBoundary=starts.isoformat(timespec='seconds')
    if trigger=='daily':event.DaysInterval=1
    if trigger=='interval':event.Repetition.Interval=f'PT{minutes}M'
    action=task.Actions.Create(0)
    script=Path(__file__).resolve()
    action.Path=str(Path(sys.executable).with_name('pythonw.exe'))
    action.Arguments=f'-B -E -X utf8 "{script}" {uid}'+(' --qa' if QA else '')
    action.WorkingDirectory=str(script.parent)
    folder.RegisterTaskDefinition(name,task,6,user,None,3)

def fire(uid,event=''):
    with closing(connect()) as db,db:
        db.execute('BEGIN IMMEDIATE')
        job=db.execute('SELECT * FROM jobs WHERE id=?',(uid,)).fetchone()
        if job is None:return
        now=datetime.now()
        trigger=job['trigger']
        if trigger=='startup':
            if not event:return
            key=event
        else:
            start=datetime.fromisoformat(job['starts'])
            if now<start:return
            if trigger=='interval':
                key=str(int((now-start).total_seconds()//(60*Board.load(job['body'])['minutes'])))
            elif trigger=='review':
                key=Board.load(job['body'])['token']
            else:
                day=now.date() if now.time()>=start.time() else now.date()-timedelta(days=1)
                key=day.isoformat() if trigger=='daily' else 'once'
        if job['occurrence']==key:return
        rid=uuid.uuid5(uuid.UUID(uid),key).hex
        try:
            if trigger=='review':remind(uid)
            else:
                data=Board.load(job['body'])
                Board.run(dict(action='post',id=rid,text=data['text'] if trigger=='interval' else data,target=job['target']))
        except Exception:
            db.execute("UPDATE jobs SET error=? WHERE id=?",('Откройте карточку в планировщике' if trigger=='review' else 'Не удалось передать на доску',uid))
            return False
        db.execute("UPDATE jobs SET occurrence=?,last=?,error='' WHERE id=?",(key,now.strftime('%d.%m %H:%M'),uid))
    if trigger=='once':
        try:register(uid)
        except Exception:pass
    return True

def describe(row):
    t=row['trigger']
    data=Board.load(row['body'])
    if t=='review':
        starts=datetime.fromisoformat(row['starts'])
        due=starts<=datetime.now()
        return dict(id=row['id'],review=True,due=due,text=data['text'],target='',answer=data['answer'],token=data['token'],
                    when='Повторение · '+starts.strftime('%d.%m.%Y %H:%M'),next=duration(GAPS[min(data['stage']+1,len(GAPS)-1)]),
                    status='Пора повторить' if due else 'Интервал · '+duration(GAPS[data['stage']]))
    when='При запуске Terhon'
    if t=='interval':
        at=datetime.fromisoformat(row['starts'])
        step=timedelta(minutes=data['minutes'])
        now=datetime.now()
        if at<=now:at+=step*((now-at)//step+1)
        when='Интервал '+duration(data['minutes'])+' · далее '+at.strftime('%d.%m %H:%M')
        data=data['text']
    elif t!='startup':
        at=datetime.fromisoformat(row['starts'])
        when=('Ежедневно' if t=='daily' else at.strftime('%d.%m.%Y'))+' в '+at.strftime('%H:%M')
    status=row['error'] or ('На доске · '+row['last'] if row['last'] else 'Запланировано')
    return dict(id=row['id'],text=data,when=when,target=Board.LABEL[row['target']] or 'Все агенты',status=status,review=False)

def run(p):
    action=p.get('action','list')
    if action=='startup':
        event=uuid.UUID(p['id']).hex
        with closing(connect()) as db:
            ids=[r[0] for r in db.execute("SELECT id FROM jobs WHERE trigger!='once' OR occurrence=''")]
        for uid in ids:fire(uid,event)
        return {}
    with closing(connect()) as db,db:
        if action in ('add','delete','again','remember','card'):
            uid=uuid.UUID(p['id']).hex
            db.execute('BEGIN IMMEDIATE')
            job=db.execute('SELECT * FROM jobs WHERE id=?',(uid,)).fetchone()
            if action=='card':
                if not job or job['trigger']!='review':return {}
                return describe(job)
            if action in ('again','remember'):
                if not job or job['trigger']!='review':raise ValueError('Карточка удалена.')
                data=Board.load(job['body'])
                if data['token']!=p.get('reviewToken'):raise ValueError('Повторение уже отмечено.')
                now=datetime.now()
                if datetime.fromisoformat(job['starts'])>now:raise ValueError('До повторения ещё есть время.')
                stage=0 if action=='again' else min(data['stage']+1,len(GAPS)-1)
                starts=(now+timedelta(minutes=GAPS[stage])).replace(microsecond=0)
                data.update(stage=stage,token=uuid.uuid4().hex)
                db.execute("UPDATE jobs SET starts=?,body=?,occurrence='',last='',error='' WHERE id=?",
                           (starts.isoformat(),w.protect(data),uid))
                register(uid,'review',starts)
            if action=='delete' and job:
                if job['trigger']!='startup' and not (job['trigger']=='once' and job['last']):register(uid)
                db.execute('DELETE FROM jobs WHERE id=?',(uid,))
            if action=='add' and not job:
                text=p['text'].strip();trigger=p['trigger'];target=p['target']
                if not text or trigger not in ('daily','once','startup','review','interval') or target not in ('','local','server'):
                    raise ValueError('Укажите задание, агента и условие запуска.')
                starts=None;minutes=0
                if trigger=='review':
                    target=''
                    text=dict(text=text,answer=(p.get('answer') or '').strip(),stage=0,token=uuid.uuid4().hex)
                    starts=(datetime.now()+timedelta(minutes=GAPS[0])).replace(microsecond=0)
                elif trigger=='interval':
                    try:minutes=int(p.get('minutes',''))
                    except (ValueError,TypeError):minutes=0
                    if minutes<1 or minutes>44640:raise ValueError('Интервал Windows от 1 минуты до 31 дня.')
                    text=dict(text=text,minutes=minutes)
                    starts=(datetime.now()+timedelta(minutes=minutes)).replace(microsecond=0)
                elif trigger!='startup':
                    now=datetime.now()
                    stamp=p['date'] if trigger=='once' else now.strftime('%d.%m.%Y')
                    try:starts=datetime.strptime(stamp+' '+p['time'],'%d.%m.%Y %H:%M')
                    except ValueError:raise ValueError('Укажите дату ДД.ММ.ГГГГ и время ЧЧ:ММ.') from None
                    if starts<=now:
                        if trigger=='once':raise ValueError('Выберите будущее время.')
                        starts+=timedelta(days=1)
                db.execute('INSERT INTO jobs(id,trigger,starts,target,body) VALUES(?,?,?,?,?)',
                           (uid,trigger,starts.isoformat() if starts else '',target,w.protect(text)))
                register(uid,trigger,starts,minutes)
        rows=[describe(row) for row in db.execute('SELECT * FROM jobs ORDER BY rowid DESC')]
        rows.sort(key=lambda r:not r.get('due'))
        return dict(items=rows,notice={'add':'Задание сохранено','delete':'Задание удалено'}.get(action,''))

if __name__=='__main__':
    if fire(uuid.UUID(sys.argv[1]).hex) is False:sys.exit(1)
