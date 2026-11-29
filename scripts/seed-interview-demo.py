"""Seeds demo accounts for the To-Be validation interview on the local stack.

Usage: python scripts/seed-interview-demo.py <output.md>
Creates one builder (project, units, client) and one owner (unit 101 with a
light and an air conditioner sending telemetry). Credentials are written to
<output.md>, never printed.
"""
import json, secrets, sys, time, urllib.request, urllib.error
from datetime import datetime, timezone, timedelta

BASE = "http://localhost:8080/api/v1"
STAMP = time.strftime("%m%d%H%M")
BUILDER = f"constructor.{STAMP}@iobuild.test"
OWNER = f"propietario.{STAMP}@iobuild.test"
PWD = "Demo-" + secrets.token_hex(3) + "!"

def call(method, path, body=None, token=None):
    req = urllib.request.Request(BASE + path, method=method, data=json.dumps(body).encode() if body is not None else None)
    req.add_header("Content-Type", "application/json")
    if token: req.add_header("Authorization", f"Bearer {token}")
    try:
        with urllib.request.urlopen(req) as r:
            raw = r.read().decode(); code = r.status
    except urllib.error.HTTPError as e:
        raw = e.read().decode(); code = e.code
    if code >= 400: sys.exit(f"{method} {path} -> {code}: {raw}")
    return json.loads(raw) if raw.strip().startswith(("{", "[")) else raw

def sign_in(email):
    d = call("POST", "/authentication/sign-in", {"email": email, "password": PWD})
    return d.get("token") or d.get("accessToken")

call("POST", "/authentication/sign-up", {"email": BUILDER, "password": PWD, "role": "Builder"})
bt = sign_in(BUILDER)
proj = call("POST", "/projects", {"name": "Residencial Los Álamos", "description": "Edificio multifamiliar de 8 pisos con domótica", "location": "Miraflores, Lima", "totalUnits": 4}, bt)
units = [call("POST", "/units", {"projectId": proj["id"], "unitNumber": n, "floor": int(n[0]), "roomNumber": n}, bt) for n in ("101", "102", "201", "202")]
call("POST", "/clients", {"fullName": "Valeria Núñez", "projectName": proj["name"], "accountStatement": "Al día", "builderId": proj["builderId"], "projectId": proj["id"], "email": OWNER, "unitId": units[0]["id"], "unitNumber": "101"}, bt)
call("POST", "/authentication/sign-up", {"email": OWNER, "password": PWD, "role": "Owner"})
ot = sign_in(OWNER)

now = datetime.now(timezone.utc)
for i, (name, typ) in enumerate([("Luz de la sala", "SmartLight"), ("Aire del dormitorio", "AirConditioner")]):
    dev = call("POST", "/devices", {"name": name, "type": typ, "location": "Depto 101", "macAddress": None, "projectId": proj["id"], "status": "online", "unitId": units[0]["id"]}, ot)
    for h in range(24, -1, -2):
        call("POST", "/devices/telemetry", {"deviceId": dev["id"], "eventId": f"seed-{STAMP}-{dev['id']}-{h}", "occurredAt": (now - timedelta(hours=h)).isoformat(), "status": "online", "reportedJson": "{\"power\":true}", "energyKwh": round(0.3 + (i * 1.2) + (h % 5) * 0.1, 2), "temperatureC": 23, "voltageV": 220})

out = sys.argv[1] if len(sys.argv) > 1 else "cuentas-demo-entrevista.md"
with open(out, "w", encoding="utf-8") as f:
    f.write(f"""# Cuentas demo para la entrevista (solo entorno local)

App: http://localhost  ·  Swagger: http://localhost:8080/swagger

| Rol | Correo | Contraseña |
|---|---|---|
| Constructor | {BUILDER} | {PWD} |
| Propietario (Depto 101, 2 dispositivos con 24 h de consumo) | {OWNER} | {PWD} |

Proyecto: {proj['name']} (unidades 101, 102, 201, 202).
""")
print(f"Seed OK. Credentials written to {out}")
