"""Check the startup task definition offline without registering a task."""
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


@unittest.skipUnless(os.name == "nt", "Windows .NET Framework compiler")
class StartWithCodexTests(unittest.TestCase):
    def test_activation_filters_ownership_and_portable_path(self):
        root = Path(__file__).resolve().parents[1]
        framework = Path(os.environ["WINDIR"]) / "Microsoft.NET"
        compiler = next(f for arch in ("Framework64", "Framework")
                        if (f := framework / arch / "v4.0.30319" / "csc.exe").is_file())
        with tempfile.TemporaryDirectory() as folder:
            test = Path(folder) / "checks.exe"
            subprocess.run([str(compiler), "/nologo", "/codepage:65001", "/out:" + str(test),
                            str(root / "runtime/StartWithCodex.cs"),
                            str(root / "tests/StartWithCodexChecks.cs")], check=True)
            subprocess.run([str(test)], check=True)
