// All network traffic is owned by the native host. The page receives only
// final-answer text and status events, never a stored credential.
window.ChatTransport = (() => {
  const host = window.chrome?.webview;
  const pending = new Map();
  let next = 0;
  function finish(id, error, value) {
    const job = pending.get(id);
    if (!job) return;
    pending.delete(id);
    job.detach();
    if (error) job.reject(new Error(error));
    else job.resolve(value);
  }
  host?.addEventListener('message', ({data}) => {
    if (data.type !== 'chat') return;
    const {id, delta, done, ms, error} = data.value;
    if (id === 0) {
      for (const key of pending.keys()) finish(key, error);
      return;
    }
    if (data.value.search) pending.get(id)?.onSearch(data.value.search);
    if (delta) pending.get(id)?.emit(delta);
    if (done) finish(id, error, ms);
  });
  function run(body, signal, emit = () => {}, onSearch = () => {}) {
    if (!host) return Promise.reject(new Error('请使用 Windows 桌面程序发送 API 请求。'));
    const id = ++next;
    return new Promise((resolve, reject) => {
      const abort = () => {
        finish(id, '请求已停止');
        host.postMessage({action:'cancelChat', value:String(id)});
      };
      pending.set(id, {resolve, reject, emit, onSearch, detach:() => signal.removeEventListener('abort', abort)});
      if (signal.aborted) { abort(); return; }
      signal.addEventListener('abort', abort, {once:true});
      try { host.postMessage({action:'chat', value:JSON.stringify({id, ...body})}); }
      catch { finish(id, '无法发送请求，请重新打开窗口。'); }
    });
  }
  function conversation(profile, turns, text) {
    // Skip failed, cancelled, legacy demo and other destinations' turns.
    const lines = [{role:'user', content:text}];
    let size = text.length;
    for (let i = turns.length - 1; i >= 0 && lines.length < 65; i--) {
      const t = turns[i];
      if (t.cad || t.state !== 'answer' || !t.body || t.contextId !== profile.contextId || t.profileId !== profile.id) continue;
      size += t.text.length + t.body.length;
      if (size > 140000) break;
      lines.unshift({role:'user', content:t.text},{role:'assistant',content:t.body});
    }
    return {model:profile.id, contextId:profile.contextId, lines};
  }
  return {run, conversation};
})();
