// One session of a habit: its screen (parts.js), the timers in the corner box, and writing it all down.
const $ = (id) => document.getElementById(id);
const host = window.chrome.webview, send = (m) => host.postMessage(m);
let rule = null, mode = "normal", over = false, views = [];

// ---------- sound: you're not looking at the screen ----------
let audio = null;
function beep(freq, ms = 140) {
  audio ??= new AudioContext();
  const o = audio.createOscillator(), g = audio.createGain(), t = audio.currentTime;
  o.frequency.value = freq; g.gain.setValueAtTime(.4, t); g.gain.exponentialRampToValueAtTime(.001, t + ms / 1000);
  o.connect(g).connect(audio.destination); o.start(t); o.stop(t + ms / 1000);
}
const ring = () => { beep(523, 160); setTimeout(() => beep(784, 400), 180); };

function buttons(...list) {
  $("bar").replaceChildren(...list.map(([label, act], i) => { const b = document.createElement("button"); b.textContent = label; b.onclick = act; if (i === 0) b.className = "main"; return b; }));
}
function say(word, text = "") { $("word").textContent = word; $("text").textContent = text; }

// ---------- the screen ----------
function answers() {
  const values = {}, texts = {};
  for (const v of views) { const a = v.get(); if (a !== undefined) (typeof a === "number" ? values : texts)[v.part.key] = a; }
  return { values, texts };
}
let saving = 0;
/** Typed is kept: the lock can open or the PC can restart before Done. */
function changed() { $("need").textContent = ""; clearTimeout(saving); saving = setTimeout(() => { if (!over) send({ type: "draft", ...answers() }); }, 300); }

function showScreen() {
  document.body.classList.remove("small"); $("main").className = ""; $("steps").hidden = $("time").hidden = true; $("screen").hidden = false;
  views.length ? say("") : say("Go and do it.", "Press Done when you're finished.");
  $("word").hidden = $("text").hidden = views.length > 0;
  buttons(["Done", done]); hurts();
}
/** Without the pain button the same place offers to skip, but not on a locked screen: that's what the emergency exit is for. */
function hurts() { const b = $("hurts"); b.textContent = rule.pain ? "It hurts, stop" : "Skip this time"; b.className = rule.pain ? "" : "plain"; b.hidden = !rule.pain && mode !== "none"; }

function done() {
  const missing = views.find((v) => v.part.required && !v.filled());
  if (missing) { $("need").textContent = missing.button ? `First finish: ${missing.part.label || "the timer"}` : `Still to do: ${missing.part.label}`; missing.focus(); return; }
  if (rule.needAnswer && !views.some((v) => v.get() !== undefined)) { $("need").textContent = "Nothing written down yet. One answer is enough."; views.find((v) => PARTS[v.part.type].ask)?.focus(); return; }
  finish();
}
function finish() { if (!over) { over = true; clearTimeout(saving); send({ type: "done", ...answers() }); } }

// ---------- timers ----------
/** Start pressed: the PC is yours again and this becomes the small box in the corner. */
function startTimer(view) {
  mode = "none"; $("exit").hidden = true; $("need").textContent = "";
  send({ type: "started" }); document.body.classList.add("small"); $("screen").hidden = true; $("word").hidden = $("text").hidden = $("time").hidden = false; hurts();
  view.part.type === "timer" ? clock(view) : holds(view);
  $("bar").firstChild?.focus();
}
/** The box stays small when Done is all that's left. */
function ended(view, value, word) {
  view.set(value); changed(); ring();
  if (views.some((v) => PARTS[v.part.type].clock ? !v.filled() : PARTS[v.part.type].ask && v.get() === undefined)) { send({ type: "grow" }); showScreen(); return; }
  $("main").className = ""; $("time").hidden = true; say(word, "Finish in your own time."); buttons(["Done", done]);
}
function clock(view) {
  const p = view.part, up = !p.minutes; let ms = 0, before = Date.now(), stopped = false;
  const stop = () => { clearInterval(timer); ended(view, Math.max(1, Math.round(ms / 60000)), "Well done"); };
  const show = () => { say(stopped ? "Paused" : rule.name); buttons([stopped ? "Go on" : "Pause", () => { stopped = !stopped; before = Date.now(); show(); }], ...(up ? [["Stop", stop]] : [])); };
  const tick = () => {
    const now = Date.now(); if (!stopped) ms += now - before; before = now;
    const s = up ? Math.floor(ms / 1000) : Math.max(0, Math.ceil(p.minutes * 60 - ms / 1000)); $("time").textContent = `${Math.floor(s / 60)}:${String(s % 60).padStart(2, "0")}`;
    if (!up && ms >= p.minutes * 60000) { clearInterval(timer); ended(view, p.minutes, "Time's up"); }
  };
  const timer = setInterval(tick, 250); show(); tick();
}
/** Second by second. Time comes from the clock, so a slow frame never makes a hold longer. */
function holds(view) {
  const p = view.part, plan = [["ready", 5]];
  for (let i = 0; i < p.rounds; i++) {
    // kind, seconds, round, word, how full the round's bar is before and after
    if (p.bothHands) plan.push(["hold", p.holdSeconds, i, "Right", 0, 50], ["switch", p.switchSeconds, i], ["hold", p.holdSeconds, i, "Left", 50, 100]);
    else plan.push(["hold", p.holdSeconds, i, "Hold", 0, 100]);
    if (i < p.rounds - 1) plan.push(["rest", p.restSeconds, i]);
  }
  $("steps").hidden = false; $("steps").replaceChildren(...Array.from({ length: p.rounds }, () => { const i = document.createElement("i"); i.append(document.createElement("b")); return i; }));
  let at = 0, left = plan[0][1] * 1000, before = performance.now(), shown = null, paused = false;
  const pause = () => { paused = !paused; before = performance.now(); show(); };
  const show = () => {
    const [kind, , i, word] = plan[at];
    $("main").className = kind === "hold" && !paused ? "hold" : "";
    say(paused ? "Paused" : kind === "hold" ? word : kind === "switch" ? "Switch" : kind === "rest" ? "Rest" : "Get ready", kind === "ready" ? (p.bothHands ? "Right hand first" : "") : kind === "switch" ? "Next: left hand" : kind === "hold" ? `${i + 1} of ${p.rounds}` : `Next: ${p.bothHands ? "right hand, " : ""}hold ${i + 2} of ${p.rounds}`);
    buttons([paused ? "Go on" : "Pause", pause]);
  };
  const frame = (now) => {
    if (over) return;
    if (!paused) left -= now - before;
    before = now;
    while (left <= 0) {
      if (plan[at][0] === "hold") { if (plan[at][5] === 100) view.reached(plan[at][2] + 1); $("steps").children[plan[at][2]].firstChild.style.width = plan[at][5] + "%"; }
      if (++at === plan.length) return ended(view, p.rounds, "Well done");
      left += plan[at][1] * 1000; beep(plan[at][0] === "hold" ? 880 : 440, 350); show();
    }
    const [kind, length, i, , from, to] = plan[at], s = Math.ceil(left / 1000);
    if (kind === "hold") $("steps").children[i].firstChild.style.width = `${to - (to - from) * left / length / 1000}%`;
    if (s !== shown) { shown = s; $("time").textContent = s; if (!paused && kind !== "hold" && s <= 3) beep(600, 80); }
    requestAnimationFrame(frame);
  };
  show(); requestAnimationFrame(frame);
}

$("hurts").onclick = () => { if (over) return; if (!rule.pain) { leave(); return; } over = true; clearTimeout(saving); send({ type: "hurts", ...answers() }); };
/** Skipped, but what was typed stays for next time. */
function leave() { over = true; clearTimeout(saving); const a = answers(); if (Object.keys(a.texts).length || Object.keys(a.values).length) send({ type: "draft", ...a }); send({ type: "exit" }); }
setupLeave(() => mode, () => $("main").focus());
// Enter goes to the next field, and from the last one to Done.
$("screen").onkeydown = (e) => {
  if (e.key !== "Enter" || e.target.tagName !== "INPUT" || e.target.type === "checkbox") return;
  const all = views.filter((v) => v.input), next = all[all.findIndex((v) => v.input === e.target) + 1];
  e.preventDefault(); next ? next.focus() : done();
};

host.addEventListener("message", (e) => {
  const m = e.data;
  if (m.kind === "habit") {
    rule = m.rule; mode = m.exit;
    $("name").textContent = rule.name; $("week").textContent = `${m.week} done in the last 7 days`; $("exit").hidden = mode === "none";
    views = rule.screen.map((p) => partView(p, { last: m.last[p.key], changed, start: startTimer }));
    $("screen").replaceChildren(...views.map((v) => v.box));
    if (m.draft) for (const v of views) {
      // the next day only the long texts are still true
      const a = m.draft.values[v.part.key] ?? m.draft.texts?.[v.part.key];
      if (a === undefined || (m.draftHours > 12 && v.part.type !== "long")) continue;
      if (PARTS[v.part.type].clock && v.part.type === "holds" && a < v.part.rounds) continue;
      v.set(a); if (v.part.type === "long") v.box.querySelector(".hint").textContent = "This is what you wrote before. It isn't saved until you press Done.";
    }
    showScreen();
    // Never put the keyboard on a button here: a space typed as the screen locks would press it.
    const first = views.find((v) => v.input && v.get() === undefined); first ? first.focus() : $("main").focus();
  } else { over = true; $("screen").hidden = true; $("word").hidden = $("text").hidden = false; say("Something went wrong", m.text); buttons(); }
});
send({ type: "ready" });
