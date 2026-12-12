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
    if (['deepseek','glm','minimax','kimi'].includes(key)) return image(key + '.ico','model-logo');
    if (['gpt','claude'].includes(key)) return image(key + '.png','model-logo');
    if (key?.startsWith('data:image/png;base64,')) return image(key,'model-logo custom');
    const symbols = {bot:'bot', chip:'cpu', cube:'cube', spark:'spark', leaf:'leaf', sun:'sun', star:'star'};
    const b = node('span','model-logo badge ' + key);
    b.append(icon(symbols[key] || 'bot'));
    return b;
  }
  function searchInfo(search,copy) {
    const links = search.links || [];
    const states = {unsupported:'当前接口未启用联网工具',empty:'未找到匹配的网页',
      failed:'联网搜索失败',unknown:'未收到完整搜索结果',unused:'本次未调用搜索',done:'已联网搜索'};
    if (!states[search.state]) return null;
    if (!links.length) {
      const message = node('small','search-state',states[search.state]);
      message.prepend(icon('globe'));
      return message;
    }
    const list = node('details','sources');
    const summary = node('summary');
    let count = 0;
    for (const link of links) {
      let url;
      try { url = new URL(link.url); } catch { continue; }
      if (!['https:','http:'].includes(url.protocol) || url.username || url.password) continue;
      const item = button('',() => copy(url.href));
      item.title = '复制网址 · ' + url.href;
      item.append(node('span','',link.title),node('small','', url.hostname),icon('copy'));
      list.append(item);
      count++;
    }
    if (!count) return null;
    summary.append(icon('globe'),(search.cited ? '引用来源' : '搜索结果') + ' · ' + count,icon('next'));
    list.prepend(summary);
    return list;
  }
  function renderTurn(t, current, events, previousAnswer = null) {
    const turn = node('article','turn ' + (t.state === 'answer' ? 'answer-finished' : t.state));
    const user = node('div','user');
    user.append(...t.files.map(f => chip(f)),node('div','bubble',t.text));
    const reply = node('div','reply');
    const header = node('div','who');
    const profile = t.profileId && Models.all().find(p => p.id === t.profileId);
    header.append(profile && t.model!=='本地规则' ? modelIcon(profile.options.icon) : image('brand.svg'),
      node('span','author',t.model), node('small','', !t.profileId ? '旧版演示' :
        t.ms ? (t.ms / 1000).toFixed(1) + ' 秒' : ''));
    if (t.body) header.append(tool('复制回复','copy',() => events.copy(t.body)));
    if (current && t.state !== 'running') header.append(tool('导出对话','save',events.save));
    if(t.cad){reply.append(header);CadUI.render(t,reply);turn.append(user,reply);return turn;}
    const answer = node('div','answer');
    if (t.state === 'running') {
      answer.append(node('span','spinner'),node('small','','正在等待回复…'));
      answer.setAttribute('aria-busy','true');
    } else MarkdownView.paint(answer,t.body || t.summary || t.code || '',events.copy,previousAnswer);
    reply.append(header,answer);
    if (t.search && t.state === 'answer') {
      const info = searchInfo(t.search,events.copy);
      if (info) reply.append(info);
    }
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
