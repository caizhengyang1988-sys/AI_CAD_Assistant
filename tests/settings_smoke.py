"""Exercise the WebView interface with in-memory, synthetic host replies."""
from pathlib import Path
import os
from playwright.sync_api import sync_playwright, expect

UI = (Path(__file__).parents[1] / 'src/UI/index.html').resolve().as_uri()
FAKE_BRIDGE = """
window.chrome ||= {};
const profiles = {}, listeners = [];
let saved = {path:'',module:'Module1',procedure:'main',unload:true};
const status = {connected:false,pid:345,revision:'31.5.0'};
window.events = [];
window.receive = (type, value) => listeners.forEach(cb => cb({data:{type,value}}));
window.chrome.webview = {
  addEventListener(type,cb){listeners.push(cb);},
  postMessage({action,value}) {
    if (action !== 'settings') return;
    const req = JSON.parse(value);
    const {id,op,model} = req;
    events.push(op);
    let result, error;
    if (op.startsWith('model.')) {
      if (op === 'model.clear') delete profiles[model];
      if (op === 'model.save') profiles[model] = {endpoint:req.endpoint,hasKey:
        !req.deleteKey && !!(req.key || profiles[model]?.hasKey)};
      result = profiles[model] || {endpoint:'',hasKey:false};
    } else switch (op) {
      case 'sw.read':result={config:saved,status}; break;
      case 'sw.connect':status.connected=true;result=status; break;
      case 'sw.disconnect':status.connected=false;result=status; break;
      case 'sw.pick':result={...saved,path:'C:/Macros/Fixture.swp'}; break;
      case 'sw.entries':result=['Feature.Edit','TestModule.main']; break;
      case 'sw.save':result=saved={...req,path:'C:/Macros/Fixture.swp'};break;
      case 'sw.run':result={ran:false};break;
    }
    receive('settings',{id,result,error});
  }
};
"""


def verify(browser, width=548, height=815):
    page = browser.new_page(viewport={'width':width,'height':height})
    page.set_default_timeout(4000)
    errors = []
    page.on("pageerror", lambda e: errors.append(str(e)))
    page.on("request", lambda r: errors.append(r.url) if r.url.startswith("http") else None)
    page.add_init_script(FAKE_BRIDGE)
    page.goto(UI)
    el = page.locator

    def shot(name):
        if 'CAPTURE_DIR' in os.environ:
            page.mouse.move(5, 5)
            page.screenshot(path=str(Path(os.environ['CAPTURE_DIR']) / (str(width) + name + '.png')))

    expect(el('#sw-label')).to_have_text('未连接SOLIDWORKS')
    el('#model').click()
    expect(el('.configure')).to_have_count(4)
    shot('menu')
    page.keyboard.press('ArrowRight')
    expect(el('.configure').first).to_be_focused()
    el('.configure').nth(1).click()
    expect(el('#api-model')).to_have_text('DeepSeek V4.1 Pro')
    expect(el('#model-name')).to_have_text('DeepSeek V4.1 Flash')
    el('#api-url').fill('ftp://invalid.example')
    el('#api-save').click()
    expect(el('#api-feedback')).to_be_visible()
    el('#api-url').fill('https://api.example.com/v1')
    el('#api-key').fill('synthetic-test-value')
    expect(el('#api-key')).to_have_attribute('type','password')
    el('#reveal').click()
    expect(el('#api-key')).to_have_attribute('type','text')
    el('#reveal').click()
    shot('api')
    el('#api-save').click()
    expect(el('#api-dialog')).to_be_hidden()
    assert not page.evaluate("JSON.stringify(localStorage).includes('synthetic-test-value')")
    el('#model').click()
    el('.configure').first.click()
    expect(el('#api-url')).to_have_value('')
    page.keyboard.press('Escape')
    el('#model').click()
    el('.configure').nth(1).click()
    expect(el('#api-url')).to_have_value('https://api.example.com/v1')
    expect(el('#api-key')).to_have_value('')
    expect(el('#api-state')).to_have_text('已配置')
    el('#api-url').fill('http://localhost:8090/v1')
    el('#api-save').click()
    expect(el('#api-feedback')).to_contain_text('更换地址')
    el('#api-delete').check()
    el('#api-save').click()
    el('#model').click()
    el('.configure').nth(1).click()
    expect(el('#api-state')).to_have_text('未配置')
    el('#api-clear').click()
    el('#api-clear').click()
    expect(el('#api-dialog')).to_be_hidden()
    print('PASS',width,'API isolation, keyboard, validation, key editing and clear')
    el('#sw-status').click()
    expect(el('#sw-run')).to_be_disabled()
    shot('sw')
    el('#sw-connect').click()
    expect(el('#sw-label')).to_have_text('已连接SOLIDWORKS')
    el('#sw-browse').click()
    el('#sw-entries').click()
    expect(el('#sw-module')).to_have_value('TestModule')
    expect(el('#sw-procedure')).to_have_value('main')
    el('#sw-entry-list').select_option('Feature.Edit')
    expect(el('#sw-procedure')).to_have_value('Edit')
    el('#sw-save').click()
    expect(el('#sw-run')).to_be_enabled()
    el('#sw-procedure').fill('Other')
    expect(el('#sw-run')).to_be_disabled()
    el('#sw-procedure').fill('Edit')
    assert 'sw.run' not in page.evaluate('events')
    el('#sw-run').click()
    expect(el('#sw-feedback')).to_contain_text('取消')
    el('#sw-connect').click()
    expect(el('#sw-label')).to_have_text('未连接SOLIDWORKS')
    el('#sw-connect').click()
    page.evaluate("receive('swStatus',{connected:false})")
    expect(el('#sw-run')).to_be_disabled()
    expect(el('#sw-label')).to_have_text('未连接SOLIDWORKS')
    assert page.evaluate("document.querySelector('#sw-dialog').scrollWidth <= document.querySelector('#sw-dialog').clientWidth")
    assert not errors, errors
    print('PASS',width,'connect, entry selection, dirty state, cancellation and disconnect')
    page.close()


if __name__ == '__main__':
    with sync_playwright() as p:
        browser = p.chromium.launch(executable_path=os.environ.get('CHROMIUM_PATH') or None,
                                    args=['--disable-gpu'])
        try:
            verify(browser)
            verify(browser,352,452)
        finally:
            browser.close()
