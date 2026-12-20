'use strict';
const fs = require('node:fs');
const path = require('node:path');
const zlib = require('node:zlib');
const os = require('node:os');
const readline = require('node:readline');
const hasZstd = typeof zlib.zstdDecompressSync === 'function';
const cache = new Map();
const num = n => Math.max(0, Number(n) || 0);
function vector(u) {
  return [u.input_tokens,u.cached_input_tokens,u.output_tokens,u.total_tokens,u.cache_write_input_tokens].map(num);
}
function parseTime(v, fallback) {
  if (v == null || v === '') return fallback;
  if (typeof v === 'number' && Number.isFinite(v)) return v < 1e11 ? v * 1000 : v;
  const s = String(v).trim();
  if (/^\d{10}$/.test(s)) return Number(s) * 1000;
  if (/^\d{13}$/.test(s)) return Number(s);
  const t = Date.parse(s);
  return Number.isFinite(t) ? t : fallback;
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
function parseGeminiCli(file) {
  const events=[];
  let errors=0;
  try {
    const mtime=fs.statSync(file).mtimeMs;
    const doc=JSON.parse(fs.readFileSync(file,'utf8').replace(/^\uFEFF/,''));
    const msgs=Array.isArray(doc.messages)?doc.messages:[];
    for(let i=0;i<msgs.length;i++) {
      const m=msgs[i];
      if(!m || !m.tokens)continue;
      const t=m.tokens;
      const rawIn=num(t.input), hit=num(t.cached), out=num(t.output)+num(t.thoughts)+num(t.tool);
      const tot=num(t.total);
      const input=(rawIn>=hit && tot>0 && Math.abs((rawIn+out)-tot)<=Math.abs((rawIn+hit+out)-tot))?rawIn:(rawIn+hit);
      const total=tot>0?Math.max(tot,input+out):(input+out);
      if(!total)continue;
      const time=parseTime(m.timestamp ?? doc.lastUpdated ?? doc.startTime, mtime);
      const id=m.id || (file+':'+i);
      events.push({key:id,time,model:m.model || doc.model || 'gemini',values:[input,hit,out,total,0]});
    }
  } catch {errors++;}
  return {events,errors,id:file,provider:'G'};
}
function parseOpenCode(file) {
  const events=[];
  let errors=0;
  try {
    const mtime=fs.statSync(file).mtimeMs;
    const raw=JSON.parse(fs.readFileSync(file,'utf8').replace(/^\uFEFF/,''));
    const list=Array.isArray(raw)?raw:[raw];
    for(let i=0;i<list.length;i++) {
      const obj=list[i];
      if(!obj || (obj.role && obj.role!=='assistant') || !obj.tokens)continue;
      const t=obj.tokens;
      const rawIn=num(t.input), hit=num(t.cache?.read), write=num(t.cache?.write);
      const input=rawIn+hit+write;
      const out=num(t.output)+num(t.reasoning);
      const total=input+out;
      if(!total)continue;
      const time=parseTime(obj.time?.completed ?? obj.time?.created ?? obj.timestamp, mtime);
      const id=obj.id || (file+':'+i);
      events.push({key:id,time,model:obj.modelID || obj.model || 'unknown',values:[input,hit,out,total,write]});
    }
  } catch {errors++;}
  return {events,errors,id:file,provider:'O'};
}
function parseCline(file) {
  const events=[];
  let errors=0;
  try {
    const mtime=fs.statSync(file).mtimeMs;
    const list=JSON.parse(fs.readFileSync(file,'utf8').replace(/^\uFEFF/,''));
    if(!Array.isArray(list))return {events,errors,id:file,provider:'R'};
    for(let i=0;i<list.length;i++) {
      const m=list[i];
      if(!m || m.say!=='api_req_started' || typeof m.text!=='string')continue;
      try {
        const info=JSON.parse(m.text);
        const rawIn=num(info.tokensIn), out=num(info.tokensOut), write=num(info.cacheWrites), hit=num(info.cacheReads);
        const input=rawIn+hit+write, total=input+out;
        if(!total)continue;
        const time=parseTime(m.ts, mtime);
        events.push({key:file+':'+i,time,model:info.model || info.apiModelId || 'unknown',values:[input,hit,out,total,write]});
      } catch {errors++;}
    }
  } catch {errors++;}
  return {events,errors,id:file,provider:'R'};
}
function extractGenericItem(obj,file,idx,mtime) {
  if(!obj || typeof obj!=='object')return null;
  if(obj.role==='user' || obj.type==='user')return null;
  const u=obj.usage || obj.tokens || obj.data?.usage || obj.message?.usage || obj.payload?.info?.last_token_usage ||
    ((obj.input_tokens!=null || obj.prompt_tokens!=null || obj.inputTokens!=null)?obj:null);
  if(!u || typeof u!=='object')return null;
  let input=0, hit=0, out=0, total=0, write=0;
  if(u.prompt_tokens!=null || u.completion_tokens!=null) {
    hit=num(u.prompt_tokens_details?.cached_tokens ?? u.cached_tokens ?? u.cache_read_input_tokens);
    const pt=num(u.prompt_tokens);
    input=pt>=hit?pt:(pt+hit);
    out=num(u.completion_tokens ?? u.output_tokens);
    total=Math.max(num(u.total_tokens),input+out);
  } else if(u.input_tokens!=null || u.inputTokens!=null || u.input!=null) {
    hit=num(u.cache_read_input_tokens ?? u.cacheReadTokens ?? u.cache_read_tokens ?? u.cached ?? u.cache?.read);
    write=num(u.cache_creation_input_tokens ?? u.cacheWriteTokens ?? u.cache?.write);
    const inVal=num(u.input_tokens ?? u.inputTokens ?? u.input);
    out=num(u.output_tokens ?? u.outputTokens ?? u.output)+num(u.reasoning);
    const totVal=num(u.total_tokens ?? u.total);
    if(inVal>=hit && totVal>0 && Math.abs((inVal+out)-totVal)<=Math.abs((inVal+hit+out)-totVal)) input=inVal+write;
    else input=inVal+hit+write;
    total=Math.max(totVal,input+out);
  } else {
    return null;
  }
  if(!total)return null;
  const time=parseTime(obj.timestamp ?? obj.created_at ?? obj.ts ?? obj.time?.completed ?? obj.time?.created ?? obj.time ?? obj.created, mtime);
  const id=obj.request_id || obj.requestId || obj.id || obj.uuid || obj.message?.id || (file+':'+idx);
  const model=obj.model || obj.modelID || obj.message?.model || obj.data?.message?.source?.model || u.model || 'unknown';
  return {key:String(id),time,model:String(model),values:[input,hit,out,total,write]};
}
function parseGeneric(file,provider) {
  const records=new Map();
  let errors=0;
  try {
    const s=fs.statSync(file);
    if(s.size>100*1024*1024)return {events:[],errors:0,id:file,provider};
    let text='';
    if(file.endsWith('.zst')) text=zlib.zstdDecompressSync(fs.readFileSync(file)).toString('utf8');
    else text=fs.readFileSync(file,'utf8');
    text=text.replace(/^\uFEFF/,'').trim();
    if(!text)return {events:[],errors:0,id:file,provider};
    if(file.endsWith('.json')) {
      const doc=JSON.parse(text);
      const arr=Array.isArray(doc)?doc:(Array.isArray(doc.messages)?doc.messages:Array.isArray(doc.events)?doc.events:Array.isArray(doc.entries)?doc.entries:[doc]);
      for(let i=0;i<arr.length;i++) {
        const e=extractGenericItem(arr[i],file,i,s.mtimeMs);
        if(e && (!records.has(e.key) || records.get(e.key).values[3]<=e.values[3])) records.set(e.key,e);
      }
    } else {
      const lines=text.split('\n');
      for(let i=0;i<lines.length;i++) {
        const line=lines[i].trim();
        if(!line || line[0]!=='{')continue;
        try {
          const obj=JSON.parse(line);
          const e=extractGenericItem(obj,file,i,s.mtimeMs);
          if(e && (!records.has(e.key) || records.get(e.key).values[3]<=e.values[3])) records.set(e.key,e);
        } catch {}
      }
    }
  } catch {errors++;}
  return {events:[...records.values()],errors,id:file,provider};
}
function deepseekOfficialPrice(name,hour) {
  const clean=name.includes('/')?name.split('/').slice(1).join('/'):name;
  if (/^deepseek-(v4-pro|v4-flash|v4-flash-vision-exp|v4\.1-flash(-1214)?|flash)$/.test(clean)) {
    const day=new Date(hour.slice(0,10)+'T00:00:00Z').getUTCDay();
    const h=Number(hour.slice(-2));
    const peak=day>=1 && day<=5 && ((h>=9 && h<12) || (h>=14 && h<18));
    const unit=clean==='deepseek-v4-pro'?[.66,.022,1.98]:[.15,.003,.6];
    return unit.map(v=>v*(peak?2:1));
  }
}
function builtinFallbackPrice(name) {
  const clean=name.includes('/')?name.split('/').slice(1).join('/'):name;
  if (/^gpt-6\.[23]-astra(?:-\d{4}-\d\d-\d\d)?$/.test(clean)) return [8,.4,40];
  if (/^gpt-6(?:\.[12])?-sol$/.test(clean)) return [2,clean==='gpt-6-sol' ? .2 : .1,10];
  if (clean==='gpt-6.1-terra') return [1,.05,5];
  if (clean==='gpt-6-luna') return [.1,.01,.5];
  if (clean==='gpt-6-astra') return [10,1,50];
  if (clean==='gemini-4-hydrogen') return [1.5,.075,7.5];
  if (clean==='gemini-4-neon') return [3,.15,15];
  if (clean==='gemini-4-carbon') return [4,.2,20];
}
let customPriceCache={path:'',mtime:-1,map:new Map()};
function loadCustomPrices() {
  const cfg=process.env.TOKENFLOW_CUSTOM_PRICES;
  if(!cfg || !fs.existsSync(cfg)) {
    customPriceCache={path:cfg||'',mtime:-1,map:new Map()};
    return customPriceCache.map;
  }
  try {
    const mtime=fs.statSync(cfg).mtimeMs;
    if(customPriceCache.path===cfg && customPriceCache.mtime===mtime) return customPriceCache.map;
    const raw=JSON.parse(fs.readFileSync(cfg,'utf8').replace(/^\uFEFF/,''));
    const map=new Map();
    if(raw && typeof raw==='object' && !Array.isArray(raw)) {
      for(const [k,v] of Object.entries(raw)) {
        const key=String(k||'').trim().toLowerCase();
        if(!key || !Array.isArray(v) || v.length!==3)continue;
        const arr=v.map(Number);
        if(arr.every(n=>Number.isFinite(n) && n>=0)) map.set(key,arr);
      }
    }
    customPriceCache={path:cfg,mtime,map};
    return map;
  } catch {
    return new Map();
  }
}
const PREFERRED_VENDORS=['openai/','anthropic/','google/','deepseek/','qwen/','moonshotai/','z-ai/','minimax/','xiaomi/','tencent/','stepfun/','x-ai/','meta-llama/','mistralai/'];
let onlinePriceCache={path:'',mtime:-1,idx:{exact:new Map(),norm:new Map()}};
function loadOnlinePrices() {
  const cfg=process.env.TOKENFLOW_ONLINE_PRICES;
  if(!cfg || !fs.existsSync(cfg)) {
    onlinePriceCache={path:cfg||'',mtime:-1,idx:{exact:new Map(),norm:new Map()}};
    return onlinePriceCache.idx;
  }
  try {
    const mtime=fs.statSync(cfg).mtimeMs;
    if(onlinePriceCache.path===cfg && onlinePriceCache.mtime===mtime) return onlinePriceCache.idx;
    const raw=JSON.parse(fs.readFileSync(cfg,'utf8').replace(/^\uFEFF/,''));
    const models=raw && raw.models && typeof raw.models==='object' && !Array.isArray(raw.models)?raw.models:{};
    const exact=new Map(), norm=new Map();
    const entries=Object.entries(models);
    const ordered=[];
    const rest=[];
    const byVendor=new Map();
    for(const v of PREFERRED_VENDORS) byVendor.set(v,[]);
    for(const item of entries) {
      const low=String(item[0]||'').trim().toLowerCase();
      const pv=PREFERRED_VENDORS.find(p=>low.startsWith(p));
      if(pv) byVendor.get(pv).push(item);
      else rest.push(item);
    }
    for(const v of PREFERRED_VENDORS) ordered.push(...byVendor.get(v));
    ordered.push(...rest);
    const stripDate=s=>s.replace(/-(?:20\d{6}|20\d{2}-\d{2}-\d{2})$/,'');
    for(const [fullId,val] of ordered) {
      if(!Array.isArray(val) || val.length!==3)continue;
      const rate=val.map(Number);
      if(!rate.every(n=>Number.isFinite(n) && n>=0))continue;
      const low=String(fullId||'').trim().toLowerCase();
      if(!low)continue;
      const slug=low.includes('/')?low.split('/').slice(1).join('/'):low;
      const rec={id:String(fullId),rate};
      if(!exact.has(low)) exact.set(low,rec);
      if(slug && !exact.has(slug)) exact.set(slug,rec);
      const nKey=slug.replace(/\./g,'-');
      if(nKey && !norm.has(nKey)) norm.set(nKey,rec);
      const sd=stripDate(slug);
      if(sd && sd!==slug) {
        if(!norm.has(sd)) norm.set(sd,rec);
        const sdn=sd.replace(/\./g,'-');
        if(!norm.has(sdn)) norm.set(sdn,rec);
      }
    }
    const idx={exact,norm};
    onlinePriceCache={path:cfg,mtime,idx};
    return idx;
  } catch {
    return {exact:new Map(),norm:new Map()};
  }
}
function resolvePrice(model,hour,customMap,onlineIdx) {
  const low=String(model||'').trim().toLowerCase();
  const noVendor=low.includes('/')?low.split('/').slice(1).join('/'):low;
  if(customMap) {
    const c=customMap.get(low) || customMap.get(noVendor);
    if(c) return {rate:c,source:'custom',matched:customMap.has(low)?low:noVendor};
  }
  const ds=deepseekOfficialPrice(low,hour) || deepseekOfficialPrice(noVendor,hour);
  if(ds) return {rate:ds,source:'builtin',matched:noVendor};
  if(low==='codex-auto-review') return {rate:null,source:'free',matched:low};
  if(low && low!=='unknown' && onlineIdx) {
    let hit=onlineIdx.exact.get(low) || onlineIdx.exact.get(noVendor) || onlineIdx.norm.get(noVendor.replace(/\./g,'-'));
    if(!hit) {
      let cand=noVendor;
      for(let i=0;i<3;i++) {
        const next=cand
          .replace(/-(?:20\d{6}|20\d{2}-\d{2}-\d{2}|(?:0[1-9]|1[0-2])(?:0[1-9]|[12]\d|3[01]))$/,'')
          .replace(/-(?:preview|latest|exp|experimental|tiered|online|beta)$/,'');
        if(!next || next===cand) break;
        cand=next;
        hit=onlineIdx.exact.get(cand) || onlineIdx.norm.get(cand.replace(/\./g,'-'));
        if(hit) break;
      }
    }
    if(hit) return {rate:hit.rate,source:'online',matched:hit.id};
  }
  const fb=builtinFallbackPrice(low) || builtinFallbackPrice(noVendor);
  if(fb) return {rate:fb,source:'builtin',matched:noVendor};
  return null;
}
function loadOverrides() {
  const cfg=process.env.TOKENFLOW_CONFIG;
  if(!cfg || !fs.existsSync(cfg))return {};
  try {
    const raw=JSON.parse(fs.readFileSync(cfg,'utf8').replace(/^\uFEFF/,''));
    const out={};
    for(const k of ['C','A','W','D','Q','L','G','O','R']) {
      if(typeof raw[k]==='string' && raw[k].trim()) out[k]=raw[k].trim();
    }
    return out;
  } catch {return {};}
}
function loadCustomProviders() {
  const cfg=process.env.TOKENFLOW_CUSTOM;
  if(!cfg || !fs.existsSync(cfg))return [];
  try {
    const raw=JSON.parse(fs.readFileSync(cfg,'utf8').replace(/^\uFEFF/,''));
    if(!Array.isArray(raw))return [];
    return raw.filter(x=>x && typeof x.key==='string' && typeof x.path==='string' && x.key.trim() && x.path.trim())
      .map(x=>({key:x.key.trim(),path:x.path.trim()}));
  } catch {return [];}
}
function scan(cutoff) {
  let errors=0, skippedZstd=false;
  const active=new Set(), sessions=new Map(), groups=new Map(), sliceMap=new Map(), seenDirs=new Set();
  const ov=loadOverrides(), customList=loadCustomProviders(), home=os.homedir();
  const customPrices=loadCustomPrices(), onlineIndex=loadOnlinePrices();
  const modelPricing={};
  const appData=process.env.APPDATA || path.join(home,'AppData','Roaming');
  const files={A:0,C:0,W:0,D:0,Q:0,L:0,G:0,O:0,R:0};
  for(const cp of customList) files[cp.key]=0;

  function claimDir(dir) {
    if(!dir || !fs.existsSync(dir))return false;
    try {
      const real=fs.realpathSync(dir).toLowerCase();
      if(seenDirs.has(real))return false;
      seenDirs.add(real);
      return true;
    } catch {return false;}
  }
  function load(file,provider) {
    if((file.endsWith('.zst') || file.endsWith('.zstd')) && !hasZstd) {
      skippedZstd=true;
      return;
    }
    try {
      const s=fs.statSync(file);
      const stamp=provider+':'+s.size+':'+s.mtimeMs;
      active.add(file);
      if (cache.get(file)?.stamp!==stamp) {
        const read=provider==='D'?dsh
          :['C','A'].includes(provider)?parse
          :provider==='G'?parseGeminiCli
          :provider==='O'?parseOpenCode
          :provider==='R'?parseCline
          :['W','Q','L'].includes(provider)?readProject
          :parseGeneric;
        cache.set(file,{stamp,...read(file,provider)});
      }
      const log=cache.get(file);
      errors+=log.errors;
      const sid=provider+':'+log.id;
      const other=sessions.get(sid);
      if (!other || other.events.length<log.events.length) sessions.set(sid,log);
    } catch {errors++;}
  }
  function list(dir) {
    if(!fs.existsSync(dir))return [];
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
  const codexBase=ov.C || process.env.CODEX_HOME || path.join(home,'.codex');
  if(ov.C && !fs.existsSync(path.join(codexBase,'sessions')) && !fs.existsSync(path.join(codexBase,'archived_sessions'))) {
    if(claimDir(codexBase)) walk(codexBase);
  } else {
    for(const sub of ['sessions','archived_sessions']) {
      const d=path.join(codexBase,sub);
      if(claimDir(d)) walk(d);
    }
  }
  const agDirs=ov.A?[ov.A]:(process.env.ANTIGRAVITY_BRAIN_DIR?[process.env.ANTIGRAVITY_BRAIN_DIR]:[path.join(home,'.gemini','antigravity','brain')]);
  for(const agDir of agDirs) {
    if(!claimDir(agDir))continue;
    for(const item of list(agDir)) {
      if (!item.isDirectory()) continue;
      const file=path.join(agDir,item.name,'.system_generated','logs','transcript.jsonl');
      if(fs.existsSync(file)) load(file,'A');
    }
  }
  function project(dir,provider) {
    for(const item of list(dir)) {
      const file=path.join(dir,item.name);
      if(item.isDirectory() && !item.isSymbolicLink()) project(file,provider);
      else if(item.isFile() && (provider==='D'
        ? item.name==='session.v3.jsonl.zstd' || (item.name==='session.jsonl.zstd' && !fs.existsSync(path.join(dir,'session.v3.jsonl.zstd')))
        : item.name.endsWith('.jsonl'))) load(file,provider);
    }
  }
  const projectDirs=[
    [ov.W?[ov.W]:[path.join(home,'.workbuddy','projects'),path.join(home,'.workbuddy-ai','projects')],'W'],
    [ov.D?[ov.D]:[path.join(home,'.dsh','sessions')],'D'],
    [ov.L?[ov.L]:(process.env.CLAUDE_CONFIG_DIR?[path.join(process.env.CLAUDE_CONFIG_DIR,'projects')]:[path.join(home,'.claude','projects')]),'L'],
    [ov.Q?[ov.Q]:[path.join(home,'.qoder-cn','logs','sessions'),path.join(home,'.qoder-cn','projects'),path.join(home,'.qoder','logs','sessions'),path.join(home,'.qoder','projects')],'Q']
  ];
  for(const [dirs,provider] of projectDirs) {
    for(const dir of dirs) {
      if(claimDir(dir)) project(dir,provider);
    }
  }
  // Gemini CLI (G)
  function walkJson(dir,provider,matchFn) {
    for(const item of list(dir)) {
      const file=path.join(dir,item.name);
      if(item.isDirectory() && !item.isSymbolicLink()) {
        if(item.name==='node_modules' || item.name==='.git')continue;
        walkJson(file,provider,matchFn);
      } else if(item.isFile() && matchFn(item.name,file)) load(file,provider);
    }
  }
  const geminiDir=ov.G || path.join(home,'.gemini','tmp');
  if(claimDir(geminiDir)) {
    walkJson(geminiDir,'G',(name,full)=>ov.G?name.endsWith('.json'):(name.startsWith('session-') && name.endsWith('.json') && full.includes(path.sep+'chats'+path.sep)));
  }
  // OpenCode (O)
  const opencodeDirs=ov.O?[ov.O]:[path.join(home,'.local','share','opencode','storage','message'),path.join(appData,'opencode','storage','message')];
  for(const dir of opencodeDirs) {
    if(claimDir(dir)) walkJson(dir,'O',name=>name.endsWith('.json'));
  }
  // Cline / Roo Code (R)
  const clineDirs=ov.R?[ov.R]:[
    path.join(appData,'Code','User','globalStorage','saoudrizwan.claude-dev','tasks'),
    path.join(appData,'Code','User','globalStorage','rooveterinaryinc.roo-cline','tasks'),
    path.join(appData,'Cursor','User','globalStorage','saoudrizwan.claude-dev','tasks'),
    path.join(appData,'Cursor','User','globalStorage','rooveterinaryinc.roo-cline','tasks')
  ];
  for(const dir of clineDirs) {
    if(claimDir(dir)) walkJson(dir,'R',name=>name==='ui_messages.json');
  }
  // 自定义平台通用嗅探
  for(const cp of customList) {
    if(claimDir(cp.path)) walkJson(cp.path,cp.key,name=>/\.(?:jsonl|jsonl\.zst|json|log)$/.test(name));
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
  const best=new Map(), counted=new Set();
  for(const log of sessions.values()) for(const e of log.events) {
    if(e.key==null)continue;
    const id=log.provider+':'+e.key;
    if(!best.has(id)||best.get(id).values[3]<e.values[3])best.set(id,e);
  }
  for(const log of sessions.values()) {
    const platform=log.provider;
    files[platform]=(files[platform]||0)+1;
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
      const time=parseTime(e.time,NaN);
      if(!Number.isFinite(time) || hit>input || Math.min(...v)<0) {errors++;continue;}
      if(cutoff && time>cutoff) continue;
      const d8=new Date(time+8*3600000);
      const iso8=d8.toISOString();
      const hour=iso8.slice(0,13);
      const day=iso8.slice(0,10);
      const slot=d8.getUTCHours()*10+Math.floor(d8.getUTCMinutes()/6);
      const model=(e.model || 'unknown').replace(/-(?:low|medium|high|xhigh|extra-high)$/,'');
      const key=[platform,hour,model].join('/');
      if(!groups.has(key)) groups.set(key,{platform,hour,model,total:0,raw:0,hit:0,out:0,cost:0,missing:0,calls:0});
      const g=groups.get(key);
      g.calls++;g.total+=total;g.raw+=input-hit;g.hit+=hit;g.out+=out;
      const resolved=resolvePrice(model,hour,customPrices,onlineIndex);
      if(resolved) {
        modelPricing[model]={source:resolved.source,matched:resolved.matched,rate:resolved.rate};
      } else {
        modelPricing[model]={source:'missing',matched:'',rate:null};
      }
      let deltaCost=0;
      if(resolved && resolved.rate) {
        const rate=resolved.rate;
        const large=platform==='C' && input>272000;
        const base=(input-hit+write*.25)*rate[0]+hit*rate[1];
        deltaCost=(base*(large?2:1)+out*rate[2]*(large?1.5:1))/1e6;
        g.cost+=deltaCost;
      } else if(!(resolved && resolved.source==='free')) g.missing+=total;
      const skey=platform+'/'+day+'/'+slot;
      if(!sliceMap.has(skey)) sliceMap.set(skey,{platform,day,slot,total:0,cost:0,calls:0});
      const sl=sliceMap.get(skey);
      sl.calls++;sl.total+=total;sl.cost+=deltaCost;
    }
  }
  return {files,errors,zstd:hasZstd,skippedZstd,rows:[...groups.values()],slices:[...sliceMap.values()],modelPricing};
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
