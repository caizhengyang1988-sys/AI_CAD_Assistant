// Offline fixture. Future model/CAD providers can emit the same view events.
window.PreviewProvider = (() => {
  const models = ['DeepSeek V4.1 Flash', 'DeepSeek V4.1 Pro', 'Qwen3', '本地模型'];
  const example = '请将涡轮叶片的高度增大10%，壁厚减小20%';
  const delay = (ms, signal) => new Promise((resolve, reject) => {
    if (signal.aborted) return reject(signal.reason);
    const cancel = () => { clearTimeout(timer); reject(signal.reason); };
    const timer = setTimeout(() => {
      signal.removeEventListener('abort', cancel);
      resolve();
    }, ms);
    signal.addEventListener('abort', cancel, {once:true});
  });
  // Only text for a read-only preview. No user text is inserted into code.
  function sample(blade) {
    return [
      "' 本地演示，仅打印预览信息",
      'Option Explicit',
      '',
      'Public Sub Main()',
      '    Dim task As String',
      '    task = "Preview only"',
      '    Debug.Print task',
      '    Call PreviewSelection',
      '    Call PreviewChanges',
      'End Sub',
      '',
      'Private Sub PreviewSelection()',
      '    Debug.Print "Selection preview"',
      'End Sub',
      '',
      'Private Sub PreviewChanges()',
      ...(blade ? [
        '    Debug.Print "叶身高度 +10%"',
        '    Debug.Print "关联特征预览"',
        '    Debug.Print "壁厚 -20%"'
      ] : ['    Debug.Print "Feature changes"']),
      '    Debug.Print "No file changes"',
      'End Sub'
    ].join('\n');
  }

  async function run(request, emit, signal) {
    const {text, model, files, pending} = request;
    const step = async (label, tool, detail) => {
      emit({kind:'start', label, tool, detail});
      await delay(475, signal);
      emit({kind:'finish'});
    };
    if (pending && /^确认(执行)?[。！!]?$/u.test(text) && !files.length) {
      await step('确认建模需求', 'Review', pending.text);
      await step('预览特征更新', 'Preview', '以演示数据展示修改顺序，未调用 SOLIDWORKS。');
      if (pending.blade) {
        await step('预览叶身高度和关联特征', 'Height', '示例联动项包括前缘气膜孔和尾缘劈缝。');
        await step('预览壁厚变化', 'Wall', '展示壁厚减小 20% 的示例结果。');
      }
      await step('完成重建预览', 'Rebuild', '当前为本地演示，实际模型保持不变。');
      emit({kind:'result', summary:pending.blade ? '示例中叶片高度增大 10%，壁厚减小 20%。' :
        '已演示以下需求的确认和重建流程。\n' + pending.text});
      return;
    }
    if (pending && /^(取消|放弃|撤销|取消执行)[。！!]?$/u.test(text)) {
      emit({kind:'answer', body:'已取消本次预览，原始文件未发生变化。'});
      return;
    }
    if (!pending && /^(确认|确认执行|取消)$/u.test(text)) {
      emit({kind:'answer', body:'当前没有待确认的任务。请输入新的建模需求。'});
      return;
    }
    const blade = text.replace(/\s/g, '').replace(/％/g,'%') === example;
    const analyze = /分析|查看|检查|读取|打开/.test(text) && !/修改|增大|减小|生成|调整/.test(text);
    await step('整理建模需求', 'Prompt', text + '\n所选模型 · ' + model + '（本地演示）');
    if (files.length) {
      await step('整理附件信息', 'FileInfo', files.map(f => f.name).join('\n') + '\n仅使用文件列表，未读取模型。');
    }
    if (analyze) {
      emit({kind:'answer', body: files.length
        ? '已添加 ' + files.length + ' 个附件。当前可以检查附件列表和对话流程。零件特征、尺寸与几何分析将在接入 SOLIDWORKS 后提供。'
        : '请通过左下角的 + 添加 CAD 文件。本地演示只展示附件信息，暂不解析零件。'});
      return;
    }
    await step('预览关联特征', 'Features', blade
      ? '叶身高度 → 前缘气膜孔、尾缘劈缝\n壁厚 → 内腔轮廓'
      : '示例流程将依次检查选择、预览变更并等待确认。');
    const code = sample(blade).split('\n');
    await step('准备 VBA 示例', 'Preview.bas', '此示例只展示代码排版和流程，不操作 CAD 文件。');
    for (let i = 1; i <= code.length; ++i) {
      emit({kind:'code', value:code.slice(0, i).join('\n')});
      await delay(56, signal);
    }
    emit({kind:'confirm', plan:{text, blade, files, model}});
  }
  return {models, example, run};
})();
