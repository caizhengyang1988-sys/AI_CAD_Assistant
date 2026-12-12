// A session owns its composer, its turns.
window.ChatStore = function(models, warn) {
  const key = 'cad-assistant.sessions.v1';
  const blank = model => ({
    id: crypto.randomUUID(), model, draft:'', files:[], turns:[], updated:Date.now()
  });
  const legacy = {'DeepSeek V4.1 Flash':'ds-flash', 'DeepSeek V4.1 Pro':'ds-pro',
    'Qwen3':'qwen3', '本地模型':'local'};
  const resolve = key => models.includes(key) ? key : models.includes(legacy[key]) ? legacy[key] : models[0];
  let sessions = [], active;
  try {
    const data = JSON.parse(localStorage.getItem(key) || '{}');
    sessions = (data.sessions || []).filter(s => Array.isArray(s.turns) && Array.isArray(s.files));
    for (const s of sessions) {
      s.model = resolve(s.model);
      delete s.pending;
      for (const t of s.turns) {
        if (t.cad) t.progress='';
        if (t.state === 'running') t.state = 'stopped';
      }
    }
    active = sessions.find(s => s.id === data.active) || blank(resolve(data.model));
  } catch {
    sessions = [];
    active = blank(models[0]);
    warn('本地记录不可用，当前对话仅在本次运行中保留。');
  }

  function save(touch = false) {
    if (touch) {
      active.updated = Date.now();
      sessions = sessions.filter(s => s.id !== active.id);
      if (active.turns.length || active.draft.trim() || active.files.length) sessions.unshift(active);
      sessions.length = Math.min(sessions.length, 30);
    }
    try {
      localStorage.setItem(key, JSON.stringify({sessions, active:active.id, model:active.model}));
    } catch { warn('未能保存本地记录。请检查存储空间或删除不需要的历史对话。'); }
  }
  return {
    get active() { return active; },
    get sessions() { return sessions; },
    save,
    select(id) {
      active = sessions.find(s => s.id === id) || blank(active.model);
      save();
    },
    remove(id) {
      sessions = sessions.filter(s => s.id !== id);
      if (active.id === id) active = blank(active.model);
      save();
    }
  };
};
