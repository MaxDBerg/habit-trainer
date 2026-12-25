"use strict";
const $ = (id) => document.getElementById(id);
const f = $("f"), host = window.chrome.webview, send = (m) => host.postMessage(m);
let s = null, types = [];

const list = (v) => v.split(/[,;\s]+/).filter(Boolean);
const names = (v) => v.split(/[,;]+/).map((x) => x.trim()).filter(Boolean);

/** Form -> settings. Anything the form doesn't show is kept as it was. */
function read() {
  for (const el of f.elements) {
    if (!el.name) continue;
    if (el.type === "radio") { if (el.checked) s[el.name] = el.value; }
    else if (el.type === "checkbox") s[el.name] = el.checked;
    else if (el.type === "number") { if (el.value !== "") s[el.name] = Math.round(+el.value); }
    else if (el.name === "times") s.times = list(el.value);
    else if (el.name === "games") s.games = names(el.value);
    else s[el.name] = el.value.trim();
  }
  s.voicevoxPath = s.voicevoxPath.replace(/^"|"$/g, "");
  return s;
}

function fill() {
  for (const el of f.elements) {
    if (!el.name) continue;
    const v = s[el.name];
    if (el.type === "radio") el.checked = v === el.value;
    else if (el.type === "checkbox") el.checked = v;
    else el.value = Array.isArray(v) ? v.join(", ") : v;
  }
  reveal();
}

/** Show only the fields that belong to the chosen option. */
function reveal() {
  for (const el of document.querySelectorAll("[data-for]")) {
    const [name, values] = el.dataset.for.split("=");
    el.hidden = !values.split("|").includes(f.elements[name].value);
  }
  rules();
}

function decks(all) {
  $("decks").replaceChildren(...all.map((d) => {
    const l = document.createElement("label"), c = document.createElement("input"), n = document.createElement("span"), t = document.createElement("span");
    const parts = d.name.split("::");
    c.type = "checkbox"; c.checked = s.decks.some((x) => x.name === d.name);
    c.onchange = () => { s.decks = s.decks.filter((x) => x.name !== d.name); if (c.checked) s.decks.push({ name: d.name, cards: 10, new: 5 }); chosen(); };
    l.style.paddingLeft = `${(parts.length - 1) * 22}px`; l.title = d.name;
    t.textContent = parts.at(-1); n.className = "n"; n.textContent = `${d.due} due, ${d.new} new today`;
    l.append(c, t, n);
    return l;
  }));
}

/** The ticked decks: how many cards from each, and in which order. */
function chosen() {
  for (const e of document.querySelectorAll("[data-cards]")) e.hidden = !s.decks.length;
  $("chosen").replaceChildren(...s.decks.map((d, i) => {
    const row = document.createElement("div"), name = document.createElement("b"), up = document.createElement("button");
    name.textContent = d.name.split("::").at(-1); name.title = d.name; row.append(name);
    for (const [label, key, min] of [["Cards", "cards", 1], ["New, at most", "new", 0]]) {
      const l = document.createElement("label"), n = document.createElement("input");
      n.type = "number"; n.min = min; n.max = 100; n.value = d[key]; n.oninput = () => { if (n.value !== "") d[key] = Math.round(+n.value); };
      l.append(label + " ", n); row.append(l);
    }
    up.type = "button"; up.textContent = "↑"; up.title = "Earlier in the break"; up.setAttribute("aria-label", `Move ${d.name} up`); up.hidden = i === 0;
    up.onclick = () => { s.decks.splice(i - 1, 2, s.decks[i], s.decks[i - 1]); chosen(); };
    row.append(up);
    return row;
  }));
}

/** Habits write straight into the settings; the fields have no name, so read() leaves them alone. */
function habits() {
  $("habits").replaceChildren(...s.habits.map((h) => {
    const box = document.createElement("div"); box.className = "habit";
    const line = (parent, label, key, type, extra = {}) => {
      const l = document.createElement("label"), i = document.createElement(type === "lines" ? "textarea" : "input"); l.className = "line";
      if (type === "lines") { i.value = h[key].join("\n"); i.oninput = () => { h[key] = i.value.split("\n").map((x) => x.trim()).filter(Boolean); }; l.style.display = "block"; }
      else if (type === "list") { i.value = h[key].join(", "); i.oninput = () => { h[key] = names(i.value); }; }
      else if (type === "checkbox") { i.type = type; i.checked = h[key]; i.onchange = () => { h[key] = i.checked; }; }
      else if (type === "number") { i.type = type; i.value = h[key]; i.oninput = () => { if (i.value !== "") h[key] = Math.round(+i.value); }; }
      else { i.value = h[key]; i.oninput = () => { h[key] = i.value.trim(); }; }
      Object.assign(i, extra); type === "checkbox" ? l.append(i, label) : l.append(label, i); parent.append(l);
    };
    line(box, "On", "on", "checkbox"); line(box, "Name", "name", "text", { size: 30 }); line(box, "Times", "times", "list", { size: 24, placeholder: "18:00" });
    // no days = every day; the last day can't be switched off
    const days = document.createElement("div"); days.className = "days"; h.days ??= [];
    for (const [n, d] of [["Mon", 1], ["Tue", 2], ["Wed", 3], ["Thu", 4], ["Fri", 5], ["Sat", 6], ["Sun", 0]]) {
      const l = document.createElement("label"), i = document.createElement("input"); i.type = "checkbox"; i.checked = !h.days.length || h.days.includes(d); i.value = d;
      i.onchange = () => { const on = [...days.querySelectorAll("input")].filter((x) => x.checked).map((x) => +x.value); if (!on.length) i.checked = true; else h.days = on.length === 7 ? [] : on; };
      l.append(i, n); days.append(l);
    }
    box.append(days);
    const show = document.createElement("div"), what = document.createElement("span"), design = document.createElement("button"); show.className = "show"; design.type = "button"; design.textContent = "Change the screen";
    const tell = () => { what.textContent = h.screen.length ? h.screen.map((p) => p.type === "text" ? "text" : p.label || PARTS[p.type].name).join(", ") : "Just a Done button"; }; tell();
    design.onclick = () => builder.open(h, (now) => { Object.assign(h, now); tell(); });
    show.append(design, what); box.append(show);
    const d = document.createElement("details"), t = document.createElement("summary"); t.textContent = "Reminders and limits"; d.append(t);
    line(d, "Reminder texts, one per line. Each reminder uses the next one.", "reminders", "lines");
    line(d, "Lock the screen after this many reminders (0 = never)", "lockAfter", "number", { min: 0 }); line(d, "Counts as missed after (hours)", "lastsHours", "number"); line(d, "Shortest pause between sessions (hours)", "hoursBetween", "number");
    const x = document.createElement("button"); x.type = "button"; x.textContent = "Remove"; x.onclick = () => { s.habits = s.habits.filter((y) => y !== h); habits(); };
    d.append(x); box.append(d); return box;
  }));
}
/** Common habits to start from. Everything can be changed afterwards. */
const COMMON = [
  ["Read a book", { times: ["21:00"] }, "Reading"], ["Do the dishes", { times: ["19:00"] }], ["Clean the floor", { times: ["11:00"], days: [6] }], ["Go for a walk", { times: ["17:30"] }, "Timer"], ["Write a journal", { times: ["21:30"] }, "Journal"],
  ["Exercise with reps", { name: "", hoursBetween: 2 }, "Exercise with reps"], ["Timed holds", { name: "", hoursBetween: 2 }, "Timed holds"], ["Something else", { name: "" }],
];
function addHabit(name, own, ready = "Just a Done button") {
  const d = new Date(), since = new Date(d - d.getTimezoneOffset() * 6e4).toISOString().slice(0, 19); // starts at its next time, not at once
  s.habits.push({ name, since, on: true, times: ["18:00"], days: [], lastsHours: 4, hoursBetween: 1, pain: false, needAnswer: false, reminders: [], lockAfter: 4, ...structuredClone(own), ...READY[ready]() });
  habits(); const box = $("habits").lastChild; box.scrollIntoView({ block: "nearest" }); box.querySelectorAll("input")[1].focus();
}
$("add").append(...COMMON.map(([name, own, ready]) => { const b = document.createElement("button"); b.type = "button"; b.textContent = name; b.onclick = () => s && addHabit(name, own, ready); return b; }));

function rules() {
  const box = $("rules");
  if (box.hidden || !types.length) return;
  const intro = document.createElement("p"); intro.className = "quiet"; intro.textContent = "Choose which field is read when the answer shows, per note type.";
  const add = document.createElement("select"); add.append(new Option("Add a note type…", ""), ...types.filter((t) => !s.readAloud[t.name]).map((t) => new Option(t.name)));
  add.onchange = () => { s.readAloud[add.value] = { from: "", saveTo: "" }; rules(); };
  const rows = Object.entries(s.readAloud).map(([name, rule]) => {
    const row = document.createElement("div"), b = document.createElement("b"), fields = types.find((t) => t.name === name)?.fields ?? [];
    row.className = "rule"; b.textContent = name; row.append(b);
    const choose = (label, key, none) => {
      const l = document.createElement("label"), sel = document.createElement("select");
      sel.append(new Option(none, ""), ...fields.map((x) => new Option(x))); sel.value = rule[key]; sel.onchange = () => { rule[key] = sel.value; };
      l.append(label + " ", sel); row.append(l);
    };
    choose("Read", "from", "choose a field");
    if (f.elements.voice.value === "voicevox") choose("Save the recording in", "saveTo", "don't save");
    const x = document.createElement("button"); x.type = "button"; x.textContent = "Remove"; x.onclick = () => { delete s.readAloud[name]; rules(); };
    row.append(x);
    return row;
  });
  box.replaceChildren(intro, ...rows, add);
}

function problem(text) {
  const p = document.createElement("p"), b = document.createElement("button");
  p.textContent = text; b.type = "button"; b.textContent = "Try again";
  b.onclick = () => { $("anki").className = ""; $("anki").textContent = "Connecting to Anki…"; send({ type: "anki", settings: read() }); };
  if (!s.decks.length) p.textContent = `Not connected. You only need this to study Anki cards. ${text}`;
  $("anki").className = s.decks.length ? "problem" : "quiet"; $("anki").replaceChildren(p, b);
}

host.addEventListener("message", (e) => {
  const m = e.data;
  if (m.kind === "settings") { s = m.settings; $("startup").checked = m.startup; fill(); habits(); chosen(); }
  else if (m.kind === "anki") {
    $("deckbox").hidden = !!m.error;
    if (m.error) return problem(m.error);
    s.ankiProfile = m.profile; types = m.types;
    s.decks = s.decks.filter((d) => m.decks.some((x) => x.name === d.name)); // renamed or deleted in Anki
    $("anki").className = "quiet"; $("anki").textContent = `Connected to Anki, profile "${m.profile}".`;
    decks(m.decks); chosen(); rules();
  } else if (m.kind === "voices") {
    $("loadvoices").disabled = false;
    $("voicenote").textContent = m.voices ? "" : "VOICEVOX doesn't answer. Is it open?";
    if (!m.voices) return;
    const sel = $("speaker");
    sel.replaceChildren(...m.voices.map((v) => new Option(v.name, v.id)));
    const set = () => { const v = m.voices.find((x) => x.id === +sel.value); s.voicevoxSpeaker = v.id; s.voicevoxCredit = v.credit; $("voicenote").textContent = `Credit: ${v.credit}`; };
    if (m.voices.some((v) => v.id === s.voicevoxSpeaker)) sel.value = s.voicevoxSpeaker;
    sel.onchange = set; sel.hidden = false; set();
  } else if (m.kind === "problem") { $("note").textContent = m.text; $("loadvoices").disabled = false; }
});

f.addEventListener("change", (e) => { if (e.target.name) reveal(); });
$("loadvoices").onclick = () => { $("loadvoices").disabled = true; $("voicenote").textContent = "Loading…"; send({ type: "voices", settings: read() }); };
$("cancel").onclick = () => send({ type: "cancel" });
$("save").onclick = () => {
  if (!s) return;
  read();
  const bad = s.times.filter((t) => !/^([01]?\d|2[0-3]):[0-5]\d$/.test(t));
  const wrong = !s.decks.length && !s.habits.length ? "Add a habit or choose an Anki deck."
    : s.habits.some((h) => !h.name) ? "Give everything under Habits a name."
    : s.habits.some((h) => h.on && (!h.times.length || h.times.some((t) => !/^([01]?\d|2[0-3]):[0-5]\d$/.test(t)))) ? "Write the times like 08:00, 18:00."
    : s.decks.length && s.trigger === "times" && (!s.times.length || bad.length) ? "Write the times like 09:00, 13:00."
    : s.decks.length && s.voice === "voicevox" && !s.voicevoxCredit ? "Load the VOICEVOX voices and choose one." : "";
  $("note").textContent = wrong;
  if (!wrong) send({ type: "save", settings: s, startup: $("startup").checked });
};
builder.init();
send({ type: "ready" });
