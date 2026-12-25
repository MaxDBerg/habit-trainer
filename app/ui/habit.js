// One session of a habit. holds: the page counts through every hold and rest. reps: write down what you did.
const $ = (id) => document.getElementById(id);
const host = window.chrome.webview, send = (m) => host.postMessage(m);
let rule = null, last = null, mode = "normal", over = false;
const values = {};

// ---------- sound: you're looking at the block, not at the screen ----------
let audio = null;
function beep(freq, ms = 140) {
  audio ??= new AudioContext();
  const o = audio.createOscillator(), g = audio.createGain(), t = audio.currentTime;
  o.frequency.value = freq; g.gain.setValueAtTime(.4, t); g.gain.exponentialRampToValueAtTime(.001, t + ms / 1000);
  o.connect(g).connect(audio.destination); o.start(t); o.stop(t + ms / 1000);
}

function buttons(...list) {
  $("bar").replaceChildren(...list.map(([label, act], i) => { const b = document.createElement("button"); b.textContent = label; b.onclick = act; if (i === 0) b.className = "main"; return b; }));
  $("bar").firstChild?.focus();
}
function say(word, text = "") { $("word").textContent = word; $("text").textContent = text; }

function field(name, unit, before) {
  const l = document.createElement("label"), n = document.createElement("span"), i = document.createElement("input"), s = document.createElement("span");
  n.textContent = name; n.style.cssText = "color:inherit;font-size:inherit;text-align:right"; i.type = "number"; i.min = 0; i.step = "1"; i.dataset.name = name;
  s.textContent = before === undefined ? unit : `${unit ? unit + " · " : ""}last time ${before}`;
  l.append(n, i, s); $("fields").append(l); $("fields").hidden = false; return i;
}
const minutes = () => Math.ceil((rule.holds * (rule.bothHands ? 2 * rule.holdSeconds + rule.switchSeconds : rule.holdSeconds) + (rule.holds - 1) * rule.restSeconds) / 60);

// ---------- timed holds ----------
let raf = 0, paused = false;
function holdsStart() {
  say(`${rule.holds} holds of ${rule.holdSeconds} seconds${rule.bothHands ? " per hand" : ""}`, `${rule.bothHands ? `Right, ${rule.switchSeconds} seconds, left, ${rule.restSeconds} seconds of rest,` : `${rule.restSeconds} seconds of rest between them,`} about ${minutes()} ${minutes() === 1 ? "minute" : "minutes"}.${rule.note ? "\n" + rule.note : ""}`);
  const what = rule.measure, b4 = last?.values?.[what], w = what ? field(what, "", b4) : null;
  if (w) { w.step = "0.5"; if (b4 !== undefined) w.value = b4; }
  $("steps").hidden = false; $("steps").replaceChildren(...Array.from({ length: rule.holds }, () => { const i = document.createElement("i"); i.append(document.createElement("b")); return i; }));
  buttons(["Start", () => { if (w && w.value !== "") values[what] = +w.value; send({ type: "started" }); document.body.classList.add("small"); $("fields").hidden = true; $("time").hidden = false; run(); }]);
}
/** Everything after Start, second by second. Time comes from the clock, so a slow frame never makes a hold longer. */
function run() {
  const plan = [["ready", 5]];
  for (let i = 0; i < rule.holds; i++) {
    // kind, seconds, round, hand, how full the round's bar is before and after
    if (rule.bothHands) plan.push(["hold", rule.holdSeconds, i, "Right", 0, 50], ["switch", rule.switchSeconds, i], ["hold", rule.holdSeconds, i, "Left", 50, 100]);
    else plan.push(["hold", rule.holdSeconds, i, "Pull", 0, 100]);
    if (i < rule.holds - 1) plan.push(["rest", rule.restSeconds, i]);
  }
  let at = 0, left = plan[0][1] * 1000, before = performance.now(), shown = null;
  const pause = () => { paused = !paused; before = performance.now(); show(); };
  const show = () => {
    const [kind, , i, hand] = plan[at];
    $("main").className = kind === "hold" && !paused ? "hold" : "";
    say(paused ? "Paused" : kind === "hold" ? hand : kind === "switch" ? "Switch" : kind === "rest" ? "Rest" : "Get ready", kind === "ready" ? (rule.bothHands ? "Right hand first" : "") : kind === "switch" ? "Next: left hand" : kind === "hold" ? `Hold ${i + 1} of ${rule.holds}` : `Next: ${rule.bothHands ? "right hand, " : ""}hold ${i + 2} of ${rule.holds}`);
    buttons([paused ? "Go on" : "Pause", pause]);
  };
  const frame = (now) => {
    if (over) return;
    if (!paused) left -= now - before;
    before = now;
    while (left <= 0) {
      if (plan[at][0] === "hold") { if (plan[at][5] === 100) values.holds = plan[at][2] + 1; $("steps").children[plan[at][2]].firstChild.style.width = plan[at][5] + "%"; }
      if (++at === plan.length) { beep(523, 160); setTimeout(() => beep(784, 400), 180); return feel(); }
      left += plan[at][1] * 1000; beep(plan[at][0] === "hold" ? 880 : 440, 350); show();
    }
    const [kind, length, i, , from, to] = plan[at], s = Math.ceil(left / 1000);
    if (kind === "hold") $("steps").children[i].firstChild.style.width = `${to - (to - from) * left / length / 1000}%`;
    if (s !== shown) { shown = s; $("time").textContent = s; if (!paused && kind !== "hold" && s <= 3) beep(600, 80); }
    raf = requestAnimationFrame(frame);
  };
  show(); raf = requestAnimationFrame(frame);
}
function feel() {
  $("main").className = ""; $("time").hidden = true; $("feelbox").hidden = false; buttons();
  const b4 = last?.values?.pain;
  say("Done. How much did it hurt?", b4 === undefined ? "" : `Last time: ${b4}`);
  $("feel").replaceChildren(...Array.from({ length: 11 }, (_, n) => { const b = document.createElement("button"); b.textContent = n; b.onclick = () => {
    values.pain = n; $("feelbox").hidden = true;
    if (n > 3 || (b4 !== undefined && n > b4)) { say("Go lighter next time", b4 !== undefined && n > b4 ? `More pain than last time (${b4} → ${n}).` : `${n} out of 10 is more than light loading should cause.`); buttons(["OK", finish]); } else finish();
  }; return b; }));
}

// ---------- reps ----------
function repsStart() {
  say("Go. Come back and write it down.", rule.note);
  const boxes = (rule.exercises.length ? rule.exercises : [rule.name]).map((x) => field(x, "reps", last?.values?.[x]));
  const save = () => { for (const b of boxes) if (+b.value > 0) values[b.dataset.name] = +b.value; if (Object.keys(values).length) finish(); else { $("text").textContent = "Nothing written down yet. One exercise is enough."; boxes[0].focus(); } };
  buttons(["Done", save]); boxes[0].focus();
  $("fields").onkeydown = (e) => { if (e.key === "Enter") { const n = boxes[boxes.indexOf(e.target) + 1]; n ? n.focus() : save(); } };
}

function finish() { if (!over) { over = true; send({ type: "done", values }); } }
$("hurts").onclick = () => { if (!over) { over = true; cancelAnimationFrame(raf); send({ type: "hurts", values }); } };
setupLeave(() => mode, () => $("bar").firstChild?.focus());

host.addEventListener("message", (e) => {
  const m = e.data;
  if (m.kind === "habit") {
    rule = m.rule; last = m.last; mode = m.exit;
    $("name").textContent = rule.name; $("week").textContent = `${m.week} done in the last 7 days`; $("exit").hidden = mode === "none";
    rule.kind === "holds" ? holdsStart() : repsStart();
  } else { over = true; say("Something went wrong", m.text); buttons(); }
});
send({ type: "ready" });
