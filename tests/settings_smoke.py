"""Exercise the WebView interface with in-memory, synthetic host replies."""
from pathlib import Path
import os
from playwright.sync_api import sync_playwright, expect

UI = (Path(__file__).parents[1] / 'src/UI/index.html').resolve().as_uri()
FAKE_BRIDGE = """
window.chrome ||= {};
const listeners = [];
const makeDefault = (id, i) => ({
  id, endpoint:'https://api.deepseek.com', hasKey:false, contextId:id,
  options:{name:i?'DeepSeek V4 Pro':'DeepSeek V4.1 Flash', icon:'deepseek',
    modelId:i?'deepseek-v4-pro':'deepseek-flash', thinking:'disabled'}
});
let profiles = ['ds-flash','ds-pro'].map(makeDefault);
window.chatRequests = [];
window.cancelled = [];
let saved = {path:'',module:'Module1',procedure:'main',unload:true};
const status = window.fixtureStatus = {connected:false,pid:345,revision:'31.5.0'};
window.events = [];
window.scriptRuns = 0;
window.connectionFails = false;
const success = () => {
  scriptRuns++;
  return {ran:true,name:'Cube10mm.swb',entry:'Module1.main',pid:345};
};
let permission = {fullAccess:false};
window.receive = (type, value) => listeners.forEach(cb => cb({data:structuredClone({type,value})}));
window.chrome.webview = {
  addEventListener(type,cb){listeners.push(cb);},
  postMessage({action,value}) {
    if (action === 'chat') {
      const req = JSON.parse(value);
      if (req.probe) receive('chat',{id:req.id,done:true,ms:31});
      else chatRequests.push(req);
      return;
    }
    if (action === 'cancelChat') cancelled.push(Number(value));
    if (action !== 'settings') return;
    const req = JSON.parse(value);
    const {id,op,model} = req;
    events.push(op);
    let result, error;
    if (op.startsWith('model.')) {
      const index = profiles.findIndex(p => p.id === model);
      if (op === 'model.clear') {
        if (index < 2) profiles[index] = makeDefault(model,index);
        else profiles.splice(index,1);
      }
      if (op === 'model.save') {
        const old = profiles[index];
        result = {id:model || 'fixture-'+id, endpoint:req.endpoint, options:req.options,
          contextId:old?.endpoint === req.endpoint ? old.contextId : 'context-'+id,
          hasKey: !req.deleteKey && !!(req.key || old?.hasKey)};
        if (old) profiles[index] = result;
        else profiles.push(result);
      } else result = profiles;
    } else switch (op) {
      case 'permission.read':result=permission;break;
      case 'permission.set':result=permission={fullAccess:req.mode==='full'};break;
      case 'sw.read':result={config:saved,status}; break;
      case 'sw.connect':
        if (connectionFails) {error='未连接到 SOLIDWORKS。';break;}
        status.connected=true;result=status; break;
      case 'sw.script': result=status.connected ? success() :
        {connect:true,ticket:'selected-once',name:'Cube10mm.swb'};break;
      case 'sw.resume':
        if (req.ticket!=='selected-once'||!status.connected||req.path) throw Error('Ticket mismatch');
        result=success();break;
      case 'sw.cancel':result=null;break;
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

    for mode in ('chat','preview','build'):
        el('[data-mode='+mode+']').click()
        el('#prompt').fill('生成一把椅子')
        el('#prompt').press('Enter')
        expect(el('#need-api')).to_contain_text('API 地址和 Key 尚未配置')
        expect(el('#prompt')).to_have_value('生成一把椅子')
    assert page.evaluate("!events.includes('cad.plan') && !chatRequests.length")
    el('#setup-api').click()
    expect(el('#api-dialog')).to_be_visible()
    page.keyboard.press('Escape')
    el('#hide-api').click()
    el('[data-mode=chat]').click()
    el('#prompt').fill('')
    assert el('#sw-status').bounding_box()['x'] < el('#permission').bounding_box()['x']
    expect(el('#sw-label')).to_have_text('未连接SOLIDWORKS')
    expect(el('#permission-label')).to_have_text('执行前确认')
    el('#run-script').click()
    expect(el('#sw-dialog')).to_be_visible()
    expect(el('#sw-pending-name')).to_have_text('Cube10mm.swb')
    expect(el('#sw-saved')).to_be_hidden()
    expect(el('#sw-connect')).to_have_text('连接并继续')
    shot('pending')
    el('#sw-close').click()
    page.evaluate("new Promise(done=>requestAnimationFrame(()=>requestAnimationFrame(()=>done())))")
    assert page.evaluate("events.includes('sw.cancel')")
    assert page.evaluate("scriptRuns===0 && !events.includes('sw.resume')")
    el('#permission').click()
    expect(el('#permission-menu button')).to_have_count(2)
    page.keyboard.press('ArrowDown')
    page.keyboard.press('Enter')
    expect(el('#permission-label')).to_have_text('允许完全访问')
    el('#sw-status').click()
    expect(el('#sw-policy')).to_contain_text('不再请求确认')
    page.keyboard.press('Escape')
    el('#permission').click()
    el('#permission-confirm').click()
    expect(el('#permission-label')).to_have_text('执行前确认')
    assert 'sw.run' not in page.evaluate('events')
    assert page.evaluate("document.querySelector('footer').scrollWidth <= innerWidth")
    el('#model').click()
    expect(el('.configure')).to_have_count(2)
    shot('menu')
    page.keyboard.press('ArrowRight')
    expect(el('.configure').first).to_be_focused()
    el('.configure').nth(1).click()
    expect(el('#api-model')).to_have_value('deepseek-v4-pro')
    expect(el('#api-web-search')).to_be_checked()
    expect(el('#api-review')).to_have_value('auto')
    el('#api-review').select_option('text')
    expect(el('#review-hint')).to_contain_text('不发送图片')
    el('#api-web-search').uncheck()
    expect(el('#search-hint')).to_contain_text('不请求联网工具')
    el('#icon-button').click()
    expect(el('#brand-choices button')).to_have_count(6)
    page.wait_for_function("Array.from(document.querySelectorAll('#brand-choices img')).filter(i=>i.naturalWidth>0).length===6")
    el('#brand-choices button[title="Claude"]').click()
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
    expect(el('#api-url')).to_have_value('https://api.deepseek.com')
    page.keyboard.press('Escape')
    el('#model').click()
    el('.configure').nth(1).click()
    expect(el('#api-web-search')).not_to_be_checked()
    expect(el('#api-review')).to_have_value('text')
    expect(el('#icon-button img')).to_have_attribute('src','claude.png')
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
    el('#model').click()
    expect(el('#model-menu > button:last-child')).to_have_text('新增')
    el('#new-model').click()
    expect(el('#api-web-search')).to_be_checked()
    el('#api-name').fill('自建模型')
    el('#api-model').fill('custom-v1')
    el('#api-url').fill('http://localhost:8080')
    el('#icon-button').click()
    el('#icon-choices button[title="星芒"]').click()
    el('#advanced summary').click()
    el('#api-thinking').select_option('high')
    expect(el('#api-temperature')).to_be_disabled()
    el('#api-protocol').select_option('gemini')
    expect(el('#thinking-row')).to_be_hidden()
    expect(el('#url-preview')).to_contain_text('/v1beta/models/custom-v1:streamGenerateContent?alt=sse')
    el('#api-protocol').select_option('anthropic')
    expect(el('#url-preview')).to_contain_text('/v1/messages')
    el('#api-temperature').fill('1.5')
    el('#api-save').click()
    expect(el('#api-feedback')).to_contain_text('高级参数')
    el('#api-temperature').fill('0.5')
    el('#api-key').fill('test-key')
    el('#api-test').click()
    expect(el('#api-feedback')).to_contain_text('连接成功')
    el('#api-save').click()
    expect(el('#model-name')).to_have_text('自建模型')
    expect(el('#model-icon .spark')).to_have_count(1)
    el('#model').click()
    el('.configure').last.click()
    el('#api-name').fill('新名称')
    el('#icon-button').click()
    el('#icon-file').set_input_files(str(Path(__file__).parents[1] / 'docs/home.png'))
    expect(el('#icon-button img.custom')).to_be_visible()
    el('#api-save').click()
    expect(el('#model-icon img.custom')).to_be_visible()
    el('#model').click()
    expect(el('.option-name').last).to_have_text('新名称')
    expect(el('.model-row img.custom')).to_be_visible()
    el('.configure').last.click()
    el('#api-clear').click()
    el('#api-clear').click()
    expect(el('.configure')).to_have_count(2)
    expect(el('#model-name')).to_have_text('DeepSeek V4.1 Flash')
    print('PASS',width,'add, protocol URL, numeric validation, test, name and icon changes, delete')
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
    page.keyboard.press('Escape')
    page.evaluate("window.fixtureStatus.connected=false;connectionFails=true")
    el('#add').click()
    el('#pick-script').click()
    el('#sw-connect').click()
    expect(el('#sw-feedback')).to_contain_text('未连接')
    assert page.evaluate("scriptRuns===0")
    page.evaluate("connectionFails=false")
    el('#sw-connect').click()
    expect(el('#sw-dialog')).to_be_hidden()
    expect(el('#script-result')).to_contain_text('Cube10mm.swb')
    assert page.evaluate("scriptRuns===1 && events.filter(x=>x==='sw.resume').length===1")
    el('#script-dismiss').click()
    el('#run-script').click()
    expect(el('#script-detail')).to_contain_text('Module1.main')
    assert page.evaluate("scriptRuns===2 && events.filter(x=>x==='sw.resume').length===1")
    el('#sw-status').click()
    expect(el('#sw-file')).to_have_value('C:/Macros/Fixture.swp')
    el('#sw-connect').click()
    page.keyboard.press('Escape')
    el('#permission').click()
    el('#permission-full').click()
    el('#run-script').click()
    expect(el('#sw-connect')).to_have_text('连接并运行')
    el('#sw-close').click()
    assert page.evaluate("scriptRuns===2 && chatRequests.length===0")
    assert not page.evaluate("JSON.stringify(localStorage).includes('Cube10mm.swb')")
    print('PASS',width,'quick scripts, cancel, connect retry, resume once, direct run and saved config isolation')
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
