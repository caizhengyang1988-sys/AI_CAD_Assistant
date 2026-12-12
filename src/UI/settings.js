// Native settings bridge and independent SOLIDWORKS panel.
window.SettingsUI = (() => {
  const $ = id => document.getElementById(id);
  const bridge = window.chrome?.webview;
  const pending = new Map();
  let counter = 0, notify, online = false, swBusy = false, saved = null;

  let fullAccess = false, savingMode = false;
  function applyPermission(value) {
    fullAccess = value?.fullAccess === true;
    $('permission-label').textContent = fullAccess ? '允许完全访问' : '执行前确认';
    $('permission').classList.toggle('full',fullAccess);
    $('permission-icon').firstElementChild.setAttribute('href',fullAccess ? '#i-unlock' : '#i-shield');
    $('permission-confirm').setAttribute('aria-checked',String(!fullAccess));
    $('permission-full').setAttribute('aria-checked',String(fullAccess));
    $('sw-policy').classList.toggle('full',fullAccess);
    $('sw-policy').querySelector('span').textContent = fullAccess ?
      '完全访问已开启。点击运行宏会立即执行，不再请求确认。宏可修改文档和本地文件。' :
      '每次运行已保存的本地宏前都会请求确认。聊天内容不会自动执行。';
    $('sw-run').textContent = fullAccess ? '直接运行宏' : '运行宏…';
    syncSw();
  }
  async function permission(mode) {
    if (savingMode) return;
    savingMode = true;
    syncSw();
    try {
      const result = mode ? await request('permission.set',{mode}) : await request('permission.read');
      applyPermission(result);
      if (mode) notify(fullAccess ? '已允许完全访问，运行代码将跳过确认' : '已恢复每次执行前确认');
    } catch (error) {
      if (!mode) applyPermission(null);
      notify(error.message);
    } finally {
      savingMode = false;
      syncSw();
    }
  }
  function updateStatus(status) {
    online = !!status.connected;
    $('sw-label').textContent = online ? '已连接SOLIDWORKS' : '未连接SOLIDWORKS';
    $('sw-current').textContent = online ? '已连接 SOLIDWORKS' : '未连接';
    $('sw-detail').textContent = online ? 'PID ' + status.pid + '  ·  版本 ' + status.revision :
      '本机 COM · 连接已启动的实例';
    if (!script) $('sw-connect').textContent = online ? '断开' : '连接';
    for (const id of ['sw-status','sw-dialog']) $(id).classList.toggle('online', online);
    syncSw();
  }
  if (bridge) bridge.addEventListener('message', ({data}) => {
    if (data.type === 'permission') { applyPermission(data.value); return; }
    if (data.type === 'swStatus') {
      if (online && !data.value.connected && !swBusy) {
        if ($('sw-dialog').open) feedback('sw', 'SOLIDWORKS 已退出，请重新连接。', 'error');
        else notify('SOLIDWORKS 已断开');
      }
      updateStatus(data.value);
    }
    if (data.type !== 'settings') return;
    const {id, error, result} = data.value;
    const p = pending.get(id);
    if (!p) return;
    pending.delete(id);
    if (error) p.reject(new Error(error));
    else p.resolve(result);
  });
  async function request(op, args = {}, tracking) {
    if (!bridge) {
      if (op === 'permission.read') return {fullAccess:false};
      if (op === 'permission.set') return {fullAccess:args.mode === 'full'};
      if (op === 'sw.read') return {config:{path:'',module:'Module1',procedure:'main',unload:true},
        status:{connected:false}};
      throw new Error('请在 Windows 桌面程序中连接 SOLIDWORKS。');
    }
    return new Promise((resolve, reject) => {
      const id = ++counter;
      tracking?.(id);
      pending.set(id, {resolve, reject});
      try { bridge.postMessage({action:'settings',value:JSON.stringify({id, op, ...args})}); }
      catch { pending.delete(id); reject(new Error('无法发送窗口请求。')); }
    });
  }

  function feedback(prefix, text = '', kind = '') {
    const el = $(prefix + '-feedback');
    el.textContent = text;
    el.className = 'feedback ' + kind;
    el.hidden = !text;
    if (text && el.closest('dialog').open) el.scrollIntoView({block:'nearest'});
  }
  const entry = () => ({module:$('sw-module').value.trim(),procedure:$('sw-procedure').value.trim(),
    unload:$('sw-unload').checked});
  function syncSw() {
    const path = $('sw-file').value;
    const data = entry();
    const valid = path && data.module && data.procedure;
    const same = saved && saved.path === path && Object.keys(data).every(k => saved[k] === data[k]);
    $('sw-connect').disabled = $('sw-browse').disabled = swBusy;
    for (const id of ['run-script','pick-script','sw-status']) $(id).disabled = swBusy || savingMode;
    $('permission').disabled = swBusy || savingMode;
    $('sw-entries').disabled = swBusy || !online || !path;
    $('sw-save').disabled = swBusy || !valid;
    $('sw-run').disabled = swBusy || !online || !valid || !same;
    $('sw-run').title = !online ? '请先连接 SOLIDWORKS' : !valid || !same ? '请先保存宏配置' : fullAccess ? '立即运行，不再确认' : '将在运行前请求确认';
    for (const id of ['sw-module','sw-procedure','sw-unload','sw-entry-list']) $(id).disabled = swBusy;
  }
  function fillSw(data) {
    $('sw-file').value = $('sw-file').title = data.path;
    $('sw-file').scrollLeft = $('sw-file').scrollWidth;
    $('sw-module').value = data.module;
    $('sw-procedure').value = data.procedure;
    $('sw-unload').checked = data.unload;
    $('sw-entry-list').hidden = true;
  }
  function selectEntry() {
    const value = $('sw-entry-list').value;
    const dot = value.lastIndexOf('.');
    if (dot < 1 || dot === value.length - 1) return;
    $('sw-module').value = value.slice(0, dot);
    $('sw-procedure').value = value.slice(dot+1);
    syncSw();
  }
  function listEntries(values) {
    const list = $('sw-entry-list');
    const names = values.filter(x => /^[^.]+\.[^.]+$/.test(x));
    list.replaceChildren(...names.map(name => new Option(name, name)));
    list.hidden = !names.length;
    if (!names.length) {
      feedback('sw','未找到可识别的无参数入口，请核对宏工程或手动填写。','error');
      return;
    }
    list.value = names.find(n => /\.main$/i.test(n)) || names[0];
    selectEntry();
    feedback('sw','已读取 ' + names.length + ' 个入口，请核对后保存。','success');
  }
  async function swAction(op) {
    if (swBusy) return;
    swBusy = true;
    syncSw();
    const hints = {connect:'正在连接 SOLIDWORKS…',entries:'正在读取入口…',run:fullAccess ? '正在运行宏…' : '等待确认或宏执行完成…'};
    feedback('sw', hints[op] || '');
    try {
      const result = await request('sw.' + op, entry());
      switch (op) {
        case 'read': saved = result.config; fillSw(saved); updateStatus(result.status); break;
        case 'connect': case 'disconnect': updateStatus(result); break;
        case 'pick': if (result) fillSw(result); break;
        case 'entries': listEntries(result); break;
        case 'save': saved = result; feedback('sw','已保存宏配置。','success'); break;
        case 'run': feedback('sw', result.ran ? 'SOLIDWORKS 已运行所选宏。' : '已取消运行。', 'success'); break;
      }
    } catch (e) { feedback('sw', e.message, 'error'); }
    finally { swBusy = false; syncSw(); }
  }

  let script = null;
  function configureDialog(selection) {
    script = selection;
    const active = !!selection;
    $('sw-dialog').classList.toggle('waiting', active);
    $('sw-pending').hidden = !active;
    for (const id of ['sw-saved','sw-save','sw-run']) $(id).hidden = active;
    $('sw-close').textContent = active ? '取消运行' : '关闭';
    $('sw-pending-name').textContent = selection?.name || '';
    $('sw-pending-help').textContent = fullAccess ?
      '已允许完全访问。连接成功后将直接运行此脚本。' : '连接成功后，请核对脚本和目标进程，再确认运行。';
    $('sw-guide').textContent = active ?
      '请在本机启动 SOLIDWORKS，等待启动完成后连接。' :
      '先打开 SOLIDWORKS，再点“连接”。从首页运行脚本时，无需填写下方的宏工程配置。';
    $('sw-connect').textContent = active ? (fullAccess ? '连接并运行' : '连接并继续') : online ? '断开' : '连接';
    $('toast').hidden = true;
    feedback('sw');
    $('sw-dialog').showModal();
    $('sw-dialog').querySelector('.config-body').scrollTop = 0;
  }
  function scriptReport(kind, title, text) {
    $('script-summary').textContent = title;
    $('script-detail').textContent = text;
    $('script-result').className = kind;
    $('script-result').hidden = false;
    $('script-dismiss').hidden = kind === 'progress';
  }
  async function runScript(resume = false) {
    if (swBusy || savingMode) return;
    swBusy = true;
    syncSw();
    const selection = resume ? script : null;
    try {
      if (selection) {
        feedback('sw','正在连接 SOLIDWORKS…');
        const status = await request('sw.connect');
        updateStatus(status);
        if (!status.connected) throw new Error('未能连接 SOLIDWORKS，请核对启动状态。');
        if (!$('sw-dialog').open || script !== selection) return;
        script = null;
        $('sw-dialog').close();
      }
      scriptReport('progress','运行SOLIDWORKS脚本',fullAccess ?
        '正在等待文件选择或脚本运行结果…' : '正在等待文件选择、确认或脚本运行结果…');
      const result = selection ? await request('sw.resume',{ticket:selection.ticket}) : await request('sw.script');
      if (result.connect) {
        $('script-result').hidden = true;
        configureDialog(result);
      } else if (result.ran) {
        scriptReport('success','SOLIDWORKS 已返回运行成功',result.name + '  ·  ' + result.entry + '  ·  PID ' + result.pid);
      } else {
        $('script-result').hidden = true;
        notify('已取消运行');
      }
    } catch (error) {
      if (selection && script === selection && $('sw-dialog').open) feedback('sw',error.message,'error');
      else scriptReport('error','脚本未完成',error.message);
    } finally { swBusy = false; syncSw(); }
  }

  function connectTask(name,verify) {
    if(swBusy || $('sw-dialog').open)throw new Error('请先关闭当前连接窗口。');
    return new Promise(resolve=>{
      configureDialog({name,resolve,verify});
      if(verify){
        $('sw-connect').textContent='连接并核对';
        $('sw-pending-help').textContent='只回读已派发任务，不运行脚本。';
      }
    });
  }
  async function linkTask(){
    if(swBusy)return;
    const selection=script;
    swBusy=true;syncSw();
    feedback('sw','正在连接 SOLIDWORKS…');
    try {
      const status=await request('sw.connect');
      updateStatus(status);
      if(!status.connected)throw new Error('请检查 SOLIDWORKS。');
      if(script!==selection || !$('sw-dialog').open)return;
      script=null;$('sw-dialog').close();
      selection.resolve(true);
    } catch(e){feedback('sw',e.message,'error');}
    finally{swBusy=false;syncSw();}
  }
  function start(toast) {
    notify = toast;
    $('sw-status').onclick = () => {
      configureDialog(null);
      swAction('read');
    };
    $('script-dismiss').onclick = () => $('script-result').hidden = true;
    $('sw-dialog').onclose = () => {
      if (!script) return;
      if(script.resolve){script.resolve(false);script=null;return;}
      const ticket = script.ticket;
      script = null;
      request('sw.cancel',{ticket}).catch(() => {});
    };
    $('sw-connect').onclick = () => script?.resolve ? linkTask() : script ? runScript(true) : swAction(online ? 'disconnect' : 'connect');
    $('sw-browse').onclick = () => swAction('pick');
    $('sw-save').onclick = () => swAction('save');
    $('sw-run').onclick = () => swAction('run');
    $('sw-entries').onclick = () => swAction('entries');
    $('sw-entry-list').onchange = () => { selectEntry(); feedback('sw'); };
    for (const id of ['sw-module','sw-procedure','sw-unload']) $(id).oninput = () => {
      if (id !== 'sw-unload') $('sw-entry-list').selectedIndex = -1;
      syncSw();
      feedback('sw');
    };
  }
  return {request, start, permission, runScript, connectTask};
})();
