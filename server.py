"""Local, read-only monitor for public assistant messages."""
import json
import re
import subprocess
import sys
import time
import webbrowser
from datetime import datetime
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlsplit
from urllib.request import build_opener, ProxyHandler

HERE = Path(__file__).resolve().parent
HOST = "127.0.0.1"
PORT = 8765
URL = f"http://{HOST}:{PORT}/"
HOME = Path.home()
ROOTS = {
    "cx": (HOME / ".codex/sessions", "*/*/*/rollout-*.jsonl"),
    "ag": (HOME / ".gemini/antigravity/brain", "*/.system_generated/logs/transcript.jsonl"),
}
LIMIT = 2 * 1024 * 1024
CACHE = {}
RULES = [
    ("修正", r"纠正|更正|撤回|改为|修正|之前.{0,10}有误"),
    ("关注", r"风险|异常|阻塞|失败|未核实|暂停|需要确认|冲突|报错"),
    ("决策", r"决定|选择|建议|计划|优先|采用|改用|暂不|不再|我会|我先|接下来|下一步"),
    ("核验", r"核验|验证|复算|实测|已确认|已完成|通过检查|巡检"),
]


def excerpt(body, default):
    lines = []
    fenced = False
    for raw in body.splitlines():
        line = raw.strip()
        if line.startswith(("```", "~~~")):
            fenced = not fenced
            continue
        if fenced or not line or line.startswith(("|", ">", "![", "---")):
            continue
        line = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", line)
        line = re.sub(r"^[#*\-\s]+", "", line).replace("**", "").replace("`", "")
        if line:
            lines.append(line)
    for line in lines:
        for sentence in re.split(r"(?<=[。！？])", line):
            match = re.sub(r"(?:无|没有|零|未见|未发现|0\s*(?:个|次)?)\s*(?:异常|失败|报错|冲突|风险)", "", sentence)
            for label, pattern in RULES:
                if re.search(pattern, match[:180]):
                    return label, sentence.strip()
    return default, next((s for s in lines if len(s) >= 12), lines[0] if lines else "展开查看消息")


def public_event(source, row):
    if not isinstance(row, dict):
        return
    default = "回复"
    if source == "cx":
        p = row.get("payload")
        if row.get("type") != "response_item" or not isinstance(p, dict):
            return
        if (p.get("type"), p.get("role"), p.get("status")) != ("message", "assistant", "completed"):
            return
        if p.get("phase") not in ("commentary", "final_answer") or not isinstance(p.get("content"), list):
            return
        default = "进度" if p["phase"] == "commentary" else "答复"
        body = "\n".join(t["text"] for t in p["content"] if isinstance(t, dict)
                         and t.get("type") == "output_text" and isinstance(t.get("text"), str))
        stamp = row.get("timestamp")
    else:
        if (row.get("source"), row.get("type"), row.get("status")) != ("MODEL", "PLANNER_RESPONSE", "DONE"):
            return
        body = row.get("content")
        stamp = row.get("created_at")
    if not isinstance(body, str) or not body.strip() or not isinstance(stamp, str):
        return
    try:
        dt = datetime.fromisoformat(stamp)
        if dt.tzinfo is None:
            return
        ms = int(dt.timestamp() * 1000)
    except (ValueError, OverflowError, OSError):
        return
    label, line = excerpt(body, default)
    return dict(time=ms, kind=label, phase=default, summary=line[:180] + ("…" if len(line) > 180 else ""),
                body=body[:12000] + ("\n…（本页仅展示前 12000 字）" if len(body) > 12000 else ""))


def read_tail(source, path, signature):
    if path in CACHE and CACHE[path][0] == signature:
        return CACHE[path][1]
    with path.open("rb") as stream:
        start = max(0, signature[1] - LIMIT)
        stream.seek(start)
        data = stream.read(LIMIT)
    lines = data.split(b"\n")
    if start:
        lines.pop(0)
    events = []
    errors = 0
    for raw in reversed(lines):
        if not raw.strip():
            continue
        try:
            event = public_event(source, json.loads(raw))
        except (ValueError, RecursionError):
            errors += 1
            continue
        if event:
            events.append(event)
            if len(events) == 30:
                break
    result = dict(events=events, errors=errors, clipped=bool(start))
    CACHE[path] = signature, result
    return result


def snapshot(source, pin):
    root, pattern = ROOTS[source]
    files = []
    missed = 0
    if not root.is_dir():
        return dict(sessions=[], events=[], warning="未找到日志目录")
    for path in root.glob(pattern):
        try:
            stat = path.stat()
            key = path.stem[-36:] if source == "cx" else path.parents[2].name
            if re.fullmatch("[a-fA-F0-9-]{36}", key):
                files.append((stat.st_mtime_ns, stat.st_size, key, path))
        except OSError:
            missed += 1
    files.sort(reverse=True)
    recent = files[:8]
    if pin and pin not in [f[2] for f in recent]:
        recent += [f for f in files[8:] if f[2] == pin][:1]
    items = {}
    for mtime, size, key, path in recent:
        try:
            items[key] = read_tail(source, path, (mtime, size))
        except OSError:
            missed += 1
    sessions = [f[2] for f in recent]
    selected = pin or max(items, key=lambda k: next((e["time"] for e in items[k]["events"]), 0), default="")
    result = items.get(selected, dict(events=[]))
    warning = ""
    if pin and pin not in items:
        warning = "固定会话暂不可读"
    elif missed:
        warning = f"{missed} 份日志暂不可读"
    elif result.get("errors"):
        warning = "有不完整记录，等待日志更新"
    elif not sessions:
        warning = "未找到会话日志"
    return dict(sessions=sessions, selected=selected, warning=warning, **result)


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        route = urlsplit(self.path)
        if self.headers.get("Host") != f"{HOST}:{PORT}" or self.headers.get("Sec-Fetch-Site") == "cross-site":
            return self.send_error(403)
        if route.path == "/":
            content = (HERE / "index.html").read_bytes()
            mime = "text/html"
        elif route.path == "/health":
            content, mime = b"research-console-v1", "text/plain"
        elif route.path == "/events" and self.headers.get("X-Console") == "1":
            params = parse_qs(route.query)
            if len(CACHE) > 24:
                CACHE.clear()
            result = {s: snapshot(s, params.get(s, [""])[0]) for s in ROOTS}
            content, mime = json.dumps(result, ensure_ascii=False).encode("utf-8", "replace"), "application/json"
            self.server.last = time.monotonic()
            tag = f'"{hash(content)}"'
            if self.headers.get("If-None-Match") == tag:
                self.send_response(304)
                self.end_headers()
                return
        else:
            return self.send_error(404)
        self.send_response(200)
        if route.path == "/events":
            self.send_header("ETag", tag)
        self.send_header("Content-Type", mime + "; charset=utf-8")
        self.send_header("Content-Length", str(len(content)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("Content-Security-Policy", "default-src 'none'; connect-src 'self'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; frame-ancestors 'none'")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.end_headers()
        self.wfile.write(content)


class LocalServer(HTTPServer):
    allow_reuse_address = False

    def get_request(self):
        conn, addr = super().get_request()
        conn.settimeout(3)
        return conn, addr


def open_window():
    if "--headless" in sys.argv:
        return
    if "--desktop" in sys.argv:
        chrome = Path(r"C:\Program Files\Google\Chrome\Application\chrome.exe")
        if not chrome.is_file():
            raise RuntimeError(f"找不到 Chrome，请检查安装路径 {chrome}")
        subprocess.Popen([str(chrome), "--app=" + URL, "--window-size=1180,780"])
    else:
        webbrowser.open(URL)


def main():
    try:
        server = LocalServer((HOST, PORT), Handler)
    except OSError:
        with build_opener(ProxyHandler({})).open(URL + "health", timeout=6) as probe:
            if probe.read(64) != b"research-console-v1":
                raise RuntimeError("8765 端口被其他程序占用")
        open_window()
        return
    with server:
        server.timeout = 5
        server.last = time.monotonic()
        open_window()
        while time.monotonic() - server.last < 900:
            server.handle_request()


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        if sys.stderr is not None:
            raise
        import ctypes
        ctypes.windll.user32.MessageBoxW(0, str(error), "Research Console", 16)
