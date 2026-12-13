"""Render anomalous and corrected plans through the production offscreen viewport."""
import base64
import json
import os
import struct
from pathlib import Path
from playwright.sync_api import sync_playwright, expect
from settings_smoke import FAKE_BRIDGE, UI

out = Path(__file__).parents[1] / 'artifacts/harness'
data = json.loads((out/'ui.json').read_text(encoding='utf-8-sig'))
fake=FAKE_BRIDGE.replace('hasKey:false','hasKey:true').replace("case 'permission.read':", """
      case 'cad.recheck':
        if(req.mode!=='preview'||req.ticket!==example.id)throw Error('recheck payload');
        result=window.example;break;
      case 'cad.plan':
        if(req.text==='模拟超时'&&!window.retried){window.retried=true;error='【特征规划 · 请求 2】单次模型请求超时，请延长超时。';break;}
        result=window.example;break;
      case 'cad.run':throw Error('draft executed');
      case 'permission.read':""")
fake += '\nwindow.example='+json.dumps(data[0])+';'
with sync_playwright() as pw:
    browser = pw.chromium.launch(executable_path=os.environ.get("CHROMIUM_PATH") or None,args=['--disable-gpu'])
    page = browser.new_page(viewport={'width':548,'height':865})
    page.set_default_timeout(5500)
    page.add_init_script(fake)
    errors=[]
    page.on('pageerror',lambda err:errors.append(str(err)))
    page.goto(UI)
    el=page.locator
    expect(el('#model')).to_be_enabled()
    for name in ('chair','plane'):
        case=json.loads((out/(name+'-check.json')).read_text(encoding='utf-8-sig'))
        for stage in ('before','after'):
            uri=page.evaluate('s=>PlanView.capture(s)',case[stage])
            image=base64.b64decode(uri.split(',')[1],validate=True)
            assert struct.unpack('>II',image[16:24])==(1200,960) and len(image)>11000
            (out/(name+'-'+stage+'.png')).write_bytes(image)
        assert (out/(name+'-before.png')).read_bytes()!=(out/(name+'-after.png')).read_bytes()
    page.evaluate("""()=>{example.state='draft';example.message='仅供检查 · 几何复核未通过，未执行';
      Object.assign(example.review,{mode:'image',issues:['坐垫与支柱分离'],blocked:true,summary:'支撑未接触'});}""")
    el('[data-mode=build]').click()
    el('#prompt').fill('建模')
    el('#prompt').press('Enter')
    expect(el('.review-issue')).to_contain_text('坐垫')
    expect(el('.job-code')).to_have_count(0)
    expect(el('.cad-card')).not_to_contain_text('准备运行')
    expect(el('.cad-card')).not_to_contain_text('导出 .swb')
    el('.review-detail button').click()
    expect(el('.review-detail img')).to_be_visible()
    assert not page.evaluate("JSON.stringify(localStorage).includes('data:image/png;base64')")
    el('.cad-card').get_by_text('带入问题重新规划').click()
    assert '坐垫' in el('#prompt').input_value()
    expect(el('[data-mode=preview]')).to_have_attribute('aria-pressed','true')
    el('#prompt').fill('模拟超时')
    el('#prompt').press('Enter')
    expect(el('.chat-error')).to_contain_text('请求 2')
    el('summary').filter(has_text='查看最近步骤').click()
    page.get_by_text('重新预览').click()
    expect(el('.cad-card')).to_have_count(2)
    el('.cad-card').last.get_by_text('复核此方案').click()
    expect(el('.cad-card')).to_have_count(3)
    assert page.evaluate("events.includes('cad.recheck')")
    assert not page.evaluate("events.includes('cad.run')")
    assert not errors, errors
    browser.close()
    print("PASS four-view PNG captures, draft hold, no saved PNG, visible diagnostics and preview retry")
