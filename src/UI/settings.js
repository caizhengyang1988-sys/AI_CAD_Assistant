// Native settings bridge and independent SOLIDWORKS panel.
window.SettingsUI = (() => {
  const $ = id => document.getElementById(id);
  const bridge = window.chrome?.webview;
  const pending = new Map();
  let counter = 0, notify, online = false, swBusy = false, saved = null;

  function updateStatus(status) {
    online = !!status.connected;
    $('sw-label').textContent = online ? '已连接SOLIDWORKS' : '未连接SOLIDWORKS';
    $('sw-current').textContent = online ? '已连接 SOLIDWORKS' : '未连接';
    $('sw-detail').textContent = online ? 'PID ' + status.pid + '  ·  版本 ' + status.revision :
      '本机 COM · 连接已启动的实例';
    $('sw-connect').textContent = online ? '断开' : '连接';
    for (const id of ['sw-status','sw-dialog']) $(id).classList.toggle('online', online);
    syncSw();
  }
  if (bridge) bridge.addEventListener('message', ({data}) => {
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
  async function request(op, args = {}) {
    if (!bridge) {
      if (op === 'sw.read') return {config:{path:'',module:'Module1',procedure:'main',unload:true},
        status:{connected:false}};
      throw new Error('请在 Windows 桌面程序中连接 SOLIDWORKS。');
    }
    return new Promise((resolve, reject) => {
      const id = ++counter;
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
    $('sw-entries').disabled = swBusy || !online || !path;
    $('sw-save').disabled = swBusy || !valid;
    $('sw-run').disabled = swBusy || !online || !valid || !same;
    $('sw-run').title = !online ? '请先连接 SOLIDWORKS' : !valid || !same ? '请先保存宏配置' : '将在运行前请求确认';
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
    const hints = {connect:'正在连接 SOLIDWORKS…',entries:'正在读取入口…',run:'等待确认或宏执行完成…'};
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

  function start(toast) {
    notify = toast;
    $('sw-status').onclick = () => {
      $('toast').hidden = true;
      $('sw-dialog').showModal();
      swAction('read');
    };
    $('sw-connect').onclick = () => swAction(online ? 'disconnect' : 'connect');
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
  return {request, start};
})();
