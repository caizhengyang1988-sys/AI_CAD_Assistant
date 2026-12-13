window.Models = (() => {
  const $ = id => document.getElementById(id);
  const dialog = $('api-dialog');
  const brands = {deepseek:'DeepSeek',glm:'GLM',minimax:'MiniMax',kimi:'Kimi',gpt:'GPT',claude:'Claude'};
  const builtin = {bot:'助手',spark:'星芒',chip:'芯片',cube:'立方体',leaf:'叶片',sun:'太阳',star:'星星'};
  const defaults = {name:'', modelId:'', icon:'bot', protocol:'chat', auth:'auto', exact:false,
    reviewMode:"auto", webSearch:true, stream:true, timeout:120, temperature:null, topP:null, maxTokens:null, system:'', thinking:'default'};
  const preview = () => ['ds-flash','ds-pro'].map((id,i) => ({
    id, endpoint:'https://api.deepseek.com', hasKey:false, contextId:id,
    options:{...defaults,name:i?'DeepSeek V4 Pro':'DeepSeek V4.1 Flash', icon:'deepseek',
      modelId:i?'deepseek-v4-pro':'deepseek-flash', thinking:'disabled'}
  }));
  const fields = {name:'api-name',modelId:'api-model',protocol:'api-protocol',auth:'api-auth',
    timeout:'api-timeout',temperature:'api-temperature',topP:'api-top-p',maxTokens:'api-limit',
    reviewMode:'api-review',webSearch:'api-web-search',system:'api-system',thinking:'api-thinking',exact:'api-exact',stream:'api-stream'};
  let items = preview(), profile, icon, clearPending, probe, notify, request, changed, saving = false;
  const desktop = !!window.chrome?.webview;
  const get = id => items.find(x => x.id === id) || items[0];
  const preset = id => ['ds-flash','ds-pro'].includes(id);
  function feedback(text = '', kind = '') {
    const msg = $('api-feedback');
    msg.className = 'feedback ' + kind;
    msg.hidden = !text;
    msg.textContent = text;
  }
  function reveal(on) {
    $('api-key').type = on ? 'text' : 'password';
    $('reveal').replaceChildren(Views.icon(on ? 'eye-off':'eye'));
    $('reveal').title = on ? '隐藏新密钥' : '显示新密钥';
    $('reveal').setAttribute('aria-label',$('reveal').title);
  }
  function choose(value) {
    icon = value;
    $('icon-button').replaceChildren(Views.modelIcon(value),Views.icon('down'));
    function choice([name,label]) {
      const el = Views.tool(label,'cube', () => {
        choose(name); showIcons(false); update();
      });
      el.replaceChildren(Views.modelIcon(name));
      el.setAttribute('aria-pressed', String(value === name));
      if (brands[name]) el.append(Views.node('span','',label));
      return el;
    }
    $('brand-choices').replaceChildren(...Object.entries(brands).map(choice));
    $('icon-choices').replaceChildren(...Object.entries(builtin).map(choice));
  }
  function showIcons(open) {
    $('icon-picker').hidden = !open;
    $('icon-button').setAttribute('aria-expanded', String(open));
  }
  async function importIcon() {
    const file = $('icon-file').files[0];
    $('icon-file').value = '';
    if (!file) return;
    if (!['image/png','image/webp','image/jpeg'].includes(file.type) || file.size > 2097152)
      return feedback('请选择 2 MB 以内的 PNG、JPG 或 WebP 图片。','error');
    const origin = profile;
    try {
      const bitmap = await createImageBitmap(file);
      const canvas = document.createElement('canvas');
      canvas.width = canvas.height = 96;
      const k = 96 / Math.max(bitmap.width, bitmap.height);
      canvas.getContext('2d').drawImage(bitmap,(96-bitmap.width*k)/2,(96-bitmap.height*k)/2,
        bitmap.width*k,bitmap.height*k);
      bitmap.close();
      if (profile !== origin || !dialog.open) return;
      choose(canvas.toDataURL('image/png'));
      showIcons(false);
      update();
    } catch { feedback('无法读取此图标，请换一张图片。','error'); }
  }
  function previewUrl() {
    let root = $('api-url').value.trim().replace(/\/+$/,'');
    if (!root) return '';
    let url;
    try { url = new URL(root); } catch { return ''; }
    if (!/^https?:\/\//i.test(root) || url.username || url.password || /[\s?#\\]/.test(root)) return '';
    const proto = $('api-protocol').value, bare = url.pathname === '/';
    if (!$('api-exact').checked) {
      if (proto === 'gemini') {
        if (!/:(streamG|g)enerateContent$/.test(root)) root += (bare ? '/v1beta' : '') + '/models/' +
          encodeURIComponent($('api-model').value.trim() || 'MODEL') +
          ($('api-stream').checked ? ':streamGenerateContent' : ':generateContent');
      } else {
        const suffix = {chat:'/chat/completions',responses:'/responses',anthropic:'/messages'}[proto];
        if (!root.toLowerCase().endsWith(suffix)) {
          if ((proto === 'anthropic' && !root.endsWith('/v1')) || (bare && url.hostname !== 'api.deepseek.com')) root += '/v1';
          root += suffix;
        }
      }
    } else root = $('api-url').value.trim();
    return root + (proto === 'gemini' && root.endsWith(':streamGenerateContent') ? '?alt=sse' : '');
  }
  function update() {
    clearPending = false;
    feedback();
    $('api-clear').textContent = preset(profile.id) ? '重置' : '删除';
    $('api-state').textContent = $('api-delete').checked ? '待删除' : $('api-key').value ?
      '待保存' : profile.hasKey ? '已配置' : '未配置';
    const url = previewUrl();
    $('url-preview').textContent = url ? 'POST  ' + url : '填写基础地址，或勾选完整地址直接使用请求路径';
    const insecure = url.startsWith('http://') && !['localhost','127.0.0.1','[::1]'].includes(new URL(url).hostname);
    $('url-preview').classList.toggle('warning',insecure);
    if (insecure) $('url-preview').textContent += ' · HTTP 明文传输，请仅用于可信网络。';
    const chat = $('api-protocol').value === 'chat';
    const id = $('api-model').value.toLowerCase().trim();
    const official = url && new URL(url).hostname === 'api.deepseek.com';
    const flash = (official || chat) && ['deepseek-flash','deepseek-v4-flash'].includes(id);
    const pro = official && id === 'deepseek-v4-pro' && chat && new URL(url).origin === 'https://api.deepseek.com' &&
      ['auto','bearer'].includes($('api-auth').value);
    const review=$('api-review').value;
    const image=review==='image'||(review==='auto'&&official&&url.startsWith('https://')&&
      ['chat','responses'].includes($('api-protocol').value)&&['deepseek-flash','deepseek-v4-flash','deepseek-v4-flash-vision-exp'].includes(id));
    $('review-hint').textContent=review==='local'?'只检查数量和空间连通性，不判断外观和缺失部件。':
      (image?'向当前模型发送几何四视图和尺寸，不截取桌面。':'向当前模型发送结构、尺寸及空间检查结果，不发送图片。')+'最多两次自动修订，可能额外计费。';
    const enabled = $('api-web-search').checked;
    $('search-hint').textContent = !enabled ? '不请求联网工具，仅使用对话内容。' :
      pro ? '按需调用 DeepSeek 搜索接口，可能额外计费。' :
      flash || (!official && !chat) ? '模型按需搜索。服务商可能额外计费。' :
      !id || !url ? '需要所选模型和接口支持联网搜索。' :
      '此接口未匹配到可用的搜索工具，将仅发送文字。';
    $('thinking-row').hidden = !chat;
    const thinking = chat && ['low','high','max'].includes($('api-thinking').value);
    $('api-temperature').max = $('api-protocol').value === 'anthropic' ? 1 : 2;
    $('api-temperature').disabled = $('api-top-p').disabled = thinking;
    $('api-limit').placeholder = $('api-protocol').value === 'anthropic' ? '4096' : '默认';
    $('sampling-help').textContent = thinking ? '思考开启时不发送温度和 Top P。' : '留空沿用服务端默认值。建议只调整其中一项。';
  }
  function edit(id) {
    if (dialog.open || saving || probe) return;
    profile = id ? get(id) : {id:'', endpoint:'', options:{...defaults},hasKey:false};
    $('toast').hidden = true;
    $('api-title').textContent = id ? '模型配置' : '新增模型';
    for (const [name,control] of Object.entries(fields)) {
      const input = $(control), value = profile.options[name] ?? defaults[name];
      if (input.type === 'checkbox') input.checked = !!value;
      else input.value = name==='auth' && value==='none' ? 'auto' : value ?? '';
    }
    choose(profile.options.icon);
    showIcons(false);
    $('api-url').value = profile.endpoint;
    $('api-key').placeholder = profile.hasKey ? '留空保留已保存的密钥' : '输入 API Key';
    $('api-key').value = '';
    $('api-delete-row').hidden = !profile.hasKey;
    $('api-delete').checked = false;
    $('api-key').disabled = $('reveal').disabled = false;
    $('api-clear').hidden = !id;
    $('advanced').open = false;
    reveal(false);
    update();
    lock();
    if (profile.unavailable)
      feedback('此配置无法读取。请切换到原 Windows 账户，或确认无需保留后' +
        (preset(profile.id) ? '重置' : '删除') + '该配置。','error');
    dialog.showModal();
    dialog.querySelector('.config-body').scrollTop = 0;
    if (profile.unavailable) dialog.querySelector('.dismiss').focus();
    else if (id && !profile.hasKey) $('api-key').focus({preventScroll:true});
    else $('api-name').focus({preventScroll:true});
  }
  function values() {
    const options = {icon};
    for (const [name,control] of Object.entries(fields)) {
      const el = $(control);
      if (!el.validity.valid && !el.disabled) {
        $('advanced').open = true;
        el.focus();
        throw new Error('请检查高级参数，数值必须在允许范围内。');
      }
      options[name] = el.type === 'checkbox' ? el.checked :
        el.type === 'number' ? (el.disabled || el.value === '' ? null : el.valueAsNumber) : el.value.trim();
    }
    const endpoint = $('api-url').value.trim();
    const key = $('api-key').value.trim(), deleteKey = $('api-delete').checked;
    if (!options.name || !options.modelId || /\s/.test(options.modelId)) throw new Error('请填写显示名称及不含空格的模型 ID。');
    if (!previewUrl()) throw new Error('请填写 HTTP(S) 地址，不要包含账号、密码或查询参数。');
    if (profile.hasKey && profile.endpoint !== endpoint && !deleteKey && !key)
      throw new Error('更换地址时，请重新输入密钥或勾选删除原密钥。');
    if (options.protocol !== 'chat') options.thinking = 'default';
    return {model:profile.id,options,endpoint,key,deleteKey};
  }
  function lock() {
    $('api-clear').disabled = !!probe || saving;
    $('api-fields').disabled = $('api-save').disabled = !!probe || saving || !!profile.unavailable;
    $('api-test').disabled = saving || !!profile.unavailable;
    $('api-test').textContent = probe ? '停止测试' : '测试连接';
  }
  async function test() {
    if (probe) { probe.abort(); return; }
    try {
      const draft = values();
      if(draft.deleteKey || !(draft.key || profile.hasKey))throw Error('大模型的 API 地址和 Key 尚未配置。');
      probe = new AbortController();
      lock();
      feedback('正在向所选服务发送测试消息…');
      const ms = await ChatTransport.run({probe:draft},probe.signal);
      feedback('连接成功，已收到模型回复 · ' + ms + ' ms。','success');
    } catch (e) { feedback(e.message,'error'); }
    finally { probe = null; lock(); }
  }
  async function save(remove) {
    if (probe || saving) return;
    try {
      const args = remove ? {model:profile.id} : values();
      if (!remove && items.some(p => p.id !== args.model && p.options.name === args.options.name))
        throw new Error('显示名称已存在，请换一个名称。');
      saving = true;
      lock();
      if (remove) {
        if (desktop) items = await request('model.clear',args);
        else items = preset(profile.id) ? items.map(x => x.id === profile.id ? preview().find(y => y.id === x.id) : x)
          : items.filter(x => x.id !== profile.id);
        changed();
      } else {
        const updated = desktop ? await request('model.save',args) : {
          id:args.model || crypto.randomUUID(),options:args.options,endpoint:args.endpoint,contextId:crypto.randomUUID(),
          hasKey:!args.deleteKey && !!(args.key || profile.hasKey)
        };
        if (args.model) items = items.map(x => x.id === updated.id ? updated : x);
        else items.push(updated);
        changed(!args.model ? updated.id : null);
      }
      dialog.close();
      notify(!desktop ? '浏览器仅预览，未保存密钥' : remove ? '配置已更新' : '模型配置已保存');
    } catch (e) { feedback(e.message,'error'); }
    finally { saving = false; lock(); }
  }
  async function start(transport,toast,refresh) {
    request = transport;
    notify = toast;
    changed = refresh;
    if (desktop) {
      items = await request('model.list');
      if (items.some(p => p.unavailable)) notify('部分配置无法读取，请点击相应模型的扳手查看。');
    }
    else $('api-note').textContent = '仅浏览器预览，不保存密钥。请在 Windows 程序中测试。';
    $('api-fields').oninput = e => {
      if (e.target.id === 'api-model' && !/^deepseek[-/]/i.test(e.target.value.trim()))
        $('api-thinking').value = 'default';
      update();
    };
    $('icon-button').onclick = () => showIcons($('icon-picker').hidden);
    $('icon-import').onclick = () => $('icon-file').click();
    $('icon-file').onchange = importIcon;
    $('api-save').onclick = () => save(false);
    $('api-test').onclick = test;
    $('api-clear').onclick = () => {
      if (clearPending) return save(true);
      clearPending = true;
      $('api-clear').textContent = preset(profile.id) ? '确认重置' : '确认删除';
      feedback('再次点击会清除该模型的密钥和配置。','error');
    };
    $('api-delete').onchange = () => {
      $('api-key').value = '';
      $('api-key').disabled = $('reveal').disabled = $('api-delete').checked;
      reveal(false); update();
    };
    $('reveal').onclick = () => reveal($('api-key').type === 'password');
    dialog.onclose = () => { probe?.abort(); $('api-key').value = ''; reveal(false); };
  }
  return {start, edit, get, all:() => items};
})();
