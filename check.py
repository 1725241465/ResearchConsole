"""Run manually with Python and Playwright. All simulated logs live in a temporary folder."""
import json
import tempfile
import threading
from pathlib import Path
from playwright.sync_api import sync_playwright, expect
import server

def check(page):
    errors = []
    page.on("pageerror", lambda e: errors.append(str(e)))
    page.goto(server.URL)
    expect(page.locator("#state")).to_contain_text("监听中", timeout=12000)
    for s in ["#cx", "#ag"]:
        panel = page.locator(s)
        assert panel.locator("details").count() > 0
        print(s, panel.locator(".session").text_content(), panel.locator("details").count())
        panel.locator("summary").first.click()
        expect(panel.locator("pre").first).to_be_visible()
        panel.locator("summary").first.click()
    page.locator("#focus").click()
    expect(page.locator("#focus")).to_have_attribute("aria-pressed", "true")
    page.locator("#all").click()
    page.locator("#cx select").select_option(index=1)
    page.wait_for_timeout(2400)
    expect(page.locator("#cx .session")).to_have_text("#"+page.locator("#cx select").input_value()[:8])
    page.locator("#cx select").select_option(index=0)
    for width in (1280, 375):
        page.set_viewport_size({"width":width,"height":800})
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
    assert not errors, errors
    assert page.request.get(server.URL+"events").status == 404
    assert page.request.get(server.URL+"server.py").status == 404

def simulate(page, root):
    ag, cx = [root / (c*36+".jsonl") for c in "ab"]
    server.ROOTS = {"ag":(root,"*/.system_generated/logs/transcript.jsonl"),"cx":(root,cx.name)}
    ag = root / ag.stem / ".system_generated/logs/transcript.jsonl"
    ag.parent.mkdir(parents=True)
    ag.touch()
    cx.touch()
    page.reload()
    expect(page.locator("#ag .empty")).to_be_visible()
    stamp = "2026-01-02T10:20:00Z"
    a = dict(type="PLANNER_RESPONSE", source="MODEL", status="DONE", thinking="PRIVATE", created_at=stamp, content="巡检零报错")
    p = dict(type="message",role="assistant",status="completed",phase="commentary",content=[dict(type="output_text",text="我先核对文件")])
    c = dict(type="response_item", timestamp=stamp, payload=p)
    assert server.public_event("ag",a)["kind"]=="核验"
    assert server.public_event("cx",dict(c,payload=dict(p,role="user"))) is None
    assert server.public_event("ag",dict(a,type="GENERIC")) is None
    assert "PRIVATE" not in str(server.public_event("ag",a))
    page.locator("#pause").click()
    ag.write_text(json.dumps(a)+"\n",encoding="utf8")
    cx.write_text(json.dumps(c)[:-1],encoding="utf8")
    page.wait_for_timeout(2500)
    expect(page.locator("#ag .empty")).to_be_visible()
    page.locator("#pause").click()
    expect(page.locator("#ag p")).to_have_text(a["content"])
    expect(page.locator("#cx .note")).to_be_visible()
    with cx.open("a",encoding="utf8") as f:
        f.write("}\n")
    ag.write_text(json.dumps(dict(a,content="建议采用新方案"))+"\n",encoding="utf8")
    expect(page.locator("#ag p")).to_have_text("建议采用新方案")
    expect(page.locator("#cx p")).to_have_text("我先核对文件")
    expect(page.locator("#cx .note")).to_be_hidden()
    print("Live update, privacy, incomplete record, pause/resume OK")

if __name__ == "__main__":
    with server.LocalServer((server.HOST,0),server.Handler) as http, sync_playwright() as pw:
        server.PORT = http.server_port
        server.URL = f"http://{server.HOST}:{server.PORT}/"
        threading.Thread(target=http.serve_forever,daemon=True).start()
        browser = pw.chromium.launch(channel="chrome",headless=True)
        try:
            page = browser.new_page()
            check(page)
            with tempfile.TemporaryDirectory() as tmp:
                simulate(page,Path(tmp))
                browser.close()
        finally:
            browser.close()
            http.shutdown()

