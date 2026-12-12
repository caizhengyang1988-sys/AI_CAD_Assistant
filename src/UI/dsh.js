// Route only DSH events. The worker has no access to the native WebView
// object. Even malformed worker output cannot select a desktop command.
(() => {
  'use strict';
  const host=window.chrome?.webview;
  if(!host)return;
  let current;
  function close() {
    current?.worker?.terminate();
    current=null;
  }
  function report(job, data) {
    if(job!==current)return;
    host.postMessage({action:'dsh',value:JSON.stringify({...data,id:job.id})});
  }
  function failed(job) {
    if(job!==current)return;
    report(job,{action:'fault'});
    close();
  }
  async function start(task) {
    close();
    const job=current={id:task.id};
    try {
      const bundle=window.CadDshBundle;
      if(!bundle || bundle.version!==task.version)throw Error();
      const bytes=new TextEncoder().encode(bundle.worker);
      const digest=new Uint8Array(await crypto.subtle.digest('SHA-256',bytes));
      if(job!==current)return;
      if(Array.from(digest,x=>x.toString(16).padStart(2,'0')).join('')!==bundle.sha)throw Error();
      const url=URL.createObjectURL(new Blob([bytes],{type:'application/javascript'}));
      try { job.worker=new Worker(url,{name:'DSH · CAD'}); }
      finally { URL.revokeObjectURL(url); }
      job.worker.onerror=job.worker.onmessageerror=()=>failed(job);
      job.worker.onmessage=({data})=>report(job,data);
      job.worker.postMessage({action:'start',id:task.id,text:task.text,model:task.model});
    } catch { failed(job); }
  }
  host.addEventListener('message',({data})=>{
    const m=data.value;
    if(data.type==='dshStart'){start(m);return;}
    if(!current || m?.id!==current.id)return;
    if(data.type==='dshResult')current.worker?.postMessage({action:'result',seq:m.seq,result:m.result});
    if(data.type==='dshStop')close();
  });
  window.addEventListener('pagehide',close);
})();
