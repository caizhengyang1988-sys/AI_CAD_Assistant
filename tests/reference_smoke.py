"""Explicit reference choice, downsampling, profile isolation and one-shot delivery."""
import os
from pathlib import Path
from playwright.sync_api import sync_playwright, expect
from settings_smoke import FAKE_BRIDGE, UI

root = Path(__file__).parents[1] / 'artifacts/harness'
fake = FAKE_BRIDGE.replace('hasKey:false','hasKey:true').replace("case 'permission.read':", """
      case 'reference.search':
        window.searched = req;
        result=[{title:'办公椅',source:'https://upload.wikimedia.org/wikipedia/commons/example.jpg',
          image:window.sample}];break;
      case 'cad.plan':
        (window.plans ||= []).push(req);
        error='模拟响应';break;
      case 'permission.read':""")
with sync_playwright() as pw:
    browser = pw.chromium.launch(executable_path=os.environ.get('CHROMIUM_PATH') or None,args=['--disable-gpu'])
    page = browser.new_page(viewport={'width':352,'height':548})
    page.set_default_timeout(5000)
    page.add_init_script(fake)
    errors=[]
    page.on('pageerror',lambda e:errors.append(str(e)))
    page.goto(UI)
    el=page.locator
    expect(el('#model')).to_be_enabled()
    expect(el('#reference')).to_be_hidden()
    page.evaluate("""()=>{const c=document.createElement('canvas');c.width=1280;c.height=720;
        c.getContext('2d').fillRect(80,80,500,230);window.sample=c.toDataURL()}""")
    el('[data-mode=preview]').click()
    assert el('#cad-modes').evaluate("e=>e.scrollWidth<=e.clientWidth")
    el('#prompt').fill('内部尺寸 基准宽500')
    el('#reference').click()
    el('#reference-query').fill('办公椅')
    el('#reference-search').click()
    el('#reference-gallery button').click()
    expect(el('#reference-use')).to_be_enabled()
    assert page.evaluate("searched.text==='办公椅' && !JSON.stringify(searched).includes('500')")
    assert el('#reference-preview').evaluate("e=>e.naturalWidth===640 && e.naturalHeight===360")
    el('#reference-use').click()
    el('#send').click()
    expect(el('.chat-error')).to_be_visible()
    assert page.evaluate("plans[0].reference.startsWith('data:image/png;base64,') && !JSON.stringify(plans[0]).includes('wikimedia')")
    assert not page.evaluate("JSON.stringify(localStorage).includes('data:image/png;base64')")
    el('#prompt').fill('再次生成')
    el('#send').click()
    expect(el('.chat-error')).to_have_count(2)
    assert page.evaluate("!plans[1].reference")
    el('#reference').click()
    el('#reference-file').set_input_files({'name':'test.png','mimeType':'image/png',
        'buffer':__import__('base64').b64decode(page.evaluate("sample.split(',')[1]"))})
    el('#reference-use').click()
    expect(el('#reference')).to_have_text('已选图')
    el('#model').click()
    el('.model-row').nth(1).locator('[role=menuitemradio]').click()
    expect(el('#reference')).to_have_text('参考图')
    el('#reference').click()
    expect(el('#reference-search')).to_be_disabled()
    expect(el('#reference-local')).to_be_disabled()
    assert not errors,errors
    browser.close()
    print('PASS online reference selection, keyword isolation, resize, one-shot planning, local image, model isolation')
