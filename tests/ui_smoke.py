"""Run against real DOM controls in Chromium. No CAD data, network or API key is needed."""
import os
from settings_smoke import FAKE_BRIDGE
import tempfile
from pathlib import Path
from playwright.sync_api import sync_playwright, expect

UI = (Path(__file__).parents[1] / "src" / "UI" / "index.html").resolve().as_uri()


def file(name):
    return dict(name=name, mimeType="application/octet-stream", buffer=b"fixture")


def run(browser):
    errors = []
    page = browser.new_page(viewport={"width": 556, "height": 823})
    page.on("pageerror", lambda err: errors.append(str(err)))
    page.on("request", lambda req: errors.append(req.url) if req.url.startswith("http") else None)
    page.set_default_timeout(8000)
    page.goto(UI)
    get = page.locator
    box = get("#prompt")
    expect(get("#model-name")).to_have_text("DeepSeek V4.1 Flash")
    expect(get("#send")).to_be_disabled()
    get("#add").click()
    with page.expect_file_chooser() as picker:
        get("#pick-cad").click()
    assert picker.value.is_multiple()
    assert ".sldprt" in get("#input-files").get_attribute("accept")
    with tempfile.TemporaryDirectory() as folder:
        paths = [Path(folder, name) for name in ["测试零件.SLDPRT","sample.stp","bad.exe"]]
        for path in paths:
            path.write_bytes(b"fixture")
        picker.value.set_files(paths)
        expect(get("#files .chip")).to_have_count(2)
        get("#files button").last.click()
        get("#input-files").set_input_files(paths[0])
        expect(get("#files .chip")).to_have_count(1)
    get("#add").click()
    with page.expect_file_chooser() as docs:
        get("#pick-doc").click()
    docs.value.set_files(file("参考图.png"))
    expect(get("#files .chip")).to_have_count(2)
    get("#files button").last.click()
    print("PASS File chooser, filter, deduplication, multi-file, Unicode, removal")
    get("#model").click()
    page.keyboard.press("ArrowDown")
    page.keyboard.press("Enter")
    expect(get("#model-name")).to_have_text("DeepSeek V4 Pro")
    box.fill("模型")
    box.evaluate("""el => el.dispatchEvent(new KeyboardEvent('keydown', {
                     key:'Enter',isComposing:true,bubbles:true}))""")
    expect(get("#messages")).to_be_hidden()
    box.press("Shift+Enter")
    box.press_sequentially("CAD")
    expect(box).to_have_value("模型\nCAD")
    page.reload()
    expect(box).to_have_value("模型\nCAD")
    expect(get("#files .chip")).to_have_count(1)
    expect(get("#model-name")).to_have_text("DeepSeek V4 Pro")
    print("PASS Model, keyboard menu, IME event, multiline, draft and attachments restore")
    box.press("Enter")
    expect(get("#need-api")).to_be_visible()
    get("#setup-api").click()
    expect(get("#api-dialog")).to_be_visible()
    page.keyboard.press("Escape")
    expect(box).to_have_value("模型\nCAD")
    page.add_init_script(FAKE_BRIDGE.replace('hasKey:false', 'hasKey:true'))
    page.reload()
    box.press("Enter")
    expect(get(".spinner")).to_be_visible()
    assert page.evaluate("chatRequests[0].lines") == [{"role":"user", "content":"模型\nCAD"}]
    assert not page.evaluate("JSON.stringify(chatRequests).includes('SLDPRT')")
    page.evaluate("receive('chat',{id:1,search:{state:'searching'}})")
    expect(get(".answer")).to_contain_text("正在联网搜索")
    page.evaluate("receive('chat',{id:1,delta:'你好'})")
    page.evaluate("""receive('chat',{id:1,search:{state:'done',cited:true,links:[
        {title:'Docs',url:'https://example.org/guide'},{title:'Invalid',url:'javascript:void(0)'}]}})""")
    expect(get(".answer")).to_have_text("你好")
    page.evaluate("receive('chat',{id:1,delta:' **测试** <img src=x>',done:true,ms:540})")
    expect(get(".answer strong")).to_have_text("测试")
    expect(get(".answer img")).to_have_count(0)
    expect(get(".user .chip")).to_contain_text("测试零件.SLDPRT")
    page.reload()
    expect(get(".sources summary")).to_have_text("引用来源 · 1")
    get(".sources summary").click()
    expect(get(".sources button")).to_have_count(1)
    expect(get(".sources button")).to_contain_text("example.org")
    print("PASS Search progress, filtered citations and history restore")
    box.fill("接着说")
    box.press("Enter")
    assert page.evaluate("chatRequests[0].lines.map(m=>m.content)") == ["模型\nCAD","你好 **测试** <img src=x>","接着说"]
    page.evaluate("receive('chat',{id:1,error:'HTTP 401',done:true})")
    expect(get(".chat-error")).to_have_text("HTTP 401")
    get(".turn .primary").click()
    assert page.evaluate("chatRequests[1].lines.length") == 3
    page.keyboard.press("Escape")
    expect(get(".reply").last).to_contain_text("已停止")
    assert page.evaluate("cancelled") == [2]
    page.evaluate("receive('chat',{id:2,delta:'late',done:true})")
    expect(get(".reply").last).not_to_contain_text("late")
    print("PASS Text only, streaming, safe markup, multi-turn, retry, cancel and late reply")
    get("#model").click()
    get(".model-row [role=menuitemradio]").first.click()
    box.fill("切换模型")
    box.press("Enter")
    assert page.evaluate("chatRequests[2].lines.length") == 1
    get("#new").click()
    page.evaluate("receive('chat',{id:3,delta:'late',done:true})")
    expect(get("#messages article")).to_have_count(0)
    get("#history").click()
    get("#search").fill("测试零件")
    expect(get(".session")).to_have_count(1)
    get(".session>button").first.click()
    expect(get(".answer").first).to_contain_text("你好")
    get("#history").click()
    get(".session.current .icon-btn").click()
    get("#confirm-remove").click()
    expect(get(".session")).to_have_count(0)
    page.keyboard.press("Escape")
    expect(get("#welcome")).to_be_visible()
    print("PASS Context isolation, create, history, search and delete")
    page.set_viewport_size({"width":352, "height":452})
    assert page.evaluate("document.getElementById('app').scrollWidth <= innerWidth")
    get("#try-chat").click()
    box.press("Enter")
    page.evaluate("receive('chat',{id:4,delta:'hello',done:true})")
    expect(get(".reply")).to_contain_text("hello")
    assert not errors, errors
    assert not page.evaluate("events.some(x=>x.startsWith('sw.'))")
    print("PASS Compact window, shortcut, no SOLIDWORKS invocation")
    page.close()


if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=os.environ.get("CHROMIUM_PATH") or None,
                                     args=["--disable-gpu"])
        try:
            run(browser)
        finally:
            browser.close()
