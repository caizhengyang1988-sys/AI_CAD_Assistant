// Developer-only baseline. Never pass host credentials or a user prompt to DSH.
// Usage: node tests/dsh-probe.mjs /path/to/node_modules/@deepseek-ai/dsh
import {spawn} from 'node:child_process';
import {readFileSync, mkdtempSync, rmSync} from 'node:fs';
import {createInterface} from 'node:readline';
import {join,resolve} from 'node:path';
import {tmpdir} from 'node:os';
import assert from 'node:assert/strict';
const root=resolve(process.argv[2]);
const meta=JSON.parse(readFileSync(join(root,'package.json'),'utf8'));
assert.equal(meta.name,'@deepseek-ai/dsh');
assert.equal(meta.version,'0.2.2-rc.5');
const cwd=mkdtempSync(join(tmpdir(),'cad-dsh-'));
try {
  for(const profile of ['sdk','sdk-minimal']){
    const p=spawn(process.execPath,[join(root,'lib/bin.js'),'--profile',profile],{
      cwd,env:{PATH:process.env.PATH, SystemRoot:process.env.SystemRoot,
        HOME:cwd,USERPROFILE:cwd,APPDATA:cwd,LOCALAPPDATA:cwd,DSH_HOME:cwd,TEMP:cwd,TMP:cwd},
      stdio:['pipe','pipe','inherit'],windowsHide:true
    });
    const timer=setTimeout(()=>p.kill(),20000);
    const send=(id,method,params)=>p.stdin.write(JSON.stringify({jsonrpc:'2.0',id,method,params})+'\n');
    const seen=[];
    const closed=new Promise(res=>p.once('close',code=>res(code)));
    send(1,'initialize',{cwd,approvalRequests:true,provider:'deepseek-official',model:'deepseek-flash'});
    for await (const line of createInterface({input:p.stdout})){
      const msg=JSON.parse(line);
      if(msg.method) { if(msg.id!=null) p.stdin.write(JSON.stringify({jsonrpc:'2.0',id:msg.id,result:{outcome:'rejected'}})+'\n'); continue; }
      seen.push(msg);
      if(msg.id===1) send(2,'shutdown');
      if(msg.id===2) p.stdin.end();
    }
    const code=await closed;
    clearTimeout(timer);
    console.log(profile,meta.version,code,seen.map(m=>[m.id,m.error?.message||Object.keys(m.result)]));
    assert.deepEqual(seen.map(m=>m.id),[1,2]);
    assert.ok(seen.every(m=>m.result && !m.error));
    assert.equal(code,0);
  }
} finally {rmSync(cwd,{recursive:true,force:true});}
