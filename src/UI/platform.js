// A small, explicit boundary between the Windows host and the UI.
// File objects are reduced to metadata immediately, including in browser preview.
window.CadPlatform = (() => {
  const bridge = window.chrome?.webview;
  const byId = id => document.getElementById(id);
  const send = (action, value = '') => bridge?.postMessage({action, value});
  const cad = 'sldprt sldasm slddrw step stp stl iges igs x_t x_b 3dm sat dxf dwg obj 3mf'.split(' ');
  const docs = 'png jpg jpeg webp bmp gif pdf doc docx xlsx xls txt md csv'.split(' ');
  const metadata = files => Array.from(files, f => ({
    name: f.name, size: f.size, modified: String(f.lastModified ?? f.modified ?? '')
  }));

  function start(onFiles, toast) {
    const input = byId('input-files');
    input.onchange = () => { onFiles(metadata(input.files)); input.value = ''; };
    window.addEventListener('dragover', e => {
      e.preventDefault();
      if (e.dataTransfer.types.includes('Files')) byId('dropzone').hidden = false;
    });
    window.addEventListener('dragleave', e => {
      if (!e.relatedTarget) byId('dropzone').hidden = true;
    });
    window.addEventListener('drop', e => {
      e.preventDefault();
      byId('dropzone').hidden = true;
      if (!document.querySelector('dialog[open]')) onFiles(metadata(e.dataTransfer.files));
    });
    if (!bridge) {
      document.body.classList.add('browser');
      return;
    }
    bridge.addEventListener('message', ({data: {type, value}}) => {
      if (type === 'files') onFiles(metadata(value));
      if (type === 'error') toast(value);
      if (type === 'copied') toast('已复制示例代码');
      if (type === 'saved' && value) toast('已导出演示记录');
      if (type === 'pin') {
        byId('pin').setAttribute('aria-pressed', String(value));
        byId('pin').title = value ? '取消置顶' : '窗口置顶';
      }
    });
    byId('titlebar').onmousedown = e => {
      if (e.button === 0 && !e.target.closest('button')) send('drag');
    };
    for (const id of ['pin', 'close', 'minimize']) byId(id).onclick = () => send(id);
    send('ready');
  }

  function pick(kind) {
    if (bridge) return send('pick', kind);
    const input = byId('input-files');
    input.accept = (kind === 'cad' ? cad : docs).map(ext => '.' + ext).join(',');
    input.click();
  }

  async function copy(value, toast) {
    if (bridge) return send('copy', value);
    try { await navigator.clipboard.writeText(value); toast('已复制示例代码'); }
    catch { toast('当前浏览器限制了剪贴板，请手动复制'); }
  }

  function save(text) {
    if (bridge) return send('export', text);
    const blob = new Blob(['\ufeff', text], {type:'text/plain;charset=utf-8'});
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = 'AI建模助手-演示记录.txt';
    a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 1000);
  }

  return {start, pick, copy, save, cad, docs};
})();
