"""
Drives the socket's Onshape document from Python.

Each person uses their own Onshape API keys, made at https://dev-portal.onshape.com/keys,
either in the environment (ONSHAPE_ACCESS_KEY, ONSHAPE_SECRET_KEY) or in
~/.onshape.json as {"access_key": "...", "secret_key": "..."}. Never in the repo.
Every successful call counts against the key owner's yearly API limit, so each
command says how many it uses.

    python onshape_api.py inspect <part studio URL>     # 2 calls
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


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] == "inspect":
        inspect(sys.argv[2])
    else:
        print(__doc__)
