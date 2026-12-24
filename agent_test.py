"""Offline test harness. No real network, profile, model, or delivery operations."""
import json, sys, tempfile, uuid
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

def test():
    calls=[]
    with tempfile.TemporaryDirectory() as folder, patch.dict(sys.modules, {
        'openai_workspace':SimpleNamespace(protect=lambda x:json.dumps(x).encode(),reveal=lambda x:x),
        'AgentWork':SimpleNamespace(prepare=lambda j,s:{'answer':'offline'}),
        'BotCommands':SimpleNamespace(talk=lambda c,t,b,mark:(mark(),calls.append((c,t,b)),'sent','ok')[2:]),
        'NativeServer':SimpleNamespace(call=lambda j:{'answer':'stub'} if j['op']=='prepare' else (calls.append(j) or {'state':'sent'}))
    }):
        import AgentQueue as q
        q.DB=Path(folder)/'offline.db'
        q.launch=lambda *a:None
        for text in ['Не отправь @abcde: пример','Отправь @abcde: черновик','Найди цены и отправь @abcde или @other',
                     'Найди цены и отправь @abcde?','Составь письмо @abcde','Найди цены, но не отправляй @abcde',
                     'Проверь @abcde','Найди цены и отправь +447700900123','Найди цены и отправь @abcde завтра']:
            assert not q.parse('telegram',text)['outgoing'],text
        def submit(text,channel='telegram',host='local'):
            p=dict(id=uuid.uuid4().hex,channel=channel,host=host,text=text,action='submit')
            q.run(p)
            return p
        def state(p):
            return q.run(dict(p,action='history'))['entries'][0]['state']
        a=submit('Найди расписание и отправь @abcde')
        q.run(a)
        submit(a['text'])
        q.drain('telegram','local')
        assert state(a)=='sent' and calls==[('telegram','@abcde','offline')]
        b=submit('Отправь @abcde: Привет')
        q.run(dict(b,action='cancel'))
        q.drain('telegram','local')
        assert state(b)=='cancelled' and len(calls)==1
        c=submit('Найди цены и отправь на +44 7700 900123','whatsapp','server')
        q.drain('whatsapp','server')
        assert state(c)=='sent' and calls[-1]['target']=='+447700900123'
        d=submit('Отправь @abcde: Тест')
        def interrupted(channel,target,body,mark):
            mark()
            raise OSError()
        sys.modules['BotCommands'].talk=interrupted
        q.drain('telegram','local')
        assert state(d)=='unknown'
        e=submit('Отправь @abcde: Новость')
        def before_send(channel,target,body,mark):
            q.run(dict(e,action='cancel'))
            mark()
            calls.append('unexpected')
        sys.modules['BotCommands'].talk=before_send
        q.drain('telegram','local')
        assert state(e)=='cancelled' and len(calls)==2

if __name__=='__main__':
    test()
    print('Offline queue tests passed.')
