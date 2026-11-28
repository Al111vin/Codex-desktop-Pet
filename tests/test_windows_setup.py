"""Exercise first pairing and channel switches without loading the pet or contacting a relay."""
import base64
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
import uuid


@unittest.skipUnless(os.name == "nt", "Windows PowerShell setup")
class WindowsSetupTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="qibai-setup-test-")
        self.addCleanup(self.temporary.cleanup)
        root = Path(self.temporary.name)
        self.shared = root / "Personal OneDrive"
        self.shared.mkdir()
        self.profile = root / "Local" / "QibaiPet"
        self.env = dict(os.environ, LOCALAPPDATA=str(self.profile.parent))
        self.channel = str(uuid.uuid4())

    def setup_channel(self, thread, *options, succeeds=True):
        script = Path(__file__).resolve().parents[1] / "scripts/setup-channel.ps1"
        result = subprocess.run(
            ["powershell.exe", "-NoProfile", "-NonInteractive", "-File", str(script),
             "-ThreadId", thread, "-OneDriveRoot", str(self.shared), *options],
            env=self.env, capture_output=True,
        )
        self.assertEqual(result.returncode == 0, succeeds, result.stderr.decode(errors="replace"))

    def config(self, thread, name):
        path = self.shared / "Qibai" / "channels" / thread / name
        return json.loads(path.read_text(encoding="utf-8"))

    def test_pair_then_switch(self):
        self.setup_channel(f"thread://{self.channel}?hostId=fixture", "-DisplayName", "Example")
        key = self.config(self.channel, "fast-pair.json")["key"]
        self.assertEqual(len(base64.b64decode(key, validate=True)), 32)
        self.assertFalse(self.config(self.channel, "relay-approved-v1.json")["enabled"])
        self.setup_channel(self.channel, "-EnableRelay")
        self.setup_channel(f"codex://threads/{self.channel}")
        local = json.loads((self.profile / "channel.json").read_text(encoding="utf-8"))
        self.assertEqual(local["displayName"], "Example")
        self.assertEqual(self.config(self.channel, "fast-pair.json")["key"], key)
        self.assertTrue(self.config(self.channel, "relay-approved-v1.json")["enabled"])
        self.setup_channel(self.channel, "-DisableRelay")
        self.assertFalse(self.config(self.channel, "relay-approved-v1.json")["enabled"])

        another = str(uuid.uuid4())
        self.setup_channel(another)
        self.assertNotEqual(self.config(another, "fast-pair.json")["key"], key)
        local = json.loads((self.profile / "channel.json").read_text(encoding="utf-8"))
        self.assertEqual(local["threadId"], another)
        self.assertEqual(local["oneDriveRoot"], str(self.shared))
        self.assertNotIn("key", local)

    def test_invalid_id_does_not_create_pair(self):
        self.setup_channel("not-a-thread", succeeds=False)
        self.assertEqual(list(self.shared.iterdir()), [])
        self.assertFalse(self.profile.exists())

    def test_damaged_existing_pair_is_preserved(self):
        folder = self.shared / "Qibai" / "channels" / self.channel
        folder.mkdir(parents=True)
        pair = folder / "fast-pair.json"
        pair.write_text("{}", encoding="utf-8")
        self.setup_channel(self.channel, succeeds=False)
        self.assertEqual(pair.read_text("utf-8"), "{}")
        self.assertFalse((folder / "relay-approved-v1.json").exists())


if __name__ == "__main__":
    unittest.main()
