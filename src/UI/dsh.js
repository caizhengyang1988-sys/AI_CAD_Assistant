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
  function failed(job,kind='worker') {
    if(job!==current)return;
    report(job,{action:'fault',kind,seq:1});
    close();
  }
  async function start(task) {
    close();
    const job=current={id:task.id};
    try {
      const bundle=window.CadDshBundle;
      if(!bundle || bundle.version!==task.version)return failed(job,'version');
      const bytes=new TextEncoder().encode(bundle.worker);
      const digest=new Uint8Array(await crypto.subtle.digest('SHA-256',bytes));
      if(job!==current)return;
      if(Array.from(digest,x=>x.toString(16).padStart(2,'0')).join('')!==bundle.sha)return failed(job,'digest');
      const url=URL.createObjectURL(new Blob([bytes],{type:'application/javascript'}));
      try { job.worker=new Worker(url,{name:'DSH · CAD'}); }
      finally { URL.revokeObjectURL(url); }
      job.worker.onerror=job.worker.onmessageerror=()=>failed(job);
      job.worker.onmessage=({data})=>report(job,data);
      job.worker.postMessage({action:'start',id:task.id,text:task.text,model:task.model});
    } catch { failed(job,'startup'); }
  }
  host.addEventListener('message',({data})=>{
    const m=data.value;
    if(data.type==='dshStart'){start(m);return;}
    if(data.type==='cadPreview' && current && m.id===current.id){
      const job=current;
      let png='';
      try{png=window.PlanView.capture(m.features);}catch{}
      report(job,{action:'snapshot',nonce:m.nonce,png});
      return;
    }
    if(!current || m?.id!==current.id)return;
    if(data.type==='dshResult')current.worker?.postMessage({action:'result',seq:m.seq,result:m.result});
    if(data.type==='dshStop')close();
  });
  window.addEventListener('pagehide',close);
})();
