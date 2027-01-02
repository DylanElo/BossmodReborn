"""Read-only inventory of an OFFLINE COPY of a cooldown-plan store and its manifest.

No repair, restore, rename, delete, or approval is performed. A readable marker
is evidence, not authorization to clear it. Exit 2 signals manual review.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import stat

EXT = ".json.edit-journal"
JOURNAL_LIMIT = 64 * 1024
HASH = re.compile(r"[0-9A-Fa-f]{64}\Z")
NAME = re.compile(r"[A-Za-z0-9_-]+\Z")

def plain_file(path):
    """Reject links/reparse points and nonregular files without following them."""
    info = path.lstat()
    if not stat.S_ISREG(info.st_mode) or getattr(info, "st_file_attributes", 0) & 0x400:
        raise ValueError("not a plain regular file")
    return info

def sha(path):
    try:
        info = plain_file(path)
        with path.open("rb") as stream:
            opened = os.fstat(stream.fileno())
            if (opened.st_dev, opened.st_ino) != (info.st_dev, info.st_ino):
                raise ValueError("file replaced during inspection")
            digest = hashlib.file_digest(stream, "sha256").hexdigest().upper()
        after = plain_file(path)
        attrs = ("st_dev", "st_ino", "st_mtime_ns", "st_size")
        if any(getattr(after, k) != getattr(info, k) for k in attrs):
            raise ValueError("file changed during inspection")
        return {"sha256": digest, "status": "readable", "bytes": info.st_size}
    except FileNotFoundError:
        return {"status": "missing"}
    except (OSError, ValueError) as ex:
        return {"status": "unreadable", "reason": str(ex)}

def no_duplicate_keys(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError("duplicate JSON key")
        result[key] = value
    return result

def validated_marker(path):
    info = plain_file(path)
    if info.st_size > JOURNAL_LIMIT:
        raise ValueError("marker exceeds bounded size")
    with path.open("rb") as stream:
        opened = os.fstat(stream.fileno())
        if (opened.st_dev, opened.st_ino) != (info.st_dev, info.st_ino):
            raise ValueError("marker replaced during read")
        raw = stream.read(JOURNAL_LIMIT + 1)
    if len(raw) != info.st_size:
        raise ValueError("marker changed or exceeded bounded size")
    marker = json.loads(raw, object_pairs_hook=no_duplicate_keys)
    keys = {"version", "guid", "primary", "staged", "rollback", "priorSha256", "candidateSha256"}
    if not isinstance(marker, dict) or set(marker) != keys or type(marker["version"]) is not int or marker["version"] != 1:
        raise ValueError("unknown marker schema")
    if any(not isinstance(marker[key], str) for key in keys - {"version"}):
        raise ValueError("invalid marker field type")
    guid = marker["guid"]
    if not NAME.fullmatch(guid) or path.name != guid + EXT or marker["primary"] != guid + ".json":
        raise ValueError("marker/plan file identity mismatch")
    for key in ("staged", "rollback"):
        expected = re.escape(guid + ".json.edit-" + ("stage" if key == "staged" else key) + "-") + r"[0-9a-fA-F]{32}\Z"
        if not re.fullmatch(expected, marker[key]):
            raise ValueError("unsafe recovery artifact name")
    for key in ("priorSha256", "candidateSha256"):
        if not HASH.fullmatch(marker[key]):
            raise ValueError("invalid SHA256 in marker")
        marker[key] = marker[key].upper()
    return marker, hashlib.sha256(raw).hexdigest().upper()

def classify(digest, prior, candidate):
    if digest.get("status") != "readable":
        return digest.get("status")
    current = digest["sha256"]
    if current == prior == candidate:
        return "matches-prior-and-candidate"
    if current == prior:
        return "matches-prior"
    if current == candidate:
        return "matches-candidate"
    return "foreign"

def validated_membership_marker(path, manifest_name):
    info = plain_file(path)
    if info.st_size > JOURNAL_LIMIT:
        raise ValueError("membership marker exceeds bounded size")
    with path.open("rb") as stream:
        opened = os.fstat(stream.fileno())
        if (opened.st_dev, opened.st_ino) != (info.st_dev, info.st_ino):
            raise ValueError("membership marker replaced during read")
        raw = stream.read(JOURNAL_LIMIT + 1)
    if len(raw) != info.st_size:
        raise ValueError("membership marker changed or exceeded bounded size")
    marker = json.loads(raw, object_pairs_hook=no_duplicate_keys)
    keys = {"version", "operation", "manifestPrimary", "manifestStage", "manifestRollback", "manifestPriorSha256",
            "manifestCandidateSha256", "planPrimary", "planRecovery", "planPriorSha256", "planCandidateSha256"}
    if not isinstance(marker, dict) or set(marker) != keys or type(marker["version"]) is not int or marker["version"] != 1:
        raise ValueError("unknown membership marker schema")
    op = marker["operation"]
    if not isinstance(op, str) or op not in {"add", "delete", "select", "legacy-manifest"}:
        raise ValueError("unknown membership operation")
    if marker["manifestPrimary"] != manifest_name or path.name != manifest_name + ".membership-journal":
        raise ValueError("membership manifest identity mismatch")
    for key, suffix in (("manifestStage", "stage"), ("manifestRollback", "rollback")):
        name = marker[key]
        if not isinstance(name, str) or not re.fullmatch(re.escape(manifest_name + ".membership-" + suffix + "-") + r"[0-9a-fA-F]{32}\Z", name):
            raise ValueError("unsafe membership manifest artifact name")
    def digest(key, nullable=False):
        val = marker[key]
        if nullable and val is None:
            return
        if not isinstance(val, str) or not HASH.fullmatch(val):
            raise ValueError("invalid membership SHA256")
        marker[key] = val.upper()
    digest("manifestPriorSha256", True)
    digest("manifestCandidateSha256")
    plan_keys = ("planPrimary", "planRecovery", "planPriorSha256", "planCandidateSha256")
    if op in {"select", "legacy-manifest"}:
        if any(marker[key] is not None for key in plan_keys):
            raise ValueError("unexpected plan artifacts in membership selection")
    else:
        primary, recovery = marker["planPrimary"], marker["planRecovery"]
        if not isinstance(primary, str) or not primary.endswith(".json") or not NAME.fullmatch(primary[:-5]):
            raise ValueError("unsafe membership plan primary")
        if not isinstance(recovery, str) or not re.fullmatch(re.escape(primary + ".membership-" + op + "-") + r"[0-9a-fA-F]{32}\Z", recovery):
            raise ValueError("unsafe membership plan recovery artifact")
        required, absent = ("planCandidateSha256","planPriorSha256") if op == "add" else ("planPriorSha256","planCandidateSha256")
        digest(required)
        if marker[absent] is not None:
            raise ValueError("unexpected hash for absent membership plan version")
    return marker, hashlib.sha256(raw).hexdigest().upper()

def membership_inventory(store, manifest_name):
    path = store.parent / (manifest_name + ".membership-journal")
    hashed = sha(path)
    if hashed.get("status") == "missing":
        return None
    item = {"name": path.name, "marker": hashed, "decision": "manual-review-required"}
    try:
        marker, raw_hash = validated_membership_marker(path, manifest_name)
        if hashed.get("sha256") != raw_hash:
            raise ValueError("membership marker changed during inspection")
        item["record"] = marker
        item["artifacts"] = {}
        for key in ("manifestPrimary", "manifestStage", "manifestRollback", "planPrimary", "planRecovery"):
            if marker[key] is None:
                continue
            is_manifest = key.startswith("manifest")
            base = store.parent if is_manifest else store
            if not is_manifest and not store.is_dir():
                info = {"status": "missing"}
            else:
                info = sha(base / marker[key])
            prefix = "manifest" if is_manifest else "plan"
            item["artifacts"][key] = {"name": marker[key], **info,
                "classification": classify(info, marker[prefix + "PriorSha256"], marker[prefix + "CandidateSha256"])}
    except (OSError, ValueError, UnicodeError, RecursionError) as ex:
        item["malformed"] = str(ex)
    return item

def inspect(store):
    store = Path(store)
    try:
        info = store.lstat()
    except FileNotFoundError:
        info = None
    if info is not None and (not stat.S_ISDIR(info.st_mode) or getattr(info, "st_file_attributes", 0) & 0x400):
        raise ValueError("store must be a plain directory, not a link/reparse point")
    manifest_name = store.name + ".manifest.json"
    manifest = sha(store.parent / manifest_name)
    membership_marker = membership_inventory(store, manifest_name)
    if info is None and membership_marker is None:
        raise ValueError("store missing without a membership marker")
    markers = []
    for path in sorted(store.iterdir(), key=lambda p: p.name) if info is not None else ():
        if not path.name.lower().endswith(EXT):
            continue
        item = {"name": path.name, "marker": sha(path), "decision": "manual-review-required"}
        try:
            marker, raw_hash = validated_marker(path)
            if item["marker"].get("sha256") != raw_hash:
                raise ValueError("marker changed during inspection")
            item["record"] = marker
            item["artifacts"] = {}
            for key in ("primary", "staged", "rollback"):
                digest = sha(store / marker[key])
                item["artifacts"][key] = {
                    "name": marker[key],
                    **digest,
                    "classification": classify(digest, marker["priorSha256"], marker["candidateSha256"])
                }
        except (OSError, ValueError, UnicodeError, RecursionError) as ex:
            item["malformed"] = str(ex)
        markers.append(item)
    return {
        "mode": "read-only offline copy inventory",
        "manifest": manifest,
        "markers": markers,
        "membershipMarker": membership_marker,
        "recoveryRequired": bool(markers) or membership_marker is not None,
        "warning": "No recovery choice or file change has been made; absence of a marker is not proof of a healthy store."
    }

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("store", help="path to an offline plain plan-store directory copied with its sibling manifest")
    args = parser.parse_args()
    try:
        result = inspect(args.store)
    except (OSError, ValueError) as ex:
        print(json.dumps({"error": str(ex), "decision": "manual-review-required"}, ensure_ascii=False))
        return 3
    print(json.dumps(result, indent=2, ensure_ascii=False))
    return 2 if result["recoveryRequired"] else 0

if __name__ == "__main__":
    raise SystemExit(main())
