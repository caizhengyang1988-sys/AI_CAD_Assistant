import {readFileSync} from 'node:fs';
import {runInNewContext} from 'node:vm';
import {strict as assert} from 'node:assert';
import {createHash} from 'node:crypto';
import catalog from './skills.mjs';
const window={};
runInNewContext(readFileSync(new URL('../src/UI/dsh-runtime.js',import.meta.url),'utf8'),{window});
const {worker,sha,version}=window.CadDshBundle;
assert.equal(createHash('sha256').update(worker).digest('hex'),sha);
const deps=JSON.parse(readFileSync(new URL('package.json',import.meta.url),'utf8')).dependencies;
assert.equal(version,deps['@deepseek-ai/dsh-agent-loop']);
for(const [name,pin] of Object.entries(deps)){
  if(name.startsWith('@deepseek-ai/dsh-'))assert.equal(pin,version,name);
}
const initial=['requirement-analysis','product-decomposition','dimension-estimation'];
const core=['parametric-design','solidworks-solid','solidworks-sketch','solidworks-multibody','solidworks-verification','task-recovery'];
const elective=Object.keys(catalog).filter(name=>!initial.includes(name)&&!core.includes(name));
assert.equal(elective.length,6,'test all six design specialties in the second stage');
const seen=[],prompts=[];
await new Promise((resolve,reject)=>{
  const timer=setTimeout(()=>reject(Error('Timeout '+seen)),7000);
  const self={postMessage:m=>{
    try {
      const {action,seq}=m;
      seen.push(action);
      let result;
      if(action==='infer'){prompts.push(m.instruction);result={candidate:'model answer'};}
      else if(action==='review')result=[null,{stage:'tool',info:'calc=10'},
        {stage:'design',design:{title:'lamp',skills:elective}},
        {stage:'revise',reason:'bad section'},{stage:'valid',receipt:'ok'}][prompts.length];
      else if(action==='skills'){assert.deepEqual([...m.skills],[...core,...elective]);result={ok:true};}
      else if(action==='submit'){assert.equal(m.receipt,'ok');result={accepted:true};}
      else if(action==='done'){assert.equal(m.version,version);clearTimeout(timer);resolve();return;}
      else throw Error('Unexpected action '+action+' '+seen);
      queueMicrotask(()=>self.onmessage({data:{action:'result',seq,result}}));
    }catch(e){clearTimeout(timer);reject(e);}
  }};
  runInNewContext(worker,{crypto,structuredClone,self,console,AbortController,AbortSignal,DOMException,
    setTimeout,clearTimeout,queueMicrotask,performance,TextEncoder,TextDecoder,URL,atob,btoa});
  self.onmessage({data:{action:'start',id:crypto.randomUUID(),model:'test',text:'lamp'}});
});
assert.deepEqual(seen,['infer','review','infer','review','skills','infer','review','infer','review','submit','done']);
for(const [name,[description,content]] of Object.entries(catalog)){
  assert.ok(prompts[0].includes(name+' '+description),'missing skill in directory: '+name);
  const stage=initial.includes(name)?0:2;
  assert.ok(prompts[stage].includes(content),'missing skill content: '+name);
  assert.ok(prompts[stage+1].includes(content),'skill lost during retry: '+name);
}
assert.ok(prompts[0].includes('SOLIDWORKS')&&prompts[1].includes('calc=10'));
assert.ok(prompts[2].includes('lamp')&&prompts[2].includes('配色'));
assert.ok(prompts[3].includes('bad section')&&prompts[3].includes('model answer'));
console.log('PASS embedded DSH '+version+' and '+Object.keys(catalog).length+' skills: '+seen);
