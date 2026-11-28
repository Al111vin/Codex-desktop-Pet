#!/usr/bin/env python3
"""Publish the lifecycle of one named Mac Codex conversation to a personal OneDrive."""
import argparse
import base64
from contextlib import contextmanager
import ctypes
from datetime import datetime, timedelta, timezone
import errno
import hashlib
import hmac
import ipaddress
import json
import os
from pathlib import Path
import plistlib
import re
import select
import socket
import sqlite3
import stat
import subprocess
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.request
from urllib.parse import urlsplit
import uuid


LABEL = "local.qibai.channel-status"
SUPPORT = Path.home() / "Library/Application Support/Qibai Desktop Pet"
SHARED = Path("status.json")
HEARTBEAT = 35
MAX_LINE = 512 * 1024
BOOTSTRAP = 16 * 1024 * 1024
SLICE = 8 * 1024 * 1024


def utc(value):
    if not isinstance(value, str):
        return None
    try:
        stamp = datetime.fromisoformat(value.replace("Z", "+00:00"))
        return stamp.astimezone(timezone.utc) if stamp.tzinfo else None
    except (ValueError, OverflowError):
        return None


def iso(stamp):
    return stamp.astimezone(timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z")


def turn_id(value):
    try:
        return str(uuid.UUID(value)) if isinstance(value, str) else None
    except ValueError:
        return None


def replace_bytes(path, content):
    path.parent.mkdir(parents=True, exist_ok=True)
    fd, staging = tempfile.mkstemp(prefix=".qibai-", dir=path.parent)
    try:
        with os.fdopen(fd, "wb") as stream:
            stream.write(content)
        os.replace(staging, path)
    finally:
        if os.path.exists(staging):
            os.unlink(staging)


def write_json(path, data):
    replace_bytes(path, (json.dumps(data, ensure_ascii=False, separators=(",", ":"))+"\n").encode())


def read_json(path):
    try:
        if path.stat().st_size > 128 * 1024:
            return {}
        value = json.loads(path.read_bytes())
        return value if isinstance(value, dict) else {}
    except (OSError, ValueError, TypeError):
        return {}


def find_log(home, thread_id):
    sessions = (home / "sessions").resolve()
    name = "rollout-*-" + thread_id + ".jsonl"
    index = home / "state_5.sqlite"
    if index.is_file():
        try:
            db = sqlite3.connect(index.resolve().as_uri() + "?mode=ro", uri=True, timeout=.5)
            try:
                row = db.execute("SELECT rollout_path FROM threads WHERE id=?", (thread_id,)).fetchone()
            finally:
                db.close()
            if row and isinstance(row[0], str):
                path = Path(row[0]).resolve()
                if sessions in path.parents and path.match(name) and path.is_file():
                    return path
        except (OSError, sqlite3.Error, ValueError):
            pass
    # The UUIDv7 time identifies the session folder even when it predates the
    # current SQLite index. Nearby local dates handle timezone differences.
    ident = uuid.UUID(thread_id)
    if ident.version == 7:
        try:
            day = datetime.fromtimestamp((ident.int >> 80) / 1000, timezone.utc)
            for offset in (0, -1, 1):
                directory = sessions / (day + timedelta(days=offset)).strftime("%Y/%m/%d")
                hit = next(directory.glob(name), None)
                if hit and sessions in hit.resolve().parents:
                    return hit
        except (ValueError, OverflowError, OSError):
            pass
    return next((p for p in sessions.glob("*/*/*/" + name)
                 if p.is_file() and sessions in p.resolve().parents), None)


def personal_drive(override):
    if override:
        root = Path(override).expanduser()
        if root.is_dir():
            return root.resolve()
        raise ValueError("指定的个人 OneDrive 文件夹不存在。")
    cloud = Path.home() / "Library/CloudStorage"
    for root in (cloud/"OneDrive-Personal", cloud/"OneDrive-个人", cloud/"OneDrive-个人版", Path.home()/"OneDrive"):
        if root.is_dir():
            resolved = root.resolve()
            if root.name == "OneDrive" and resolved.parent == cloud and resolved.name not in (
                    "OneDrive-Personal", "OneDrive-个人", "OneDrive-个人版"):
                continue
            return resolved
    raise ValueError("请先在 Mac 登录与 Windows 相同的个人 OneDrive，或把它的目录作为参数传给安装程序。")


# Convert plans, commentary and commands to fixed labels on this device.
# The outbound document contains only IDs, timestamps, states and these labels.
ACTIVITIES = (
    (r"测试|pytest|unittest|\btests?\b", "正在运行或核对测试"),
    (r"审阅|审查|review|\bgit diff\b", "正在审阅变更"),
    (r"构建|编译|\b(?:build|compile|compiling)\b", "正在构建项目"),
    (r"合并|\b(?:merge|merging)\b", "正在处理代码合并"),
    (r"调试|诊断|debug|diagnos", "正在排查问题"),
    (r"图表|可视化|plot|figure", "正在整理图表"),
    (r"报告|说明|文档|readme|report|documentation", "正在整理项目说明"),
)


def activity(text):
    if not isinstance(text, str):
        return ""
    for pattern, label in ACTIVITIES:
        if re.search(pattern, text[:2800], re.IGNORECASE):
            return label
    return ""


def step_text(text):
    if not isinstance(text, str) or not text.strip():
        return ""
    return activity(text) or "正在执行项目计划"


def active_step(plan):
    if not isinstance(plan, list):
        return ""
    return next((step_text(s.get("step")) for s in plan if isinstance(s, dict)
                 and s.get("status") in ("in_progress", "inProgress")), "")


def empty_status():
    return {"turnId": None, "state": "unknown", "summary": "", "completedAt": None, "completions": []}


DEFAULTS = {"unknown":"", "idle":"", "working":"正在处理项目任务", "completed":"本轮任务已完成",
            "interrupted":"本轮任务已中断", "failed":"本轮任务未成功"}
LABELS = frozenset(label for _,label in ACTIVITIES) | frozenset(DEFAULTS.values()) | frozenset((
    "正在执行项目计划","正在运行项目命令","正在修改项目文件","正在查询项目资料","正在查阅资料",
    "正在整理项目计划","Mac 暂时读不到这个频道"))


def safe_status(value):
    # A cursor from an older version may contain detailed plan text. Rebuild the
    # outbound shape and values instead of trusting any prior serialization.
    out = empty_status()
    if not isinstance(value, dict):
        return out
    state = value.get("state")
    if isinstance(state,str) and state in DEFAULTS:
        out["state"] = state
    summary = value.get("summary")
    out["summary"] = summary if isinstance(summary,str) and summary in LABELS else DEFAULTS[out["state"]]
    out["turnId"] = turn_id(value.get("turnId"))
    when = utc(value.get("completedAt"))
    out["completedAt"] = iso(when) if when and out["state"] == "completed" else None
    ledger = {}
    rows = value.get("completions")
    for h in rows if isinstance(rows,list) else []:
        if isinstance(h,dict):
            ident, when = turn_id(h.get("turnId")), utc(h.get("at"))
            if ident and when:
                ledger[ident] = {"turnId":ident,"at":iso(when)}
    out["completions"] = sorted(ledger.values(),key=lambda h:h["at"])[-48:]
    return out


class Watcher:
    def __init__(self, home, store, thread_id):
        self.thread_id = thread_id
        self.home, self.store = home, store
        self.path = None
        self.next_search = 0
        self.checkpoint = store / "cursor.json"
        saved = read_json(self.checkpoint)
        if saved.get("threadId") != self.thread_id:
            saved = {}
        self.status = safe_status(saved.get("status"))
        self.identity = saved.get("file")
        self.offset = saved["offset"] if type(saved.get("offset")) is int and saved["offset"] >= 0 else 0
        self.dropping = saved.get("dropping") is True
        plan = saved.get("plan")
        self.plan = plan if isinstance(plan,str) and plan in LABELS else ""
        pending = saved.get("pendingPlan")
        self.pending_plan = pending if (isinstance(pending,list) and len(pending)==2 and
            isinstance(pending[0],str) and isinstance(pending[1],str) and pending[1] in LABELS) else None
        when = utc(saved.get("eventTime"))
        self.event_time = iso(when) if when else ""
        self.dirty = bool(saved)
        self.history_db = None
        self.history_file = None
        self.history_tip = None
        self.next_history = 0
        self.next_detail = 0

    def reset(self, st, identity):
        previous = self.status["completions"]
        self.status = empty_status()
        self.status["completions"] = previous
        self.plan = ""
        self.event_time = ""
        self.pending_plan = None
        self.identity = identity
        self.offset = max(0, st.st_size - BOOTSTRAP)
        self.dropping = self.offset > 0
        self.dirty = True

    def consume(self, item):
        payload = item.get("payload")
        if not isinstance(payload, dict):
            return
        envelope, kind = item.get("type"), payload.get("type")
        if envelope == "event_msg" and kind in ("task_started", "task_complete", "turn_aborted", "turn_failed"):
            turn = turn_id(payload.get("turn_id"))
            stamp = utc(item.get("timestamp"))
            if not turn or not stamp:
                return
            if kind == "task_started":
                if turn == self.status["turnId"]:
                    return
                self.status.update(turnId=turn, state="working", summary="正在处理项目任务", completedAt=None)
                self.event_time = iso(stamp)
                self.plan, self.pending_plan = "", None
                return
            if self.status["state"] == "working" and self.status["turnId"] != turn:
                return
            final = {"task_complete":"completed", "turn_aborted":"interrupted", "turn_failed":"failed"}[kind]
            summary = {"completed":"本轮任务已完成", "interrupted":"本轮任务已中断", "failed":"本轮任务未成功"}[final]
            when = iso(stamp)
            self.status.update(turnId=turn, state=final, completedAt=when if final=="completed" else None, summary=summary)
            self.event_time = when
            self.plan, self.pending_plan = "", None
            if final == "completed" and not any(x["turnId"] == turn for x in self.status["completions"]):
                history = self.status["completions"] + [{"turnId":turn, "at":when}]
                self.status["completions"] = sorted(history, key=lambda v:v["at"])[-48:]
            return
        if self.status["state"] != "working":
            return
        text = ""
        if envelope == "event_msg" and kind in ("plan_update", "plan_updated"):
            if payload.get("turn_id") and payload["turn_id"] != self.status["turnId"]:
                return
            self.plan = active_step(payload.get("plan"))
        elif envelope == "response_item" and kind == "function_call":
            name = str(payload.get("name") or "").split(".")[-1]
            if name == "update_plan":
                args = payload.get("arguments")
                if isinstance(args, str):
                    args = json.loads(args)
                if isinstance(args, dict) and isinstance(payload.get("call_id"), str):
                    self.pending_plan = [payload["call_id"], active_step(args.get("plan"))]
            elif name == "exec_command":
                text = activity(payload.get("arguments")) or "正在运行项目命令"
            elif name in ("apply_patch", "edit_file"):
                text = "正在修改项目文件"
        elif envelope == "response_item" and kind == "function_call_output" and self.pending_plan:
            if payload.get("call_id") == self.pending_plan[0]:
                if payload.get("output") in ("Plan updated", "Plan updated."):
                    self.plan = self.pending_plan[1]
                self.pending_plan = None
        elif envelope == "event_msg" and kind == "agent_message" and payload.get("phase") == "commentary":
            text = activity(payload.get("message"))
        elif envelope == "response_item" and kind == "message" and payload.get("role") == "assistant" and payload.get("phase") == "commentary":
            for part in payload.get("content") or []:
                if isinstance(part, dict) and part.get("type") == "output_text":
                    text = activity(part.get("text"))
                    if text:
                        break
        if self.plan or text:
            self.status["summary"] = self.plan or text

    def sample_log(self, clock):
        if not self.path or not self.path.is_file():
            if clock >= self.next_search:
                self.path = find_log(self.home, self.thread_id)
                self.next_search = clock + 45
            if not self.path or not self.path.is_file():
                return "missing"
        st = self.path.stat()
        if self.identity == [st.st_dev,st.st_ino] and self.offset == st.st_size:
            return "ok"
        with self.path.open("rb") as src:
            st = os.fstat(src.fileno())
            identity = [st.st_dev, st.st_ino]
            if self.identity != identity or self.offset > st.st_size:
                self.reset(st, identity)
            src.seek(self.offset)
            end = min(self.offset + SLICE, st.st_size)
            while self.offset < end:
                line = src.readline(MAX_LINE + 1)
                if not line:
                    break
                complete = line.endswith(b"\n")
                if not self.dropping and not complete and len(line) <= MAX_LINE:
                    break  # retry a partially written JSON record on the next poll
                self.offset += len(line)
                self.dirty = True
                if self.dropping or not complete or len(line) > MAX_LINE:
                    self.dropping = not complete
                    continue
                # Skip conversation bodies, tool outputs, media and reasoning as
                # early as possible. Untrusted message strings cannot make events.
                if not any(key in line[:450] for key in (b'"event_msg"', b'"response_item"')):
                    continue
                try:
                    item = json.loads(line)
                    if isinstance(item, dict):
                        self.consume(item)
                except (ValueError, TypeError, RecursionError):
                    continue
            return "backlog" if end < st.st_size and self.offset < st.st_size else "ok"

    def close_db(self):
        if self.history_db:
            self.history_db.close()
        self.history_db = self.history_file = self.history_tip = None
        self.next_history = self.next_detail = 0

    def sample_history(self):
        path = self.home/"thread_history_1.sqlite"
        if not path.is_file():
            self.close_db()
            return False
        st = path.stat()
        identity = (st.st_dev, st.st_ino)
        if self.history_file != identity:
            self.close_db()
            self.history_db = sqlite3.connect(path.resolve().as_uri() + "?mode=ro", uri=True, timeout=.25)
            self.history_db.execute("PRAGMA query_only=ON")
            self.history_file = identity
        db = self.history_db
        now = time.monotonic()
        try:
            db.execute("BEGIN")
            query = ("SELECT turn_id,status,started_at,completed_at FROM thread_turns "
                     "WHERE thread_id=? ORDER BY rollout_ordinal DESC LIMIT ?")
            latest = db.execute(query, (self.thread_id,1)).fetchone()
            if not latest:
                return False
            lifecycle = latest != self.history_tip or now >= self.next_history
            if (not lifecycle and self.status["turnId"] == latest[0] and
                    (latest[1] != "inProgress" or now < self.next_detail)):
                return True
            rows = db.execute(query,(self.thread_id,64)).fetchall() if lifecycle else [latest]
            self.history_tip = latest
            if lifecycle:
                self.next_history = now + 35
            self.next_detail = now + 1.5
            ledger = {h["turnId"]:h for h in self.status["completions"]}
            for ident, value, begin, end in rows:
                if turn_id(ident) and value == "completed" and isinstance(end, (int, float)):
                    ledger[ident] = {"turnId":ident, "at":iso(datetime.fromtimestamp(end, timezone.utc))}
            history = sorted(ledger.values(), key=lambda h:h["at"])[-48:]
            if history != self.status["completions"]:
                self.status["completions"] = history
                self.dirty = True
            ident, value, begin, end = rows[0]
            states = {"inProgress":"working","completed":"completed","failed":"failed","interrupted":"interrupted"}
            state = states.get(value)
            if not state or not turn_id(ident):
                return False
            if self.status["turnId"] == ident and self.status["state"] in ("completed","interrupted","failed") and state=="working":
                return False  # the indexed writer may be catching up with its terminal event
            stamp = end if state != "working" and end is not None else begin
            stamp = iso(datetime.fromtimestamp(stamp, timezone.utc)) if isinstance(stamp, (int, float)) else ""
            if self.status["turnId"] != ident and self.event_time and stamp and stamp < self.event_time:
                return False
            if state == "working":
                if self.status["turnId"] != ident:
                    self.plan = ""
                detail = self.plan or self.history_activity(db, ident) or "正在处理项目任务"
            else:
                detail = {"completed":"本轮任务已完成","interrupted":"本轮任务已中断","failed":"本轮任务未成功"}[state]
                self.plan = ""
            changes = dict(turnId=ident, state=state, summary=detail,
                           completedAt=ledger.get(ident, {}).get("at") if state=="completed" else None)
            if any(self.status.get(k) != v for k,v in changes.items()):
                self.status.update(changes)
                self.dirty = True
            if stamp:
                self.event_time = stamp
            return True
        finally:
            db.rollback()

    def history_activity(self, db, turn):
        # Fetch only typed progress from recent items of this turn. Never include
        # tool results, command strings or transcripts in the shared document.
        sql = ("SELECT item_type,CASE WHEN length(item_json)<32768 THEN "
               "CASE item_type WHEN 'agentMessage' THEN CASE WHEN json_extract(item_json,'$.phase')='commentary' "
               "THEN substr(json_extract(item_json,'$.text'),1,420) END "
               "WHEN 'commandExecution' THEN substr(json_extract(item_json,'$.command'),1,420) END END "
               "FROM thread_items WHERE thread_id=? AND turn_id=? ORDER BY rollout_ordinal DESC LIMIT 8")
        labels = {"commandExecution":"正在运行项目命令","fileChange":"正在修改项目文件",
                  "mcpToolCall":"正在查询项目资料","webSearch":"正在查阅资料","plan":"正在整理项目计划"}
        try:
            for kind, snippet in db.execute(sql, (self.thread_id, turn)):
                summary = activity(snippet) or labels.get(kind)
                if summary:
                    return summary
        except sqlite3.Error:
            pass  # the turn lifecycle is still usable if this version lacks item details
        return ""

    def sample(self, clock):
        try:
            outcome = self.sample_log(clock)
        except OSError:
            outcome = "missing"
        if outcome == "backlog":
            return outcome
        try:
            if self.sample_history():
                return "ok"
        except (OSError, sqlite3.Error, OverflowError, ValueError):
            self.close_db()
        return outcome

    def save(self):
        if self.dirty:
            write_json(self.checkpoint, {"threadId":self.thread_id, "file":self.identity, "offset":self.offset,
                "dropping":self.dropping, "status":self.status, "plan":self.plan, "pendingPlan":self.pending_plan,
                "eventTime":self.event_time})
            self.dirty = False


class CloudWriter(threading.Thread):
    """File Provider may block during hydration; keep it off the sampling path."""
    def __init__(self, drive):
        super().__init__(name="Qibai OneDrive",daemon=True)
        self.drive = drive
        self.pending = {}
        self.condition = threading.Condition()

    def put(self, name, value):
        with self.condition:
            self.pending[name] = value
            self.condition.notify()

    def run(self):
        while True:
            with self.condition:
                while not self.pending:
                    self.condition.wait()
                batch,self.pending = self.pending,{}
            failed = {}
            for name,value in batch.items():
                try:
                    if not self.drive.is_dir():
                        raise FileNotFoundError()
                    write_json(self.drive/name, value)
                except OSError:
                    failed[name] = value
            if failed:
                with self.condition:
                    for name,value in failed.items():
                        self.pending.setdefault(name,value)
                time.sleep(3)


PAIR = SHARED.parent/"fast-pair.json"
APPROVAL = SHARED.parent/"relay-approved-v1.json"
ENDPOINT = SHARED.parent/"fast-endpoint.json"
LAN_PORT = 48529
SAMPLE_SECONDS = .40
PRIVATE_NETS = tuple(ipaddress.IPv4Network(n) for n in (
    "10.0.0.0/8","172.16.0.0/12","192.168.0.0/16","169.254.0.0/16"))


def b64(data):
    return base64.b64encode(data).decode("ascii")


def mac_tag(key, text):
    return b64(hmac.new(key,text.encode("ascii"),hashlib.sha256).digest())


class MacAes:
    """Use macOS CommonCrypto AES-256-CBC with PKCS#7 and a fresh IV."""
    def __init__(self):
        ptr,n = ctypes.c_void_p,ctypes.c_size_t
        self.library = ctypes.CDLL("/usr/lib/system/libcommonCrypto.dylib")
        self.crypt = self.library.CCCrypt
        self.crypt.argtypes = [ctypes.c_uint32,ctypes.c_uint32,ctypes.c_uint32,ptr,n,ptr,ptr,n,ptr,n,ctypes.POINTER(n)]
        self.crypt.restype = ctypes.c_int
        test = self(bytes(range(32)),bytes(range(16)),b"qibai private status")
        if test.hex()!="b18aede48d15b1886ee6a4fda450b49daf7b393422defbf04df77460549ded11":
            raise OSError("macOS AES self-test failed")

    def __call__(self,key,iv,plain):
        out = ctypes.create_string_buffer(len(plain)+16)
        used = ctypes.c_size_t()
        if self.crypt(0,0,1,key,len(key),iv,plain,len(plain),out,len(out),ctypes.byref(used)) != 0:
            raise ValueError("macOS AES unavailable")
        return out.raw[:used.value]


def decoded_key(pair):
    try:
        raw = base64.b64decode(pair.get("key",""),validate=True)
        return raw if pair.get("schema")==1 and len(raw)==32 else None
    except (ValueError,TypeError):
        return None


def shared_setting(path):
    # File Provider can allow an interactive installer to read an item while
    # rejecting an open by its LaunchAgent. Only this exact failure uses enrollment.
    try:
        with path.open("rb") as stream:
            raw = stream.read(4097)
        obj = json.loads(raw) if len(raw)<=4096 else {}
        return "read",obj if isinstance(obj,dict) else {}
    except FileNotFoundError:
        return "missing",{}
    except OSError as error:
        return ("denied" if error.errno==errno.EPERM else "unavailable"),{}
    except (ValueError,TypeError):
        return "read",{}


class Enrollment:
    """One user-only credential file. A readable cloud revocation also invalidates its fallback."""
    thread_lock = threading.Lock()

    def __init__(self,drive,store):
        self.drive = drive
        self.folder = store/"pairing"
        self.file = self.folder/"enrollment-v1.json"

    @contextmanager
    def locked(self):
        with self.thread_lock:
            self.folder.mkdir(mode=0o700,parents=True,exist_ok=True)
            # Independent per-user store. Never modify the File Provider permissions.
            if self.folder.is_symlink():
                raise OSError("配对目录必须是本机的用户目录。")
            if os.name!="posix":
                yield
                return
            import fcntl
            fd = os.open(self.folder,os.O_RDONLY|os.O_DIRECTORY|os.O_NOFOLLOW)
            try:
                info = os.fstat(fd)
                if info.st_uid!=os.getuid():
                    raise OSError("配对目录所有者无效。")
                if stat.S_IMODE(info.st_mode)!=0o700:
                    os.fchmod(fd,0o700)
                fcntl.flock(fd,fcntl.LOCK_EX)
                yield
            finally:
                os.close(fd)

    def read(self):
        try:
            info = self.file.lstat()
        except FileNotFoundError:
            return dict(schema=1,enrolled=False,key=None,provider="ntfy.sh",
                        remoteApproved=False,relayDisabled=False)
        if (not stat.S_ISREG(info.st_mode) or
                (os.name=="posix" and (info.st_uid!=os.getuid() or stat.S_IMODE(info.st_mode)!=0o600))):
            raise OSError("本机配对文件的所有者或权限无效。")
        with self.file.open("rb") as stream:
            obj = json.loads(stream.read(4097))
        if (not isinstance(obj,dict) or obj.get("schema")!=1 or obj.get("provider")!="ntfy.sh" or
                any(type(obj.get(k)) is not bool for k in ("enrolled","remoteApproved","relayDisabled"))):
            raise ValueError("本机配对文件格式无效。")
        return obj

    def disable(self):
        with self.locked():
            obj = self.read()
            obj["relayDisabled"] = True
            write_json(self.file,obj)

    def resolve(self,action=None):
        with self.locked():
            obj = self.read()
            previous = obj.copy()
            pair_state,pair = shared_setting(self.drive/PAIR)
            consent_state,consent = shared_setting(self.drive/APPROVAL)
            supplied = decoded_key(pair)
            approved = (consent.get("schema")==1 and consent.get("enabled") is True and
                        consent.get("provider")=="ntfy.sh")
            if action in ("import","enable") and not supplied:
                raise ValueError("当前用户无法读取有效的 OneDrive 配对文件。")
            if action=="enable" and not approved:
                raise ValueError("请先在个人 OneDrive 中开启 ntfy.sh 跨网络提醒，再于 Mac 上重新启用。")
            if action in ("import","install","enable") and supplied:
                obj["enrolled"] = True
            if action=="enable":
                obj["relayDisabled"] = False
            cached = decoded_key(obj) if obj["enrolled"] else None
            key = cached if pair_state=="denied" else supplied
            if obj["enrolled"] and pair_state in ("read","missing"):
                if supplied!=cached:
                    obj["remoteApproved"] = False
                obj["key"] = b64(supplied) if supplied else None
            if obj["enrolled"] and consent_state in ("read","missing"):
                # Approval from a readable file applies to the currently paired key.
                obj["remoteApproved"] = bool(key and approved)
            if previous!=obj:
                # mkstemp in replace_bytes creates mode 0600 before the atomic rename.
                write_json(self.file,obj)
            allow = obj["remoteApproved"] if consent_state=="denied" else approved
            return key,bool(key and allow and not obj["relayDisabled"])

    def current(self):
        try:
            return self.resolve()
        except (OSError,ValueError):
            return None,False


def derive(key,label):
    return hmac.new(key,label.encode("ascii"),hashlib.sha256).digest()


class RefuseRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class CompletionRelay(threading.Thread):
    """Optional encrypted completion-only transport. Source progress stays in the private feed."""
    def __init__(self,drive,store,thread_id,encrypt,post=None):
        self.thread_id = thread_id
        super().__init__(name="Qibai completion relay",daemon=True)
        self.drive,self.store,self.encrypt = drive,store,encrypt
        self.post = post or self.post_https
        self.signal = threading.Event()
        self.latest = None
        self.settings = APPROVAL
        self.enrollment = Enrollment(drive,store)
        self.marker = store/"relay-checkpoint.json"
        self.pair = None
        self.active = False
        self.seen = []
        self.pending = []
        self.next_send = 0
        self.attempts = 0
        self.last_success = None
        self.last_error = None

    @staticmethod
    def post_https(url,body):
        req = urllib.request.Request(url,data=body,method="POST",headers={
            "X-Cache":"no","X-Firebase":"no","Content-Type":"text/plain"})
        with urllib.request.build_opener(RefuseRedirect()).open(req,timeout=5) as resp:
            if not 200 <= resp.status < 300:
                raise OSError("Publish failed")

    def update(self,feed):
        if feed.get("threadId") != self.thread_id:
            return
        self.latest = feed["completions"]
        self.signal.set()

    def configure(self):
        key,approved = self.enrollment.current()
        if not approved:
            key = None
        if key == self.pair:
            return
        self.pair,self.active = key,False
        self.seen,self.pending,self.attempts = [],[],0
        self.last_success = self.last_error = None
        self.next_send = 0
        if not key:
            self.save()
            return
        marker = read_json(self.marker)
        pairing_id = hashlib.sha256(key).hexdigest()
        if marker.get("threadId")==self.thread_id and marker.get("pairingId")==pairing_id:
            self.active = marker.get("active") is True
            self.seen = [v for v in marker.get("seen",[]) if turn_id(v)==v and isinstance(v,str)][-96:]
            self.pending = safe_status({"completions":marker.get("pending")})["completions"]
            self.last_success = marker.get("lastSent")

    def save(self):
        try:
            write_json(self.marker,dict(threadId=self.thread_id,pairingId=hashlib.sha256(self.pair).hexdigest() if self.pair else None,
                       active=self.active,seen=self.seen[-96:],pending=self.pending[-48:],
                       lastSent=self.last_success,lastError=self.last_error))
        except OSError:
            pass

    def flush(self,now,clock):
        if not self.pair or self.latest is None:
            return
        changed = not self.active
        for event in self.latest:
            ident = event["turnId"]
            if ident in self.seen:
                continue
            self.seen.append(ident)
            changed = True
            age = (now-utc(event["at"])).total_seconds()
            if self.active and -60 <= age <= 300:
                self.pending.append(event)
        self.active = True
        self.seen = self.seen[-96:]
        if changed:
            self.save()
        if not self.pending or clock < self.next_send:
            return
        key,approved = self.enrollment.current()
        if not approved or key!=self.pair:
            self.configure()
            return
        event = self.pending[0]
        age = (now-utc(event["at"])).total_seconds()
        if age < -60 or age > 300 or self.attempts>=8:
            self.pending.pop(0)
            self.attempts = 0
            self.next_send = 0
            self.save()
            return
        item = dict(schema=1,threadId=self.thread_id,turnId=event["turnId"],state="completed",
                    summary=DEFAULTS["completed"],completedAt=event["at"],observedAt=iso(now),completions=[event])
        iv = os.urandom(16)
        raw = json.dumps(item,ensure_ascii=False,separators=(",",":")).encode("utf-8")
        ct = self.encrypt(derive(self.pair,"qibai-relay-aes-v1"),iv,raw)
        head = "E1 "+b64(iv+ct)
        signature = mac_tag(derive(self.pair,"qibai-relay-auth-v1"),head)
        topic = "q-"+derive(self.pair,"qibai-relay-topic-v1").hex()[:40]
        try:
            self.post("https://ntfy.sh/"+topic,(head+" "+signature).encode("ascii"))
        except (OSError,ValueError) as error:
            self.attempts += 1
            self.next_send = clock + min(30,2**self.attempts)
            self.last_error = getattr(error,"code",None) or "transport"
            self.save()
            return
        self.last_success = dict(turnId=event["turnId"],at=iso(now))
        self.pending.pop(0)
        self.last_error = None
        self.attempts = 0
        self.next_send = 0
        self.save()

    def run(self):
        config_time = 0
        while True:
            self.signal.wait(1)
            self.signal.clear()
            clock = time.monotonic()
            if clock >= config_time or self.pending:
                self.configure()
                config_time = clock+8
            self.flush(datetime.now(timezone.utc),clock)


def physical_lans(text):
    """ifconfig lists literal IPv4/netmask pairs for active Wi-Fi and Ethernet."""
    result = {}
    blocks = re.split(r"(?m)^(?=\S)",text)
    for block in blocks:
        if not re.match(r"^(?:en|bridge)\d+:\s+flags=\d+<[^>]*\bUP\b",block):
            continue
        if "status: inactive" in block:
            continue
        for addr,mask in re.findall(r"(?m)^\s+inet ([\d.]+) netmask (0x[0-9a-fA-F]+|[\d.]+)",block):
            try:
                ip = ipaddress.IPv4Address(addr)
                mask = str(ipaddress.IPv4Address(int(mask,16))) if mask.startswith("0x") else mask
                net = ipaddress.IPv4Network((addr,mask),strict=False)
            except ValueError:
                continue
            if any(ip in allowed for allowed in PRIVATE_NETS) and net.prefixlen >= 8:
                result[str(ip)] = net
    return result


def local_lans():
    try:
        proc = subprocess.run(["/sbin/ifconfig","-a"],stdout=subprocess.PIPE,stderr=subprocess.DEVNULL,
                              timeout=3, check=True, text=True)
        return physical_lans(proc.stdout)
    except (OSError,subprocess.SubprocessError):
        return {}


class FastLan(threading.Thread):
    def __init__(self,drive,store,thread_id,cloud):
        self.thread_id = thread_id
        super().__init__(name="Qibai LAN",daemon=True)
        self.drive,self.store,self.cloud = drive,store,cloud
        self.enrollment = Enrollment(drive,store)
        self.lock = threading.Lock()
        self.snapshot = None
        self.key = self.aes = self.packet = self.sent_snapshot = None
        self.bindings = {}
        self.seen = {}
        self.last_descriptor = None
        self.last_contact = None
        self.last_diag = 0
        self.last_turn = None
        self.running = True

    def update(self,feed):
        # Cap fast packets to a single ordinary Ethernet frame. OneDrive
        # carries the complete ledger for extended absences and restarts.
        if feed.get("threadId") != self.thread_id:
            return
        compact = dict(feed,completions=feed["completions"][-4:])
        with self.lock:
            self.snapshot = compact

    def close(self):
        self.running = False

    def set_key(self,key):
        if key != self.key:
            self.key = key
            self.cipher_key = hmac.new(key,b"qibai-fast-aes-v1",hashlib.sha256).digest() if key else None
            self.seen.clear()
            self.sent_snapshot = self.packet = self.last_descriptor = None

    def configure(self):
        key,_ = self.enrollment.current()
        self.set_key(key)
        wanted = local_lans() if key and self.aes else {}
        for addr in list(self.bindings):
            if wanted.get(addr) != self.bindings[addr][1]:
                self.bindings.pop(addr)[0].close()
        for addr,net in wanted.items():
            if addr in self.bindings:
                continue
            sock = socket.socket(socket.AF_INET,socket.SOCK_DGRAM)
            try:
                sock.bind((addr,LAN_PORT))
                sock.setblocking(False)
                self.bindings[addr] = sock,net
            except OSError:
                sock.close()
        descriptor = tuple(sorted(self.bindings))
        if key and descriptor != self.last_descriptor:
            record = b64(json.dumps(dict(threadId=self.thread_id,addresses=list(descriptor),port=LAN_PORT),
                                    separators=(",",":")).encode("utf-8"))
            self.cloud.put(ENDPOINT,dict(schema=1,record=record,mac=mac_tag(key,"endpoint1\n"+record)))
            self.last_descriptor = descriptor
        self.diagnose()

    def diagnose(self):
        try:
            write_json(self.store/"fast-local.json",dict(paired=bool(self.key),aes=bool(self.aes),
                interfaces=list(self.bindings),port=LAN_PORT,lastAuthenticatedReply=self.last_contact,
                lastTurnId=self.last_turn))
        except OSError:
            pass
        self.last_diag = time.monotonic()

    def reply(self,query,peer,subnet,now):
        if not self.key or len(query) != 80:
            return None
        source = ipaddress.ip_address(peer)
        if (source not in subnet or source in (subnet.network_address,subnet.broadcast_address) or
                (not subnet.is_loopback and not any(source in net for net in PRIVATE_NETS))):
            return None
        try:
            tag,nonce,sign = query.decode("ascii").split(" ")
            if tag != "Q1" or not re.fullmatch(r"[0-9a-f]{32}",nonce):
                return None
            if abs(now-int(nonce[:8],16)) > 60 or nonce in self.seen:
                return None
            if not hmac.compare_digest(mac_tag(self.key,"Q1 "+nonce),sign):
                return None
        except (ValueError,UnicodeError):
            return None
        with self.lock:
            feed = self.snapshot
        if not feed:
            return None
        if len(self.seen)>=160:
            self.seen = {n:t for n,t in self.seen.items() if now-t<=121}
            if len(self.seen)>=512:
                return None
        self.seen[nonce] = now
        if self.sent_snapshot is not feed:
            plain = json.dumps(feed,ensure_ascii=False,separators=(",",":")).encode("utf-8")
            iv = os.urandom(16)
            self.packet = b64(iv+self.aes(self.cipher_key,iv,plain))
            self.sent_snapshot = feed
        head = "R1 "+nonce+" "+self.packet
        return (head+" "+mac_tag(self.key,head)).encode("ascii")

    def run(self):
        try:
            self.aes = MacAes()
        except (OSError,AttributeError):
            self.diagnose()
            return
        next_config = 0
        try:
            while self.running:
                clock = time.monotonic()
                if clock >= next_config:
                    self.configure()
                    next_config = clock + 15
                by_sock = {sock:net for sock,net in self.bindings.values()}
                if not by_sock:
                    time.sleep(.5)
                    continue
                ready = select.select(list(by_sock),[],[],.5)[0]
                for sock in ready:
                    try:
                        msg,peer = sock.recvfrom(256)
                        answer = self.reply(msg,peer[0],by_sock[sock],time.time())
                        if answer:
                            sock.sendto(answer,peer)
                            self.last_contact = iso(datetime.now(timezone.utc))
                            current_turn = self.sent_snapshot["turnId"]
                            if current_turn != self.last_turn or self.last_diag+10 < clock:
                                self.last_turn = current_turn
                                self.diagnose()
                    except (OSError,ValueError):
                        pass
        finally:
            for sock,net in self.bindings.values():
                sock.close()


def publish(w, drive, once):
    previous = None
    last = float("-inf")
    lan = relay = None
    if not once:
        cloud = CloudWriter(drive)
        cloud.start()
        if sys.platform == "darwin":
            lan = FastLan(drive,w.store,w.thread_id,cloud)
            lan.start()
            try:
                relay = CompletionRelay(drive,w.store,w.thread_id,MacAes())
                relay.start()
            except (OSError,AttributeError):
                pass  # OneDrive and the separate LAN worker remain available.
    while True:
        now = time.monotonic()
        try:
            source = w.sample(now)
        except (OSError, sqlite3.Error):
            source = "missing"
        if source == "backlog":
            continue
        state = safe_status(w.status)
        if once:
            w.close_db()
        if source == "missing":
            state.update(state="unknown", summary="Mac 暂时读不到这个频道", completedAt=None)
        fingerprint = json.dumps(state, sort_keys=True)
        if previous != fingerprint or now - last >= HEARTBEAT or once:
            feed = dict(state,schema=1,threadId=w.thread_id,observedAt=iso(datetime.now(timezone.utc)))
            if once:
                if not drive.is_dir():
                    raise ValueError("个人 OneDrive 文件夹不可用。")
                write_json(drive/SHARED,feed)
            else:
                if lan:
                    lan.update(feed)
                if relay:
                    relay.update(feed)
                cloud.put(SHARED,feed)
            previous,last = fingerprint,now
            w.save()
        if once:
            if source != "ok" or state["state"] == "unknown":
                raise ValueError("未能确认所选聊天的最近状态，请检查 Mac Codex 的会话目录。")
            return
        time.sleep(SAMPLE_SECONDS)


def channel_id(value):
    """Accept a copied chat UUID or a Codex link; return a safe directory name."""
    raw = value.strip()
    if "://" in raw:
        parsed = urlsplit(raw)
        if parsed.scheme == "thread" and not parsed.path.rstrip("/"):
            raw = parsed.netloc
        elif parsed.scheme == "codex" and parsed.netloc in ("thread", "threads"):
            raw = parsed.path.strip("/")
    ident = turn_id(raw)
    if not ident or raw.lower() != ident or uuid.UUID(ident).int == 0:
        raise ValueError("请输入有效的 Codex 聊天 UUID 或 thread://、codex://threads/ 链接。")
    return ident


def list_channels(home):
    """Display only local chat names and IDs. Never read message bodies."""
    found = {}
    index = home / "state_5.sqlite"
    if index.is_file():
        db = sqlite3.connect(index.resolve().as_uri() + "?mode=ro", uri=True, timeout=1)
        try:
            cols = {row[1] for row in db.execute("PRAGMA table_info(threads)")}
            if "id" in cols:
                title = "substr(title, 1, 100)" if "title" in cols else "''"
                order = "updated_at DESC" if "updated_at" in cols else "id DESC"
                for ident, name in db.execute(f"SELECT id,{title} FROM threads ORDER BY {order} LIMIT 60"):
                    if turn_id(ident):
                        found[turn_id(ident)] = "".join(c if c.isprintable() else " " for c in str(name or ""))
        except sqlite3.Error:
            pass
        finally:
            db.close()
    history = home / "thread_history_1.sqlite"
    if history.is_file():
        db = sqlite3.connect(history.resolve().as_uri() + "?mode=ro", uri=True, timeout=1)
        try:
            for (ident,) in db.execute("SELECT thread_id FROM thread_turns GROUP BY thread_id "
                                       "ORDER BY max(started_at) DESC LIMIT 60"):
                if turn_id(ident):
                    found.setdefault(turn_id(ident), "")
        except sqlite3.Error:
            pass
        finally:
            db.close()
    if not found:
        pattern = re.compile(r"([0-9a-fA-F-]{36})[.]jsonl$")
        for path in sorted((home / "sessions").glob("*/*/*/rollout-*.jsonl"), reverse=True):
            hit = pattern.search(path.name)
            if hit and turn_id(hit.group(1)):
                found.setdefault(turn_id(hit.group(1)), "")
            if len(found) >= 60:
                break
    for ident, name in found.items():
        print(ident, name, sep="\t")
    if not found:
        print("没有找到本机聊天。请先在 Mac 的 Codex 中发送一条消息，或用 --codex-home 指定会话目录。")


def gui_domain():
    if sys.platform != "darwin":
        raise ValueError("此操作需要在运行 Codex 的 Mac 登录账户中执行。")
    return "gui/" + str(os.getuid())


def service_loaded(domain):
    return subprocess.run(["launchctl","print",domain+"/"+LABEL], stdout=subprocess.DEVNULL,
                          stderr=subprocess.DEVNULL).returncode == 0


def verify_service_root(plist, root):
    if plist.exists():
        config = plistlib.loads(plist.read_bytes())
        args = config.get("ProgramArguments", [])
        if config.get("Label") != LABEL or len(args) < 2 or Path(args[1]).resolve() != root / "qibai_bridge.py":
            raise ValueError("已有服务来自其他安装目录；请用原安装时的 --local-store 操作。")


def install(home, root, personal, thread_id):
    domain = gui_domain()
    plist = Path.home() / "Library/LaunchAgents" / (LABEL + ".plist")
    verify_service_root(plist, root)
    if Path(__file__).resolve().parent == root and not plist.exists():
        raise ValueError("请选择独立的应用数据目录，不要把下载的源码目录作为 --local-store。")
    drive = personal / "Qibai" / "channels" / thread_id
    if not drive.is_dir():
        raise ValueError("请先运行 Windows 配对脚本，等待该频道文件夹同步到 Mac 的个人 OneDrive。")
    store = root / "channels" / thread_id
    store.mkdir(parents=True, exist_ok=True)
    probe = Watcher(home, store, thread_id)
    try:
        while True:
            outcome = probe.sample(time.monotonic())
            if outcome != "backlog":
                break
        if outcome != "ok" or probe.status["state"] == "unknown":
            raise ValueError("未找到该聊天的本地任务状态。请先在这台 Mac 的 Codex 中发送一条消息，并核对 UUID。")
    finally:
        probe.close_db()
    key, approved = Enrollment(drive, store).resolve("install")
    if not key:
        raise ValueError("Mac 安装器未读到有效的配对文件。请先在 Windows 配对并等待 OneDrive 下载完成。")

    script = root / "qibai_bridge.py"
    selection = root / "active-channel.json"
    config = {"Label": LABEL, "ProgramArguments": [sys.executable, str(script), "--serve",
              "--thread-id", thread_id, "--codex-home", str(home), "--onedrive", str(personal),
              "--local-store", str(root)], "RunAtLoad": True, "KeepAlive": True,
              "ThrottleInterval": 15, "ProcessType": "Background"}
    source = Path(__file__).read_bytes()
    files = {script: source, plist: plistlib.dumps(config)}
    previous = {path: path.read_bytes() if path.exists() else None for path in (*files, selection)}
    was_loaded = service_loaded(domain)
    if was_loaded:
        subprocess.run(["launchctl","bootout",domain+"/"+LABEL],check=True)
    try:
        for path, content in files.items():
            replace_bytes(path, content)
        subprocess.run(["launchctl","bootstrap",domain,str(plist)],check=True)
        write_json(selection, {"threadId": thread_id, "onedrive": str(personal)})
    except (OSError, subprocess.SubprocessError):
        if service_loaded(domain):
            subprocess.run(["launchctl","bootout",domain+"/"+LABEL],check=True)
        for path, content in previous.items():
            if content is not None:
                replace_bytes(path, content)
            elif path.exists():
                path.unlink()
        if was_loaded and previous[plist] is not None:
            subprocess.run(["launchctl","bootstrap",domain,str(plist)],check=True)
        raise
    print("Mac 状态同步已安装。本机配对已登记，跨网络完成提醒" + ("已启用。" if approved else "已关闭。"))


def uninstall(root):
    domain = gui_domain()
    plist = Path.home() / "Library/LaunchAgents" / (LABEL + ".plist")
    verify_service_root(plist, root)
    if not plist.is_file():
        if service_loaded(domain):
            raise ValueError("服务已加载，但缺少安装清单。请先核对本机的 LaunchAgents 目录。")
        print("没有已安装的 Mac 后台同步服务。")
        return
    if service_loaded(domain):
        subprocess.run(["launchctl","bootout",domain+"/"+LABEL],check=True)
    # Preserve private pairing data so the user can reconnect without changing Windows.
    for path in (plist, root / "qibai_bridge.py", root / "active-channel.json"):
        if path.exists():
            path.unlink()
    print("Mac 后台同步已卸载。频道配对缓存仍保存在本机的 channels 目录中。")


def show_status(root):
    domain = gui_domain()
    print("后台服务：" + ("已加载" if service_loaded(domain) else "未加载"))
    active = read_json(root / "active-channel.json")
    if not turn_id(active.get("threadId")):
        print("尚未安装频道。")
        return
    thread_id = channel_id(active["threadId"])
    print("本机所选频道：" + thread_id)
    store = root / "channels" / thread_id
    lan = read_json(store / "fast-local.json")
    relay = read_json(store / "relay-checkpoint.json")
    print("最近记录的局域网配对：" + ("已就绪" if lan.get("paired") else "尚未就绪"))
    print("最近记录的公网中继：" + ("已启用" if relay.get("active") else "尚未启用"))
    progress = read_json(store / "cursor.json")
    status = safe_status(progress.get("status"))
    print("最近任务状态：" + status["state"])
    if relay.get("lastError"):
        print("最近一次中继投递未成功。")


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--thread-id", help="Mac 上所选 Codex 聊天的 UUID 或聊天链接")
    p.add_argument("--codex-home", type=Path, default=Path(os.environ.get("CODEX_HOME") or Path.home()/".codex"))
    p.add_argument("--local-store", type=Path, default=SUPPORT)
    p.add_argument("--onedrive", help="两台设备使用的个人 OneDrive 根目录")
    mode = p.add_mutually_exclusive_group(required=True)
    mode.add_argument("--list-channels",action="store_true",help="仅在本机列出最近聊天的 ID 和可用的标题")
    mode.add_argument("--once",action="store_true",help="把本轮状态写入配对频道的 OneDrive 文件夹一次")
    mode.add_argument("--serve",action="store_true",help=argparse.SUPPRESS)
    mode.add_argument("--install",action="store_true",help="安装或切换到指定频道")
    mode.add_argument("--status",action="store_true",help="查看已安装的服务及本机配对状态")
    mode.add_argument("--uninstall",action="store_true",help="停止并移除 Mac 后台服务")
    mode.add_argument("--check-fast-cipher",action="store_true")
    mode.add_argument("--import-pair",action="store_true",help="重新导入当前用户的配对配置")
    mode.add_argument("--disable-relay",action="store_true",help="在此 Mac 持久关闭所选频道的跨网络提醒")
    mode.add_argument("--enable-relay",action="store_true",help="验证 OneDrive 的授权并恢复所选频道的跨网络提醒")
    args = p.parse_args()
    home = args.codex_home.expanduser().resolve()
    root = args.local_store.expanduser().resolve()
    if args.list_channels:
        list_channels(home)
        return
    if args.check_fast_cipher:
        gui_domain()
        MacAes()
        print("Native AES-256-CBC/PKCS7 verified.")
        return
    if args.uninstall:
        uninstall(root)
        return
    if args.status:
        show_status(root)
        return

    active = read_json(root / "active-channel.json")
    value = args.thread_id or (None if args.install else active.get("threadId"))
    if not isinstance(value, str):
        raise ValueError("请用 --thread-id 选择频道。使用 --list-channels 可以查看本机聊天。")
    thread_id = channel_id(value)
    store = root / "channels" / thread_id
    if args.disable_relay:
        Enrollment(None,store).disable()
        print("这台 Mac 上该频道的跨网络完成提醒已关闭。")
        return
    personal = personal_drive(args.onedrive or active.get("onedrive"))
    if args.install:
        install(home, root, personal, thread_id)
        return
    drive = personal / "Qibai" / "channels" / thread_id
    if args.import_pair or args.enable_relay:
        _, approved = Enrollment(drive,store).resolve("enable" if args.enable_relay else "import")
        print("本机配对已登记。跨网络完成提醒" + ("已启用。" if approved else "已关闭。"))
        return
    if not drive.is_dir() and args.once:
        raise ValueError("没有找到同步的频道文件夹。请检查配对及个人 OneDrive 根目录。")
    publish(Watcher(home, store, thread_id), drive, args.once)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, sqlite3.Error, subprocess.CalledProcessError) as error:
        sys.exit(str(error))


