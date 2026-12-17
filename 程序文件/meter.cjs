'use strict';
const fs = require('node:fs');
const path = require('node:path');
const zlib = require('node:zlib');
const os = require('node:os');
const readline = require('node:readline');
const codex = process.env.CODEX_HOME || path.join(os.homedir(), '.codex');
const ag = 'D:\\Agents Outputs\\Antigravity\\brain';
const cache = new Map();
const num = n => Math.max(0, Number(n) || 0);
function vector(u) {
  return [u.input_tokens,u.cached_input_tokens,u.output_tokens,u.total_tokens,u.cache_write_input_tokens].map(num);
}
function parse(file, provider) {
  let data = fs.readFileSync(file);
  if (file.endsWith('.zst')) data = zlib.zstdDecompressSync(data);
  const events = [];
  let id = file, model = '', errors = 0;
  const seen = new Set();
  let start = 0;
  while (start < data.length) {
    let end = data.indexOf(10,start);
    if (end < 0) end = data.length;
    const line = data.subarray(start,end);
    start = end+1;
    if (!line.length) continue;
    if (provider === 'C' && !/session_meta|turn_context|token_count|model_reroute/.test(line.subarray(0,220).toString())) continue;
    if (provider === 'A' && !line.includes('"input_tokens"')) continue;
    try {
      const obj = JSON.parse(line.toString().replace(/^\uFEFF/,''));
      if (provider === 'A') {
        if (obj.input_tokens == null) continue;
        const key = obj.step_index == null ? start : obj.step_index+'@'+obj.created_at;
        if (seen.has(key)) continue;
        seen.add(key);
        const raw=num(obj.input_tokens), hit=num(obj.cache_read_tokens), out=num(obj.output_tokens);
        events.push({time:obj.created_at,model:obj.model,values:[raw+hit,hit,out,raw+hit+out,0]});
      } else {
        const p=obj.payload;
        if (obj.type==='session_meta' && id===file) id=p.id || id;
        if (obj.type==='turn_context') model=p.model;
        if (p?.type==='model_reroute') model=p.to_model || model;
        if (p?.type==='token_count' && p.info?.total_token_usage) {
          events.push({time:obj.timestamp,model,values:vector(p.info.total_token_usage),
            last:p.info.last_token_usage && vector(p.info.last_token_usage)});
        }
      }
    } catch {errors++;}
  }
  return {events,provider,id,errors};
}
function dsh(file) {
  const bytes=fs.readFileSync(file);
  const marker=Buffer.from('28b52ffd','hex');
  const events=[];
  let errors=0, buffer='', session='';
  function record(line) {
    if (!line.trim()) return;
    const p=JSON.parse(line);
    if(p.type==='session') {
      session=p.id;

    }
    const u=p.data?.usage;
    if(!u || p.type!=='assistant/message') return;
    const hit=num(u.cacheReadTokens), raw=num(u.inputTokens)+num(u.cacheWriteTokens),out=num(u.outputTokens);
    events.push({key:[p.time,raw,hit,out,p.data.message?.source?.model].join(':'),time:p.time,model:p.data.message?.source?.model,
      values:[raw+hit,hit,out,raw+hit+out,0]});
  }
  for(let start=0;start<bytes.length;) {
    let end=bytes.indexOf(marker,start+4);
    if(end<0)end=bytes.length;
    try {
      buffer+=zlib.zstdDecompressSync(bytes.subarray(start,end)).toString();
      const lines=buffer.split('\n');
      buffer=lines.pop();
      for(const line of lines) record(line);
    } catch {errors++;}
    start=end;
  }
  try {record(buffer);} catch {errors++;}
  return {events,errors,provider:'D',id:file};
}
function readProject(file,provider) {
  const records=new Map();
  let errors=0;
  for(const line of fs.readFileSync(file,'utf8').split('\n')) {
    if (!line.trim())continue;
    try {
      const p=JSON.parse(line);
      const msg=p.message, meta=p.providerData;
      const qlog=provider==='Q' && p.type==='model.response.completed';
      const u=qlog?p.data:msg?.usage;
      if(!u || (provider==='Q' && !qlog && !p.requestTokenAnchor?.requestId)) continue;
      if(provider==='L' && p.type!=='assistant')continue;
      const time=p.timestamp??p.ts;
      const key=provider==='W'?meta?.messageId:provider==='Q'?(p.request_id || p.requestTokenAnchor?.requestId):msg.id;
      const hit=num(u.cache_read_input_tokens), write=num(u.cache_creation_input_tokens);
      const input=num(u.input_tokens)+(provider==='W'?0:hit+write);
      const out=num(u.output_tokens);
      if(!input && !out && provider!=='Q')continue;
      const id=key||p.uuid||p.id||file+':'+records.size;
      const model=meta?.model||msg?.model||u.model;
      const e={key:id,time,model,values:[input,hit,out,input+out,0]};
      if(!records.has(id)||records.get(id).values[3]<=input+out)records.set(id,e);
    }catch{errors++;}
  }
  return {events:[...records.values()],errors,id:file,provider};
}
function prices(name,hour) {
  if (/^deepseek-(v4-pro|v4-flash|v4-flash-vision-exp|v4\.1-flash(-1214)?|flash)$/.test(name)) {
    const day=new Date(hour.slice(0,10)+'T00:00:00Z').getUTCDay();
    const h=Number(hour.slice(-2));
    const peak=day>=1 && day<=5 && ((h>=9 && h<12) || (h>=14 && h<18));
    const unit=name==='deepseek-v4-pro'?[.66,.022,1.98]:[.15,.003,.6];
    return unit.map(v=>v*(peak?2:1));
  }
  if (/^gpt-6\.[23]-astra(?:-\d{4}-\d\d-\d\d)?$/.test(name)) return [8,.4,40];
  if (/^gpt-6(?:\.[12])?-sol$/.test(name)) return [2,name==='gpt-6-sol' ? .2 : .1,10];
  if (name==='gpt-6.1-terra') return [1,.05,5];
  if (name==='gpt-6-luna') return [.1,.01,.5];
  if (name==='gpt-6-astra') return [10,1,50];
  if (name==='gemini-4-hydrogen') return [1.5,.075,7.5];
  if (name==='gemini-4-neon') return [3,.15,15];
  if (name==='gemini-4-carbon') return [4,.2,20];
}
function scan(cutoff) {
  let errors=0;
  const active=new Set(), sessions=new Map(), groups=new Map();
  function load(file,provider) {
    try {
      const s=fs.statSync(file);
      const stamp=s.size+':'+s.mtimeMs;
      active.add(file);
      if (cache.get(file)?.stamp!==stamp) {
        const read=provider==='D'?dsh:['C','A'].includes(provider)?parse:readProject;
        cache.set(file,{stamp,...read(file,provider)});
      }
      const log=cache.get(file);
      errors+=log.errors;
      const other=sessions.get(log.id);
      if (!other || other.events.length<log.events.length) sessions.set(log.id,log);
    } catch {errors++;}
  }
  function list(dir) {
    try {return fs.readdirSync(dir,{withFileTypes:true});}
    catch {errors++;return [];}
  }
  function walk(dir) {
    for(const item of list(dir)) {
      const file=path.join(dir,item.name);
      if(item.isDirectory() && !item.isSymbolicLink()) walk(file);
      else if(item.isFile() && /\.jsonl(?:\.zst)?$/.test(item.name)) load(file,'C');
    }
  }
  walk(path.join(codex,'sessions'));
  const archive=path.join(codex,'archived_sessions');
  if(fs.existsSync(archive)) walk(archive);
  for(const item of list(ag)) {
    if (!item.isDirectory()) continue;
    const file=path.join(ag,item.name,'.system_generated','logs','transcript.jsonl');
    if(fs.existsSync(file)) load(file,'A');
  }
  function project(dir,provider) {
    if(!fs.existsSync(dir))return;
    for(const item of list(dir)) {
      const file=path.join(dir,item.name);
      if(item.isDirectory() && !item.isSymbolicLink()) project(file,provider);
      else if(item.isFile() && (provider==='D'
        ? item.name==='session.v3.jsonl.zstd' || (item.name==='session.jsonl.zstd' && !fs.existsSync(path.join(dir,'session.v3.jsonl.zstd')))
        : item.name.endsWith('.jsonl'))) load(file,provider);
    }
  }
  for(const [folder,provider] of [['.workbuddy/projects','W'],['.workbuddy-ai/projects','W'],
    ['.dsh/sessions','D'],['.claude/projects','L'],['.qoder-cn/logs/sessions','Q'],
    ['.qoder-cn/projects','Q'],['.qoder/logs/sessions','Q'],['.qoder/projects','Q']]) {
    project(path.join(os.homedir(),folder),provider);
  }
  for(const f of cache.keys()) if(!active.has(f)) cache.delete(f);
  const owners=new Map();
  for(const log of sessions.values()) if(log.provider==='C') {
    for(const e of log.events) {
      const key=e.values.join();
      if(!owners.has(key)) owners.set(key,log.id);
      else if(owners.get(key)!==log.id) owners.set(key,'shared');
    }
  }
  const files={A:0,C:0,W:0,D:0,Q:0,L:0};
  const best=new Map(), counted=new Set();
  for(const log of sessions.values()) for(const e of log.events) {
    if(e.key==null)continue;
    const id=log.provider+':'+e.key;
    if(!best.has(id)||best.get(id).values[3]<e.values[3])best.set(id,e);
  }
  for(const log of sessions.values()) {
    const platform=log.provider;
    files[platform]++;
    let prev=null;
    for(const e of log.events) {
      if(e.key!=null) {
        const id=platform+':'+e.key;
        if(best.get(id)!==e || counted.has(id))continue;
        counted.add(id);
      }
      let v=e.values;
      if(platform==='C') {
        const cumulative=v;
        if(!prev || v[3]<prev[3]) {
          const inherited=e.last && e.last[3]<v[3] && owners.get(v.join())==='shared';
          v=inherited?[0,0,0,0,0]:(e.last || v);
        } else v=v.map((x,i)=>x-prev[i]);
        prev=cumulative;
      }
      const [input,hit,out,total,write]=v;
      if(!total && platform!=='Q') continue;
      const time=/^\d{13}$/.test(e.time)?Number(e.time):Date.parse(e.time);
      if(!Number.isFinite(time) || hit>input || Math.min(...v)<0) {errors++;continue;}
      if(cutoff && time>cutoff) continue;
      const hour=new Date(time+8*3600000).toISOString().slice(0,13);
      const model=(e.model || 'unknown').replace(/-(?:low|medium|high|xhigh|extra-high)$/,'');
      const key=[platform,hour,model].join('/');
      if(!groups.has(key)) groups.set(key,{platform,hour,model,total:0,raw:0,hit:0,out:0,cost:0,missing:0,calls:0});
      const g=groups.get(key);
      g.calls++;g.total+=total;g.raw+=input-hit;g.hit+=hit;g.out+=out;
      const rate=prices(model,hour);
      if(rate) {
        const large=platform==='C' && input>272000;
        const base=(input-hit+write*.25)*rate[0]+hit*rate[1];
        g.cost+=(base*(large?2:1)+out*rate[2]*(large?1.5:1))/1e6;
      } else if(model!=='codex-auto-review') g.missing+=total;
    }
  }
  return {files,errors,rows:[...groups.values()]};
}
if(process.argv[2]==='test') {
  const result=scan(Date.parse('2026-12-17T12:16:39.999Z'));
  for(const p of ['C','A']) {
    const rows=result.rows.filter(r=>r.platform===p && r.hour>='2026-12-07');
    console.log(p,result.files[p],result.errors,...['total','raw','hit','out','cost','missing'].map(k=>rows.reduce((n,r)=>n+r[k],0)));
  }
} else {
  readline.createInterface({input:process.stdin}).on('line',()=>{
    try {console.log(JSON.stringify(scan()));}
    catch {console.log('null');}
  });
}
