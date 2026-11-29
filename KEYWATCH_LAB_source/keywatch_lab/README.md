# KEYWATCH LAB — Consent-based remote-support starter

This is a starter application for invitation-based sessions, explicit participant consent,
browser screen sharing, audit records, and participant-selected file uploads.

## Important capability boundaries

- Browser screen sharing uses `getDisplayMedia()` and requires an HTTPS origin (localhost is
  allowed for development) plus a participant action in the browser's screen picker.
- This starter does **not** implement remote mouse/keyboard injection or unattended access.
  A full Windows remote-support agent needs a separately installed, signed, authenticated
  application with visible consent and revocation.
- Android browser support for screen sharing varies. Native Android screen capture uses
  Android MediaProjection consent. Accessibility-based remote input requires a separate
  disclosed app and must not be hidden.
- iOS does not allow a normal web page to take over the device. Use Apple's screen broadcast/
  support mechanisms where available; arbitrary remote control is not supported.
- SMS and call-history data is not read from devices. Participants can upload a file they
  independently exported. iOS and Android export options vary by OS and vendor.
- Do not use this system to access devices or records without the device owner's informed,
  specific permission.

## Run locally

Python 3.11+ recommended.

```bash
python -m venv .venv
# Windows PowerShell:
.venv\\Scripts\\Activate.ps1
# macOS/Linux:
source .venv/bin/activate

pip install -r requirements.txt
```

Set an operator secret before starting:

```powershell
$env:ADMIN_KEY = "replace-with-a-long-random-secret"
uvicorn app:app --host 127.0.0.1 --port 8000
```

Open http://127.0.0.1:8000. Enter the same ADMIN_KEY in the operator console.
Create an invitation. The operator token is returned once by the API response; keep it
private. The participant link is `/join/{session_id}` and the participant token must be
shared separately through a trusted channel. For production, implement one-time invitation
redemption so the token is not manually entered.

## WebRTC screen sharing

The participant must approve screen sharing in the app and then choose a screen/window in
the browser's native picker. The operator viewer currently has a simple signaling flow.
For production, use TURN servers, rate limiting, stronger invitation redemption, TLS,
secure cookie/session handling, and a persistent signaling service.

## Public HTTPS deployment

Deploy behind a reverse proxy that terminates TLS (Caddy, nginx, or a managed HTTPS host).
Set a strong `ADMIN_KEY` environment variable. Do not expose the development server directly
to the public internet. Configure WebSocket proxying and a TURN service for reliable WebRTC
across restrictive networks.

## Audit and exports

Audit events are stored in SQLite. Participant-uploaded files are limited to 10 MB and
CSV/TXT/VCF/PDF/ZIP. Files are stored locally in `uploads/`. Add retention limits, malware
scanning, encryption at rest, access logging, and deletion controls before production use.

## SMTP

SMTP reporting is not enabled in this starter. Add it only after configuring an authenticated
mail provider and a policy that avoids emailing sensitive personal exports by default.
