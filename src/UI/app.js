(() => {
  'use strict';
  const $ = id => document.getElementById(id);
  const {node, button, tool, icon, chip, renderTurn, modelIcon} = Views;
  const input = $('prompt');
  const viewport = $('viewport');
  const log = $('messages');
  let toastTimer, busy = null, removeId, store;
  const active = () => store.active;
  function toast(text) {
    clearTimeout(toastTimer);
    $('toast').textContent = text;
    $('toast').hidden = false;
    toastTimer = setTimeout(() => $('toast').hidden = true, 2600);
  }
  function scrollEnd() { viewport.scrollTop = viewport.scrollHeight; }
  function setPrompt(text, focus = true) {
    input.value = text;
    updateDraft();
    if (focus) input.focus();
  }
  function updateDraft() {
    active().draft = input.value;
    store.save(true);
    resizeInput();
    setButton();
  }
  function resizeInput() {
    input.style.height = 'auto';
    input.style.height = input.scrollHeight + 'px';
  }
  function setButton() {
    const b = $('send');
    b.disabled = !busy && !input.value.trim();
    $('model').disabled = !!busy;
    b.setAttribute('aria-label', busy ? '停止生成' : '发送');
    b.title = busy ? '停止生成  Esc' : '发送  Enter';
    b.classList.toggle('busy', !!busy);
    b.replaceChildren(icon(busy ? 'stop' : 'send'));
    input.placeholder = active().files.length ? '输入消息，仅发送文字' : '输入消息，Enter 发送，Shift + Enter 换行';
    for(const id of ['new','history','cad-example','try-chat'])$(id).disabled=!!busy?.turn.cad;
    CadUI.sync(!!busy);
  }
  function showFiles() {
    const files = active().files;
    $('local-files').hidden = $('files').hidden = !files.length;
    $('files').replaceChildren(...files.map((file, i) => chip(file, () => {
      files.splice(i, 1);
      store.save(true);
      showFiles();
      input.focus();
    })));
    setButton();
  }
  function addFiles(files) {
    if (!files.length) return;
    const messages = new Set();
    const chosen = active().files;
    for (const f of files) {
      const ext = f.name.split('.').pop().toLowerCase();
      if (!f.name.includes('.') || ![...CadPlatform.cad, ...CadPlatform.docs].includes(ext)) {
        messages.add('已跳过不支持的文件格式');
      } else if (chosen.some(c => c.name === f.name && c.size === f.size && c.modified === f.modified)) {
        messages.add('已跳过重复文件');
      } else if (chosen.length >= 12) messages.add('每条消息最多添加 12 个文件');
      else chosen.push(f);
    }
    if (messages.size) toast([...messages].join('，'));
    store.save(true);
    showFiles();
    input.focus();
  }
  function openPicker(mode) {
    closeMenus();
    CadPlatform.pick(mode);
  }
  function updateCatalog(created) {
    for (const s of [...store.sessions, active()]) s.model = Models.get(s.model).id;
    if (created) active().model = created;
    store.save();
    modelMenu();
  }
  function modelMenu() {
    $('need-api').hidden=true;
    const menu = $('model-menu');
    const current = Models.get(active().model);
    CadReference.sync(current);
    $('model-icon').replaceChildren(modelIcon(current.options.icon));
    $('model-name').textContent = current.options.name;
    $('model').title = current.options.name + ' · ' + current.options.modelId;
    menu.replaceChildren(node('div', 'menu-label', '选择模型'));
    for (const profile of Models.all()) {
      const {name, icon:logo} = profile.options;
      const selected = current === profile;
      const option = button('', () => {
        active().model = profile.id;
        store.save();
        closeMenus();
        modelMenu();
        input.focus();
      });
      option.title = name + ' · ' + profile.options.modelId;
      option.append(modelIcon(logo), node('span','option-name',name));
      option.setAttribute('role', 'menuitemradio');
      option.setAttribute('aria-checked', String(selected));
      if (selected) option.append(icon('tick','tick'));
      const row = node('div', 'model-row');
      row.setAttribute('role', 'none');
      const configure = tool('配置 ' + name + ' 的 API', 'wrench', () => {
        closeMenus();
        Models.edit(profile.id);
      });
      configure.setAttribute('role', 'menuitem');
      configure.setAttribute('aria-haspopup','dialog');
      configure.classList.add('configure');
      row.append(option, configure);
      menu.append(row);
    }
    const add = button('新增', () => { closeMenus(); Models.edit(); }, '', 'plus');
    add.id = 'new-model';
    add.setAttribute('role','menuitem');
    add.setAttribute('aria-haspopup','dialog');
    menu.append(add);
  }
  function closeMenus(refocus = false) {
    for (const id of ['add','model','permission']) {
      const menu = $(id + '-menu');
      if (refocus && !menu.hidden) $(id).focus();
      menu.hidden = true;
      $(id).setAttribute('aria-expanded','false');
    }
  }
  function toggleMenu(id) {
    const menu = $(id + '-menu');
    const open = menu.hidden;
    closeMenus();
    if (open) {
      menu.hidden = false;
      $(id).setAttribute('aria-expanded','true');
      (menu.querySelector('[aria-checked=true]') || menu.querySelector('button')).focus();
    }
  }

  function exportRecord() {
    const rows = ['AI 建模助手 · 对话记录', ''];
    for (const t of active().turns) {
      rows.push('用户', t.text, ...t.files.map(f => '本地附件 · ' + f.name), '', t.model);
      if (!t.profileId) rows.push('旧版演示');
      if (t.job) rows.push(t.job.name+' '+t.job.size, t.job.message, ...(t.job.checks||[]),t.job.code);
      if (t.code) rows.push(t.code);
      if (t.body) rows.push(t.body);
      if (t.summary) rows.push(t.summary);
      if (t.search?.links?.length) {
        rows.push(t.search.cited ? '引用来源' : '搜索结果');
        for (const link of t.search.links) rows.push(link.title + '  ' + link.url);
      }
      if (t.error) rows.push(t.error);
      if (t.state === 'stopped') rows.push('已停止');
      rows.push('');
    }
    CadPlatform.save(rows.join('\n').replace(/\r?\n/g, '\r\n'));
  }

  const events = {
    copy: value => CadPlatform.copy(value, toast),
    save: exportRecord,
    configure: () => Models.edit(active().model),
    retry: () => {
      if (busy) return;
      if (input.value.trim() || active().files.length) {
        toast('请先发送或清空正在编辑的内容');
        input.focus();
        return;
      }
      const s = active();
      const last = s.turns.pop();
      s.files = last.files;
      setPrompt(last.text);
      redraw();
      submit();
    }
  };
  function redraw() {
    const turns = active().turns;
    $('welcome').hidden = !!turns.length;
    log.hidden = !turns.length;
    log.replaceChildren(...turns.map((turn, i) => renderTurn(turn, i === turns.length - 1, events)));
    input.value = active().draft;
    resizeInput();
    modelMenu();
    showFiles();
    scrollEnd();
  }
  function redrawLast() {
    const follow = viewport.scrollHeight - viewport.clientHeight - viewport.scrollTop < 65;
    const prev = log.lastElementChild;
    prev.replaceWith(renderTurn(active().turns.at(-1), true, events, prev.querySelector('.answer')));
    if (follow) scrollEnd();
  }

  // Keep an unfinished job scoped to its own session. Aborted jobs cannot
  // append into a newly selected conversation.
  function stop() {
    if (!busy) return;
    const {controller, turn} = busy;
    if(turn.cad){controller.abort();return;}
    busy = null;
    controller.abort();
    turn.state = 'stopped';
    store.save(true);
    setButton();
    redrawLast();
  }
  async function taskAction(turn,op,p=Models.get(active().model)) {
    if(busy)return;
    const session=active(), controller=new AbortController();
    turn.state='running';
    busy={turn,controller};
    function paint(update) {
      if(active()!==session)return;
      const i=session.turns.indexOf(turn);
      if(i<0)return;
      const prev=log.children[i];
      if(!prev)return;
      // Measure before inserting a live canvas. The new height alone must not
      // be mistaken for the user having scrolled up to read older results.
      const follow=viewport.scrollHeight-viewport.scrollTop-viewport.clientHeight<90;
      update?.();
      const logBody=prev.querySelector('.cad-thinking[open] .thinking-scroll');
      const offset=logBody?.scrollTop;
      prev.replaceWith(renderTurn(turn,i===session.turns.length-1,events));
      if(logBody)logBody.scrollTop=offset;
      if(follow){
        const finished=turn.job && !turn.error && turn.state==='answer';
        const card=finished && log.children[i].querySelector('.cad-thinking:not([open])');
        if(card)card.scrollIntoView({block:'start'});
        else scrollEnd();
      }
      setButton();
    }
    try {await CadUI.work(turn,op,p,controller.signal,paint);}
    finally {
      busy=null;turn.state='answer';
      for(const s of store.sessions)for(const t of s.turns)
        if(turn.job && t.job?.id===turn.job.id)t.job=turn.job;
      store.save(active()===session);
      paint();setButton();
    }
  }
  function configured(p){
    const ok=!!(p && !p.unavailable && p.hasKey && p.endpoint?.trim() && p.options.modelId && p.options.auth!=='none');
    $('need-api').hidden=ok;
    return ok;
  }
  $('setup-api').onclick=()=>Models.edit(active().model);
  $('hide-api').onclick=()=>{$('need-api').hidden=true;input.focus();};
  async function submit() {
    closeMenus();
    if (busy) { stop(); return; }
    const s = active();
    const text = input.value.trim();
    if (!text) return;
    const p = Models.get(s.model);
    if(!configured(p))return;
    if(CadUI.mode()!=='chat'){
      if(s.files.length){toast('请移除普通附件，图片可从“参考图”单独选择');return;}
      const turn={text,files:[],cad:CadUI.mode(),profileId:p.id,model:p.options.name,state:'running'};
      if(s.prepare && text===s.prepare.text && turn.cad==='build')turn.prepare=s.prepare.id;
      if(turn.prepare && CadReference.has())return toast('复用已核对方案时请先移除参考图');
      delete s.prepare;
      if(s.revising) {
        const old=s.turns.find(t=>t.job?.id===s.revising)?.job;
        if(old)turn.previous={name:old.name,size:old.size,sketch:old.sketch,depth:old.depth,
          parameters:old.design?.parameters,sourceId:old.id};
        delete s.revising;
      }
      s.turns.push(turn);s.draft='';
      store.save(true);redraw();
      return taskAction(turn,'plan',p);
    }
    delete s.revising;delete s.prepare;
    const request = ChatTransport.conversation(p, s.turns, text);
    const turn = {text, files:s.files, model:p.options.name, profileId:p.id, contextId:p.contextId,
      body:'', state:'running'};
    s.turns.push(turn);
    s.files = [];
    s.draft = '';
    const controller = new AbortController();
    busy = {controller, turn};
    store.save(true);
    redraw();
    input.focus();
    // Batch small SSE events. The raw text is still the source of truth for
    // context, history, copying and export, even if a render is pending.
    const answer = log.lastElementChild.querySelector('.answer');
    let repaint, nextPaint = 0;
    const cancelPaint = () => clearTimeout(repaint);
    controller.signal.addEventListener('abort',cancelPaint,{once:true});
    function paint() {
      repaint = undefined;
      if (busy?.controller !== controller || !answer.isConnected) return;
      const follow = viewport.scrollHeight - viewport.clientHeight - viewport.scrollTop < 65;
      MarkdownView.paint(answer,turn.body,events.copy);
      nextPaint = performance.now() + Math.min(320, 70 + turn.body.length / 240);
      if (follow) scrollEnd();
    }
    try {
      turn.ms = await ChatTransport.run(request, controller.signal, delta => {
        if (controller.signal.aborted || active() !== s) return;
        turn.body += delta;
        if (repaint !== undefined) return;
        const delay = nextPaint - performance.now();
        if (delay <= 0) paint();
        else repaint = setTimeout(paint,delay);
      }, search => {
        if (controller.signal.aborted || active() !== s) return;
        turn.search = search;
        const progress = answer.querySelector('small');
        if (progress && search.state === 'searching') progress.textContent = '正在联网搜索…';
        if (progress && search.state === 'done') progress.textContent = '正在整理搜索结果…';
      });
      if (!controller.signal.aborted) turn.state = 'answer';
    } catch (err) {
      if (!controller.signal.aborted) {
        turn.state = 'error';
        turn.error = err.message;
      }
    } finally {
      cancelPaint();
      controller.signal.removeEventListener('abort',cancelPaint);
      if (busy?.controller === controller) {
        busy = null;
        store.save(true);
        redrawLast();
        setButton();
      }
    }
  }

  function switchTo(id) {
    if(busy?.turn.cad){toast('建模任务进行中，请先停止或等待结果');return;}
    stop();
    closeMenus();
    store.select(id);
    CadUI.select('chat');
    redraw();
    input.focus();
  }
  function history() {
    if(busy?.turn.cad)return;
    closeMenus();
    $('search').value = '';
    listHistory();
    $('history-modal').showModal();
    $('search').focus();
  }
  function listHistory() {
    const list = $('sessions');
    const query = $('search').value.trim().toLowerCase();
    list.replaceChildren();
    for (const s of store.sessions) {
      const turns = [...s.turns, {text:s.draft, files:s.files}];
      if (!turns.some(t => [t.text, ...t.files.map(f => f.name)].join(' ').toLowerCase().includes(query))) continue;
      const row = node('div', s === active() ? 'session current' : 'session');
      const title = turns[0].text.trim() || turns[0].files[0]?.name || '新对话';
      const go = button('', () => {
        $('history-modal').close();
        if (s !== active()) switchTo(s.id);
      });
      go.append(node('span','',title), node('small','',new Date(s.updated).toLocaleString('zh-CN') +
        (s.turns.length ? ' · ' + s.turns.length + ' 轮对话' : ' · 草稿')));
      row.append(go, tool('删除对话', 'trash', () => {
        removeId = s.id;
        $('remove-modal').showModal();
      }));
      list.append(row);
    }
    if (!list.children.length) list.append(node('p','', query ? '未找到相关对话。' : '暂无历史对话。'));
  }
  $('confirm-remove').onclick = () => {
    const current = active().id === removeId;
    if (current) stop();
    store.remove(removeId);
    $('remove-modal').close();
    if (current) redraw();
    listHistory();
  };
  $('search').oninput = listHistory;
  $('new').onclick = () => switchTo();
  $('history').onclick = history;
  for (const b of document.querySelectorAll('.dismiss')) b.onclick = () => b.closest('dialog').close();
  for (const b of document.querySelectorAll('.info')) b.onclick = () => $('about').showModal();
  for (const id of ['add','model','permission']) $(id).onclick = () => toggleMenu(id);
  for (const mode of ['confirm','full']) $('permission-' + mode).onclick = () => {
    closeMenus(true);
    SettingsUI.permission(mode);
  };
  $('run-script').onclick = $('pick-script').onclick = () => {
    closeMenus();
    SettingsUI.runScript();
  };
  $('pick-cad').onclick = () => openPicker('cad');
  $('pick-doc').onclick = () => openPicker('docs');
  $('input-files').oncancel = () => input.focus();
  $('configure-current').onclick = events.configure;
  $('try-chat').onclick = () => {CadUI.select('chat');setPrompt('你好，请用一句话介绍一下自己。');};
  $('send').onclick = submit;
  input.oninput = updateDraft;
  input.onkeydown = e => {
    if (!store || e.isComposing || e.keyCode === 229) return;
    if (e.key === 'Enter' && !e.shiftKey) {
      e.preventDefault();
      if (!busy && !e.repeat) submit();
    }
  };
  document.addEventListener('pointerdown', e => {
    if (!e.target.closest('.menu,#add,#model,#permission')) closeMenus();
  });
  document.addEventListener('keydown', e => {
    if (!store || e.isComposing || e.keyCode === 229 || document.querySelector('dialog[open]')) return;
    const menu = document.querySelector('.menu:not([hidden])');
    if (e.key === 'Escape') {
      if (menu) closeMenus(true);
      else stop();
    } else if (menu && menu.id === 'model-menu' && ['ArrowRight','ArrowLeft'].includes(e.key)) {
      e.preventDefault();
      document.activeElement.closest('.model-row')?.querySelector(
        e.key === 'ArrowRight' ? '.configure' : '[role=menuitemradio]')?.focus();
    } else if (menu && ['ArrowDown','ArrowUp','Home','End'].includes(e.key)) {
      e.preventDefault();
      const gear = document.activeElement.classList.contains('configure');
      const items = [...menu.querySelectorAll(gear ? '.configure' : 'button:not(.configure)')];
      const i = items.indexOf(document.activeElement);
      const j = e.key === 'Home' ? 0 : e.key === 'End' ? items.length - 1 :
        (i + (e.key === 'ArrowUp' ? -1 : 1) + items.length) % items.length;
      items[j].focus();
    } else if (e.key === 'Tab' && menu) closeMenus(true);
    else if (e.ctrlKey && !e.altKey && !e.shiftKey) {
      const shortcut = {o:() => openPicker('cad'), h:history, n:() => switchTo()}[e.key.toLowerCase()];
      if (shortcut) { e.preventDefault(); shortcut(); }
    }
  });
  window.addEventListener('resize', resizeInput);
  $('app').inert = true;
  CadReference.start(()=>Models.get(active().model));
  CadUI.start({button:setButton,copy:events.copy,toast,prompt:setPrompt,action:taskAction,configure:events.configure,
    recheck:job=>{
      const s=active(),p=Models.get(s.model);
      if(busy||!configured(p))return;
      const t={text:'复核原方案 · '+job.name,reviewOf:job.id,sourceName:job.name,
        files:[],profileId:p.id,model:p.options.name,cad:'preview',state:'running'};
      CadUI.select('preview');s.turns.push(t);store.save(true);redraw();
      return taskAction(t,'recheck',p);
    },
    retry:t=>{
      if(busy||input.value.trim())return toast('请先保留或清空草稿');
      delete active().prepare;delete active().revising;
      CadReference.clear();CadUI.select('preview');setPrompt(t.text);submit();
    },
    edit:(t,run=false,changes='')=>{
      if(input.value.trim())return toast('请先保留或清空草稿');
      const j=t.job;
      active().revising=j?.id;
      CadUI.select(run?'build':'preview');
      delete active().prepare;
      const original=j?.prompt||t.text;
      if(run && j?.design){
        const text='按已预览的“'+j.name+'”方案新建一个零件，保留已核对的 '+j.features.length+' 步。';
        active().prepare={text,id:j.id};setPrompt(text);
        toast('发送将复用该方案，按当前权限执行');return;
      }
      setPrompt(original+(changes?'\n本次调整优先于旧参数。'+changes:''));
      if(changes)toast('已带入修改，发送后将重新规划并预览');
      else input.select();
    },
    restore:job=>{
      if(busy)return;
      const s=active();
      const old=s.turns.find(t=>t.job?.id===job.id);
      if(old)old.job=job;
      else s.turns.push({text:'查看任务 · '+job.name+' '+job.size,files:[],model:job.model,profileId:s.model,
        state:'answer',cad:'record',job});
      store.save(true);redraw();
      if(old)log.children[s.turns.indexOf(old)].scrollIntoView({block:'start'});
    }
  });
  SettingsUI.start(toast);
  CadPlatform.start(addFiles, toast);
  Promise.all([SettingsUI.permission(), Models.start(SettingsUI.request, toast, updateCatalog)]).then(() => {
    store = ChatStore(Models.all().map(p => p.id), toast);
    $('app').inert = false;
    redraw();
  }).catch(err => {
    $('titlebar').inert = false;
    $('app').inert = false;
    for (const el of document.querySelectorAll('#app > :not(header,#toast)')) el.inert = true;
    $('new').disabled = $('history').disabled = true;
    $('toast').textContent = '加载模型配置失败，请关闭并重试。' + err.message;
    $('toast').hidden = false;
  });
})();
