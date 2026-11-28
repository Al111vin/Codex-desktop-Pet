"""Installation and configuration tests using temporary homes and a mock login service."""
import base64
from contextlib import redirect_stdout
import io
import json
from pathlib import Path
import plistlib
import sqlite3
import subprocess
import tempfile
import unittest
from unittest.mock import patch

import qibai_bridge as bridge


FIRST = "aaaaaaaa-aaaa-4aaa-aaaa-aaaaaaaaaaaa"
SECOND = "bbbbbbbb-bbbb-4bbb-bbbb-bbbbbbbbbbbb"
TURN_A = "11111111-1111-4111-a111-111111111111"
TURN_B = "22222222-2222-4222-a222-222222222222"


class PublicSetup(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.home = Path(self.temp.name)
        self.codex = self.home / "codex"
        self.root = self.home / "local"
        self.personal = self.home / "drive"
        self.plist = self.home / "Library/LaunchAgents" / (bridge.LABEL + ".plist")
        self.db = self.codex / "thread_history_1.sqlite"
        self.codex.mkdir()
        con = sqlite3.connect(self.db)
        try:
            con.execute("CREATE TABLE thread_turns(thread_id,turn_id,status,started_at,completed_at,rollout_ordinal)")
            con.execute("INSERT INTO thread_turns VALUES(?,?,?,?,?,?)",(FIRST,TURN_A,"completed",100,120,1))
            con.execute("INSERT INTO thread_turns VALUES(?,?,?,?,?,?)",(SECOND,TURN_B,"inProgress",130,None,2))
            con.commit()
        finally:
            con.close()
        for ident in (FIRST, SECOND):
            bridge.write_json(self.share(ident) / bridge.PAIR,
                              {"schema": 1, "key": base64.b64encode(bytes(range(32))).decode()})

    def share(self, ident):
        return self.personal / "Qibai" / "channels" / ident

    def cli(self, *args):
        with patch("sys.argv",["bridge","--codex-home",str(self.codex),"--local-store",str(self.root),*args]):
            out = io.StringIO()
            with redirect_stdout(out):
                bridge.main()
            return out.getvalue()

    def test_channel_link_formats_and_invalid_inputs(self):
        for value in (FIRST.upper(), "thread://" + FIRST + "?hostId=local", "codex://threads/" + FIRST):
            self.assertEqual(bridge.channel_id(value), FIRST)
        for value in ("", "../"+FIRST, "00000000-0000-0000-0000-000000000000",
                      "https://example.org/"+FIRST, "thread://" + FIRST + "/wrong"):
            with self.subTest(value=value), self.assertRaises(ValueError):
                bridge.channel_id(value)

    def test_list_names_stays_local_and_lists_history_ids(self):
        idx = sqlite3.connect(self.codex / "state_5.sqlite")
        try:
            idx.execute("CREATE TABLE threads(id,title,updated_at)")
            idx.execute("INSERT INTO threads VALUES(?,?,?)",(FIRST,"Example\nprivate title",42))
            idx.commit()
        finally:
            idx.close()
        with patch.object(bridge,"personal_drive",side_effect=AssertionError):
            listing = self.cli("--list-channels")
        self.assertIn(FIRST + "\tExample private title", listing)
        self.assertIn(SECOND, listing)
        self.assertFalse(self.root.exists())

    def test_two_once_runs_separate_shared_output_and_local_cursors(self):
        for ident in (FIRST, SECOND):
            self.cli("--once","--thread-id",ident,"--onedrive",str(self.personal))
        for ident, turn, other in ((FIRST,TURN_A,TURN_B),(SECOND,TURN_B,TURN_A)):
            feed = json.loads((self.share(ident) / bridge.SHARED).read_bytes())
            self.assertEqual((feed["threadId"],feed["turnId"]), (ident,turn))
            self.assertNotIn(other,str(feed))
            self.assertTrue((self.root / "channels" / ident / "cursor.json").is_file())

    def test_install_switch_rollback_and_uninstall(self):
        state = {"loaded": False, "fail_next": False}

        def launch(args, **kwargs):
            self.assertEqual(args[0], "launchctl")
            if args[1] == "bootout":
                state["loaded"] = False
            elif args[1] == "bootstrap":
                if state["fail_next"]:
                    state["fail_next"] = False
                    raise subprocess.CalledProcessError(1, args)
                state["loaded"] = True
            else:
                self.fail("unexpected launchctl operation")
            return subprocess.CompletedProcess(args,0)

        active = self.root / "active-channel.json"
        with patch.object(bridge,"gui_domain",return_value="gui/123"), patch.object(Path,"home",return_value=self.home), \
             patch.object(bridge,"service_loaded",side_effect=lambda domain:state["loaded"]), \
             patch.object(bridge.subprocess,"run",side_effect=launch):
            for ident in (FIRST, SECOND):
                self.cli("--install","--thread-id",ident,"--onedrive",str(self.personal))
                args = plistlib.loads(self.plist.read_bytes())["ProgramArguments"]
                self.assertEqual(args[args.index("--thread-id")+1],ident)
                self.assertEqual(json.loads(active.read_bytes())["threadId"],ident)
                self.assertTrue(state["loaded"])
            state["fail_next"] = True
            with self.assertRaises(subprocess.CalledProcessError):
                self.cli("--install","--thread-id",FIRST,"--onedrive",str(self.personal))
            self.assertEqual(json.loads(active.read_bytes())["threadId"],SECOND)
            self.assertIn(SECOND,plistlib.loads(self.plist.read_bytes())["ProgramArguments"])
            self.assertTrue(state["loaded"])
            self.assertIn(SECOND,self.cli("--status"))
            with patch.object(bridge,"personal_drive",side_effect=AssertionError):
                self.cli("--disable-relay")
                self.cli("--uninstall")
            self.assertFalse(state["loaded"])
            self.assertFalse(active.exists())
            self.assertFalse(self.plist.exists())
            self.assertFalse((self.root/"qibai_bridge.py").exists())
            self.assertTrue((self.root/"channels"/SECOND/"pairing/enrollment-v1.json").exists())
            self.assertTrue((self.share(SECOND)/bridge.PAIR).exists())
            (self.root/"qibai_bridge.py").write_text("independent source file",encoding="utf-8")
            self.cli("--uninstall")
            self.assertTrue((self.root/"qibai_bridge.py").exists())


if __name__ == "__main__":
    unittest.main()
