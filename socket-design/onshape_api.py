"""
Drives the socket's Onshape document from Python.

Each person uses their own Onshape API keys, made at https://dev-portal.onshape.com/keys,
either in the environment (ONSHAPE_ACCESS_KEY, ONSHAPE_SECRET_KEY) or in
~/.onshape.json as {"access_key": "...", "secret_key": "..."}. Never in the repo.
Every successful call counts against the key owner's yearly API limit, so each
command says how many it uses.

    python onshape_api.py inspect <part studio URL>          # 2 calls
    python onshape_api.py push-fs <part studio URL> a.fs ...  # about 10 calls
    python onshape_api.py push-fs --no-version <part studio URL> a.fs ...
    python onshape_api.py patient <template URL> <fit.csv> <out folder> [name]   # about 10 calls

push-fs saves a version first (the next V number), so any change can be undone from
Onshape's version history. It finds each Feature Studio by the feature name in
its code (annotation "Feature Type Name") and replaces the code, or adds a new
Feature Studio when none has it. Then it lists any feature that fails in the part studio.

patient loads the fit CSV and its _arm CSV into the template's loft (the general shell
part studio, set up once with its picks), rebuilds, downloads the shell and the two liner
pieces as STL, and puts the template back. The CSVs go in two tabs, "patient fit.csv" and
"patient fit_arm.csv", reused every run. (A copy per patient would be cleaner, but copying
needs copy rights on the document.)
"""
import base64
import datetime
import json
import os
import re
import sys
import time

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

    def request(self, method, path, raw=False, **kwargs):
        if raw:
            kwargs.setdefault("headers", {})["Accept"] = "*/*"
        for wait in (5, 15, 30, 60, 0):
            r = self.session.request(method, BASE + path, timeout=300, allow_redirects=not raw, **kwargs)
            if r.status_code != 429 or not wait:
                break
            # Too many requests in a short time: Onshape asks to slow down.
            time.sleep(min(int(r.headers.get("Retry-After", wait)), 120))
        if raw and r.is_redirect:
            # Downloads redirect to another Onshape host; requests drops the auth header on the way.
            r = self.session.get(r.headers["Location"], timeout=300, headers={
                "Authorization": self.session.headers["Authorization"], "Accept": "*/*"})
        if r.ok:
            self.calls += 1
        if r.status_code == 402:
            raise SystemExit("Onshape refused the call: the yearly API limit is used up.")
        if not r.ok:
            raise SystemExit(f"{method} {path} failed: {r.status_code} {r.text[:500]}")
        if raw:
            return r.content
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
    try:
        states = api.request("GET", f"/partstudios/d/{did}/w/{wid}/e/{eid}/features").get("featureStates", {})
    except SystemExit as e:
        print(f"Couldn't check the part studio afterwards: {e}")
        states = None
    if states is not None:
        bad = {k: v.get("featureStatus") for k, v in states.items() if v.get("featureStatus") not in (None, "OK")}
        print("Every feature in the part studio builds." if not bad else f"Features not OK: {bad}")
    print(f"{api.calls} API calls used.")


LOFT = "loftFromSuperellipseStations"
SPLIT = "linerSplitLocks"
OUTPUT_PARTS = {"socket shell": "shell", "liner bottom ring": "liner_bottom_ring", "liner top cup": "liner_top_cup"}


def _features(api, did, wid, eid):
    return api.request("GET", f"/partstudios/d/{did}/w/{wid}/e/{eid}/features")


def _one(features, feature_type):
    hits = [f for f in features["features"] if f.get("featureType") == feature_type and not f.get("suppressed")]
    if len(hits) != 1:
        raise SystemExit(f"The part studio needs exactly one {feature_type} feature, it has {len(hits)}.")
    return hits[0]


def _param(feature, pid):
    for p in feature["parameters"]:
        if p["parameterId"] == pid:
            return p
    raise SystemExit(f"{feature['name']} has no parameter {pid}; push the latest .fs files first.")


def _update(api, did, wid, eid, features, feature):
    return api.request("POST", f"/partstudios/d/{did}/w/{wid}/e/{eid}/features/featureid/{feature['featureId']}",
                       json={"btType": "BTFeatureDefinitionCall-1406", "feature": feature,
                             "serializationVersion": features["serializationVersion"],
                             "sourceMicroversion": features["sourceMicroversion"], "rejectMicroversionSkew": False})


def _broken(features):
    names = {f["featureId"]: f["name"] for f in features["features"]}
    return {names.get(k, k): v.get("featureStatus") for k, v in features.get("featureStates", {}).items()
            if v.get("featureStatus") not in (None, "OK", "INFO")}


def _messages(api, did, wid, eid, features, names):
    """The status message of each named feature, as Onshape shows it on hover."""
    ids = {f["name"]: f["featureId"] for f in features["features"]}
    lines = "".join(f's ~= "{n}: " ~ toString(getFeatureStatus(context, makeId("{ids[n]}"))) ~ "\\n";\n'
                    for n in names if n in ids)
    script = f"function(context is Context, queries is map)\n{{ var s = \"\";\n{lines}return s; }}"
    r = api.request("POST", f"/partstudios/d/{did}/w/{wid}/e/{eid}/featurescript", json={"script": script, "queries": {}})
    return (r.get("result") or {}).get("value", "")


def _not_ok(api, did, wid, eid, features):
    """{feature name: status message} for every feature that isn't OK, in one call. Reading the
    feature list again would do it too, but Onshape locks that endpoint for a day after a burst."""
    live = [(f["name"], f["featureId"]) for f in features["features"] if not f.get("suppressed")]
    rows = ",".join(f'["{n}", "{i}"]' for n, i in live)
    script = ("function(context is Context, queries is map)\n{ var s = \"\";\n"
              f"for (var f in [{rows}])\n"
              "{ const st = getFeatureStatus(context, makeId(f[1]));\n"
              "  if (st != undefined && st.statusType != undefined && toString(st.statusType) != \"OK\" && toString(st.statusType) != \"INFO\")\n"
              "    s ~= f[0] ~ \": \" ~ toString(st.statusEnum) ~ \" \" ~ (st.statusMsg == undefined ? \"\" : st.statusMsg) ~ \"\\n\"; }\n"
              "return s; }")
    r = api.request("POST", f"/partstudios/d/{did}/w/{wid}/e/{eid}/featurescript", json={"script": script, "queries": {}})
    if r.get("result") is None:
        return {"(status check)": "; ".join(n.get("message", "") for n in r.get("notices", []))}
    return dict(line.split(": ", 1) for line in r["result"]["value"].splitlines() if ": " in line)


def general_csv(url, path, api=None):
    """Downloads the general shell's stations CSV, the one in the template's loft table.
    Returns (path, the part studio's features), the features to pass on to patient_socket."""
    did, wid, eid = parse_url(url)
    api = api or Onshape()
    features = _features(api, did, wid, eid)
    ns = _param(_one(features, LOFT), "stationTable").get("namespace", "")
    m = re.match(r"e([0-9a-f]{24})::", ns)
    if not m:
        raise SystemExit("The template's loft has no stations CSV in its table.")
    with open(path, "wb") as f:
        f.write(api.request("GET", f"/blobelements/d/{did}/w/{wid}/e/{m[1]}", raw=True))
    return path, features


def _upload(api, did, wid, tabs, path, tab_name):
    """Puts the CSV in the tab of that name (made the first time), so runs don't pile up tabs."""
    with open(path, "rb") as f:
        upload = {"file": (tab_name, f, "text/csv")}
        if tab_name in tabs:
            el = api.request("POST", f"/blobelements/d/{did}/w/{wid}/e/{tabs[tab_name]}", files=upload)
        else:
            el = api.request("POST", f"/blobelements/d/{did}/w/{wid}", files=upload, data={"encodedFilename": tab_name})
    return f"e{el['id']}::m{el['microversionId']}"


def _export(api, did, wid, eid, parts, out_dir, name, log):
    """All the output parts in one STL download (a zip, one file per part)."""
    import io
    import zipfile
    wanted = {}
    for part_name, suffix in OUTPUT_PARTS.items():
        hits = [p["partId"] for p in parts if p["name"] == part_name and p.get("bodyType") == "solid"]
        if len(hits) == 1:
            wanted[part_name] = (hits[0], suffix)
        else:
            log(f"Onshape: {len(hits)} parts named {part_name}, not exported.")
    if not wanted:
        return {}
    data = api.request("GET", f"/partstudios/d/{did}/w/{wid}/e/{eid}/stl", raw=True,
                       params={"partIds": ",".join(p for p, _ in wanted.values()), "units": "millimeter",
                               "mode": "binary", "resolution": "fine", "grouping": "false"})
    os.makedirs(out_dir, exist_ok=True)
    files = {}
    if data[:2] == b"PK":
        with zipfile.ZipFile(io.BytesIO(data)) as z:
            for part_name, (_, suffix) in wanted.items():
                entry = [n for n in z.namelist() if os.path.splitext(os.path.basename(n))[0].endswith(part_name)]
                if len(entry) != 1:
                    log(f"Onshape: {part_name} not found in the download ({', '.join(z.namelist())}).")
                    continue
                files[part_name] = os.path.join(out_dir, f"{name}_{suffix}.stl")
                with open(files[part_name], "wb") as f:
                    f.write(z.read(entry[0]))
    elif len(wanted) == 1:
        part_name, (_, suffix) = next(iter(wanted.items()))
        files[part_name] = os.path.join(out_dir, f"{name}_{suffix}.stl")
        with open(files[part_name], "wb") as f:
            f.write(data)
    else:
        raise SystemExit("Onshape sent the parts as one STL, not one file each.")
    for path in files.values():
        log(f"Onshape: wrote {path}.")
    return files


def patient_socket(url, fit_csv, out_dir, name, log=print, api=None, features=None):
    """Loads the fit into the template's loft, rebuilds, downloads the shell and liner
    pieces as STL, then puts the loft back as it was. Returns {part: STL path}.
    features: the part studio's features if just read (general_csv), saves a call.
    About 9 calls."""
    did, wid, eid = parse_url(url)
    arm_csv = fit_csv[:-4] + "_arm.csv"
    for path in (fit_csv, arm_csv):
        if not os.path.isfile(path):
            raise SystemExit(f"Missing {path}.")
    api = api or Onshape()
    log("Onshape: uploading the fit CSVs.")
    tabs = {e["name"]: e["id"] for e in api.request("GET", f"/documents/d/{did}/w/{wid}/elements")}
    fit_ns = _upload(api, did, wid, tabs, fit_csv, "patient fit.csv")
    arm_ns = _upload(api, did, wid, tabs, arm_csv, "patient fit_arm.csv")

    features = features or _features(api, did, wid, eid)
    loft = _one(features, LOFT)
    saved = json.loads(json.dumps(loft))
    files = {}
    try:
        log("Onshape: switching the loft to the patient fit and rebuilding.")
        _param(loft, "sculpting")["value"] = "AUTOMATED"
        _param(loft, "fitTable")["namespace"] = fit_ns
        _param(loft, "armTable")["namespace"] = arm_ns
        _param(loft, "makeArm")["value"] = True
        _update(api, did, wid, eid, features, loft)

        broken = _not_ok(api, did, wid, eid, features)
        if broken:
            log("Onshape: features not OK with this fit, check the STLs:\n"
                + "\n".join(f"{k}: {v}" for k, v in broken.items()))
        parts = api.request("GET", f"/parts/d/{did}/w/{wid}/e/{eid}")
        files = _export(api, did, wid, eid, parts, out_dir, name, log)
    finally:
        log("Onshape: putting the template back.")
        _update(api, did, wid, eid, features, saved)
    log(f"Onshape: done, {api.calls} API calls.")
    return files


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] == "inspect":
        inspect(sys.argv[2])
    elif len(sys.argv) >= 4 and sys.argv[1] == "push-fs":
        args = sys.argv[2:]
        keep = "--no-version" not in args
        args = [a for a in args if a != "--no-version"]
        push_feature_scripts(args[0], args[1:], version=keep)
    elif len(sys.argv) in (5, 6) and sys.argv[1] == "patient":
        fit = sys.argv[3]
        patient_socket(sys.argv[2], fit, sys.argv[4],
                       sys.argv[5] if len(sys.argv) == 6 else os.path.basename(fit)[:-4])
    else:
        print(__doc__)
