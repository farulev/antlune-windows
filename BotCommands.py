"""Commands are sent to one named bot, via the user's existing Terhon browser profile."""
from pathlib import Path
import os,json,re,time,sqlite3,uuid
from contextlib import closing,contextmanager
import browser_gateway as gateway
import openai_workspace as w

ROOT=Path(os.environ['LOCALAPPDATA'])/'Terhon'/'Native'
DB=ROOT/('bots-test.sqlite' if os.environ.get('TERHON_NATIVE_QA')=='1' else 'bots.sqlite')
CHANNELS={'telegram':'Telegram','whatsapp':'WhatsApp'}

def recipient(provider,raw):
    raw=raw.strip()
    if provider=='whatsapp':
        number=re.sub(r'^(?:https?://)?wa\.me/','',raw,flags=re.I)
        number=re.sub(r'[\s()-]','',number)
        if not re.fullmatch(r'\+?[1-9][0-9]{6,14}',number):
            raise ValueError('Укажите телефон с кодом страны или ссылку wa.me/номер.')
        return '+'+number.lstrip('+')
    if provider=='telegram':
        bot=re.sub(r'^(?:https?://)?t\.me/|^@','',raw,flags=re.I).rstrip('/')
        if not re.fullmatch(r'[A-Za-z0-9_]{5,32}',bot):
            raise ValueError('Укажите @имя_бота или ссылку t.me/имя_бота.')
        return '@'+bot.lower()
    raise ValueError('Неизвестный канал.')

@contextmanager
def session(channel,pair=False,target=None):
    from playwright.sync_api import sync_playwright
    with gateway.profile_lock(), sync_playwright() as pw:
        browser=pw.chromium.launch_persistent_context(str(gateway.BASE/'profile'),channel='chrome',headless=not pair,timeout=24000)
        try:
            page=browser.new_page()
            page.set_default_timeout(10000)
            url=gateway.URLS[channel]
            if channel=='whatsapp' and target:url+='send?phone='+target[1:]
            page.goto(url,wait_until='domcontentloaded',timeout=35000)
            for _ in range(600 if pair else 42):
                state=gateway.auth_state(page,channel)
                if state=='authorized_ui_signal':break
                if state=='device_link_required' and not pair:
                    raise ValueError('Нужно подключить аккаунт. Нажмите «Войти».')
                page.wait_for_timeout(500)
            else:raise ValueError('Нет подтверждения входа. Проверьте подключение и авторизацию.')
            yield page
        finally:
            try:browser.close()
            except Exception:pass

def telegram(page,target):
    # Match the entire username, then bind the result to the open conversation by peer ID.
    search=page.locator('#column-left .input-search input:visible, #column-left input[type=search]:visible, #column-left input[placeholder="Search"]:visible, #column-left input[placeholder="Поиск"]:visible').first
    search.fill(target)
    exact=re.compile(r'(?<![\w@])'+re.escape(target)+r'(?!\w)',re.I)
    results=page.locator('#column-left [data-peer-id]:visible').filter(has_text=exact)
    try:results.first.wait_for(state='visible',timeout=12000)
    except Exception:raise ValueError('Не найдено точное совпадение имени бота. Проверьте @username.')
    matches={}
    for i in range(results.count()):
        row=results.nth(i)
        peer=row.get_attribute('data-peer-id')
        sub=row.locator('.row-subtitle, .dialog-subtitle, .subtitle, .user-username, .peer-username')
        if peer and peer.isdigit() and any(exact.search(t.strip()) for t in sub.all_inner_texts()):
            matches[peer]=row
    if len(matches)!=1:raise ValueError('Не удалось однозначно определить бота по @username.')
    peer,row=next(iter(matches.items()))
    row.click()
    scope=page.locator('#column-center .chat.active:visible').last
    scope.wait_for()
    def verify():
        if not scope.is_visible():return False
        return bool(scope.locator('.topbar [data-peer-id="'+peer+'"], .chat-info [data-peer-id="'+peer+'"]').count() or scope.get_attribute('data-peer-id')==peer or re.fullmatch(r'#'+peer,page.evaluate('location.hash')))
    for _ in range(35):
        if verify():break
        page.wait_for_timeout(150)
    if not verify():raise ValueError('Telegram не подтвердил открытый чат.')
    return scope,verify,'.chat-input .input-message-input[contenteditable=true]:visible, .chat-input [contenteditable=true][role=textbox]:visible','.bubble.is-out','.bubble:not(.is-out) .message'

def whatsapp(page,target):
    scope=page.locator('#main:visible')
    try:scope.wait_for(timeout=22000)
    except Exception:raise ValueError('WhatsApp не открыл этот номер. Проверьте код страны и номер.')
    phone=target[1:]
    def verify():
        return scope.evaluate("""(node,phone)=>{
          const title=node.querySelector('header [title]');
          if(title && title.title.replace(/\\D/g,'')===phone)return true;
          const ids=node.querySelectorAll('[data-id]');
          for(let i=ids.length-1;i>=0;i--){
            const m=ids[i].dataset.id.match(/^(?:true|false)_(\\d+)@(?:c\\.us|s\\.whatsapp\\.net)_/);
            if(m)return m[1]===phone;
          }
          return false;
        }""",phone)
    for _ in range(30):
        if verify():break
        page.wait_for_timeout(200)
    if not verify():raise ValueError('Номер в открытом чате не подтверждён. Отправки не было.')
    return scope,verify,'footer [contenteditable=true][role=textbox]:visible','.message-out','.message-in .selectable-text'

def incoming(scope,selector):
    return scope.locator(selector).evaluate_all("""els => els.slice(-6).map(el=>{
        const node=el.cloneNode(true);
        node.querySelectorAll('.time,.reply,.reactions,[data-testid="msg-meta"]').forEach(x=>x.remove());
        return [el.closest('[data-mid]')?.getAttribute('data-mid')||el.closest('[data-id]')?.getAttribute('data-id')||'',node.textContent.trim()];
    }).filter(row=>row[1])""")

def talk(channel,target,text,mark_sent):
    with session(channel,target=target) as page:
        scope,verify,composer_sel,outgoing_sel,incoming_sel=globals()[channel](page,target)
        page.wait_for_timeout(650)
        before=incoming(scope,incoming_sel)
        if not text:
            return 'read','\n\n'.join(v for _,v in before) or 'В открытом чате нет текстовых ответов.'
        composer=scope.locator(composer_sel)
        try:composer.first.wait_for(state='visible',timeout=4500)
        except Exception:pass
        start=scope.locator('button:visible').filter(has_text=re.compile(r'^\s*(?:start|запустить|старт|начать)\s*$',re.I))
        click_start=channel=='telegram' and not composer.count() and start.count()==1 and text=='/start'
        outgoing=scope.locator(outgoing_sel).filter(has_text=text)
        count=outgoing.count()
        if not click_start:
            if composer.count()!=1:raise ValueError('В чате нет поля ввода. Попробуйте /start или откройте бота в мессенджере.')
            if composer.inner_text().strip():raise ValueError('В чате есть черновик. Он сохранён, команда не отправлена.')
            composer.fill(text)
        if not verify():raise ValueError('Чат изменился. Команда не отправлена.')
        mark_sent()
        if click_start:start.first.click()
        else:composer.press('Enter')
        seen=False
        for _ in range(32):
            page.wait_for_timeout(350)
            if not verify():break
            if outgoing.count()>count:seen=True
            if seen:
                new=[t for t in incoming(scope,incoming_sel) if t not in before]
                if new:return 'reply','\n\n'.join(v for _,v in new)
        if seen:return 'sent','Команда появилась в чате. Поздний ответ можно получить кнопкой «Ответы».'
        return 'unknown','Отправка не подтверждена. Проверьте чат перед повтором.'

def save(db,channel,row):
    with db:
        db.execute('INSERT OR REPLACE INTO journal(uid,channel,data) VALUES(?,?,?)',(row['id'],channel,w.protect(row)))

def run(p):
    channel=p['channel']
    if channel not in CHANNELS:raise ValueError('Неизвестный канал.')
    action=p['action']
    ROOT.mkdir(exist_ok=True,parents=True)
    with closing(sqlite3.connect(DB,timeout=10)) as db:
        db.execute('CREATE TABLE IF NOT EXISTS journal(seq INTEGER PRIMARY KEY,uid TEXT UNIQUE,channel TEXT,data BLOB)')
        if action=='history':
            entries=[json.loads(w.reveal(b)) for b, in db.execute('SELECT data FROM journal WHERE channel=? ORDER BY seq DESC LIMIT 100',(channel,))]
            for e in entries:
                if e['state'] in ('pending','sending'):e.update(state='unknown',result='Завершение не подтверждено. Проверьте чат перед повтором.')
            return {'entries':entries}
        if action in ('status','pair'):
            with session(channel,action=='pair'):
                return {'result':CHANNELS[channel]+' подключён'}
        if action not in ('send','read'):raise ValueError('Неизвестная команда.')
        target=recipient(channel,p['target'])
        text=p.get('text','').strip() if action=='send' else ''
        if action=='send' and not text:raise ValueError('Введите команду.')
        uid=uuid.UUID(p['id']).hex
        row=dict(id=uid,time=time.strftime('%d.%m %H:%M'),target=target,text=text,state='pending',result='')
        try:
            with db:db.execute('INSERT INTO journal(uid,channel,data) VALUES(?,?,?)',(uid,channel,w.protect(row)))
        except sqlite3.IntegrityError:raise ValueError('Эта команда уже зарегистрирована. Повторной отправки не будет.')
        def mark():
            row.update(state='sending')
            save(db,channel,row)
        try:
            state,result=talk(channel,target,text,mark)
        except Exception as e:
            if row['state']=='sending':state,result='unknown','Связь прервалась после начала отправки. Проверьте чат перед повтором.'
            elif isinstance(e,ValueError):state,result='failed',str(e)
            elif 'profile is in use' in str(e):state,result='failed','Дождитесь завершения предыдущей команды Terhon.'
            else:state,result='failed','Не удалось открыть чат. Проверьте подключение к '+CHANNELS[channel]+'.'
        row.update(state=state,result=result)
        save(db,channel,row)
        return row
