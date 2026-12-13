"""Exercise transient model-detail rendering, privacy and controls using the WebView bridge."""
import os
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

with sync_playwright() as pw:
    browser=pw.chromium.launch(executable_path=os.environ.get("CHROMIUM_PATH") or None,args=['--disable-gpu'])
    for width in (548,352):
        page=browser.new_page(viewport={'width':width,'height':830})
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
        panel.locator('summary').click()
        expect(el('.thinking-scroll')).to_contain_text('fixture-a <b>markup</b>')
        expect(el('.thinking-scroll')).not_to_contain_text('stale')
        page.evaluate("""()=>{
          receive('cadProgress',{id:jobId,line:'已加载 task-recovery'});
          receive('cadProgress',{id:jobId,line:'请求 2 · 特征规划'});
          receive('cadThinking',{id:jobId,round:2,label:'特征规划',text:'fixture-b'});
        }""")
        expect(el('.thinking-scroll')).to_be_visible()
        expect(panel).to_contain_text('task-recovery')
        expect(panel).to_contain_text('fixture-b')
        page.get_by_text('暂停',exact=True).click()
        expect(el('.job-progress')).to_contain_text('已暂停')
        page.get_by_text('继续',exact=True).click()
        expect(el('.job-progress')).to_contain_text('特征规划')
        assert page.evaluate("document.body.scrollWidth<=window.innerWidth")
        page.get_by_text('停止',exact=True).click()
        expect(el('.chat-error')).to_contain_text('用户停止')
        assert page.evaluate("events.slice(-3).join(',')==='cad.pause,cad.resume,cad.cancel'")
        assert not page.evaluate("JSON.stringify(localStorage).includes('fixture-')")
        assert not errors,errors
        page.close()
    browser.close()
print('PASS collapsed provider stream, live updates, privacy, task-recovery label and pause/resume/stop at both widths')
