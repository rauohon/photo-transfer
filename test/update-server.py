"""업데이트 시험용 가짜 릴리스 서버: python update-server.py <port> <새 PhotoTransfer.exe> <버전>
/ok/latest 정상 · /badhash/latest 해시 다름 · /broken/latest 켜지지 않는 exe · /slow/latest 느린 다운로드"""
import hashlib, http.server, io, json, sys, time, zipfile

port, exe, ver = int(sys.argv[1]), open(sys.argv[2], "rb").read(), sys.argv[3]
name = f"PhotoTransfer-{ver}-win-x64.zip"
def pack(data):
    b = io.BytesIO()
    with zipfile.ZipFile(b, "w", zipfile.ZIP_STORED) as z: z.writestr("사진 옮기기/PhotoTransfer.exe", data)
    return b.getvalue()
good = pack(exe)
files = {"ok": good, "slow": good, "badhash": good, "broken": pack(exe[:len(exe) // 2])}

class H(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
        kind, what = self.path.strip("/").split("/", 1)
        data = files[kind]
        if what == "latest":
            digest = "0" * 64 if kind == "badhash" else hashlib.sha256(data).hexdigest()
            data = json.dumps({"tag_name": "v" + ver, "assets": [{"name": name, "size": len(data), "digest": "sha256:" + digest,
                "browser_download_url": f"http://127.0.0.1:{port}/{kind}/{name}"}]}).encode()
        self.send_response(200); self.send_header("Content-Length", str(len(data))); self.end_headers()
        try:
            for i in range(0, len(data), 1 << 20):
                self.wfile.write(data[i:i + (1 << 20)])
                if kind == "slow" and what != "latest": time.sleep(0.3)
        except ConnectionError: pass

http.server.ThreadingHTTPServer(("127.0.0.1", port), H).serve_forever()
