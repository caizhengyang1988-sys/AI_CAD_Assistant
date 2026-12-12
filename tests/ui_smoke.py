"""Run against real DOM controls in Chromium. No CAD data, network or API key is needed."""
import os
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
    expect(get("#model-name")).to_have_text("DeepSeek V4.1 Pro")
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
    expect(get("#model-name")).to_have_text("DeepSeek V4.1 Pro")
    print("PASS Model, keyboard menu, IME event, multiline, draft and attachments restore")
    get("#modify").click()
    box.press("Enter")
    expect(get(".note .primary")).to_be_visible()
    expect(get(".snippet pre")).to_contain_text("Sub Main")
    expect(get(".user .chip")).to_contain_text("测试零件.SLDPRT")
    get("summary").first.click()
    expect(get("details").first.locator("p")).to_be_visible()
    page.reload()
    expect(get(".note .primary")).to_be_visible()
    box.fill("确认")
    get("#send").click()
    expect(get(".outcome")).to_contain_text("20%")
    with page.expect_download() as export:
        get(".outcome .primary").click()
    assert export.value.suggested_filename.endswith(".txt")
    assert "测试零件.SLDPRT" in export.value.path().read_text(encoding="utf-8-sig")
    get(".outcome button").last.click()
    expect(get(".outcome")).to_contain_text("已撤销")
    print("PASS Preview steps, pending plan restore, typed confirmation, export, undo")
    get("#new").click()
    get("#macro").click()
    get("#send").click()
    expect(get("#send")).to_have_attribute("aria-label","停止生成")
    page.keyboard.press("Escape")
    expect(get(".reply")).to_contain_text("已停止")
    get("#new").click()
    get("#history").click()
    get("#search").fill("测试零件")
    expect(get(".session")).to_have_count(1)
    get(".session>button").first.click()
    expect(get(".outcome")).to_contain_text("已撤销")
    get("#history").click()
    get(".session.current .icon-btn").click()
    get("#confirm-remove").click()
    expect(get(".session")).to_have_count(1)
    page.keyboard.press("Escape")
    expect(get("#welcome")).to_be_visible()
    print("PASS Stop, create, history, search and delete")
    page.set_viewport_size({"width":352, "height":452})
    assert page.evaluate("document.getElementById('app').scrollWidth <= innerWidth")
    with page.expect_file_chooser() as cad:
        get("#analyze").click()
    cad.value.set_files(file("演示.stl"))
    expect(box).to_have_value("请打开并分析所选 CAD 零件的主要特征。")
    box.press("Enter")
    expect(get(".answer")).to_contain_text("1 个附件")
    box.fill("<img src=x onerror=alert(1)>")
    box.press("Enter")
    expect(get(".bubble").last).to_have_text("<img src=x onerror=alert(1)>")
    expect(get(".bubble img")).to_have_count(0)
    get("#new").click()
    page.wait_for_timeout(600)
    expect(get("#messages article")).to_have_count(0)
    assert not errors, errors
    print("PASS Compact window, analysis shortcut, escaped text, session isolation and offline operation")
    page.close()


if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=os.environ.get("CHROMIUM_PATH") or None,
                                     args=["--disable-gpu"])
        try:
            run(browser)
        finally:
            browser.close()
