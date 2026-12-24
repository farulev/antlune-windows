"""Per-request native desktop adapter. The existing Terhon profile owns secrets and history."""
import sys
import os
import json
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent.parent/"modules-runtime"))
import openai_workspace as w
import terhon_files as files

def handle():
    if os.environ.get("TERHON_NATIVE_QA") == "1":
        w.DATABASE=w.PRIVATE/'native-synthetic-tests.sqlite'
    req=json.load(sys.stdin.buffer)
    op,p=req['op'],req['payload']
    if op=='schedule':
        import Scheduler
        try:return Scheduler.run(p)
        except ValueError as ex:raise w.Problem(str(ex)[:160])
        except Exception as ex:raise w.Problem('Сбой планировщика Windows. '+str(ex)[:120])
    if op=='board':
        import Board
        try:return Board.run(p)
        except ValueError as ex:raise w.Problem(str(ex)[:160])
    if op=='agents':
        import AgentQueue
        return AgentQueue.run(p)
    if op=='benchmark':
        import Benchmark
        try:return Benchmark.run(p)
        except w.Problem:raise
        except (RuntimeError,ValueError) as ex:raise w.Problem(str(ex)[:160])
    if op=='bots':
        import BotCommands
        try:return BotCommands.run(p)
        except ValueError:raise
        except Exception as e:
            if 'profile is in use' in str(e):raise ValueError('Профиль занят. Дождитесь окончания команды.')
            raise ValueError('Не удалось подключиться к мессенджеру. Проверьте сеть и вход.')
    if op=='file':
        db=w.database()
        try:
            session=files.Session(db)
            if p['name']=='rollback':
                return {'ok':True,'path':session.undo(p['args'].get('token',''))}
            _,v=session.execute(p['name'],p['args'])
            return v
        finally:
            db.close()
    if op in ("models","send"):
        from ReliableChat import run
        return run(op,p)
    return w.run(op,p)

if __name__=='__main__':
    try:
        w.output({'type':'result','value':handle()})
    except w.Problem as e:
        w.output({'type':'error','message':str(e)})
    except w.requests.RequestException:
        w.output({'type':'error','message':'Нет связи с OpenAI. Попробуйте ещё раз.'})
    except Exception as e:
        w.output({'type':'error','message':files.describe_error(e)})
