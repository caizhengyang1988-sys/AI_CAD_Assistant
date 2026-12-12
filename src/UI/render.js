// User-provided values only go through textContent. The only SVG references
// are to local symbols from index.html.
window.Views = (() => {
  function node(tag, cls = '', text = '') {
    const n = document.createElement(tag);
    n.className = cls;
    n.textContent = text;
    return n;
  }
  function icon(name, cls = '') {
    const ns = 'http://www.w3.org/2000/svg';
    const svg = document.createElementNS(ns, 'svg');
    svg.setAttribute('class', cls);
    svg.setAttribute('aria-hidden', 'true');
    const use = document.createElementNS(ns, 'use');
    use.setAttribute('href', '#i-' + name);
    svg.append(use);
    return svg;
  }
  function image(src, cls = '') {
    const n = node('img', cls);
    n.src = src;
    n.alt = '';
    n.draggable = false;
    return n;
  }
  function button(text, onClick, cls = '', name = '') {
    const btn = node('button', cls, text);
    if (name) btn.prepend(icon(name));
    btn.onclick = onClick;
    return btn;
  }
  function tool(label, name, onClick) {
    const b = button('', onClick, 'icon-btn', name);
    b.setAttribute('aria-label', label);
    b.title = label;
    return b;
  }
  function chip(file, remove) {
    const ext = file.name.split('.').pop().toLowerCase();
    const part = {sldprt:'SOLIDWORKS 零件', sldasm:'SOLIDWORKS 装配体', slddrw:'SOLIDWORKS 工程图'}[ext];
    const box = node('div', 'chip');
    const size = file.size < 1024 ? file.size + ' B' : file.size < 1048576
      ? Math.ceil(file.size / 1024) + ' KB' : (file.size / 1048576).toFixed(2) + ' MB';
    box.title = file.name + ' · ' + size;
    const meta = node('div', 'meta');
    meta.append(node('span', '', file.name));
    if (remove) meta.append(node('small','',(part || ext.toUpperCase()) + ' · ' + size));
    box.append(part ? image('part.svg') : icon(CadPlatform.cad.includes(ext) ? 'cube' : 'file'), meta);
    if (remove) box.append(tool('移除 ' + file.name, 'x', remove));
    return box;
  }
  function highlight(line) {
    const row = node('div');
    if (line.trim().startsWith("'")) row.append(node('span', 'comment', line));
    else {
      for (const s of line.split(/("[^"]*"|\b(?:Public|Private|Option|Explicit|Sub|End|Call|Dim|As|String)\b)/g)) {
        if (s) row.append(node('span', s.startsWith('"') ? 'string' : /^[A-Za-z]+$/.test(s) ? 'keyword' : '', s));
      }
    }
    return row;
  }
  function snippet(code, copy) {
    const block = node('div', 'snippet');
    const head = node('div', 'code-head');
    const lines = code.split('\n');
    head.append(icon('code'), 'Preview.bas', node('small', '', 'VBA · ' + lines.length + ' 行'),
      tool('复制示例代码', 'copy', () => copy(code)));
    const pre = node('pre');
    pre.tabIndex = 0;
    pre.append(...lines.map(highlight));
    block.append(head, pre);
    return block;
  }
  function step(item) {
    const detail = node('details', item.done ? '' : 'running');
    const summary = node('summary');
    summary.append(item.done ? icon('done') : node('span','spinner'), item.label,
      node('small', '', item.tool), icon('next'));
    detail.append(summary, node('p', '', item.detail));
    return detail;
  }
  function renderTurn(t, current, events) {
    const pair = node('article');
    const user = node('div', 'user');
    for (const f of t.files) user.append(chip(f));
    user.append(node('div', 'bubble', t.text));
    const reply = node('div', 'reply');
    const who = node('div','who');
    who.append(image('brand.svg'), 'AI 建模助手', node('small','',t.model));
    reply.append(who);
    for (const item of t.steps) if (item.done || t.state === 'running') reply.append(step(item));
    if (t.code) reply.append(snippet(t.code, events.copy));
    if (t.body) reply.append(node('div','answer',t.body));
    if (t.state === 'stopped') reply.append(node('small','','已停止 · 没有修改文件'));
    if (t.state === 'confirm') {
      const note = node('div','note');
      note.append(icon('shield'));
      if (current) {
        const body = node('div','', '示例脚本已就绪。输入“确认”继续演示，也可直接修改需求。');
        const actions = node('div','actions');
        actions.append(button('确认演示', () => events.respond('确认'), 'action primary'),
          button('取消', () => events.respond('取消'), 'action'));
        body.append(actions);
        note.append(body);
      } else note.append('示例脚本已就绪。');
      reply.append(note);
    }
    if (t.state === 'result') {
      const result = node('div', 'outcome');
      result.append(node('strong','',t.undone ? '已撤销预览' : '已完成修改预览'),
        node('p','',t.summary), node('small','','仅演示交互，未执行宏或更改实际零件。'));
      const actions = node('div','actions');
      actions.append(button('另存为记录', events.save, 'action primary', 'save'));
      if (current && !t.undone) actions.append(button('撤销修改', events.undo, 'action', 'undo'));
      result.append(actions);
      reply.append(result);
    }
    pair.append(user, reply);
    return pair;
  }
  function modelIcon(name) {
    return name.startsWith('DeepSeek') ? image('deepseek.svg','model-logo') : icon('cpu','model-logo');
  }
  return {node, button, tool, icon, chip, renderTurn, modelIcon};
})();
