// Hand Control - the tracking page.
// It opens the camera, finds the hand with Google's MediaPipe hand model (stored in this folder),
// and passes 21 points per picture to HandControl.exe. The picture itself stays in this page:
// it is drawn in the preview window and then thrown away. Nothing is saved, nothing is sent out.
// With head and eye control on it also finds the face (Google's MediaPipe face model) and passes on
// nine numbers per picture: where the nose is, how wide the face is, and how far the eyes and mouth are open.
import { FilesetResolver, HandLandmarker, FaceLandmarker } from './mediapipe/vision_bundle.mjs';

const host = window.chrome && window.chrome.webview;
const post = (s) => { if (host) host.postMessage(s); };
const $ = (id) => document.getElementById(id);
const video = $('v'), canvas = $('c'), ctx = canvas.getContext('2d');

const cfg = { fps: 15, idleFps: 5, delegate: 'GPU', camera: '', mirror: true, aL: 0.2, aR: 0.8, aT: 0.15, aB: 0.6, zone: 0.4 };
let landmarker = null, usedDelegate = '', loading = null;
let stream = null, running = false, wantRun = false, preview = true, busy = false;
let rate = 0;      // pictures a second the host last asked for (slower when no hand is about)
let lastVideoTime = -1, frames = 0, inferSum = 0, lastStat = performance.now();
let hud = { state: 'starting', pose: '', pi: '', pm: '', note: '', down: false, island: false, detail: '', hotkey: true };
let camLabel = '';

// ---- the face (head and eye control)
// faceMode, set by the host: 0 = do not look for a face, 1 = every picture (the head is steering),
// 2 = a few times a second (only watching for the "turn on" signal), 3 = a few times a second (the hand is steering)
let faceMode = 0, faceLm = null, faceDelegate = '', faceLoading = null, faceBroken = false;
let lastFaceAt = 0, lastFace = null, faceFrames = 0, faceSum = 0;
let headHud = { enabled: false, on: false, seen: false, waiting: false, shut: false, down: false };

async function ensureFace() {
  if (faceLm || faceBroken) return;
  if (!faceLoading) {
    faceLoading = (async () => {
      const t0 = performance.now();
      try {
        const there = await fetch('/models/face_landmarker.task', { method: 'HEAD' });
        if (!there.ok) { faceBroken = true; post('fm|missing'); return; }
        const files = await FilesetResolver.forVisionTasks('/mediapipe/wasm');
        const make = (delegate) => FaceLandmarker.createFromOptions(files, {
          baseOptions: { modelAssetPath: '/models/face_landmarker.task', delegate },
          runningMode: 'VIDEO',
          numFaces: 1,
          outputFaceBlendshapes: true,
          minFaceDetectionConfidence: 0.5,
          minFacePresenceConfidence: 0.5,
          minTrackingConfidence: 0.5,
        });
        let want = cfg.delegate === 'CPU' ? 'CPU' : 'GPU';
        try { faceLm = await make(want); faceDelegate = want; }
        catch (e) { post('e|face model on ' + want + ' failed: ' + e.message); faceLm = await make('CPU'); faceDelegate = 'CPU'; }
        post('fm|loaded on ' + faceDelegate + ' in ' + Math.round(performance.now() - t0) + ' ms');
      } catch (e) {
        faceBroken = true;
        post('fm|error|' + String(e && e.message ? e.message : e).replace(/\|/g, ' '));
      }
    })();
  }
  await faceLoading;
}

function shape(cats, name) {
  for (const c of cats) if (c.categoryName === name) return c.score;
  return 0;
}

// Where the eyes point, as six numbers worked out from the face points (no picture leaves this page):
//   eyeAcross, eyeDown : where the coloured part of the eye sits between the eye corners (both eyes averaged)
//   lookSide           : the face model's own "looking sideways" reading
//   turn, nod, tilt    : how the head is turned, nodded and tilted
function gazeNumbers(lm, bs, aspect) {
  if (lm.length < 478) return null;
  const P = (i) => ({ x: lm[i].x * aspect, y: lm[i].y });      // same scale across and down
  const eye = (a, b, iris) => {
    const A = P(a), B = P(b), I = P(iris);
    const w = Math.hypot(B.x - A.x, B.y - A.y);
    if (w < 1e-6) return null;
    const ux = (B.x - A.x) / w, uy = (B.y - A.y) / w;
    const dx = I.x - (A.x + B.x) / 2, dy = I.y - (A.y + B.y) / 2;
    return { h: (dx * ux + dy * uy) / w, v: (-dx * uy + dy * ux) / w };
  };
  const r = eye(33, 133, 468), l = eye(362, 263, 473);
  if (!r || !l) return null;
  const L = P(234), R = P(454), top = P(10), chin = P(152), nose = P(1);
  const fw = Math.hypot(R.x - L.x, R.y - L.y), fh = Math.hypot(chin.x - top.x, chin.y - top.y);
  if (fw < 1e-6 || fh < 1e-6) return null;
  const fux = (R.x - L.x) / fw, fuy = (R.y - L.y) / fw, fvx = (chin.x - top.x) / fh, fvy = (chin.y - top.y) / fh;
  const turn = ((nose.x - (L.x + R.x) / 2) * fux + (nose.y - (L.y + R.y) / 2) * fuy) / fw;
  const nod = ((nose.x - (top.x + chin.x) / 2) * fvx + (nose.y - (top.y + chin.y) / 2) * fvy) / fh;
  const side = ((shape(bs, 'eyeLookOutLeft') + shape(bs, 'eyeLookInRight')) - (shape(bs, 'eyeLookInLeft') + shape(bs, 'eyeLookOutRight'))) / 2;
  return [(r.h + l.h) / 2, (r.v + l.v) / 2, side, turn, nod, Math.atan2(fuy, fux)];
}

// "g|0|aspect"  or  "g|1|aspect|noseX|noseY|faceWidth|blinkLeft|blinkRight|lookUp|lookDown|mouthOpen"
//                   followed, when the eyes can be made out, by "|eyeAcross|eyeDown|lookSide|turn|nod|tilt"
function packFace(res, pictureAspect) {
  const aspect = pictureAspect || (video.videoWidth || 4) / (video.videoHeight || 3);
  const lm = res.faceLandmarks && res.faceLandmarks[0];
  const bs = res.faceBlendshapes && res.faceBlendshapes[0] && res.faceBlendshapes[0].categories;
  // no face: also say how many faces, points and eye/mouth readings came back, to tell "nobody there" from a fault
  if (!lm || !bs || lm.length < 455) {
    return 'g|0|' + aspect.toFixed(4) + '|' + (res.faceLandmarks ? res.faceLandmarks.length : -1) + '|' + (lm ? lm.length : 0) + '|' + (bs ? bs.length : 0);
  }
  const nose = lm[1], a = lm[234], b = lm[454];
  const width = Math.hypot(a.x - b.x, (a.y - b.y) / aspect);        // as a part of the picture's width
  const f = (v) => v.toFixed(4);
  const gz = gazeNumbers(lm, bs, aspect);
  return 'g|1|' + aspect.toFixed(4) + '|' + nose.x.toFixed(5) + '|' + nose.y.toFixed(5) + '|' + f(width) + '|' +
    f(shape(bs, 'eyeBlinkLeft')) + '|' + f(shape(bs, 'eyeBlinkRight')) + '|' +
    f((shape(bs, 'eyeLookUpLeft') + shape(bs, 'eyeLookUpRight')) / 2) + '|' +
    f((shape(bs, 'eyeLookDownLeft') + shape(bs, 'eyeLookDownRight')) / 2) + '|' + f(shape(bs, 'jawOpen')) +
    (gz ? '|' + gz.map((v) => v.toFixed(5)).join('|') : '');
}

function faceStep(now) {
  if (faceMode === 0 || faceBroken) { lastFace = null; return; }
  if (!faceLm) { ensureFace(); return; }
  if (faceMode !== 1 && now - lastFaceAt < 190) return;
  lastFaceAt = now;
  const t0 = performance.now();
  const res = faceLm.detectForVideo(video, t0);
  faceSum += performance.now() - t0; faceFrames++;
  lastFace = res;
  post(packFace(res));
}

const ticker = new Worker('tick.js');
ticker.onmessage = onTick;

const LINKS = [[0,1],[1,2],[2,3],[3,4],[0,5],[5,6],[6,7],[7,8],[5,9],[9,10],[10,11],[11,12],[9,13],[13,14],[14,15],[15,16],[13,17],[17,18],[18,19],[19,20],[0,17]];

async function makeLandmarker(delegate, mode) {
  const files = await FilesetResolver.forVisionTasks('/mediapipe/wasm');
  return HandLandmarker.createFromOptions(files, {
    baseOptions: { modelAssetPath: '/models/hand_landmarker.task', delegate },
    runningMode: mode,
    numHands: 1,
    minHandDetectionConfidence: 0.5,
    minHandPresenceConfidence: 0.5,
    minTrackingConfidence: 0.5,
  });
}

async function ensureModel() {
  if (landmarker) return;
  if (!loading) {
    loading = (async () => {
      const t0 = performance.now();
      let want = cfg.delegate === 'CPU' ? 'CPU' : 'GPU';
      try { landmarker = await makeLandmarker(want, 'VIDEO'); usedDelegate = want; }
      catch (e) {
        post('e|model on ' + want + ' failed: ' + e.message);
        landmarker = await makeLandmarker('CPU', 'VIDEO'); usedDelegate = 'CPU';
      }
      post('model|loaded on ' + usedDelegate + ' in ' + Math.round(performance.now() - t0) + ' ms');
    })();
  }
  await loading;
}

// Getting the camera back by itself. Windows needs a moment to let go of a camera that was only just
// closed (opening it again at once fails as "busy"), and a video call, another app or a loose plug can
// take the camera away for a while. So: wait before reopening, and after any failure keep trying until
// it works, without anyone having to restart Hand Control.
const REOPEN_WAIT_MS = 1500;
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
let lastStopAt = -1e9, starting = false, retryTimer = 0, retryCount = 0, lastErrorText = '';

function stopCamera() {
  if (stream) { for (const t of stream.getTracks()) t.stop(); stream = null; lastStopAt = performance.now(); }
  video.srcObject = null;
  running = false;
  ticker.postMessage(0);
}

// Which camera to use: the one named in the settings (Camera=) when it is plugged in,
// otherwise an external webcam ahead of the laptop's own camera.
const BUILT_IN = /facetime|buil[dt][\s-]?in|integrated|internal/i;
async function listCameras() {
  const cams = (await navigator.mediaDevices.enumerateDevices()).filter((d) => d.kind === 'videoinput');
  post('cams|' + cams.map((d) => d.label.replace(/\|/g, ' ')).join('|'));
  return cams;
}
function wantedCamera(cams) {
  if (cfg.camera) {
    const named = cams.find((d) => d.label.toLowerCase().includes(cfg.camera.toLowerCase()));
    if (named) return named;
  }
  return cams.find((d) => d.label && !BUILT_IN.test(d.label)) || null;      // null = keep what Windows gave
}

async function startCamera() {
  const base = { width: { ideal: 640 }, height: { ideal: 480 }, frameRate: { ideal: 30 } };
  let s = await navigator.mediaDevices.getUserMedia({ audio: false, video: base });
  const want = wantedCamera(await listCameras());
  const cur = s.getVideoTracks()[0];
  if (want && cur && cur.label !== want.label) {
    for (const t of s.getTracks()) t.stop();
    try {
      s = await navigator.mediaDevices.getUserMedia({ audio: false, video: Object.assign({ deviceId: { exact: want.deviceId } }, base) });
    } catch (e) {
      post('e|camera "' + want.label + '" would not open (' + (e && e.name ? e.name : e) + '), using the first camera instead');
      s = await navigator.mediaDevices.getUserMedia({ audio: false, video: base });
    }
  }
  stream = s;
  video.srcObject = s;
  await video.play();
  const track = s.getVideoTracks()[0];
  if (track) track.addEventListener('ended', () => { if (stream === s) onCamerasChanged(); });      // unplugged
  camLabel = track ? track.label : '';
  canvas.width = video.videoWidth || 640;
  canvas.height = video.videoHeight || 480;
  post('cam|ok|' + camLabel.replace(/\|/g, ' ') + '|' + video.videoWidth + '|' + video.videoHeight);
}

// A camera was plugged in or pulled out while we are running: move to the wanted one,
// or carry on with what is left.
let camSwitching = false;
async function onCamerasChanged() {
  if (camSwitching) return;
  camSwitching = true;
  try {
    await new Promise((r) => setTimeout(r, 1000));      // give Windows a moment to finish
    if (!stream || !wantRun) return;
    const want = wantedCamera(await listCameras());
    const track = stream.getVideoTracks()[0];
    const gone = !track || track.readyState === 'ended';
    if (gone || (want && track.label !== want.label)) {
      stopCamera();
      if (wantRun) await run(true);
    }
  } catch (e) {
    post('e|camera change: ' + (e && e.message ? e.message : e));
  } finally { camSwitching = false; }
}
if (navigator.mediaDevices && navigator.mediaDevices.addEventListener) navigator.mediaDevices.addEventListener('devicechange', onCamerasChanged);

function explain(e) {
  const n = e && e.name ? e.name : '';
  if (n === 'NotAllowedError') return 'Windows is not letting this app use the camera. Check Settings > Privacy > Camera > "Allow desktop apps to access your camera".';
  if (n === 'NotFoundError' || n === 'OverconstrainedError') return 'No camera was found.';
  if (n === 'NotReadableError' || n === 'AbortError') return 'The camera is busy. Another app (a video call, the Camera app) may be using it.';
  return 'Camera problem: ' + (e && e.message ? e.message : e);
}

async function run(on) {
  wantRun = on;
  if (retryTimer) { clearTimeout(retryTimer); retryTimer = 0; }
  if (!on) { retryCount = 0; lastErrorText = ''; stopCamera(); post('cam|off'); drawIdle(); return; }
  if (starting) return;                                  // one start at a time; it looks at wantRun again when it ends
  starting = true;
  try {
    if (retryCount === 0) post('cam|starting');
    await ensureModel();
    if (!wantRun) return;
    if (!stream) {
      const wait = REOPEN_WAIT_MS - (performance.now() - lastStopAt);
      if (wait > 0) await sleep(wait);
      if (!wantRun) return;
      await startCamera();
    }
    if (!wantRun) { stopCamera(); return; }
    running = true;
    lastVideoTime = -1;
    ticker.postMessage(rate || cfg.fps);
    if (retryCount > 0) post('e|camera is back after ' + retryCount + (retryCount === 1 ? ' failed try' : ' failed tries'));
    retryCount = 0; lastErrorText = '';
  } catch (e) {
    stopCamera();
    const text = explain(e), name = e && e.name ? e.name : '';
    // A first "busy" is often over within seconds, so it is only reported if the next try fails too.
    // After that the reason is reported once (again if it changes) and the tries carry on quietly.
    if (text !== lastErrorText && (retryCount >= 1 || name !== 'NotReadableError')) {
      lastErrorText = text;
      post('cam|error|' + text.replace(/\|/g, ' '));
      hud.state = 'error'; hud.detail = text;
      drawIdle();
    }
    retryCount++;
    const again = name === 'NotAllowedError' ? 15000 : retryCount <= 20 ? 3000 : 10000;
    if (wantRun) retryTimer = setTimeout(() => { retryTimer = 0; if (wantRun && !running) run(true); }, again);
  } finally {
    starting = false;
    // asked to run again while this start was giving up (off and on in quick succession): start afresh
    if (wantRun && !running && !retryTimer) retryTimer = setTimeout(() => { retryTimer = 0; if (wantRun && !running) run(true); }, 300);
  }
}

function onTick() {
  if (!running || !landmarker || busy || video.readyState < 2) return;
  if (video.currentTime === lastVideoTime) return;      // no new picture yet
  lastVideoTime = video.currentTime;
  busy = true;
  try {
    const t0 = performance.now();
    const res = landmarker.detectForVideo(video, t0);
    inferSum += performance.now() - t0; frames++;
    send(res);
    faceStep(t0);
    if (preview) draw(res);
  } catch (e) {
    post('e|detect: ' + e.message);
  } finally { busy = false; }
  const now = performance.now();
  if (now - lastStat >= 1000) {
    const secs = (now - lastStat) / 1000;
    post('s|' + (frames / secs).toFixed(1) + '|' + (frames ? inferSum / frames : 0).toFixed(1) + '|' + video.videoWidth + '|' + video.videoHeight + '|' + usedDelegate + '|' + (document.hidden ? 1 : 0) +
      '|' + (faceFrames / secs).toFixed(1) + '|' + (faceFrames ? faceSum / faceFrames : 0).toFixed(1));
    frames = 0; inferSum = 0; faceFrames = 0; faceSum = 0; lastStat = now;
  }
}

function pack(res) {
  const aspect = ((res.w || video.videoWidth || 4) / (res.h || video.videoHeight || 3)).toFixed(4);
  if (!res.landmarks || res.landmarks.length === 0) return '0|' + aspect;
  const lm = res.landmarks[0];
  const w = res.worldLandmarks && res.worldLandmarks[0];
  const hd = res.handedness || res.handednesses;
  const score = hd && hd[0] && hd[0][0] ? hd[0][0].score : 0;
  let s = '1|' + aspect + '|' + score.toFixed(3) + '|' + lm.map((p) => p.x.toFixed(5) + ',' + p.y.toFixed(5) + ',' + p.z.toFixed(5)).join(',');
  if (w) s += '|' + w.map((p) => p.x.toFixed(5) + ',' + p.y.toFixed(5) + ',' + p.z.toFixed(5)).join(',');
  return s;
}

function send(res) { post('f|' + pack(res)); }

// ---------------------------------------------------------------- preview drawing

function drawIdle() {
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.fillStyle = '#000';
  ctx.fillRect(0, 0, canvas.width, canvas.height);
  refreshText();
}

function draw(res) {
  const W = canvas.width, H = canvas.height;
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  if (cfg.mirror) { ctx.translate(W, 0); ctx.scale(-1, 1); }
  ctx.drawImage(video, 0, 0, W, H);
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  const ux = (x) => (cfg.mirror ? 1 - x : x) * W;

  // the area the pointer listens to, and the line an open hand has to rise above for the notch
  ctx.lineWidth = 1;
  ctx.strokeStyle = 'rgba(255,255,255,.30)';
  ctx.setLineDash([6, 6]);
  ctx.strokeRect(cfg.aL * W, cfg.aT * H, (cfg.aR - cfg.aL) * W, (cfg.aB - cfg.aT) * H);
  ctx.strokeStyle = 'rgba(255,159,10,.60)';
  ctx.beginPath(); ctx.moveTo(0, cfg.zone * H); ctx.lineTo(W, cfg.zone * H); ctx.stroke();
  ctx.setLineDash([]);
  ctx.font = '600 11px Segoe UI';
  ctx.fillStyle = 'rgba(255,255,255,.55)';
  ctx.fillText('Pointer area', cfg.aL * W + 7, cfg.aB * H - 8);
  ctx.fillStyle = 'rgba(255,159,10,.85)';
  ctx.fillText('Open hand above this line opens the notch', 8, cfg.zone * H - 7);

  if (res.landmarks && res.landmarks.length) {
    const lm = res.landmarks[0];
    const awake = hud.state === 'awake';
    ctx.strokeStyle = awake ? 'rgba(48,209,88,.95)' : 'rgba(255,255,255,.60)';
    ctx.lineWidth = 2; ctx.lineCap = 'round'; ctx.lineJoin = 'round';
    ctx.beginPath();
    for (const [a, b] of LINKS) { ctx.moveTo(ux(lm[a].x), lm[a].y * H); ctx.lineTo(ux(lm[b].x), lm[b].y * H); }
    ctx.stroke();
    ctx.fillStyle = '#fff';
    for (const p of lm) { ctx.beginPath(); ctx.arc(ux(p.x), p.y * H, 2.2, 0, 6.3); ctx.fill(); }
    // the fingertip that steers
    ctx.strokeStyle = hud.down ? '#ff453a' : '#0a84ff';
    ctx.lineWidth = 2.5;
    ctx.beginPath(); ctx.arc(ux(lm[8].x), lm[8].y * H, hud.down ? 9 : 12, 0, 6.3); ctx.stroke();
  }

  // the face: a ring on the nose (what steers the head pointer) and a mark on each eye
  const fl = faceMode !== 0 && lastFace && lastFace.faceLandmarks && lastFace.faceLandmarks[0];
  if (fl && fl.length >= 455) {
    const col = headHud.on ? (headHud.waiting ? 'rgba(142,142,147,.95)' : 'rgba(10,132,255,.95)') : 'rgba(255,255,255,.55)';
    ctx.strokeStyle = col; ctx.lineWidth = 2.5;
    ctx.beginPath(); ctx.arc(ux(fl[1].x), fl[1].y * H, headHud.shut ? 6 : 10, 0, 6.3); ctx.stroke();
    ctx.fillStyle = col;
    for (const i of [468, 473, 159, 386]) {
      if (!fl[i]) continue;
      ctx.beginPath(); ctx.arc(ux(fl[i].x), fl[i].y * H, 2.5, 0, 6.3); ctx.fill();
    }
  }
}

const WORDS = {
  starting: ['#8e8e93', 'Starting'], paused: ['#8e8e93', 'Paused'], error: ['#ff453a', 'Camera problem'],
  asleep: ['#ff9f0a', 'Ready'], awake: ['#30d158', 'Hand'], head: ['#0a84ff', 'Head and eyes'],
};
const POSES = { Point: 'pointing', Two: 'two fingers (scroll)', Open: 'open hand', Fist: 'fist', Other: 'hand seen', None: 'no hand in view' };

function refreshText() {
  const w = (hud.state === 'asleep' && headHud.on && !headHud.waiting) ? WORDS.head : (WORDS[hud.state] || WORDS.starting);
  $('dot').style.background = w[0];
  $('dot').style.boxShadow = '0 0 0 2.5px ' + w[0] + '38';
  $('state').textContent = hud.state === 'awake' && hud.island ? 'Notch' : w[1];
  const big = $('big');
  if (hud.state === 'paused') { big.style.display = ''; big.textContent = 'Paused. The camera is off.' + (hud.hotkey ? ' Ctrl+Alt+H turns it back on.' : ''); }
  else if (hud.state === 'error') { big.style.display = ''; big.textContent = hud.detail || 'Camera problem.'; }
  else if (hud.state === 'starting') { big.style.display = ''; big.textContent = 'Starting the camera\u2026'; }
  else big.style.display = 'none';
  const note = $('note');
  if (hud.note) { note.style.display = ''; note.textContent = hud.note; } else note.style.display = 'none';
  let line = '';
  if (hud.state === 'awake' || hud.state === 'asleep') {
    const sep = '  \u00b7  ';
    line = POSES[hud.pose] || hud.pose;
    line = line.charAt(0).toUpperCase() + line.slice(1);
    if (hud.pi !== '') line += sep + 'pinch ' + Number(hud.pi).toFixed(2) + (hud.down ? ' (pinched)' : '');
    if (headHud.enabled) {
      line += sep + 'Head ' + (faceBroken ? 'not available' : !headHud.on ? 'off' : headHud.waiting ? 'waiting for the hand' :
        !headHud.seen ? 'on, no face in view' : headHud.down ? 'holding' : headHud.shut ? 'eyes shut' : 'steering');
    }
    if (camLabel) line += sep + camLabel.replace(/\s*\([0-9a-f]{4}:[0-9a-f]{4}\)\s*$/i, '');
  }
  $('line').textContent = line || '\u00a0';
  $('toggle').textContent = hud.state === 'paused' ? 'Turn On' : 'Pause';
}

// ---------------------------------------------------------------- testing with the sample photos

async function testImages(names) {
  let lmI = null, d = cfg.delegate === 'CPU' ? 'CPU' : 'GPU';
  try { lmI = await makeLandmarker(d, 'IMAGE'); }
  catch (e) { post('e|image model on ' + d + ' failed: ' + e.message); d = 'CPU'; lmI = await makeLandmarker('CPU', 'IMAGE'); }
  // the face tracker too, if its model is in the folder (the sample photos show a face as well as a hand)
  let faceI = null;
  try {
    const there = await fetch('/models/face_landmarker.task', { method: 'HEAD' });
    if (there.ok) {
      const files = await FilesetResolver.forVisionTasks('/mediapipe/wasm');
      faceI = await FaceLandmarker.createFromOptions(files, {
        baseOptions: { modelAssetPath: '/models/face_landmarker.task', delegate: d }, runningMode: 'IMAGE', numFaces: 1, outputFaceBlendshapes: true,
      });
    }
  } catch (e) { post('e|face image model failed: ' + e.message); faceI = null; }
  for (const name of names) {
    try {
      const img = new Image();
      img.src = '/test/' + name;
      await img.decode();
      if (faceI) {
        try {
          faceI.detect(img);
          const f0 = performance.now();
          const fr = faceI.detect(img);
          post('imgf|' + name + '|' + (performance.now() - f0).toFixed(1) + '|' + d + '|' + packFace(fr, img.naturalWidth / img.naturalHeight));
        } catch (e) { post('imgf|' + name + '|error|' + String(e && e.message ? e.message : e).replace(/\|/g, ' ')); }
      } else post('imgf|' + name + '|none');
      lmI.detect(img);                                   // first call warms up
      const t0 = performance.now();
      const res = lmI.detect(img);
      const ms = (performance.now() - t0).toFixed(1);
      res.w = img.naturalWidth; res.h = img.naturalHeight;
      post('img|' + name + '|' + ms + '|' + d + '|' + pack(res));
    } catch (e) { post('img|' + name + '|error|' + String(e && e.message ? e.message : e).replace(/\|/g, ' ')); }
  }
  lmI.close();
  if (faceI) faceI.close();
}

// ---------------------------------------------------------------- messages from HandControl.exe

function onHost(m) {
  const p = String(m).split('|');
  switch (p[0]) {
    case 'cfg':
      cfg.fps = Number(p[1]) || 15; cfg.idleFps = Number(p[2]) || 5; cfg.delegate = p[3] || 'GPU'; cfg.camera = p[4] || '';
      cfg.mirror = p[5] !== '0'; cfg.aL = Number(p[6]); cfg.aR = Number(p[7]); cfg.aT = Number(p[8]); cfg.aB = Number(p[9]); cfg.zone = Number(p[10]);
      break;
    case 'run': run(p[1] === '1'); break;
    case 'rate': rate = Number(p[1]) || cfg.fps; if (running) ticker.postMessage(rate); break;
    case 'preview': preview = p[1] === '1'; if (!preview) drawIdle(); break;
    case 'hud':
      hud = { state: p[1], pose: p[2], pi: p[3], pm: p[4], note: p[5], down: p[6] === '1', island: p[7] === '1', detail: p[8] || '', hotkey: p[9] !== '0' };
      refreshText();
      break;
    case 'face': faceMode = Number(p[1]) || 0; if (faceMode !== 0) ensureFace(); else lastFace = null; break;
    case 'head':
      headHud = { enabled: p[1] === '1', on: p[2] === '1', seen: p[3] === '1', waiting: p[4] === '1', shut: p[5] === '1', down: p[6] === '1' };
      break;
    case 'test': testImages(p.slice(1)); break;
  }
}

if (host) host.addEventListener('message', (e) => onHost(e.data));
$('toggle').addEventListener('click', () => post('ui|toggle'));
$('hide').addEventListener('click', () => post('ui|hide'));
window.addEventListener('error', (e) => post('e|' + e.message));
window.addEventListener('unhandledrejection', (e) => post('e|' + (e.reason && e.reason.message ? e.reason.message : e.reason)));
drawIdle();
post('ready');
