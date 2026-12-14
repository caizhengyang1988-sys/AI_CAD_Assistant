// A single explicit reference is held outside chat history, jobs and localStorage.
window.CadReference = (() => {
  const $ = id => document.getElementById(id);
  const dialog=$('reference-dialog'), launch=$('reference'), query=$('reference-query');
  const status=$('reference-status'), search=$('reference-search'), file=$('reference-file');
  const gallery=$('reference-gallery'), use=$('reference-use'), preview=$('reference-preview');
  let selected, pending, current, serial=0, searching=false;
  function clear() {
    selected=null;
    launch.textContent='参考图';
    launch.setAttribute('aria-pressed','false');
  }
  function sync(p) {
    if(selected && (p.contextId!==selected.context || p.id!==selected.model))clear();
  }
  function take(p) {
    sync(p);
    const png=selected?.png;
    clear();
    return png;
  }
  function choose(ref) {
    pending=ref;
    if(ref)preview.src=ref.png;
    else preview.removeAttribute('src');
    preview.hidden=!ref;
    use.disabled=!ref;
    $('reference-source').textContent=ref?.source || '';
  }
  async function load(source,label,link='') {
    const seq=++serial;
    choose(null);
    status.textContent='正在读取图片…';
    try {
      let bitmap;
      if(typeof source==='string'){
        bitmap=new Image();
        bitmap.src=source;
        await bitmap.decode();
      }else{
        if(!['image/png','image/webp','image/jpeg'].includes(source.type) || source.size>8388608)
          throw Error();
        bitmap=await createImageBitmap(source);
      }
      try {
        if(seq!==serial || !dialog.open)return;
        const canvas=document.createElement('canvas');
        let edge=640,png;
        do {
          const scale=Math.min(1,edge/Math.max(bitmap.width,bitmap.height));
          canvas.width=Math.max(1,Math.round(bitmap.width*scale));
          canvas.height=Math.max(1,Math.round(bitmap.height*scale));
          const ctx=canvas.getContext('2d');
          ctx.fillStyle='white';ctx.fillRect(0,0,canvas.width,canvas.height);
          ctx.drawImage(bitmap,0,0,canvas.width,canvas.height);
          png=canvas.toDataURL('image/png');
          edge-=80;
        }while(png.length>1100000 && edge>=320);
        if(png.length>1100000 || !png.startsWith('data:image/png;base64,'))throw Error();
        choose({png,source:link,label,model:current.id,context:current.contextId});
        status.textContent=label+' · 请核对主体、视角和部件数量';
      } finally {bitmap.close?.();}
    }catch{if(seq===serial)status.textContent='无法读取，请换用 8 MB 以内的 JPG、PNG 或 WebP。';}
  }
  function stopSearch() {
    if(searching)SettingsUI.request('reference.cancel').catch(()=>{});
    searching=false;
  }
  async function find() {
    const text=query.value.trim();
    if(search.disabled || !text){query.focus();return;}
    const seq=++serial;
    searching=true;search.disabled=true;
    status.textContent='正在检索维基百科图片…';
    gallery.replaceChildren();choose(null);
    try{
      const matches=await SettingsUI.request('reference.search',{text,model:current.id,contextId:current.contextId});
      if(seq!==serial || !dialog.open)return;
      for(const match of matches){
        const b=document.createElement('button'),image=new Image();
        image.src=match.image;
        image.alt='';
        b.append(image,document.createTextNode(match.title));
        b.title=match.source;
        b.onclick=()=>load(match.image,match.title,match.source);
        gallery.append(b);
      }
      status.textContent=matches.length?'点选符合需求的图片，可再次搜索。':'没有可用图片，请换个关键词或选择本机图片。';
    }catch(e){if(seq===serial)status.textContent=e.message;}
    finally{if(seq===serial){searching=false;search.disabled=false;}}
  }
  function start(profile) {
    launch.onclick=()=>{
      current=profile();
      sync(current);
      const o=current.options;
      const auto=['deepseek-flash','deepseek-v4-flash','deepseek-v4-flash-vision-exp'].includes(o.modelId.toLowerCase()) &&
        /^https:\/\/api\.deepseek\.com(?:\/|$)/i.test(current.endpoint) && ['chat','responses'].includes(o.protocol||'chat');
      const vision=o.reviewMode==='image' || ((o.reviewMode||'auto')==='auto' && auto);
      search.disabled=query.disabled=!vision || o.webSearch===false;
      $('reference-local').disabled=!vision;
      $('reference-remove').disabled=!selected;
      $('reference-destination').textContent='发送建模需求时，选定的缩略图将发给 '+o.name+' 用于本次需求分解。文字尺寸优先。';
      status.textContent=!vision?'请选用 Flash，或为视觉模型开启多视图复核。':
        search.disabled?'联网搜索已关闭，可选择本机图片。':selected?.label || '建议选择主体完整、背景简单的产品图。';
      choose(vision?selected:null);
      dialog.showModal();
    };
    search.onclick=find;
    query.onkeydown=e=>{if(e.key==='Enter' && !e.isComposing){e.preventDefault();find();}};
    $('reference-local').onclick=()=>file.click();
    file.onchange=()=>{
      const img=file.files[0];file.value='';
      if(img){stopSearch();search.disabled=query.disabled;gallery.replaceChildren();load(img,'本机图片');}
    };
    $('reference-remove').onclick=()=>{clear();dialog.close();};
    use.onclick=()=>{
      if(!pending)return;
      selected=pending;launch.textContent='已选图';launch.setAttribute('aria-pressed','true');dialog.close();
    };
    dialog.onclose=()=>{
      ++serial;stopSearch();choose(null);gallery.replaceChildren();query.value='';current=null;
    };
  }
  return {start,clear,sync,take,has:()=>!!selected};
})();
