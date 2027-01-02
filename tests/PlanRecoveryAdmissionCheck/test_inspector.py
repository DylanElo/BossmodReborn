import hashlib
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

root=Path(__file__).resolve().parents[2]
spec=importlib.util.spec_from_file_location("inspect_plan_recovery",root/"tools/verification/inspect_plan_recovery.py")
inspector=importlib.util.module_from_spec(spec)
spec.loader.exec_module(inspector)

class InspectorTests(unittest.TestCase):
    def setUp(self):
        self.tmp=tempfile.TemporaryDirectory()
        self.store=Path(self.tmp.name)/"plans"
        self.store.mkdir()
        self.manifest=self.store.parent/"plans.manifest.json"
        self.manifest.write_bytes(b"manifest original")
        self.before=b"prior plan bytes"
        self.after=b"candidate plan bytes"
        self.primary=self.store/"p.json"
        self.staged=self.store/("p.json.edit-stage-"+"1"*32)
        self.rollback=self.store/("p.json.edit-rollback-"+"2"*32)
        self.marker=self.store/"p.json.edit-journal"
        self.primary.write_bytes(self.before)
        self.staged.write_bytes(self.after)
        self.rec={
            "version":1,"guid":"p","primary":self.primary.name,"staged":self.staged.name,"rollback":self.rollback.name,
            "priorSha256":hashlib.sha256(self.before).hexdigest().upper(),
            "candidateSha256":hashlib.sha256(self.after).hexdigest().upper()
        }
    def tearDown(self):
        self.tmp.cleanup()
    def write_marker(self):
        self.marker.write_text(json.dumps(self.rec))
    def inventory(self):
        before={p: p.read_bytes() for p in [self.manifest,*self.store.iterdir()] if p.is_file() and not p.is_symlink()}
        result=inspector.inspect(self.store)
        after={p:p.read_bytes() for p in [self.manifest,*self.store.iterdir()] if p.is_file() and not p.is_symlink()}
        self.assertEqual(before,after)
        return result
    def classify(self):
        self.write_marker()
        report=self.inventory()
        self.assertTrue(report["recoveryRequired"])
        self.assertEqual(report["markers"][0]["decision"],"manual-review-required")
        return {k:v["classification"] for k,v in report["markers"][0]["artifacts"].items()}
    def test_no_marker_not_health_claim(self):
        result=self.inventory()
        self.assertFalse(result["recoveryRequired"])
        self.assertIn("not proof",result["warning"])
    def test_prior_stage(self):
        self.assertEqual(self.classify(),{"primary":"matches-prior","staged":"matches-candidate","rollback":"missing"})
    def test_published(self):
        self.rollback.write_bytes(self.before);self.primary.write_bytes(self.after);self.staged.unlink()
        self.assertEqual(self.classify(),{"primary":"matches-candidate","staged":"missing","rollback":"matches-prior"})
    def test_foreign(self):
        self.primary.write_bytes(b"foreign")
        self.assertEqual(self.classify()["primary"],"foreign")
    def test_truncated(self):
        self.marker.write_bytes(b"{")
        report=self.inventory()
        self.assertTrue(report["recoveryRequired"])
        self.assertIn("malformed",report["markers"][0])
    def test_path_traversal(self):
        self.rec["rollback"]="../plans.manifest.json";self.write_marker()
        result=self.inventory()["markers"][0]
        self.assertIn("malformed",result)
        self.assertNotIn("artifacts",result)
    def test_duplicate_keys(self):
        self.marker.write_text('{"version":1,"version":2}')
        self.assertIn("duplicate",self.inventory()["markers"][0]["malformed"])
    def test_symlink(self):
        self.primary.unlink();self.primary.symlink_to(self.manifest)
        self.assertEqual(self.classify()["primary"],"unreadable")
    def test_unknown_hash(self):
        self.rec["priorSha256"]="bad";self.write_marker()
        self.assertIn("invalid SHA256",self.inventory()["markers"][0]["malformed"])
    def test_equal_hashes(self):
        self.rec["candidateSha256"]=self.rec["priorSha256"]
        self.assertEqual(self.classify()["primary"],"matches-prior-and-candidate")

if __name__=="__main__":
    unittest.main(verbosity=2)
