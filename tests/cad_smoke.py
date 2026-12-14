"""Exercise native job cards using the fixtures emitted by tests/Harness."""
import json
import re
import os
from pathlib import Path
from playwright.sync_api import sync_playwright, expect
from settings_smoke import FAKE_BRIDGE, UI

out = Path(__file__).parents[1]/'artifacts/harness'
data = json.loads((out/'ui.json').read_text(encoding='utf-8-sig'))
fake = FAKE_BRIDGE.replace('hasKey:false','hasKey:true').replace("case 'permission.read':", """
      case 'cad.prepare': case 'cad.plan':
        if(req.text.includes('缺失')) {error='请给出边长和单位';break;}
        result={...samples[0],preview:req.mode==='preview'};
        if(!result.preview) result.message='已生成 · 等待执行';
        break;
      case 'cad.run':
        if(req.path||req.code||req.mode||!req.ticket)throw Error('unsafe payload');
        result=status.connected?samples[1]:{connect:true};break;
      case 'cad.verify':result=samples[1];break;
      case 'cad.recent':result=samples;break;
      case 'cad.read':result=samples.find(s=>s.id===req.ticket);break;
      case 'cad.export':result=true;break;
      case 'permission.read':""")
fake += '\nwindow.samples='+json.dumps(data)+';'

def run(browser,w,h):
    errors=[]
    page=browser.new_page(viewport={'width':w,'height':h})
    page.on('pageerror',lambda err: errors.append(str(err)))
    page.add_init_script(fake)
    page.set_default_timeout(4800)
    page.goto(UI)
    el=page.locator
    expect(el('#model')).to_be_enabled()
    def shot(name):
        assert page.evaluate("document.querySelector('#app').scrollWidth<=innerWidth")
        page.screenshot(path=str(out/(name+str(w)+'.png')))
    shot('home')
    el('#cad-example').click()
    el('#prompt').press('Enter')
    expect(el('.cad-card')).to_contain_text('仅生成')
    expect(el('.cad-card')).to_contain_text('DSH 0.3.0-rc.1')
    page.wait_for_function("document.querySelector('canvas')?.width>350")
    assert page.evaluate("document.querySelector('canvas').toDataURL().length>3000")
    expect(el('.plan-list button')).to_have_count(18)
    el('summary').filter(has_text='设计参数').click()
    expect(el('.param-list input').last).to_be_disabled()
    el('.param-list input').first.fill('555')
    el('.cad-card').get_by_text('准备运行').click()
    expect(el('#prompt')).to_have_value('')
    el('.cad-card').get_by_text('按修改值重新规划').click()
    expect(el('#prompt')).to_have_value(re.compile('555 mm'))
    el('#prompt').fill('')
    el('.param-list input').first.fill('500')
    el('summary').filter(has_text='设计参数').click()
    el('.cad-card').scroll_into_view_if_needed()
    canvas=el('.cad-card canvas')
    canvas.scroll_into_view_if_needed()
    initial=canvas.evaluate('e=>e.toDataURL()')
    canvas.hover()
    page.mouse.down()
    page.mouse.move(100,150,steps=3)
    page.mouse.up()
    page.wait_for_function("img=>document.querySelector('canvas').toDataURL()!==img",arg=initial)
    el('.preview-strip button').click()
    page.wait_for_function("img=>document.querySelector('canvas').toDataURL()===img",arg=initial)
    expect(el('.cad-card')).not_to_contain_text('继续运行')
    assert not page.evaluate("events.includes('cad.run')")
    if w>400: page.evaluate("document.getElementById('viewport').scrollTop=100")
    shot('plan')
    el('.cad-card summary').last.click()
    expect(el('.job-code pre')).to_contain_text('FeatureExtrusion3')
    el('.cad-card summary').last.click()
    el('.cad-card').get_by_text('导出 .swb').click()
    assert page.evaluate("events.includes('cad.export')")
    el('.cad-card').get_by_text('准备运行').click()
    expect(el('[data-mode=build]')).to_have_attribute('aria-pressed','true')
    assert not page.evaluate("events.includes('cad.run')")
    el('[data-mode=build]').click()
    el('#prompt').press('Enter')
    expect(el('#sw-dialog')).to_be_visible()
    el('#sw-close').click()
    expect(el('.job-progress')).to_have_count(0)
    el('.cad-card').last.get_by_text('继续运行').click()
    el('#sw-connect').click()
    expect(el('.verified')).to_be_visible()
    shot('result')
    el('#task-history').click()
    expect(el('#job-list button')).to_have_count(4)
    el('#job-list button').last.click()
    expect(el('.unknown')).to_be_visible()
    el('.unknown').get_by_text('只读核对').click()
    expect(el('.unknown')).to_have_count(0)
    assert page.evaluate("events.filter(e=>e==='cad.run').length===3 && events.filter(e=>e==='cad.verify').length===1")
    el('#prompt').fill('缺失')
    el('#prompt').press('Enter')
    expect(el('.chat-error')).to_contain_text('边长')
    el('[data-mode=chat]').click()
    assert page.evaluate("ChatTransport.conversation({id:'ds-flash',contextId:'ds-flash'},JSON.parse(localStorage.getItem('cad-assistant.sessions.v1')).sessions[0].turns,'test').lines.length===1")
    assert not errors, errors
    print('PASS',w,'CAD preview, script, export, cancel connection, continue, read-only recovery and context isolation')
    page.close()

with sync_playwright() as p:
    browser=p.chromium.launch(executable_path=os.environ.get('CHROMIUM_PATH') or None,args=['--disable-gpu'])
    try:
        run(browser,548,815)
        run(browser,352,452)
    finally:
        browser.close()
