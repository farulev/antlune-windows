'use strict';
// Private JSON-lines adapter for the native window. No network listener for IPC.
// No phone pairing, shell command, or external program runs at startup.
const {spawn, execFile} = require('node:child_process');
const crypto = require('node:crypto');
const fs = require('node:fs');
const path = require('node:path');
const readline = require('node:readline');
const {pathToFileURL} = require('node:url');
const {promisify} = require('node:util');
const {Console} = require('node:console');
const {Writable} = require('node:stream');
const sink = new Writable({write(_chunk, _encoding, done) { done(); }});
// Some optional modules use console.info. Reserve stdout for framed replies only.
globalThis.console = new Console({stdout: sink, stderr: sink});

const ROOT = 'D:\\FARULEV\\Terhon-Native\\modules-runtime';
const AGENTS = 'F:\\Farulev AI\\Computer Agents';
const system = path.join(process.env.SystemRoot, 'System32');
const legacy = file => require(path.join(ROOT, file));
const commanderModule = file => import(pathToFileURL(path.join('D:\\FARULEV\\Terhon-Commander', file)).href);
const handlers = new Map();
const handle = (name, fn) => handlers.set(name, fn);

// Only fixed executables can be launched by the desktop shortcut buttons.
const tools = {
  explorer: ['explorer.exe', []],
  notepad: ['notepad.exe', []],
  calculator: ['calc.exe', []],
  telegram: ['explorer.exe', ['shell:AppsFolder\\Telegram.TelegramDesktop']],
  whatsapp: ['explorer.exe', ['shell:AppsFolder\\5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App']],
  settings: ['explorer.exe', ['ms-settings:']]
};
function launch(exe, args, cwd) {
  if (exe === 'explorer.exe') exe = path.join(process.env.SystemRoot, exe);
  else if (!path.isAbsolute(exe)) exe = path.join(system, exe);
  if (!fs.existsSync(exe)) throw Error('Программа не установлена.');
  const child = spawn(exe, args, {cwd, detached:true, stdio:'ignore', windowsHide:false, shell:false});
  child.on('error', () => {});
  if (!child.pid) throw Error('Не удалось запустить программу.');
  child.unref();
  return {requested:true, pid:child.pid};
}
function openFolder(folder, create=false) {
  if (create) fs.mkdirSync(folder, {recursive:true});
  if (!fs.statSync(folder).isDirectory()) throw Error('Папка не найдена.');
  launch('explorer.exe', [folder], ROOT);
  return {opened:true, error:null};
}

handle('inventory',()=>({tools:Object.keys(tools),agents:[
{name:'OpenComputer',installed:fs.existsSync(path.join(AGENTS,'OpenComputer-installed','node_modules','electron','dist','electron.exe')),note:'Runtime and visual inference smoke verified earlier; unrestricted desktop task not verified.'},
{name:'UFO',installed:fs.existsSync(path.join(AGENTS,'UFO-resumable-venv','Scripts','python.exe')),note:'Dependencies installed; GUI/model execution not verified.'},
{name:'ShowUI-OOTB',installed:fs.existsSync(path.join(AGENTS,'ShowUI-OOTB-resumable-venv','Scripts','python.exe')),note:'Dependencies installed; GUI/model execution not verified.'}
]}));
handle('launch-app',async name=>{if(typeof name!=='string'||!Object.hasOwn(tools,name))throw new Error('Unknown application');let [exe,args]=tools[name];return launch(exe,args,ROOT);});
handle('open-browser', () => launch('explorer.exe', ['https://www.google.com/'], ROOT));
handle('open-sounds', () => openFolder(path.join(process.env.LOCALAPPDATA, 'Terhon', 'desktop-alpha07', 'sounds'), true));
handle('open-models', name => {
  const roots = {main:'D:\\FARULEV\\models', experimental:'D:\\FARULEV\\models-experimental',
    vps:'D:\\FARULEV\\models-vps', external:'F:\\Farulev AI\\Offline\\models'};
  if (typeof name !== 'string' || !Object.hasOwn(roots, name)) throw Error('Unknown folder');
  return openFolder(roots[name]);
});

// OpenComputer is a separate, optional third-party program launched on explicit request.
const taskDir=path.join(process.env.LOCALAPPDATA,'Terhon','computer-task-bridge');
function runComputerTask(goal){
 if(typeof goal!=='string'||!goal.trim()||goal.length>2000)throw Error('Invalid task');
 fs.mkdirSync(taskDir,{recursive:true});
 const id=crypto.randomUUID().replace(/-/g,''),p=path.join(AGENTS,'OpenComputer-installed');
 const f=path.join(taskDir,id+'.request.json');
 fs.writeFileSync(f,JSON.stringify({id,goal:goal.trim(),created:Date.now()}),{flag:'wx',mode:0o600});
 const result=launch(path.join(p,'node_modules','electron','dist','electron.exe'),[p,'--terhon-task',id],p);
 if(!result.pid){fs.unlinkSync(f);throw Error('Computer agent could not launch')}
 return {id,state:'submitted'};
}
function computerTaskStatus(id){
 if(typeof id!=='string'||!/^[a-f0-9]{32}$/.test(id))throw Error('Invalid task ID');
 const f=path.join(taskDir,id+'.result.json');
 if(!fs.existsSync(f))return {id,state:'awaiting_agent'};
 return JSON.parse(fs.readFileSync(f,'utf8'));
}
handle('run-computer-task',runComputerTask);
handle('computer-task-status',computerTaskStatus);
handle('opencomputer', () => {
  const folder = path.join(AGENTS, 'OpenComputer-installed');
  return launch(path.join(folder, 'node_modules', 'electron', 'dist', 'electron.exe'), [folder], folder);
});
function localPath(value) {
  if (typeof value !== 'string' || !/^[a-z]:\\/i.test(value) || /[:\x00-\x1f]/.test(value.slice(2))) {
    throw Error('Нужен локальный путь Windows.');
  }
  return value;
}
const terminal = legacy('ai-terminal.cjs').create({
  submit:runComputerTask, status:computerTaskStatus,
  withdraw:id => fs.unlinkSync(path.join(taskDir, id+'.request.json'))
});
handle('ai-terminal', async (action, value) => {
  if (action === 'pick') terminal.select(localPath(value));
  else if (action === 'start') terminal.start(value);
  else if (action === 'stop') await terminal.stop(value);
  else if (action !== 'read') throw Error('Unknown terminal action');
  return terminal.read();
});

const adbPath='F:\\Terhon-PhoneUse-Lab\\toolchain\\android-sdk\\platform-tools\\adb.exe';
const scrcpyPath='F:\\Terhon-PhoneUse-Lab\\toolchain\\scrcpy\\scrcpy-win64-v5.0.1\\scrcpy.exe';
const knownPhones={'RF8W80P9E6K':'Samsung','007516c908254b1f':'Realme'};
function adbRead(args){return new Promise((resolve,reject)=>execFile(adbPath,args,{windowsHide:true,timeout:5000},(err,out)=>err?reject(Error('ADB unavailable')):resolve(out.trim())));}
async function phoneList(){
 const lines=(await adbRead(['devices'])).split(/\r?\n/).map(x=>x.trim().split(/\s+/)).filter(x=>x.length===2&&x[0]!=='List'&&/^[a-zA-Z0-9._:\-\[\]]{1,200}$/.test(x[0]));
 const rows=await Promise.all(lines.map(async([serial,state])=>{
  let hardware=serial;if(!Object.hasOwn(knownPhones,hardware)&&state==='device'){try{hardware=await adbRead(['-s',serial,'shell','getprop','ro.serialno']);}catch{return null;}}
  if(!Object.hasOwn(knownPhones,hardware))return null;
  return {serial,name:knownPhones[hardware],state,transport:serial===hardware?'USB':'paired ADB'};
 }));
 return rows.filter(Boolean);
}
function localEndpoint(raw){
 if(typeof raw!=="string")throw Error("Invalid endpoint");
 const m=raw.trim().match(/^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3}):(\d{1,5})$/);
 if(!m)throw Error("Enter private IPv4:port from Android");
 const [a,b,c,d,p]=m.slice(1).map(Number);
 if([a,b,c,d].some(x=>x>255)||p<1024||p>65535||!(a===10||(a===172&&b>=16&&b<=31)||(a===192&&b===168)))throw Error("Private LAN endpoint required");
 return [a,b,c,d].join(".")+":"+p;
}
function pairPhone(endpoint,code){
 return new Promise((resolve,reject)=>{
  const p=spawn(adbPath,["pair",endpoint],{windowsHide:true,stdio:["pipe","pipe","pipe"]});
  let output="",done=false;
  const finish=(err,result)=>{if(done)return;done=true;clearTimeout(timer);if(err)reject(err);else resolve(result);};
  const timer=setTimeout(()=>{p.kill();finish(Error("Pairing timed out"));},20000);
  p.on("error",()=>finish(Error("ADB unavailable")));
  p.stdout.on("data",b=>{if(output.length<4096)output+=b.toString()});
  p.stderr.on("data",b=>{if(output.length<4096)output+=b.toString()});
  p.stdin.on("error",()=>{});
  p.on("close",n=>{if(n===0&&/successfully paired/i.test(output))finish(null,{paired:true});else finish(Error("Pairing rejected. Check Android code and port."));});
  p.stdin.end(code+"\n");
 });
}
handle('phone-pair',async(endpoint,code)=>{
 endpoint=localEndpoint(endpoint);if(typeof code!=="string"||! /^\d{6}$/.test(code))throw Error("Six digit Android pairing code required");
 return pairPhone(endpoint,code);
});
handle('phone-connect',async endpoint=>{
 endpoint=localEndpoint(endpoint);
 const x=await adbRead(['connect',endpoint]);
 if(!/connected to|already connected/i.test(x)||/failed|unable/i.test(x))throw Error("ADB connection failed");
 // The UI can only control the two existing personal device identities.
 const rows=await phoneList();return {connected:rows.some(d=>d.serial===endpoint&&d.state==="device"),devices:rows};
});
handle('phone-status',async()=>({devices:await phoneList()}));
handle('device-hub-phone',async payload=>legacy('device-hub.cjs').runPhone(payload,phoneList,adbRead));
handle('phone-mirror',async serial=>{if(typeof serial!=='string')throw Error('Unknown device');const d=(await phoneList()).find(x=>x.serial===serial&&x.state==='device');if(!d)throw Error('Device not authorized or disconnected');if(!fs.existsSync(scrcpyPath))throw Error('scrcpy missing');const p=spawn(scrcpyPath,['-s',serial,'--no-audio','--window-title','Terhon Phone - '+d.name],{cwd:path.dirname(scrcpyPath),env:{...process.env,ADB:adbPath},detached:true,stdio:'ignore',windowsHide:true});p.on('error',()=>{});p.unref();return {requested:!!p.pid,pid:p.pid||null};});

// Commander tools use the existing private stdio client, never a public port.
let client;
const commander = () => client ??= commanderModule('client.mjs');
handle('commander-session', async value => (await commanderModule('session.mjs')).sessionControl(value));
handle('commander-tools', async () => (await commander()).tools());
handle('commander-call', async (name, args) => {
  if (typeof name !== 'string' || !args || typeof args !== 'object' || Array.isArray(args)) {
    throw Error('Invalid tool arguments');
  }
  return (await commander()).call(name, args);
});
handle('commander-swarm', async prompt => {
  if (typeof prompt !== 'string' || prompt.length > 12000) throw Error('Invalid prompt');
  return (await commanderModule('swarm.mjs')).runSwarm(prompt);
});

// The separate, pre-existing authenticated Android bridge is opt-in. Keep its
// pairing token in Windows Credential Manager, outside the app and its logs.
let phoneModule;
const phoneCommanderBridge = () => phoneModule ??= commanderModule('phone-bridge.mjs');
async function commanderToken(rotate) {
  const python = process.env.TERHON_PYTHON ||
    path.join(process.env.LOCALAPPDATA,'Programs','Python','Python311','python.exe');
  const program = [
    'import secrets, sys, win32cred as cred, pywintypes',
    'name="Terhon.Native.CommanderPairing"',
    'token=None',
    'if sys.argv[1]=="read":',
    '    try: token=cred.CredRead(name,cred.CRED_TYPE_GENERIC)["CredentialBlob"].decode("ascii")',
    '    except pywintypes.error as e:',
    '        if e.winerror!=1168: raise',
    'if token is None:',
    '    token=secrets.token_hex(32)',
    '    cred.CredWrite(dict(Type=cred.CRED_TYPE_GENERIC,TargetName=name,UserName="Terhon",',
    '                        CredentialBlob=token.encode("ascii"),Persist=cred.CRED_PERSIST_LOCAL_MACHINE),0)',
    'sys.stdout.write(token)'
  ].join('\n');
  try {
    const {stdout} = await promisify(execFile)(python, ['-B','-E','-c',program,rotate?'rotate':'read'],
      {windowsHide:true, timeout:10000, maxBuffer:4096});
    if (/^[a-f0-9]{64}$/.test(stdout)) return stdout;
  } catch { /* Do not echo credential helper output or command-line data. */ }
  throw Error('Хранилище учётных данных Windows недоступно.');
}
async function startPhoneCommander(rotate=false){
 const bridge=await phoneCommanderBridge();const info=await bridge.start(18469,await commanderToken(rotate));
 const paired=[];try{for(const dev of await phoneList()){if(dev.state==='device'){try{await adbRead(['-s',dev.serial,'reverse','tcp:18469','tcp:18469']);paired.push(dev.name)}catch{}}}}catch{}
 return {...info,paired,endpoint:'https://desktop-5g4e4ps.tail8fc8d1.ts.net'};
}
async function pairCommanderUsbPhones(){
 const {token}=await startPhoneCommander(),paired=[],failed=[];
 for(const dev of await phoneList()){
  if(dev.transport!=='USB'||dev.state!=='device'||!Object.hasOwn(knownPhones,dev.serial))continue;
  try{
   await new Promise((resolve,reject)=>{
    const cmd="run-as com.terhon.phoneuse sh -c 'umask 077; mkdir -p files; cat > files/commander-pairing.pending.tmp && mv files/commander-pairing.pending.tmp files/commander-pairing.pending'";
    const p=spawn(adbPath,['-s',dev.serial,'shell','-T',cmd],{windowsHide:true,stdio:['pipe','ignore','ignore']});
    const timer=setTimeout(()=>{p.kill();reject(Error('USB pairing timed out'))},10000);
    p.on('error',()=>{clearTimeout(timer);reject(Error('ADB pairing unavailable'))});
    p.stdin.on('error',()=>{});
    p.on('close',code=>{clearTimeout(timer);code===0?resolve():reject(Error('Phone pairing rejected'))});
    p.stdin.end(JSON.stringify({endpoint:'https://desktop-5g4e4ps.tail8fc8d1.ts.net',token}),'utf8');
   });
   paired.push(dev.name);
  }catch{failed.push(dev.name)}
 }
 return {paired,failed};
}
let pairing = Promise.resolve();
function pairingAction(fn) {
  return () => {
    const action = pairing.then(fn);
    pairing = action.catch(() => {});
    return action;
  };
}
handle('commander-phone-pair-usb', pairingAction(pairCommanderUsbPhones));
handle('commander-phone-start', pairingAction(() => startPhoneCommander()));
handle('commander-phone-rotate', pairingAction(async () => {
  (await phoneCommanderBridge()).stop();
  return startPhoneCommander(true);
}));
handle('commander-phone-stop', pairingAction(async () => {
  if (phoneModule) (await phoneModule).stop();
  return true;
}));

const torrents = legacy('torrents.cjs');
const torrentDeep = legacy('torrents-deep.cjs');
handle('torrent-deep-start',(q,o)=>torrentDeep.start(q,o ?? {}));
handle('torrent-deep-status',id=>torrentDeep.status(id));
handle('torrent-deep-stop',id=>torrentDeep.stop(id));
handle('torrent-verify',(id,url)=>torrentDeep.verify(id,url));
handle('torrent-search',q=>torrents.search(q));
handle('torrent-browse',keys=>torrents.browse(keys));
handle('torrent-web-download',key=>torrents.webDownload(key));
handle('torrent-download',key=>torrents.download(key));
handle('torrent-magnet',s=>torrents.magnet(s));
handle('torrent-status',()=>torrents.status());
handle('torrent-file', file => torrents.localTorrent(localPath(file)));
handle('torrent-folder', () => {openFolder(torrents.folder, true); return true;});

function cleanError(err) {
  if (err?.code === 'EADDRINUSE') return 'Порт Commander уже занят. Проверьте другой запущенный экземпляр Terhon.';
  return String(err?.message || 'Ошибка модуля Terhon.').slice(0, 1000)
    .replace(/\b(?:sk-[\w-]{15,}|Bearer\s+\S+|[a-f0-9]{64})\b/gi, '[hidden]');
}

function reply(obj) { process.stdout.write(JSON.stringify(obj) + '\n'); }
const active = new Set();
async function request(line) {
  let id = 0;
  try {
    if (line.length > 8 * 1024 * 1024) throw Error('Request too large');
    const req = JSON.parse(line.replace(/^\uFEFF/, ''));
    if (!Number.isSafeInteger(req?.id)) throw Error('Invalid request ID');
    id = req.id;
    if (!handlers.has(req.op) || !Array.isArray(req.args) || req.args.length > 3) {
      throw Error('Invalid operation or arguments');
    }
    if (active.size >= 128) throw Error('Too many concurrent operations');
    const result = await handlers.get(req.op)(...req.args);
    reply({id, ok:true, value:result ?? null});
  } catch (error) {
    reply({id, ok:false, error:cleanError(error)});
  }
}
const input = readline.createInterface({input:process.stdin, crlfDelay:Infinity, terminal:false});
input.on('line', line => {
  const operation = request(line);
  active.add(operation);
  operation.finally(() => active.delete(operation));
});
input.on('close', async () => {
  await Promise.allSettled([...active]);
  if (phoneModule) try { (await phoneModule).stop(); } catch {}
  if (client || phoneModule) try { await (await commander()).close(); } catch {}
});
process.stdout.on('error', () => input.close());
