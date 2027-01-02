import hashlib
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
root=Path(__file__).resolve().parents[2]
spec=importlib.util.spec_from_file_location("inspect_plan_recovery",root/"tools/verification/inspect_plan_recovery.py")
inspector=importlib.util.module_from_spec(spec);spec.loader.exec_module(inspector)
def digest(b):return hashlib.sha256(b).hexdigest().upper()

class CombinedInspectorTests(unittest.TestCase):
    def setUp(self):
        self.tmp=tempfile.TemporaryDirectory();self.parent=Path(self.tmp.name);self.store=self.parent/"plans";self.store.mkdir()
        self.manifest=self.parent/"plans.manifest.json";self.manifest.write_bytes(b"prior")
        self.stage=self.parent/(self.manifest.name+".membership-stage-"+"1"*32);self.stage.write_bytes(b"candidate")
        self.rollback=self.parent/(self.manifest.name+".membership-rollback-"+"2"*32)
        self.marker=self.parent/(self.manifest.name+".membership-journal")
        self.plan=self.store/"p.json";self.plan.write_bytes(b"plan")
        self.recovery=self.store/("p.json.membership-delete-"+"3"*32)
        self.rec={"version":1,"operation":"select","manifestPrimary":self.manifest.name,"manifestStage":self.stage.name,"manifestRollback":self.rollback.name,
                  "manifestPriorSha256":digest(b"prior"),"manifestCandidateSha256":digest(b"candidate"),
                  "planPrimary":None,"planRecovery":None,"planPriorSha256":None,"planCandidateSha256":None}
    def tearDown(self): self.tmp.cleanup()
    def write(self): self.marker.write_text(json.dumps(self.rec))
    def snapshot(self):
        return {str(p.relative_to(self.parent)): p.read_bytes() if p.is_file() and not p.is_symlink() else "<entry>" for p in self.parent.rglob("*")}
    def inspect(self):
        before=self.snapshot();result=inspector.inspect(self.store);self.assertEqual(before,self.snapshot());return result
    def test_select(self):
        self.write();result=self.inspect()
        self.assertTrue(result["recoveryRequired"]);self.assertEqual(result["markers"],[])
        self.assertEqual(result["membershipMarker"]["artifacts"]["manifestPrimary"]["classification"],"matches-prior")
    def test_delete_retired(self):
        self.rec.update(operation="delete",planPrimary=self.plan.name,planRecovery=self.recovery.name,planPriorSha256=digest(b"plan"))
        self.plan.rename(self.recovery);self.write();result=self.inspect()["membershipMarker"]["artifacts"]
        self.assertEqual(result["planRecovery"]["classification"],"matches-prior");self.assertEqual(result["planPrimary"]["classification"],"missing")
    def test_add_published(self):
        self.rec.update(operation="add",planPrimary=self.plan.name,planRecovery="p.json.membership-add-"+"3"*32,planCandidateSha256=digest(b"plan"))
        self.write();result=self.inspect()["membershipMarker"]["artifacts"];self.assertEqual(result["planPrimary"]["classification"],"matches-candidate")
    def test_both(self):
        self.write();(self.store/"p.json.edit-journal").write_text("partial")
        result=self.inspect();self.assertEqual(len(result["markers"]),1);self.assertIsNotNone(result["membershipMarker"])
    def test_directory_marker(self):
        self.marker.mkdir();result=self.inspect();self.assertTrue(result["recoveryRequired"]);self.assertIn("malformed",result["membershipMarker"])
    def test_missing_store_with_marker(self):
        self.plan.unlink();self.store.rmdir();self.write();result=self.inspect();self.assertTrue(result["recoveryRequired"]);self.assertFalse(self.store.exists())
    def test_foreign_artifact_path(self):
        self.rec["manifestStage"]="../unsafe";self.write();item=self.inspect()["membershipMarker"];self.assertIn("malformed",item);self.assertNotIn("artifacts",item)
    def test_partial_and_unknown_hash(self):
        self.marker.write_text("{");self.assertIn("malformed",self.inspect()["membershipMarker"])
        self.rec["manifestCandidateSha256"]="bad";self.write();self.assertIn("malformed",self.inspect()["membershipMarker"])
    def test_manifest_prior_absent(self):
        self.rec["manifestPriorSha256"]=None;self.manifest.unlink();self.write();result=self.inspect()["membershipMarker"]
        self.assertIsNone(result["record"]["manifestPriorSha256"]);self.assertEqual(result["artifacts"]["manifestPrimary"]["classification"],"missing")
if __name__=="__main__":unittest.main(verbosity=2)
