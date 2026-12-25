// A steady beat for the tracker. It lives in a worker so it keeps time even when the
// preview window is out of sight (browsers slow down timers in pages nobody is looking at).
let id = 0;
onmessage = (e) => {
  if (id) { clearInterval(id); id = 0; }
  const fps = Number(e.data) || 0;
  if (fps > 0) id = setInterval(() => postMessage(0), 1000 / fps);
};
