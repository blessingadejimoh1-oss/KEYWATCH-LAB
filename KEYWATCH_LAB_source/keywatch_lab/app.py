import os, sqlite3, secrets, time, json
from pathlib import Path
from datetime import datetime, timezone
from fastapi import FastAPI, HTTPException, Header, UploadFile, File, WebSocket, WebSocketDisconnect
from fastapi.responses import FileResponse, HTMLResponse
from fastapi.staticfiles import StaticFiles
from pydantic import BaseModel

ROOT = Path(__file__).parent
DB = ROOT / "keywatch.db"
UPLOADS = ROOT / "uploads"
UPLOADS.mkdir(exist_ok=True)
ADMIN_KEY = os.getenv("ADMIN_KEY", "change-this-before-deploying")
MAX_UPLOAD = 10 * 1024 * 1024
app = FastAPI(title="KEYWATCH LAB")
app.mount("/static", StaticFiles(directory=ROOT / "static"), name="static")

# In-memory WebSocket peers; session authorization is checked against SQLite.
peers = {}

def db():
    c = sqlite3.connect(DB)
    c.row_factory = sqlite3.Row
    return c

def init_db():
    with db() as c:
        c.execute("""CREATE TABLE IF NOT EXISTS sessions (
            id TEXT PRIMARY KEY, operator_token TEXT NOT NULL,
            participant_token TEXT NOT NULL, label TEXT,
            status TEXT NOT NULL, consent_screen INTEGER DEFAULT 0,
            consent_control INTEGER DEFAULT 0, created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL)""")
        c.execute("""CREATE TABLE IF NOT EXISTS audit (
            id INTEGER PRIMARY KEY AUTOINCREMENT, session_id TEXT,
            actor TEXT, action TEXT, details TEXT, created_at TEXT NOT NULL)""")
        c.execute("""CREATE TABLE IF NOT EXISTS exports (
            id TEXT PRIMARY KEY, session_id TEXT, original_name TEXT,
            stored_name TEXT, size INTEGER, created_at TEXT NOT NULL)""")

def now():
    return datetime.now(timezone.utc).isoformat()

def audit(session_id, actor, action, details=""):
    with db() as c:
        c.execute("INSERT INTO audit(session_id,actor,action,details,created_at) VALUES(?,?,?,?,?)",
                  (session_id, actor, action, details[:500], now()))

def require_admin(key):
    if not key or not secrets.compare_digest(key, ADMIN_KEY):
        raise HTTPException(401, "Invalid operator credential")

def get_session(sid):
    with db() as c:
        row = c.execute("SELECT * FROM sessions WHERE id=?", (sid,)).fetchone()
    if not row:
        raise HTTPException(404, "Session not found")
    return dict(row)

def require_participant(sid, token):
    s = get_session(sid)
    if not token or not secrets.compare_digest(token, s["participant_token"]):
        raise HTTPException(403, "Invalid participant invitation")
    return s

@app.on_event("startup")
def startup():
    init_db()

@app.get("/", response_class=HTMLResponse)
def dashboard():
    return FileResponse(ROOT / "static" / "index.html")

@app.get("/join/{sid}", response_class=HTMLResponse)
def join_page(sid: str):
    return FileResponse(ROOT / "static" / "participant.html")

class CreateSession(BaseModel):
    label: str = "Participant device"

@app.post("/api/sessions")
def create_session(body: CreateSession, x_admin_key: str = Header(default="")):
    require_admin(x_admin_key)
    sid = secrets.token_urlsafe(9)
    op = secrets.token_urlsafe(32)
    pt = secrets.token_urlsafe(32)
    t = now()
    with db() as c:
        c.execute("""INSERT INTO sessions
            (id,operator_token,participant_token,label,status,created_at,updated_at)
            VALUES(?,?,?,?,?,?,?)""", (sid, op, pt, body.label[:100], "invited", t, t))
    audit(sid, "operator", "session_created", "Invitation generated")
    return {"id": sid, "operator_token": op, "participant_token": pt,
            "invite_url": f"/join/{sid}", "status": "invited"}

@app.get("/api/sessions")
def list_sessions(x_admin_key: str = Header(default="")):
    require_admin(x_admin_key)
    with db() as c:
        rows = c.execute("""SELECT id,label,status,consent_screen,consent_control,
            created_at,updated_at FROM sessions ORDER BY created_at DESC""").fetchall()
    return [dict(r) for r in rows]

@app.get("/api/sessions/{sid}")
def session_detail(sid: str, x_admin_key: str = Header(default="")):
    require_admin(x_admin_key)
    s = get_session(sid)
    return {k:s[k] for k in ("id","label","status","consent_screen","consent_control","created_at","updated_at")}

class Consent(BaseModel):
    participant_token: str
    screen: bool = False
    control: bool = False

@app.post("/api/sessions/{sid}/consent")
def consent(sid: str, body: Consent):
    s = require_participant(sid, body.participant_token)
    if s["status"] in ("stopped", "expired"):
        raise HTTPException(410, "Session is no longer active")
    if body.control and not body.screen:
        raise HTTPException(400, "Screen sharing must be approved before remote assistance")
    with db() as c:
        c.execute("""UPDATE sessions SET status=?, consent_screen=?, consent_control=?, updated_at=?
                     WHERE id=?""",
                  ("consented" if body.screen else "invited", int(body.screen), int(body.control), now(), sid))
    audit(sid, "participant", "consent_updated",
          f"screen={'yes' if body.screen else 'no'}; remote_assistance={'yes' if body.control else 'no'}")
    return {"ok": True, "screen": body.screen, "control": body.control}

@app.post("/api/sessions/{sid}/stop")
def stop_session(sid: str, participant_token: str = "", x_admin_key: str = Header(default="")):
    if x_admin_key:
        require_admin(x_admin_key)
        actor = "operator"
    else:
        require_participant(sid, participant_token)
        actor = "participant"
    with db() as c:
        c.execute("UPDATE sessions SET status='stopped', consent_screen=0, consent_control=0, updated_at=? WHERE id=?",
                  (now(), sid))
    audit(sid, actor, "session_stopped", "All session permissions revoked")
    return {"ok": True}

@app.get("/api/sessions/{sid}/audit")
def get_audit(sid: str, x_admin_key: str = Header(default="")):
    require_admin(x_admin_key)
    with db() as c:
        rows = c.execute("SELECT actor,action,details,created_at FROM audit WHERE session_id=? ORDER BY id DESC LIMIT 200",
                         (sid,)).fetchall()
    return [dict(r) for r in rows]

@app.post("/api/sessions/{sid}/exports")
async def upload_export(sid: str, participant_token: str, file: UploadFile = File(...)):
    s = require_participant(sid, participant_token)
    if s["status"] == "stopped":
        raise HTTPException(410, "Session stopped")
    name = Path(file.filename or "participant-export").name[:120]
    data = await file.read(MAX_UPLOAD + 1)
    if len(data) > MAX_UPLOAD:
        raise HTTPException(413, "Maximum upload size is 10 MB")
    ext = Path(name).suffix.lower()
    if ext not in (".csv", ".txt", ".vcf", ".pdf", ".zip"):
        raise HTTPException(400, "Allowed formats: CSV, TXT, VCF, PDF, ZIP")
    export_id = secrets.token_urlsafe(12)
    stored = export_id + ext
    (UPLOADS / stored).write_bytes(data)
    with db() as c:
        c.execute("INSERT INTO exports(id,session_id,original_name,stored_name,size,created_at) VALUES(?,?,?,?,?,?)",
                  (export_id, sid, name, stored, len(data), now()))
    audit(sid, "participant", "export_uploaded", f"{name}; {len(data)} bytes; user-selected upload")
    return {"ok": True, "export_id": export_id}

@app.get("/api/sessions/{sid}/exports")
def list_exports(sid: str, x_admin_key: str = Header(default="")):
    require_admin(x_admin_key)
    with db() as c:
        rows = c.execute("SELECT id,original_name,size,created_at FROM exports WHERE session_id=? ORDER BY created_at DESC",
                         (sid,)).fetchall()
    return [dict(r) for r in rows]

@app.get("/api/exports/{export_id}")
def download_export(export_id: str, x_admin_key: str = Header(default="")):
    require_admin(x_admin_key)
    with db() as c:
        r = c.execute("SELECT * FROM exports WHERE id=?", (export_id,)).fetchone()
    if not r:
        raise HTTPException(404, "Export not found")
    audit(r["session_id"], "operator", "export_downloaded", r["original_name"])
    return FileResponse(UPLOADS / r["stored_name"], filename=r["original_name"])

@app.websocket("/ws/{sid}/{role}")
async def signaling(ws: WebSocket, sid: str, role: str, token: str):
    await ws.accept()
    try:
        s = get_session(sid)
        valid = (role == "operator" and secrets.compare_digest(token, s["operator_token"])) or \
                (role == "participant" and secrets.compare_digest(token, s["participant_token"]))
        if not valid:
            await ws.close(code=1008)
            return
        if s["status"] == "stopped" or not s["consent_screen"]:
            await ws.close(code=1008)
            return
        peers.setdefault(sid, {})[role] = ws
        audit(sid, role, "signaling_connected", "WebRTC signaling connected")
        await ws.send_text(json.dumps({"type":"ready"}))
        while True:
            message = await ws.receive_text()
            # Only relay signaling messages; no arbitrary commands or keystroke data.
            try:
                payload = json.loads(message)
            except Exception:
                continue
            if payload.get("type") not in ("offer", "answer", "candidate", "hangup"):
                continue
            other = "participant" if role == "operator" else "operator"
            peer = peers.get(sid, {}).get(other)
            if peer:
                await peer.send_text(json.dumps(payload))
    except WebSocketDisconnect:
        pass
    except Exception:
        pass
    finally:
        if sid in peers:
            peers[sid].pop(role, None)
            if not peers[sid]:
                peers.pop(sid, None)
        try:
            audit(sid, role, "signaling_disconnected", "WebSocket disconnected")
        except Exception:
            pass
