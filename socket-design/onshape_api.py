"""
Drives the socket's Onshape document from Python.

Each person uses their own Onshape API keys, made at https://dev-portal.onshape.com/keys,
either in the environment (ONSHAPE_ACCESS_KEY, ONSHAPE_SECRET_KEY) or in
~/.onshape.json as {"access_key": "...", "secret_key": "..."}. Never in the repo.
Every successful call counts against the key owner's yearly API limit, so each
command says how many it uses.

    python onshape_api.py inspect <part studio URL>          # 2 calls
    python onshape_api.py push-fs <part studio URL> a.fs ...  # about 20 calls
    python onshape_api.py push-fs --no-version <part studio URL> a.fs ...

push-fs saves a version first (the next V number), so any change can be undone from
Onshape's version history. It finds each Feature Studio by the feature name in
its code (annotation "Feature Type Name") and replaces the code, or adds a new
Feature Studio when none has it. Then it lists any feature that fails in the part studio.
"""
import base64
import json
import os
import re
import sys

import requests

BASE = "https://cad.onshape.com/api/v10"


class Onshape:
    def __init__(self):
        access, secret = os.environ.get("ONSHAPE_ACCESS_KEY"), os.environ.get("ONSHAPE_SECRET_KEY")
        saved = os.path.join(os.path.expanduser("~"), ".onshape.json")
        if (not access or not secret) and os.path.exists(saved):
            with open(saved) as f:
                keys = json.load(f)
            access, secret = keys.get("access_key"), keys.get("secret_key")
        if not access or not secret:
            raise SystemExit(f"No Onshape API keys: set ONSHAPE_ACCESS_KEY and ONSHAPE_SECRET_KEY, or put them in {saved}.")
        self.session = requests.Session()
        token = base64.b64encode(f"{access}:{secret}".encode()).decode()
        self.session.headers.update({"Authorization": f"Basic {token}", "Accept": "application/json;charset=UTF-8"})
        self.calls = 0

    def request(self, method, path, **kwargs):
        r = self.session.request(method, BASE + path, timeout=60, **kwargs)
        if r.ok:
            self.calls += 1
        if r.status_code == 402:
            raise SystemExit("Onshape refused the call: the yearly API limit is used up.")
        if not r.ok:
            raise SystemExit(f"{method} {path} failed: {r.status_code} {r.text[:500]}")
        return r.json() if r.content else None


def parse_url(url):
    """Document, workspace and element ids from a part studio URL."""
    m = re.search(r"/documents/(\w+)/w/(\w+)/e/(\w+)", url)
    if not m:
        raise SystemExit("Paste the part studio's URL, the one with /documents/.../w/.../e/... in it.")
    return m.groups()


def inspect(url):
    """Prints the document's tabs and every feature in the part studio with its
    parameters, to see how the loft points at its CSVs."""
    did, wid, eid = parse_url(url)
    api = Onshape()
    for el in api.request("GET", f"/documents/d/{did}/w/{wid}/elements"):
        print(f"tab {el['id']}: {el['name']} ({el['elementType']}, {el.get('dataType', '')})")
    features = api.request("GET", f"/partstudios/d/{did}/w/{wid}/e/{eid}/features")
    for f in features["features"]:
        # older replies wrap each feature and parameter in "message", newer ones don't
        msg = f.get("message", f)
        print(f"\nfeature {msg.get('featureId')}: {msg.get('name')} ({msg.get('featureType')})")
        for p in msg.get("parameters", []):
            pm = p.get("message", p)
            value = {k: v for k, v in pm.items() if k not in ("parameterId", "hasUserCode", "nodeId", "importMicroversion")}
            text = json.dumps(value)
            print(f"  {pm.get('parameterId')}: {text[:300]}{' ...' if len(text) > 300 else ''}")
    print(f"\n{api.calls} API calls used.")


def save_version(api, did, wid):
    """Saves a version named the next V number after the document's highest (V27 -> V28)."""
    taken = [int(m[1]) for v in api.request("GET", f"/documents/d/{did}/versions")
             if (m := re.fullmatch(r"V(\d+)", v["name"].strip()))]
    name = f"V{max(taken, default=0) + 1}"
    api.request("POST", f"/documents/d/{did}/versions", json={"documentId": did, "workspaceId": wid, "name": name})
    return name


def feature_names(code):
    return set(re.findall(r'"Feature Type Name"\s*:\s*"([^"]*)"', code))


def push_feature_scripts(url, paths, version=True):
    did, wid, eid = parse_url(url)
    files = {}
    for path in paths:
        with open(path, encoding="utf-8") as f:
            code = f.read()
        names = feature_names(code)
        if not names:
            raise SystemExit(f"{path} has no Feature Type Name, can't tell which Feature Studio it belongs in.")
        files[path] = (code, names)
    api = Onshape()
    if version:
        print(f"Saved version {save_version(api, did, wid)}.")
    studios = [e for e in api.request("GET", f"/documents/d/{did}/w/{wid}/elements")
               if e["elementType"] == "FEATURESTUDIO"]
    current = {}
    for el in studios:
        current[el["id"]] = (el["name"], api.request("GET", f"/featurestudios/d/{did}/w/{wid}/e/{el['id']}"))
    for path, (code, names) in files.items():
        hits = [k for k, (_, r) in current.items() if feature_names(r["contents"]) & names]
        if len(hits) > 1:
            print(f"Skipped {path}: {len(hits)} Feature Studios define {', '.join(names)}: "
                  + ", ".join(current[k][0] for k in hits))
            continue
        if hits:
            k = hits[0]
            name, r = current[k]
            if r["contents"].replace("\r\n", "\n") == code.replace("\r\n", "\n"):
                print(f"{name}: already up to date.")
                continue
        else:
            name = sorted(names)[0]
            k = api.request("POST", f"/featurestudios/d/{did}/w/{wid}", json={"name": name})["id"]
            r = api.request("GET", f"/featurestudios/d/{did}/w/{wid}/e/{k}")
        api.request("POST", f"/featurestudios/d/{did}/w/{wid}/e/{k}",
                    json={"contents": code, "serializationVersion": r["serializationVersion"],
                          "sourceMicroversion": r["sourceMicroversion"], "rejectMicroversionSkew": False})
        print(f"{name}: {'updated' if hits else 'new Feature Studio'} from {os.path.basename(path)}.")
    states = api.request("GET", f"/partstudios/d/{did}/w/{wid}/e/{eid}/features").get("featureStates", {})
    bad = {k: v.get("featureStatus") for k, v in states.items() if v.get("featureStatus") not in (None, "OK")}
    print("Every feature in the part studio builds." if not bad else f"Features not OK: {bad}")
    print(f"{api.calls} API calls used.")


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] == "inspect":
        inspect(sys.argv[2])
    elif len(sys.argv) >= 4 and sys.argv[1] == "push-fs":
        args = sys.argv[2:]
        keep = "--no-version" not in args
        args = [a for a in args if a != "--no-version"]
        push_feature_scripts(args[0], args[1:], version=keep)
    else:
        print(__doc__)
