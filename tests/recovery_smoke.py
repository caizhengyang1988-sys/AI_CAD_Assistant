"""Exercise transient model-detail rendering, privacy and controls using the WebView bridge."""
import os
import json
from pathlib import Path
from playwright.sync_api import sync_playwright, expect
from settings_smoke import FAKE_BRIDGE, UI

bridge = FAKE_BRIDGE.replace('hasKey:false','hasKey:true').replace("case 'permission.read':", """
      case 'cad.plan': window.jobId=id;receive('cadProgress',{id,line:'请求 1 · 需求分解'});return;
      case 'cad.pause':
      case 'cad.resume':
      case 'cad.cancel':
        if(req.cancelId!==window.jobId)throw Error('cancel id');
        if(op==='cad.cancel')receive('settings',{id:window.jobId,error:'用户停止'});
        result=true;break;
      case 'permission.read':""")

output=Path(__file__).parents[1]/'artifacts/harness'
features=json.loads((output/'chair-check.json').read_text(encoding='utf-8-sig'))['after']

with sync_playwright() as pw:
    browser=pw.chromium.launch(executable_path=os.environ.get("CHROMIUM_PATH") or None,args=['--disable-gpu'])
    for width,height in ((548,830),(352,830),(352,460),(352,620)):
        page=browser.new_page(viewport={'width':width,'height':height})
        errors=[]
        page.on('pageerror',lambda err:errors.append(str(err)))
        page.add_init_script(bridge)
        page.goto(UI)
        el=page.locator
        expect(el('#model')).to_be_enabled()
        el('#cad-example').click()
        el('#send').click()
        panel=el('.cad-thinking')
        expect(panel).to_be_visible()
        expect(el('.thinking-scroll')).not_to_be_visible()
        page.evaluate("""()=>{
          receive('cadThinking',{id:jobId+1,round:1,label:'wrong',text:'stale'});
          receive('cadThinking',{id:jobId,round:1,label:'需求分解',text:'fixture-a <b>markup</b>'});
        }""")
        expect(el('.current-result')).to_contain_text('需求分解')
        page.evaluate('''features=>{
           receive('cadGeometry',{id:jobId+1,features,parts:5,total:5,bodies:17,label:'wrong'});
           receive('cadProgress',{id:jobId,result:true,line:'分段校验通过 · 座面 · 3/5'});
           receive('cadGeometry',{id:jobId,features:features.slice(0,12),parts:3,total:5,bodies:12,label:'分部件草案 · 座面已加入'});
           receive('cadProgress',{id:jobId,line:'连续修订中 · 本地固定等待 2 秒，可暂停或停止'});
           receive('cadProgress',{id:jobId,line:'本地等待结束 · 2011 ms'});
           receive('cadProgress',{id:jobId,line:'请求 4 · 等待模型响应'});
           receive('cadProgress',{id:jobId,line:'模型请求 4 耗时 3110 ms'});
        }''',features)
        expect(el('.current-result')).to_contain_text('座面')
        expect(el('.live-stage')).to_contain_text('3/5')
        expect(el('.live-scene canvas')).to_be_visible()
        expect(el('.thinking-scroll')).not_to_be_visible()
        page.wait_for_function("document.querySelector('.live-scene canvas').toDataURL().length>2000")
        before=el('.live-scene canvas').evaluate("c=>c.toDataURL()")
        page.evaluate('''features=>{
           receive('cadProgress',{id:jobId,line:'请求 5 · 几何复核'});
           receive('cadGeometry',{id:jobId,features,parts:5,total:5,bodies:17,label:'方案 2 · 待复核'});
           receive('cadProgress',{id:jobId,result:true,line:'第 2 轮 · 17 个实体 · 1 组空间连通区域'});
           receive('cadProgress',{id:jobId,line:'模型正在复核四视图与部件关系'});
        }''',features)
        expect(el('.current-result')).to_contain_text('17 个实体')
        expect(el('.live-stage')).to_contain_text('5/5')
        page.wait_for_function("before=>document.querySelector('.live-scene canvas').toDataURL()!==before",arg=before)
        assert page.evaluate('''()=>{
          const v=document.querySelector('#viewport').getBoundingClientRect();
          return ['.current-result','.live-scene canvas','.cad-thinking','.cad-controls'].every(sel=>{
            const box=document.querySelector(sel).getBoundingClientRect();
            return box.top>=v.top && box.bottom<=v.bottom+1;
          })
        }'''), (width,height)
        if height==830:
            page.screenshot(path=output/('progress-'+str(width)+'.png'))
        panel.locator('summary').click()
        expect(el('.thinking-scroll')).to_contain_text('fixture-a <b>markup</b>')
        expect(el('.thinking-scroll')).not_to_contain_text('stale')
        expect(el('.thinking-scroll')).to_contain_text('本地等待结束')
        expect(el('.thinking-scroll')).to_contain_text('模型请求 4 耗时')
        expect(el('.current-result')).to_contain_text('17 个实体')
        el('.thinking-scroll').evaluate('log=>log.scrollTop=0')
        page.evaluate("""()=>{
          receive('cadProgress',{id:jobId,line:'已加载 task-recovery'});
          receive('cadProgress',{id:jobId,line:'请求 6 · 特征规划'});
          receive('cadThinking',{id:jobId,round:2,label:'特征规划',text:'fixture-b'});
          receive('cadThinking',{id:jobId,round:2,label:'特征规划',append:true,text:'-append'});
        }""")
        expect(el('.thinking-scroll')).to_be_visible()
        expect(panel).to_contain_text('task-recovery')
        expect(panel).to_contain_text('fixture-b-append')
        assert el('.thinking-scroll').evaluate('log=>log.scrollTop')==0
        panel.locator('summary').click()
        expect(el('.current-result')).to_contain_text('17 个实体')
        page.evaluate('''()=>{
          for(let n=3;n<=16;n++)receive('cadThinking',{id:jobId,round:n,label:'测试',text:'fixture-'+n});
        }''')
        expect(el('.thinking-scroll')).not_to_be_visible()
        panel.locator('summary').click()
        expect(el('.thinking-scroll section')).to_have_count(16)
        expect(panel).to_contain_text('fixture-a')
        expect(panel).to_contain_text('fixture-16')
        page.get_by_text('暂停',exact=True).click()
        expect(el('.job-progress')).to_contain_text('已暂停')
        page.get_by_text('继续',exact=True).click()
        expect(el('.job-progress')).to_contain_text('特征规划')
        assert page.evaluate("document.body.scrollWidth<=window.innerWidth")
        page.get_by_text('停止',exact=True).click()
        expect(el('.chat-error')).to_contain_text('用户停止')
        expect(el('.live-scene canvas')).to_have_count(1)
        expect(el('.live-stage')).to_contain_text('仅供查看')
        assert not page.locator('.cad-card').count()
        assert page.evaluate("events.slice(-3).join(',')==='cad.pause,cad.resume,cad.cancel'")
        assert not page.evaluate("JSON.stringify(localStorage).includes('fixture-')")
        assert not errors,errors
        print('PASS live summaries, geometry, timing isolation and full history',width,height)
        page.close()
    browser.close()
print('PASS collapsed provider stream, live updates, privacy, task-recovery label and pause/resume/stop at both widths')
