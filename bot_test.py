"""Offline tests. Isolated DOM fixtures never connect to a messenger."""
from pathlib import Path
import tempfile,sys,uuid
from contextlib import contextmanager
sys.path.insert(0,str(Path(__file__).parent.parent/'Terhon-Desktop-Alpha07'))
import BotCommands as b
from playwright.sync_api import sync_playwright
@contextmanager
def offline(channel,target=None):
    html=("""
    <div id="column-left"><div class="input-search"><input></div><div data-peer-id="12345"><span class="row-subtitle">@testingbot</span></div></div>
    <div id="column-center"><div class="chat active" data-peer-id="12345"><div class="chat-input"><div contenteditable="true" class="input-message-input" role="textbox"></div></div></div></div>
    """ if channel=='telegram' else """
    <div id="main"><header><span title="+1 202 555 0191">Bot</span></header>
    <footer><div contenteditable="true" role="textbox"></div></footer></div>
    """)
    page.set_content(html)
    page.evaluate("""()=>{document.querySelector('[role=textbox]').onkeydown=e=>{
     if(e.key==='Enter'){e.preventDefault();const p=document.querySelector('#main,.chat.active');
      p.insertAdjacentHTML('beforeend','<div class="message-out bubble is-out">'+e.target.innerText+'</div><div class="message-in bubble"><span class="selectable-text message">test reply</span></div>');}
    }}""")
    yield page
with tempfile.TemporaryDirectory() as td,sync_playwright() as pw:
    b.DB=Path(td)/'test.sqlite'
    browser=pw.chromium.launch(channel='chrome',headless=True)
    page=browser.new_page()
    page.route('**/*',lambda route:route.abort())
    b.session=offline
    for channel,t in [('telegram','@testingbot'),('whatsapp','+12025550191')]:
        p=dict(channel=channel,target=t,text='/help',id=uuid.uuid4().hex,action='send')
        result=b.run(p)
        assert result['state']=='reply' and result['result']=='test reply',result
        assert b.run(dict(channel=channel,action='history'))['entries']==[result]
        try:b.run(p)
        except ValueError:pass
        else:raise AssertionError('duplicate')
        assert b'test reply' not in b.DB.read_bytes()
        print(channel,'command, reply, encrypted history and deduplication OK')
    browser.close()
