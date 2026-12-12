"""Exercise the actual streaming and history paths with deterministic text."""
import os
from playwright.sync_api import sync_playwright, expect
from settings_smoke import FAKE_BRIDGE, UI

FENCE = chr(96) * 3
SOURCE = '''## 结果摘要

| 项目 | 单位 | 初值 | 终值 | 变化量 | 状态 |
|:---|:---:|---:|---:|---:|:---:|
| **长度** | mm | 50 | 55 | +10% | 完成 |
| a\\|b | mm | 10 | 8 | -20% | 复核 |
'''
EXTRA = '''
### 建议
> **请检查** *单位* 和 ~~旧值~~。

1. 导入数据
   - 确认来源
2. 执行校验

- [x] 已保存
- [ ] 待复核

---

正文 &amp; `x < y`<br>第二行

''' + FENCE + '''python
print("## 不解析")
''' + FENCE + '''

[参考](https://example.org/guide)
![示意图](https://example.org/image.png)
[无效地址](javascript:alert(1))

<img src="https://example.org/" onerror="window.bad=true">
<script>window.bad=true</script>
'''


def verify(browser, width):
    errors = []
    page = browser.new_page(viewport={"width":width, "height":720})
    page.on("pageerror", lambda err: errors.append(str(err)))
    page.on("request", lambda req: errors.append(req.url) if req.url.startswith("http") else None)
    page.add_init_script(FAKE_BRIDGE.replace("hasKey:false", "hasKey:true"))
    page.set_default_timeout(4000)
    page.goto(UI)
    el = page.locator
    page.evaluate("""() => {
        window.copied = [];
        CadPlatform.copy = value => copied.push(value);
        CadPlatform.save = value => window.transcript = value;
    }""")
    el("#prompt").fill("# 保留我的原文")
    el("#prompt").press("Enter")
    expect(el(".bubble")).to_have_text("# 保留我的原文")
    expect(el(".bubble h1")).to_have_count(0)

    def delta(text, done=False):
        page.evaluate("v => receive('chat',v)", {"id":1,"delta":text,"done":done})

    # Split inside the divider and an inline strong span.
    pos = SOURCE.index('|---:') + 2
    pos2 = SOURCE.index('长度') + 1
    delta(SOURCE[:pos])
    expect(el(".running h2")).to_have_text("结果摘要")
    delta(SOURCE[pos:pos2])
    expect(el(".running th")).to_have_count(6)
    delta(SOURCE[pos2:])
    expect(el(".running tbody tr")).to_have_count(2)
    expect(el(".answer td strong")).to_have_text("长度")
    expect(el(".answer tbody tr").last.locator("td").first).to_have_text("a|b")
    expect(el("th").nth(1)).to_have_css("text-align","center")
    expect(el("td").nth(2)).to_have_css("text-align","right")
    assert page.evaluate("document.querySelector('#viewport').scrollWidth<=document.querySelector('#viewport').clientWidth")
    if width < 400:
        assert el(".md-table").evaluate("el => el.scrollWidth > el.clientWidth")
        el(".md-table").evaluate("el => {el.scrollLeft=80}")
        delta("| 最后一行 | mm | 0 | 0 | 0 | OK |\n")
        expect(el(".running tbody tr")).to_have_count(3)
        assert el(".md-table").evaluate("el => el.scrollLeft") == 80
    delta(EXTRA,True)
    expect(el(".answer-finished h3")).to_have_text("建议")
    if width < 400:
        page.wait_for_function("document.querySelector('.md-table').scrollLeft===80")
    expect(el(".answer blockquote em")).to_have_text("单位")
    expect(el(".answer del")).to_have_text("旧值")
    expect(el(".answer ol ul li")).to_have_text("确认来源")
    expect(el(".answer .md-task input").first).to_be_checked()
    expect(el(".answer hr")).to_have_count(1)
    expect(el(".answer code")).to_have_text("x < y")
    expect(el(".answer code + br")).to_have_count(1)
    expect(el(".answer pre")).to_have_text('print("## 不解析")')
    expect(el(".answer img,.answer script,.answer a")).to_have_count(0)
    expect(el(".answer .md-link")).to_have_count(2)
    assert not page.evaluate("window.bad")
    el(".answer .md-link").first.click()
    el(".code-head button").click()
    el(".who [aria-label='复制回复']").click()
    el(".who [aria-label='导出对话']").click()
    copied = page.evaluate("copied")
    assert copied[:2] == ["https://example.org/guide", 'print("## 不解析")']
    assert copied[2].startswith(SOURCE) and copied[2].endswith(EXTRA)
    assert copied[2] in page.evaluate("transcript").replace('\r\n','\n')
    page.reload()
    expect(el(".answer h2")).to_have_text("结果摘要")
    expect(el("th")).to_have_count(6)
    el("#prompt").fill("追问")
    el("#prompt").press("Enter")
    assert page.evaluate("chatRequests[0].lines[1].content") == copied[2]
    delta('\n\n'.join('#' * i + ' Level ' + str(i) for i in range(1,7)))
    expect(el(".running h6")).to_have_text("Level 6")
    page.keyboard.press("Escape")
    for i in range(1,7):
        expect(el(f".stopped h{i}")).to_have_text("Level " + str(i))
    assert not errors, errors
    print("PASS",width,"Markdown streaming, table scrolling, literal HTML, copy/export, restore, context and cancel")
    page.close()


if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=os.environ.get("CHROMIUM_PATH") or None,
                                     args=["--disable-gpu"])
        try:
            verify(browser,548)
            verify(browser,352)
        finally:
            browser.close()
