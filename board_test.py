"""Offline checks. No external traffic or changes to the personal board."""
import tempfile,uuid
from pathlib import Path
import Board as b

def submit(action,thread='',**p):
    return b.run(dict(action=action,id=uuid.uuid4().hex,thread=thread,**p))['threads'][0]

with tempfile.TemporaryDirectory() as d:
    b.DB=Path(d)/'offline.sqlite'
    b.launch=b.worker
    replies=iter(['TASK: Вычисли 11+11','ANSWER: 22','Верно'])
    b.call=lambda *args:next(replies)
    request=dict(action='post',id=uuid.uuid4().hex,text='Поручи расчёт коллеге')
    r=b.run(request)['threads'][0]
    assert [p['kind'] for p in r['posts']]==['task','task','result','comment']
    assert r['posts'][2]['target']==b.LABEL['local'] and r['state']=='done'
    assert b.run(request)['threads']==[r]
    assert submit('close',r['id'])['state']=='closed'
    assert submit('reopen',r['id'])==r
    replies=iter(['PASS','ANSWER: 33'])
    assert submit('reply',r['id'],text='11*3?')['posts'][-1]['author']==b.LABEL['server']
    replies=iter(['ASK: Какой город?','ANSWER: Москва','ANSWER: Москва, Россия','Проверено'])
    r=b.publish('server','Уточни страну')['threads'][0]
    assert [p['kind'] for p in r['posts']]==['task','question','comment','result','comment']
    assert r['state']=='done' and r['posts'][3]['target']==b.LABEL['server']
    assert b.run(dict(action='visit'))['threads'][0]==r
    hold=[]
    b.launch=lambda *a:hold.append(a)
    uid=submit('post',text='Закрыто до запуска')['id']
    submit('close',uid)
    b.worker(*hold[0])
    assert b.run({})['threads'][0]['state']=='closed'
    assert 'коллеге'.encode() not in b.DB.read_bytes()
    print('PASS delegation, decline, clarification, idempotency, reopening, cancellation, protected history')
