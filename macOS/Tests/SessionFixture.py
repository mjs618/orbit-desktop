"""Create one real local Codex turn with a synthetic, loopback-only Responses stream."""
import contextlib
import json
import os
import subprocess
import sys
import threading
import time
import uuid
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

MARK = "ORBIT_LOCAL_SESSION_730"
HOST = "127.0.0.1"
TITLE = "Orbit Fixture"


class LocalResponse(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_POST(self):
        print("INFO local response requested", flush=True)
        self.rfile.read(int(self.headers["Content-Length"]))
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.end_headers()
        message = {"type": "message", "id": "msg_demo", "role": "assistant", "status": "completed",
                   "content": [{"type": "output_text", "text": MARK}]}
        for event in [
            {"type": "response.created", "response": {"id": "resp_demo", "status": "in_progress"}},
            {"type": "response.output_item.done", "output_index": 0, "item": message},
            {"type": "response.completed", "response": {"id": "resp_demo", "status": "completed", "output": [message]}},
        ]:
            self.wfile.write(("data: " + json.dumps(event) + "\n\n").encode())


@contextlib.contextmanager
def client(exe, root, endpoint):
    home = root / "codex"
    env = {k: os.environ[k] for k in ("PATH", "SystemRoot", "COMSPEC", "WINDIR") if k in os.environ}
    env.update({k: str(root) for k in ("HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "TMPDIR", "TEMP", "TMP")})
    env.update(CODEX_HOME=str(home), OPENAI_BASE_URL=endpoint,
               HTTPS_PROXY=f"http://{HOST}:1", HTTP_PROXY=f"http://{HOST}:1", NO_PROXY=HOST)
    with subprocess.Popen([exe, "app-server"], cwd=root, env=env, stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, encoding="utf-8") as proc:
        timeout = threading.Timer(32, proc.kill)
        timeout.start()

        def receive(method=None):
            for line in proc.stdout:
                msg = json.loads(line)
                if method and msg.get("method") == method:
                    return msg["params"]
                if not method and msg.get("id") == 1:
                    return msg["result"]
            raise RuntimeError()

        def call(method, **params):
            print("INFO fixture " + method, flush=True)
            print(json.dumps({"id": 1, "method": method, "params": params}), file=proc.stdin, flush=True)
            return receive()

        try:
            call("initialize", clientInfo={"name": "orbit_test", "version": "1"})
            print('{"method":"initialized"}', file=proc.stdin, flush=True)
            yield call, receive
        finally:
            proc.stdin.close()
            try:
                proc.wait(timeout=5)
            except subprocess.TimeoutExpired:
                proc.kill()
            timeout.cancel()


def run():
    exe, folder = map(Path, sys.argv[1:])
    if not exe.is_file() or exe.suffix.lower() in (".cmd", ".bat") or folder.is_symlink():
        raise ValueError()
    exe, root = exe.resolve(), folder.resolve()
    root.mkdir(exist_ok=True)
    if any(root.iterdir()):
        raise FileExistsError()
    home = root / "codex"
    home.mkdir(mode=0o700)
    if os.getenv("ORBIT_WAIT_FOR_WATCH") == "1":
        (home / "sessions").mkdir()
        for _ in range(300):
            if (root / "watch.active").exists():
                break
            time.sleep(0.1)
        else:
            raise TimeoutError()
    config = home / "config.toml"
    with ThreadingHTTPServer((HOST, 0), LocalResponse) as http:
        http.handle_error = lambda *_: None
        threading.Thread(target=http.serve_forever, daemon=True).start()
        endpoint = f"http://{HOST}:{http.server_port}/v1"
        config.write_text(f'''model_provider = "fixture"
model = "gpt-5.4"
cli_auth_credentials_store = "file"
check_for_update_on_startup = false
web_search = "disabled"
project_doc_max_bytes = 0
[model_providers.fixture]
name = "Local fixture"
base_url = "{endpoint}"
wire_api = "responses"
requires_openai_auth = false
[analytics]
enabled = false
''', encoding="utf-8")
        with client(exe, root, endpoint) as (call, receive):
            thread = call("thread/start", cwd=str(root), sandbox="read-only", approvalPolicy="never")["thread"]
            key = str(uuid.UUID(thread["id"]))
            call("turn/start", threadId=key, input=[{"type": "text", "text": "Orbit fixture"}])
            if receive("turn/completed")["turn"]["status"] != "completed":
                raise RuntimeError()
            call("thread/name/set", threadId=key, name=TITLE)
        with client(exe, root, endpoint) as (call, _):
            thread = call("thread/resume", threadId=key)["thread"]
            if thread["id"] != key or thread["name"] != TITLE or not any(
                item.get("type") == "agentMessage" and item.get("text") == MARK
                for turn in thread["turns"] for item in turn["items"]
            ):
                raise RuntimeError()
        http.shutdown()
    # Keep the same local provider selected for the desktop read-back. No account is configured.
    rollout, = (home / "sessions").rglob("rollout-*.jsonl")
    rows = [json.loads(line) for line in rollout.read_text(encoding="utf-8").splitlines()]
    meta = rows[0]["payload"]
    if meta["id"] != key or meta["source"] not in ("vscode", "cli") or not any(
        row["type"] == "event_msg" and row["payload"].get("type") == "task_complete"
        and row["payload"].get("last_agent_message") == MARK for row in rows
    ):
        raise RuntimeError()
    receipt = root / "session.pending"
    receipt.write_text(key, encoding="ascii")
    receipt.replace(root / "session.id")


if __name__ == "__main__":
    try:
        run()
    except Exception as error:
        sys.exit("FAIL isolated Codex fixture: " + type(error).__name__)
    print("PASS Codex local turn, disk completion and fresh-process resume of matching ID and reply", flush=True)
