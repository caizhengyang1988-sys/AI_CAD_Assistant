// Test-only transport between the production DshSession and the embedded JS.
import {readFileSync} from 'node:fs';
import {runInNewContext} from 'node:vm';
import {createInterface} from 'node:readline';
const window={};
runInNewContext(readFileSync(new URL('../src/UI/dsh-runtime.js',import.meta.url),'utf8'),{window});
let id;
const self={postMessage:m=>process.stdout.write(JSON.stringify({...m,id})+'\n')};
runInNewContext(window.CadDshBundle.worker,{crypto,structuredClone,self,console,AbortController,AbortSignal,
  DOMException,setTimeout,clearTimeout,queueMicrotask,performance,TextEncoder,TextDecoder,URL,atob,btoa});
for await(const line of createInterface({input:process.stdin})){
  // Windows .NET Framework can write a UTF-8 BOM when redirecting stdin.
  const {type,value}=JSON.parse(line.replace(/^\uFEFF/,''));
  if(type==='dshStart' && value.version===window.CadDshBundle.version && !id){
    id=value.id;
    self.onmessage({data:{action:'start',...value}});
  }else if(type==='dshResult' && value.id===id){
    self.onmessage({data:{action:'result',...value}});
  }else throw Error('Unexpected host response');
}
