// Drive the actual packaged worker bytes under V8, with a mock host. The
// Chromium integration suite also exercises Worker, CSP and the C# bridge.
import {readFileSync} from 'node:fs';
import {runInNewContext} from 'node:vm';
import {strict as assert} from 'node:assert';
import {createHash} from 'node:crypto';
import {fileURLToPath} from 'node:url';
const window={};
runInNewContext(readFileSync(fileURLToPath(new URL('../src/UI/dsh-runtime.js',import.meta.url)),'utf8'),{window});
const {worker,version,sha}=window.CadDshBundle;
assert.equal(createHash('sha256').update(worker).digest('hex'),sha);
assert.equal(version,'0.2.2-rc.5');
async function run(offline,bad) {
  const seen=[];
  await new Promise((resolve,reject)=>{
    const timer=setTimeout(()=>reject(Error('Worker timeout '+seen)),5000);
    const self={postMessage: m=>{
      try {
        const {action,seq}=m;
        seen.push(action);
        assert.equal(seq,seen.length);
        let result;
        switch(action) {
          case 'reference':result={context:'cube, mm',shape:'cube',dimensions:[10],preview:true,offline};break;
          case 'infer':
            assert.ok(!offline && m.instruction.includes('cube, mm'));
            result={candidate:bad-->0?'not a plan':'{"shape":"cube","intent":"build","mm":[10]}'};break;
          case 'validate':
            if(m.candidate==='not a plan')result={valid:false};
            else {
              assert.equal(JSON.parse(m.candidate).shape,'cube');
              result={valid:true,receipt:'ticket',shape:'cube'};
            }
            break;
          case 'submit':
            assert.equal(m.receipt,'ticket');
            assert.equal(m.steps.join('/'),'newPart/frontPlane/rectangle/blindBoss/rebuild');
            result={accepted:true};break;
          case 'done':case 'exhausted':
            assert.equal(m.version,version);
            clearTimeout(timer);resolve();return;
          default:throw Error('Unexpected action '+action);
        }
        queueMicrotask(()=>self.onmessage({data:{action:'result',seq,result}}));
      }catch(e){clearTimeout(timer);reject(e);}
    }};
    runInNewContext(worker,{crypto,structuredClone,self,console,AbortController,AbortSignal,DOMException,
      setTimeout,clearTimeout,queueMicrotask,performance,TextEncoder,TextDecoder,URL,atob,btoa});
    self.onmessage({data:{action:'start',id:crypto.randomUUID(),model:'test',text:'10 mm cube'}});
  });
  return seen.join(',');
}
assert.equal(await run(true,0),'reference,validate,submit,done');
assert.equal(await run(false,0),'reference,infer,validate,submit,done');
assert.equal(await run(false,1),'reference,infer,validate,infer,validate,submit,done');
assert.equal(await run(false,3),'reference,infer,validate,infer,validate,infer,validate,exhausted');
console.log('PASS embedded DSH '+version+': offline, model, repair, exhaustion');
