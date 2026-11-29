"""Smoke run of the To-Be endpoints against the local API (http://localhost:8080)."""
import json, sys, time, urllib.request, urllib.error
from datetime import datetime, timezone, timedelta

BASE = "http://localhost:8080/api/v1"
STAMP = str(int(time.time()))
BUILDER = f"builder.tobe.{STAMP}@iobuild.test"
OWNER = f"owner.tobe.{STAMP}@iobuild.test"
PWD = "TobeDemo#2026"

def call(method, path, body=None, token=None, show=True):
    req = urllib.request.Request(BASE + path, method=method, data=json.dumps(body).encode() if body is not None else None)
    req.add_header("Content-Type", "application/json")
    if token: req.add_header("Authorization", f"Bearer {token}")
    try:
        with urllib.request.urlopen(req) as r:
            code, raw = r.status, r.read().decode()
    except urllib.error.HTTPError as e:
        code, raw = e.code, e.read().decode()
    data = json.loads(raw) if raw.strip().startswith(("{", "[")) else raw
    if show: print(f"{method} {path} -> {code}\n  {json.dumps(data, ensure_ascii=False)[:600]}")
    return code, data

def token_of(email):
    _, d = call("POST", "/authentication/sign-in", {"email": email, "password": PWD}, show=False)
    return d.get("token") or d.get("accessToken") or d

print("== setup ==")
call("POST", "/authentication/sign-up", {"email": BUILDER, "password": PWD, "role": "Builder"})
bt = token_of(BUILDER); print("builder token ok" if isinstance(bt, str) else bt)
_, me = call("GET", "/users", token=bt, show=False)
_, proj = call("POST", "/projects", {"name": f"Residencial To-Be {STAMP}", "description": "Demo", "location": "Lima", "totalUnits": 4}, bt)
pid = proj["id"]
_, unit = call("POST", "/units", {"projectId": pid, "unitNumber": "101", "floor": 1, "roomNumber": "101"}, bt)
uid = unit["id"]
bid = proj.get("builderId")
call("POST", "/clients", {"fullName": "Propietaria Demo", "projectName": proj["name"], "accountStatement": "Al día", "builderId": bid, "projectId": pid, "email": OWNER, "unitId": uid, "unitNumber": "101"}, bt)
call("POST", "/authentication/sign-up", {"email": OWNER, "password": PWD, "role": "Owner"})
ot = token_of(OWNER)
for name, typ in [("Luz sala", "SmartLight"), ("Aire dormitorio", "AirConditioner")]:
    call("POST", "/devices", {"name": name, "type": typ, "location": "Depto 101", "macAddress": None, "projectId": pid, "status": "online", "unitId": uid}, ot)
_, devs = call("GET", f"/devices?unitId={uid}", token=ot)

print("\n== EC-01 trial ==")
call("POST", "/subscriptions/trial", token=bt)
call("POST", "/subscriptions/trial", token=bt)          # duplicate -> 409
call("GET", "/subscriptions/trial", token=bt)
call("POST", "/subscriptions/trial", token=ot)          # owner -> 403

print("\n== EC-03 alerts ==")
call("PUT", "/alerts/push-token", {"token": "fcm-demo-token-" + STAMP, "platform": "android"}, ot)
call("GET", "/alerts", token=ot)
call("PUT", "/alerts/high_consumption", {"enabled": True, "threshold": 0}, ot)  # 400
call("PUT", "/alerts/high_consumption", {"enabled": True, "threshold": 2.5}, ot)
call("PUT", "/alerts/device_offline", {"enabled": True}, ot)
dev_list = devs if isinstance(devs, list) else devs.get("devices", devs.get("items", []))
now = datetime.now(timezone.utc)
for i, d in enumerate(dev_list):
    at = now - timedelta(minutes=30) if i == 1 else now
    call("POST", "/devices/telemetry", {"deviceId": d["id"], "eventId": f"tobe-{STAMP}-{i}", "occurredAt": at.isoformat(), "status": "online", "reportedJson": "{\"power\":true}", "energyKwh": 3.4 if i == 0 else 0.4, "temperatureC": 22, "voltageV": 220})
call("POST", "/alerts/evaluate", token=ot)
call("POST", "/alerts/evaluate", token=ot)   # cooldown -> no repeats

print("\n== EC-05 scenes ==")
call("GET", "/scenes/templates")
call("POST", "/scenes/night/activate", token=ot)
call("POST", "/scenes/party/activate", token=ot)   # 404
print("\nBUILDER", BUILDER, "OWNER", OWNER, "PWD", PWD)
