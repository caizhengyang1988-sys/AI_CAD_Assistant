"""Run the embedded DSH worker under the production page and CSP, with mock IPC."""
import os
from playwright.sync_api import sync_playwright
from settings_smoke import FAKE_BRIDGE, UI

BRIDGE = FAKE_BRIDGE.replace("if (action === 'chat')", """
    if (action === 'dsh') {
      const m=JSON.parse(value);
      const {action,id,seq}=m;
      window.calls.push(m);
      let result;
      switch(action) {
        case 'infer':
          if(id==='cancel') {receive('dshStop',{id});return;}
          result={candidate:'{}'};break;
        case 'review':
          result=seq===2?{stage:'design',design:{title:'测试',skills:['furniture-design']}}:
            {stage:'valid',receipt:'test'};break;
        case 'skills':result={ok:true};break;
        case 'submit':
          result={accepted:true};break;
        case 'fault': case 'done': case 'exhausted':
          receive('dshStop',{id});return;
        default:throw Error('Unexpected worker message');
      }
      receive('dshResult',{id,seq,result});
      return;
    }
    if (action === 'chat')""")

with sync_playwright() as p:
    browser = p.chromium.launch(executable_path=os.environ.get('CHROMIUM_PATH') or None,
                                args=['--disable-gpu'])
    try:
        page = browser.new_page()
        errors, external = [], []
        page.on('pageerror', lambda err: errors.append(str(err)))
        page.on('request', lambda req: external.append(req.url) if req.url.startswith('http') else None)
        page.set_default_timeout(7000)
        page.add_init_script(BRIDGE)
        page.goto(UI)

        def run(name, terminal):
            page.evaluate("""id=>{
              window.calls=[];
              receive('dshStart',{id,model:'test',text:'圆柱体直径10mm，高20mm',
                    version:id==='wrong'?'0.0':'0.3.0-rc.2'});
            }""", name)
            page.wait_for_function("end=>calls.at(-1)?.action===end", arg=terminal)
            messages = page.evaluate('calls')
            assert all(m["id"] == name for m in messages)
            return messages

        assert len(run("wrong", "fault")) == 1
        assert len(run("cancel","infer"))==1
        msgs=run("next","done")
        assert [m["action"] for m in msgs]==["infer","review","skills","infer","review","submit","done"]
        assert "furniture-design" in msgs[2]["skills"]
        assert "靠背" in msgs[3]["instruction"]
        assert msgs[-1]["version"] == "0.3.0-rc.2"
        page.evaluate("window.CadDshBundle={...CadDshBundle,worker:CadDshBundle.worker+' '}")
        assert len(run("corrupt", "fault")) == 1
        assert page.evaluate("!events.includes('cad.run') && !scriptRuns")
        assert not errors and not external, (errors, external)
        print("PASS DSH in Chromium: CSP, digest, version, cancel, restart, planning, no script dispatch or network")
    finally:
        browser.close()
