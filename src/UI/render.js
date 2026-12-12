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
  function modelIcon(key) {
    if (key === 'deepseek') return image('deepseek.svg','model-logo');
    if (key?.startsWith('data:image/png;base64,')) return image(key,'model-logo custom');
    const symbols = {bot:'bot', chip:'cpu', cube:'cube', spark:'spark', leaf:'leaf', sun:'sun', star:'star'};
    const b = node('span','model-logo badge ' + key);
    b.append(icon(symbols[key] || 'bot'));
    return b;
  }
  function formatted(text, target, copy) {
    // A small, deliberately non-HTML subset. Links and images are inert.
    const fence = String.fromCharCode(96).repeat(3);
    text.split(fence).forEach((part, i) => {
      if (i % 2) {
        const match = part.match(/^([a-z0-9_#+.-]{0,24})\s*?\r?\n/i);
        const content = part.slice(match?.[0].length || 0).replace(/\n$/, '');
        const box = node('div','snippet');
        const header = node('div','code-head');
        header.append(icon('code'),match?.[1] || '代码',node('small'),tool('复制代码','copy',() => copy(content)));
        box.append(header,node('pre','',content));
        target.append(box);
        return;
      }
      for (const segment of part.split(/(\*\*[^*\n]+\*\*|\x60[^\x60\n]+\x60)/g)) {
        if (segment.startsWith('**') && segment.endsWith('**') && segment.length > 4)
          target.append(node('strong','',segment.slice(2,-2)));
        else if (segment.startsWith('\x60') && segment.endsWith('\x60') && segment.length > 2)
          target.append(node('code','',segment.slice(1,-1)));
        else target.append(segment);
      }
    });
  }
  function renderTurn(t, current, events) {
    const turn = node('article','turn ' + (t.state === 'answer' ? 'answer-finished' : t.state));
    const user = node('div','user');
    user.append(...t.files.map(f => chip(f)),node('div','bubble',t.text));
    const reply = node('div','reply');
    const header = node('div','who');
    const profile = t.profileId && Models.all().find(p => p.id === t.profileId);
    header.append(profile ? modelIcon(profile.options.icon) : image('brand.svg'),
      node('span','author',t.model), node('small','', !t.profileId ? '旧版演示' :
        t.ms ? (t.ms / 1000).toFixed(1) + ' 秒' : ''));
    if (t.body) header.append(tool('复制回复','copy',() => events.copy(t.body)));
    if (current && t.state !== 'running') header.append(tool('导出对话','save',events.save));
    const answer = node('div','answer');
    if (t.state === 'running') {
      answer.append(node('span','spinner'),node('small','','正在等待回复…'));
      answer.setAttribute('aria-busy','true');
    } else formatted(t.body || t.summary || t.code || '',answer,events.copy);
    reply.append(header,answer);
    if (t.state === 'error') reply.append(node('div','chat-error', t.error));
    if (t.state === 'stopped') reply.append(node('small','','已停止生成'));
    if (current && ['error','stopped'].includes(t.state)) {
      const actions = node('div','actions');
      actions.append(button('重试',events.retry,'action primary'),button('配置当前模型',events.configure,'action'));
      reply.append(actions);
    }
    turn.append(user,reply);
    return turn;
  }
  return {node,icon,button,tool,chip,renderTurn,modelIcon};
})();
