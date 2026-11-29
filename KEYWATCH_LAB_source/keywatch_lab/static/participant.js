const sid=location.pathname.split("/").pop(),$=id=>document.getElementById(id);
let token=sessionStorage.getItem("kw_participant_"+sid)||"",stream=null,pc=null,ws=null;
if(!token){token=prompt("Enter the participant invitation token supplied by the operator:")||"";if(token)sessionStorage.setItem("kw_participant_"+sid,token)}
function say(t){$("status").textContent=t}
async function consent(screen,control){let r=await fetch(`/api/sessions/${sid}/consent`,{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify({participant_token:token,screen,control})});if(!r.ok)throw Error((await r.json()).detail||"Consent failed");return r.json()}
$("controlConsent").onchange=()=>{if($("controlConsent").checked&&!$("screenConsent").checked){$("controlConsent").checked=false;alert("Approve screen sharing first.")}};
$("approveBtn").onclick=async()=>{try{await consent($("screenConsent").checked,$("controlConsent").checked);$("shareBtn").disabled=!$("screenConsent").checked;say("Your selected permissions have been saved. You remain in control.");}catch(e){say(e.message)}};
$("shareBtn").onclick=async()=>{
 try{
  if(!$("screenConsent").checked)throw Error("Approve screen sharing first.");
  if(!navigator.mediaDevices?.getDisplayMedia)throw Error("This browser does not support screen sharing. Try a supported desktop browser.");
  stream=await navigator.mediaDevices.getDisplayMedia({video:true,audio:false});
  $("localVideo").srcObject=stream;
  const proto=location.protocol==="https:"?"wss":"ws";
  ws=new WebSocket(`${proto}://${location.host}/ws/${sid}/participant?token=${encodeURIComponent(token)}`);
  pc=new RTCPeerConnection({iceServers:[{urls:"stun:stun.l.google.com:19302"}]});
  stream.getTracks().forEach(t=>pc.addTrack(t,stream));
  pc.onicecandidate=e=>{if(e.candidate&&ws.readyState===1)ws.send(JSON.stringify({type:"candidate",candidate:e.candidate}))};
  ws.onmessage=async e=>{let m=JSON.parse(e.data);if(m.type==="answer"){await pc.setRemoteDescription(m);say("Screen sharing is active. Select Stop to end it.");}else if(m.type==="candidate"&&m.candidate){try{await pc.addIceCandidate(m.candidate)}catch{}}};
  ws.onopen=async()=>{let offer=await pc.createOffer();await pc.setLocalDescription(offer);ws.send(JSON.stringify({type:"offer",sdp:offer.sdp}))};
  stream.getVideoTracks()[0].onended=()=>stopAll();
 }catch(e){say(e.message)}
};
async function stopAll(){
 if(stream)stream.getTracks().forEach(t=>t.stop());
 if(ws)ws.close();if(pc)pc.close();stream=pc=ws=null;$("localVideo").srcObject=null;
 try{await fetch(`/api/sessions/${sid}/stop`,{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify({participant_token:token})})}catch{}
 $("shareBtn").disabled=true;say("Session stopped and permissions revoked.");
}
$("stopBtn").onclick=stopAll;
$("uploadBtn").onclick=async()=>{
 const f=$("exportFile").files[0];if(!f)return alert("Choose a file you exported yourself.");
 const data=new FormData();data.append("file",f);
 let r=await fetch(`/api/sessions/${sid}/exports?participant_token=${encodeURIComponent(token)}`,{method:"POST",body:data});
 $("uploadStatus").textContent=r.ok?"Your selected file was uploaded.":(await r.text());
};
