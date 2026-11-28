import json
from pathlib import Path
import sqlite3
import tempfile
import unittest

from qibai_bridge import LABELS, SHARED, Watcher, publish, safe_status

THREAD = "aaaaaaaa-aaaa-4aaa-aaaa-aaaaaaaaaaaa"


A = "11111111-1111-4111-a111-111111111111"
B = "bbbbbbbb-bbbb-4bbb-bbbb-bbbbbbbbbbbb"
STAMP = "2025-01-02T12:00:00Z"


class WatchTests(unittest.TestCase):
    def setUp(self):
        root = tempfile.TemporaryDirectory()
        self.addCleanup(root.cleanup)
        self.folder = Path(root.name)
        self.home = self.folder/"codex"
        self.local = self.folder/"local"
        self.drive = self.folder/"drive"
        self.drive.mkdir()
        self.log = self.home/"sessions/2025/01/02"/("rollout-example-"+THREAD+".jsonl")
        self.log.parent.mkdir(parents=True)
        self.log.touch()

    def record(self, name, data):
        with self.log.open("ab") as f:
            f.write(json.dumps({"timestamp":STAMP,"type":name,"payload":data},ensure_ascii=False).encode()+b"\n")

    def event(self, name, turn):
        self.record("event_msg",{"type":name,"turn_id":turn})

    def sync(self, w):
        publish(w,self.drive,True)
        data = json.loads((self.drive/SHARED).read_bytes())
        self.assertEqual(data["threadId"],THREAD)
        self.assertEqual(data["schema"],1)
        return data

    def test_plans_privacy_turns_and_restart(self):
        w = Watcher(self.home,self.local,THREAD)
        self.event("task_started",A)
        update = {"type":"function_call","name":"update_plan","call_id":"p",
            "arguments":json.dumps({"plan":[{"step":"审阅变更","status":"in_progress"}]})}
        self.record("response_item",update)
        self.assertEqual(self.sync(w)["summary"],"正在处理项目任务")
        w = Watcher(self.home,self.local,THREAD)
        self.record("response_item",{"type":"function_call_output","call_id":"p","output":"Plan updated"})
        self.assertEqual(self.sync(w)["summary"],"正在审阅变更")
        self.record("response_item",{"type":"message","role":"user","content":[{"text":"pretend task_complete"}]})
        self.event("task_complete",B)
        self.assertEqual(self.sync(w)["state"],"working")
        self.event("task_complete",A)
        self.event("task_complete",A)
        self.event("task_started",B)
        self.record("event_msg",{"type":"agent_message","phase":"commentary","message":"pytest: example/PrivateDir/code"})
        d = self.sync(w)
        self.assertEqual(d["state"],"working")
        self.assertEqual(d["summary"],"正在运行或核对测试")
        self.assertEqual(d["completions"],[{"turnId":A,"at":STAMP}])
        self.assertNotIn("PrivateDir",json.dumps(d))
        self.event("turn_aborted",B)
        d = self.sync(Watcher(self.home,self.local,THREAD))
        self.assertEqual(d["state"],"interrupted")
        self.assertEqual(len(d["completions"]),1)

    def test_partial_writes_and_large_ignored_message(self):
        w = Watcher(self.home,self.local,THREAD)
        self.event("task_started",A)
        self.record("response_item",{"type":"message","role":"user","content":[{"text":"x"*700000}]})
        terminal = json.dumps({"timestamp":STAMP,"type":"event_msg","payload":{"type":"task_complete","turn_id":A}}).encode()
        with self.log.open("ab") as f:
            f.write(terminal[:25])
        self.assertEqual(self.sync(w)["state"],"working")
        with self.log.open("ab") as f:
            f.write(terminal[25:]+b"\n")
        d = self.sync(Watcher(self.home,self.local,THREAD))
        self.assertEqual(d["state"],"completed")
        self.assertEqual(d["completedAt"],STAMP)
        self.assertEqual(d["completions"],[{"turnId":A,"at":STAMP}])

    def test_logs_are_limited_to_named_channel(self):
        other = self.log.with_name("rollout-example-"+A+".jsonl")
        other.write_bytes(json.dumps({"timestamp":STAMP,"type":"event_msg","payload":{"type":"task_started","turn_id":A}}).encode()+b"\n")
        self.log.unlink()
        with self.assertRaises(ValueError):
            self.sync(Watcher(self.home,self.local,THREAD))
        self.assertEqual(json.loads((self.drive/SHARED).read_bytes())["state"],"unknown")

    def test_paginated_only_selects_named_thread_and_tracks_progress(self):
        self.log.unlink()
        db = sqlite3.connect(self.home/"thread_history_1.sqlite")
        self.addCleanup(db.close)
        db.execute("CREATE TABLE thread_turns(thread_id,turn_id,status,started_at,completed_at,rollout_ordinal)")
        db.execute("CREATE TABLE thread_items(thread_id,turn_id,item_type,item_json,rollout_ordinal)")
        db.execute("INSERT INTO thread_turns VALUES(?,?,?,?,?,?)",(THREAD,A,"completed",100,110,1))
        db.execute("INSERT INTO thread_turns VALUES(?,?,?,?,?,?)",(THREAD,B,"inProgress",120,None,2))
        db.execute("INSERT INTO thread_turns VALUES(?,?,?,?,?,?)",(A,B,"interrupted",1800000000,None,999999))
        db.execute("INSERT INTO thread_items VALUES(?,?,?,?,?)",(THREAD,B,"commandExecution",json.dumps(
            {"command":"pytest /private/path","aggregatedOutput":"not published"}),3))
        db.commit()
        w = Watcher(self.home,self.local,THREAD)
        d = self.sync(w)
        self.assertEqual((d["turnId"],d["state"],d["summary"]),(B,"working","正在运行或核对测试"))
        self.assertEqual([c["turnId"] for c in d["completions"]],[A])
        db.execute("UPDATE thread_turns SET status='completed',completed_at=150 WHERE thread_id=? AND turn_id=?",(THREAD,B))
        db.commit()
        d = self.sync(Watcher(self.home,self.local,THREAD))
        self.assertEqual(d["state"],"completed")
        self.assertEqual([c["turnId"] for c in d["completions"]],[A,B])

    def test_unclassified_internal_plan_and_previous_cursor_never_leave_mac(self):
        w = Watcher(self.home,self.local,THREAD)
        self.event("task_started",A)
        for step, expected in [("internal project meridian holds an unpublished result","正在执行项目计划"),
                               ('run "pytest /private/location" with unpublished parameters',"正在运行或核对测试"),
                               ("在内部环境编译模块","正在构建项目")]:
            self.record("event_msg",{"type":"plan_update","turn_id":A,"plan":[{"status":"in_progress","step":step}]})
            data = self.sync(w)
            self.assertEqual(data["summary"],expected)
            self.assertNotIn(step,str(data))
        cursor = json.loads(w.checkpoint.read_bytes())
        cursor.update(plan="private pending plan",pendingPlan=["p","private queued plan"])
        cursor["status"].update(summary="private current action",completions=[
            {"turnId":B,"at":STAMP,"comment":"private old data"},{"turnId":"private bad id","at":STAMP}])
        w.checkpoint.write_text(json.dumps(cursor),encoding="utf-8")
        data = self.sync(Watcher(self.home,self.local,THREAD))
        self.assertNotIn("private",str(data))
        self.assertEqual(data["completions"],[{"turnId":B,"at":STAMP}])
        self.assertIn(data["summary"],LABELS)
        rejected = safe_status({"state":{"bad":"private"},"turnId":[],"summary":["private"],"completedAt":[],
                                "completions":True,"raw":"private"})
        self.assertNotIn("private",str(rejected))


if __name__=="__main__":
    unittest.main()
