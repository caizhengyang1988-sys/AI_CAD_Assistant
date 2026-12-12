// Marked is used only as a lexer. All elements and attributes are constructed
// here. A reply cannot insert arbitrary markup, load a URL or call the host.
window.MarkdownView = (() => {
  'use strict';
  const entities = {amp:'&',lt:'<',gt:'>',quot:'"',apos:"'",nbsp:'\u00a0',
    mdash:'—',ndash:'–',times:'×',plusmn:'±',deg:'°',le:'≤',ge:'≥',rarr:'→'};
  function unescapeText(text) {
    return text.replace(/&(#x[\da-f]+|#\d+|[a-z]+);/gi, (original, key) => {
      if (key[0] !== '#') return Object.hasOwn(entities,key) ? entities[key] : original;
      const n = key[1].toLowerCase() === 'x' ? parseInt(key.slice(2),16) : Number(key.slice(1));
      return n > 0 && n <= 0x10ffff && (n < 0xd800 || n > 0xdfff) ? String.fromCodePoint(n) : original;
    });
  }

  function build(tokens, copy) {
    const {node, icon, tool} = Views;
    const fragment = document.createDocumentFragment();
    function children(parent, list) {
      for (const token of list) {
        const child = render(token);
        if (child != null) parent.append(child);
      }
      return parent;
    }
    function table(token) {
      const box = node('div','md-table');
      box.tabIndex = 0;
      box.setAttribute('role','region');
      box.setAttribute('aria-label','表格，可横向滚动');
      const grid = node('table');
      function row(cells, header) {
        const tr = node('tr');
        for (const cell of cells) {
          const el = node(header ? 'th' : 'td', cell.align ? 'md-' + cell.align : '');
          if (header) el.scope = 'col';
          tr.append(children(el,cell.tokens));
        }
        return tr;
      }
      grid.createTHead().append(row(token.header,true));
      const body = grid.createTBody();
      for (const cells of token.rows) body.append(row(cells,false));
      box.append(grid);
      return box;
    }
    function code(token) {
      const box = node('div','snippet');
      const header = node('div','code-head');
      const language = token.lang?.split(/\s/)[0] || '代码';
      header.append(icon('code'),node('span','',language),node('small'),
        tool('复制代码','copy',() => copy(token.text)));
      const pre = node('pre','',token.text);
      pre.tabIndex = 0;
      box.append(header,pre);
      return box;
    }
    function link(token) {
      const label = token.type === 'image' ? '图片 · ' + (token.text || '查看地址') : token.text;
      let url;
      try { url = new URL(unescapeText(token.href)); } catch { return label; }
      if (!['http:','https:'].includes(url.protocol) || url.username || url.password) return label;
      const el = node('button','md-link');
      el.type = 'button';
      el.title = '复制链接 · ' + url.href;
      if (token.type === 'link' && token.tokens?.length) children(el,token.tokens);
      else el.append(label || url.hostname);
      el.append(icon('copy'));
      el.onclick = () => copy(url.href);
      return el;
    }
    function render(t) {
      switch (t.type) {
        case 'def': case 'space': return null;
        case 'heading': return children(node('h' + t.depth),t.tokens);
        case 'paragraph': return children(node('p'),t.tokens);
        case 'blockquote': case 'strong': case 'em': case 'del':
          return children(node(t.type),t.tokens);
        case 'hr': case 'br': return node(t.type);
        case 'table': return table(t);
        case 'code': return code(t);
        case 'codespan': return node('code','',t.text);
        case 'list': {
          const list = node(t.ordered ? 'ol' : 'ul');
          if (t.ordered) list.start = t.start;
          for (const item of t.items)
            list.append(children(node('li',item.task ? 'md-task' : ''),item.tokens));
          return list;
        }
        case 'checkbox': {
          const check = node('input');
          check.type = 'checkbox';
          check.checked = t.checked;
          check.disabled = true;
          return check;
        }
        case 'image': case 'link': return link(t);
        case 'text': return t.tokens ? children(document.createDocumentFragment(),t.tokens) : unescapeText(t.text);
        case 'escape': return t.text;
        case 'html': return /^<br\s*\/?>$/i.test(t.raw) ? node('br') : t.raw;
        default: return t.raw;
      }
    }
    return children(fragment,tokens);
  }

  // Keep a table's horizontal position and a code block's scroll offset
  // across streamed chunks, final completion and cancellation.
  function paint(target, text, copy, previous = target) {
    const selector = '.md-table,pre';
    const scrollers = previous ? [...previous.querySelectorAll(selector)] : [];
    const offsets = scrollers.map(el => [el.scrollLeft,el.scrollTop]);
    try {
      const tokens = marked.lexer(text, {gfm:true,breaks:true});
      const fragment = build(tokens,copy);
      // Leave complete paragraphs alone while a new block is growing.
      if (target === previous) {
        let index = 0;
        while (target.childNodes[index] && target.childNodes[index].isEqualNode(fragment.firstChild)) {
          fragment.firstChild.remove();
          index++;
        }
        while (target.childNodes.length > index) target.lastChild.remove();
        target.append(fragment);
      } else target.replaceChildren(fragment);
      target.classList.remove('md-plain');
    } catch {
      target.classList.add('md-plain');
      target.textContent = text;
    }
    if (!offsets.length) return;
    const restore = () => target.querySelectorAll(selector).forEach((el,i) => {
      if (offsets[i] && el !== scrollers[i]) el.scrollTo(...offsets[i]);
    });
    if (target.isConnected) restore();
    else requestAnimationFrame(() => { if (target.isConnected) restore(); });
  }
  return {paint};
})();
