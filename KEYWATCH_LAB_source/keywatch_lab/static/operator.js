let key="", active=null, pc=null, ws=null, operatorTokens={};
const $=id=>document.getElementById(id);
function headers(){return {"Content-Type":"application/json","X-Admin-Key":key}}
async function api(url,opts={}){let r=await fetch(url,{...opts,headers:{...headers(),...(opts.headers||{})}});if(!r.ok)throw Error((await r.json()).detail||r.statusText);return r.json()}
$("loginBtn").onclick=async()=>{key=$("adminKey").value;try{await loadSessions();$("workspace").classList.remove("hidden");$("authState").textContent="Authenticated";}catch(e){$("authState").textContent=e.message;key=""}};
$("createBtn").onclick=async()=>{try{let d=await api("/api/sessions",{method:"POST",body:JSON.stringify({label:$("label").value})});let url=location.origin+d.invite_url+"#token="+encodeURIComponent(d.participant_token);operatorTokens[d.id]=d.operator_token;sessionStorage.setItem("kw_op_"+d.id,d.operator_token);$("inviteResult").innerHTML=`<p>Participant invitation: <a target="_blank" rel="noopener" href="${url}">${url}</a></p><p class="muted">The invitation contains a private bearer token. Share it only with the intended participant.</p><p>Operator session credential saved in this browser session.</p>`;await loadSessions()}catch(e){alert(e.message)}};
$("refreshBtn").onclick=loadSessions;
async function loadSessions(){let data=await api("/api/sessions");$("sessions").innerHTML=data.map(s=>`<div class="session"><div class="row"><b>${esc(s.label||"Participant")}</b><span class="pill">${esc(s.status)}</span><button class="secondary" onclick="selectSession('${s.id}')">Open</button></div><small>${esc(s.id)} · Screen consent: ${s.consent_screen?"yes":"no"} · Remote assistance consent: ${s.consent_control?"yes":"no"}</small></div>`).join("")||"No sessions yet."}
function esc(s){return String(s).replace(/[&<>"']/g,c=>({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[c]))}
window.selectSession=async id=>{active=id;$("activeSession").textContent="Session "+id+" selected. Connect only after participant approval.";await showRecords();$("activeSession").ondblclick=connectViewer;};
async function showRecords(){if(!active)return;let [audit,exports]=await Promise.all([api(`/api/sessions/${active}/audit`),api(`/api/sessions/${active}/exports`)]);$("records").innerHTML="<h3>Audit trail</h3>"+audit.map(a=>`<div class=record>${esc(a.created_at)} · <b>${esc(a.actor)}</b> · ${esc(a.action)} — ${esc(a.details||"")}</div>`).join("")+"<h3>Participant-submitted exports</h3>"+exports.map(x=>`<div class=record>${esc(x.original_name)} (${x.size} bytes) · <a href="#" onclick="downloadExport('${x.id}');return false">Download</a></div>`).join("")}
window.downloadExport=async id=>{let r=await fetch(`/api/exports/${id}`,{headers:{"X-Admin-Key":key}});if(!r.ok)return alert("Download failed");let b=await r.blob(),a=document.createElement("a");a.href=URL.createObjectURL(b);a.download="participant-export";a.click();URL.revokeObjectURL(a.href)};
$("disconnectBtn").onclick=()=>{if(ws)ws.close();if(pc)pc.close();ws=pc=null;$("remoteVideo").srcObject=null};
$("connectBtn").onclick=()=>connectViewer();
async function connectViewer(){
 if(!active)return alert("Select a session first");
 // Operator token is returned once at creation; enter it locally for this session.
 let token=prompt("Paste the operator session token shown when this invitation was created:");
 if(!token)return;
 let detail=await api(`/api/sessions/${active}`);
 if(!detail.consent_screen)return alert("Participant has not approved screen sharing.");
 const proto=location.protocol==="https:"?"wss":"ws";
 ws=new WebSocket(`${proto}://${location.host}/ws/${active}/operator?token=${encodeURIComponent(token)}`);
 pc=new RTCPeerConnection({iceServers:[{urls:"stun:stun.l.google.com:19302"}]});
 pc.ontrack=e=>$("remoteVideo").srcObject=e.streams[0];
 pc.onicecandidate=e=>{if(e.candidate&&ws.readyState===1)ws.send(JSON.stringify({type:"candidate",candidate:e.candidate}))};
 ws.onmessage=async e=>{let m=JSON.parse(e.data);if(m.type==="offer"){await pc.setRemoteDescription(m);let a=await pc.createAnswer();await pc.setLocalDescription(a);ws.send(JSON.stringify({type:"answer",sdp:a.sdp}));}else if(m.type==="candidate"&&m.candidate){try{await pc.addIceCandidate(m.candidate)}catch{}}};
 ws.onopen=()=>{$("activeSession").textContent="Signaling connected; waiting for participant screen share."};
}
$("activeSession").ondblclick=()=>connectViewer();
