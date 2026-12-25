// Shows a card the way Anki rendered it. Cards can contain their own scripts (shared decks, written by anyone),
// so they run in a sandboxed frame that can't reach this page, only send it key presses.
const $ = (id) => document.getElementById(id);
const host = window.chrome.webview;
const send = (m) => host.postMessage(m);
let card = null, back = false, typed = "", lastParts = null, seen = "";

/** Sound files in the order Anki numbers its play buttons: walk the template and collect them from the fields it shows. */
function sounds(template, fields) {
  const out = [], skip = [];
  const add = (s) => { for (const m of s.matchAll(/\[sound:([^\]]+)\]/g)) out.push(m[1]); };
  const filled = (n) => n in fields && fields[n].value.replace(/<(?!img|audio|video)[^>]*>|&nbsp;|\s/gi, "") !== "";
  for (const part of template.replace(/<!--[\s\S]*?-->/g, "").split(/(\{\{[^}]*\}\})/)) {
    const tag = /^\{\{\s*([#^/]?)\s*(.*?)\s*\}\}$/.exec(part);
    if (!tag) { if (!skip.includes(true)) add(part); continue; }
    const [, sign, name] = tag;
    if (sign === "/") skip.pop();
    else if (sign) skip.push(filled(name) !== (sign === "#"));
    else if (!skip.includes(true)) {
      const tts = /^tts\s+(\S+).*?:([^:]+)$/.exec(name); // {{tts ja_JP voices=...:Field}}: spoken, not a file
      if (tts) out.push({ say: plain(fields[tts[2]]?.value ?? ""), lang: tts[1].replace("_", "-") });
      else add(fields[name.split(":").pop()]?.value ?? "");
    }
  }
  return out;
}

const plain = (html) => new DOMParser().parseFromString(html.replace(/\[sound:[^\]]+\]/g, ""), "text/html").body.textContent.trim();
const esc = (s) => s.replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c]);

/** [[type:Field]]: an answer box on the front, what you typed next to the right answer on the back. */
function typing(html) {
  return html.replace(/\[\[type:(?:[^\]:]*:)*([^\]]+)\]\]/g, (_, name) => {
    if (!back) return `<input id="typeans" autocomplete="off" style="font:inherit;padding:6px 10px;max-width:90%">`;
    const right = plain(card.fields[name]?.value ?? "");
    if (!typed) return esc(right);
    return typed.trim() === right ? `<span style="color:#1f7a3f">${esc(right)}</span>` : `<s style="color:#b3392b">${esc(typed)}</s> → ${esc(right)}`;
  });
}

// Runs inside the card's frame, before the card's own scripts.
const FRAME = `<script>
  addEventListener("keydown", (e) => {
    if (e.isComposing || e.repeat) return;
    // The browser may refuse to focus the answer box before the first key press, so do it on that press.
    const box = document.getElementById("typeans");
    if (box && document.activeElement !== box) { box.focus(); return; }
    if (!/^(INPUT|TEXTAREA)$/.test(e.target.tagName)) { if (e.key === " ") e.preventDefault(); parent.postMessage({ key: e.key }, "*"); }
    else if (e.key === "Enter") parent.postMessage({ key: "Enter" }, "*");
  });
  addEventListener("input", (e) => { if (e.target.id === "typeans") parent.postMessage({ typed: e.target.value }, "*"); });
  window.__player = null;
  addEventListener("load", () => parent.postMessage({ seen: document.body.innerText }, "*")); // what a question is about
  addEventListener("message", (e) => { if (e.source !== parent || !e.data.play) return;
    // Some cards bring their own <audio> instead of a play button: use the one that is showing.
    if (e.data.play.length) __playAll(e.data.play);
    else [...document.querySelectorAll("audio")].find((a) => a.parentElement.offsetParent)?.play().catch(() => {});
  });
  function __play(f) {
    if (__player) __player.pause(); speechSynthesis.cancel();
    if (f.say !== undefined) { const u = new SpeechSynthesisUtterance(f.say); u.lang = f.lang; speechSynthesis.speak(u); __player = {}; u.onend = () => __player.onended && __player.onended(); return; }
    __player = new Audio(f); return __player.play().catch(() => {});
  }
  function __playAll(list) { let i = 0; const go = () => { if (i < list.length) { __play(list[i++]); __player.onended = go; } }; go(); }
  document.addEventListener("click", (e) => { const a = e.target.closest("[data-sound]"); if (a) { e.preventDefault(); __play(JSON.parse(a.dataset.sound)); } });
<\/script>
<style>.replay-button{display:inline-flex;vertical-align:middle;cursor:pointer;margin:3px;color:inherit;text-decoration:none;font-size:22px}</style>`;

function render() {
  const t = card.templates[card.ord] ?? card.templates[0]; // cloze cards share one template
  const files = { q: sounds(t.Front, card.fields), a: back ? sounds(t.Back.replace(/\{\{\s*FrontSide\s*\}\}/g, ""), card.fields) : [] };
  const url = (f) => typeof f === "string" ? encodeURIComponent(f) : f;
  const html = typing(back ? card.answer : card.question).replace(/\[anki:play:([qa]):(\d+)\]/g, (_, s, i) => {
    const f = files[s][i];
    return f ? `<a href="#" class="replay-button soundLink" data-sound="${esc(JSON.stringify(url(f)))}" aria-label="Play sound">&#9654;</a>` : "";
  });
  const mine = files[back ? "a" : "q"].filter(Boolean).map(url); // this side's sounds
  const auto = card.autoplay && card.play ? mine : [];
  replay = mine.length ? mine : files.q.filter(Boolean).map(url);
  $("card").srcdoc = `<!doctype html><html><head><meta charset="utf-8"><base href="https://media.habittrainer/">${FRAME}</head>
    <body class="card card${card.ord + 1}">${html}<script>document.getElementById("typeans")?.focus();__playAll(${JSON.stringify(auto).replace(/</g, "\\u003c")})<\/script></body></html>`;
  $("card").hidden = false; $("msg").hidden = true;
  progress(card.parts, card.part);
  $("exit").hidden = card.exit === "none";
  $("credit").textContent = card.voice ? card.credit : "";
  canPlay = replay.length > 0 || html.includes("<audio");
  $("read").hidden = !(back && card.voice) && !canPlay;
  if (back && card.voice && card.play && !auto.length) read();
  $("askbtn").hidden = false;
  asked();
  bar();
}

/** One line per deck. The rows stay in place between cards, so growing and filling can be animated. */
function progress(parts, active) {
  const box = $("decks");
  while (box.children.length < parts.length) {
    const row = document.createElement("div"), fill = document.createElement("i"), name = document.createElement("span"), count = document.createElement("span");
    row.setAttribute("role", "progressbar"); row.append(fill, name, count); box.append(row);
  }
  parts.forEach((p, i) => {
    const row = box.children[i], [fill, name, count] = row.children, short = p.name.split("::").at(-1);
    row.className = i === active ? "active" : p.done === p.total ? "full" : "";
    fill.style.width = `${(p.done / p.total) * 100}%`;
    name.textContent = short; count.textContent = `${p.done} / ${p.total}`;
    row.title = p.name; row.setAttribute("aria-label", short); row.setAttribute("aria-valuemax", p.total); row.setAttribute("aria-valuenow", p.done);
  });
}

/** Earlier questions about this card, with the answer; only on the answer side, because they could give it away. */
function asked() {
  const list = back ? card.asked.slice(-3) : [];
  $("asked").hidden = !list.length;
  $("asked").replaceChildren(...list.map((q) => entry(q)));
}
function entry(q, where) {
  const box = document.createElement("div"), b = document.createElement("b"), p = document.createElement("p");
  box.className = "qa"; b.textContent = q.text; p.textContent = q.answer || "Saved. The answer will show here.";
  if (where) { const w = document.createElement("div"); w.className = "where"; w.textContent = where; box.append(w); }
  box.append(b, p); return box;
}
function openAsk() { if (!card || !$("leave").hidden) return; $("ask").hidden = false; $("question").value = ""; $("question").focus(); }
function closeAsk() { $("ask").hidden = true; $("card").focus(); }

function voiceArrived(m) {
  if (card?.id !== m.id) return;
  card.voice = m.voice;
  $("credit").textContent = card.credit;
  if (back) { $("read").hidden = false; if (card.play) read(); }
}

function bar() {
  const el = $("bar"), when = (i) => (card.next[i] ?? "").replace(/[\u2068\u2069]/g, "");
  el.replaceChildren();
  const button = (label, sub, cls, act) => {
    const b = document.createElement("button"), s = document.createElement("small");
    b.className = cls; b.textContent = label; s.textContent = sub; b.append(s); b.onclick = act; el.append(b);
  };
  if (!back) button("Show answer", card.question.includes("[[type:") ? "Enter" : "Space", "main", show);
  else for (const [i, [label, ease]] of choices().entries()) button(label, `${i + 1} · ${when(ease - 1)}`, ease === 3 ? "main" : "", () => answer(ease));
}
const choices = () => (card.four ? [["Again", 1], ["Hard", 2], ["Good", 3], ["Easy", 4]] : [["Didn't know", 1], ["Knew it", 3]]);

// Keys go to the card (an answer box may be waiting there), unless the exit dialog is open.
$("card").onload = () => { if (card && $("leave").hidden && $("ask").hidden) $("card").focus(); };

let reader = null, replay = [], canPlay = false;
/** R or the button: the chosen voice on the answer side, otherwise the card's own sounds. */
function read() {
  if (!card) return;
  if (!(back && card.voice)) { if (canPlay) $("card").contentWindow.postMessage({ play: replay }, "*"); return; }
  reader?.pause(); speechSynthesis.cancel();
  if (card.voice.file) { reader = new Audio("https://voice.habittrainer/" + card.voice.file); reader.play().catch(() => {}); }
  else { const u = new SpeechSynthesisUtterance(card.voice.say); u.lang = card.voice.lang; speechSynthesis.speak(u); }
}

const show = () => { if (card && !back) { back = true; render(); } };
const answer = (ease) => { if (card && back) { const id = card.id; card = null; reader?.pause(); speechSynthesis.cancel(); send({ type: "answer", id, ease }); } };
function key(k) {
  if (!card || !$("leave").hidden || !$("ask").hidden) return;
  if (k === " " || k === "Enter") back ? answer(3) : show();
  else if (k === "q" || k === "Q") openAsk();
  else if (k === "r" || k === "R") read();
  else if (back && /^[1-4]$/.test(k)) { const c = choices()[k - 1]; if (c) answer(c[1]); }
}
addEventListener("keydown", (e) => { if (e.repeat || /^(BUTTON|INPUT|TEXTAREA)$/.test(e.target.tagName) && (e.key === " " || e.key === "Enter" || e.target.tagName !== "BUTTON")) return; if (/^q$/i.test(e.key) && $("ask").hidden) e.preventDefault(); key(e.key); });
addEventListener("message", (e) => {
  if (e.source !== $("card").contentWindow) return;
  if (typeof e.data?.key === "string") key(e.data.key);
  if (typeof e.data?.seen === "string") seen = e.data.seen.slice(0, 2000);
  if (typeof e.data?.typed === "string" && !back) typed = e.data.typed;
});
$("read").onclick = read;
$("askbtn").onclick = openAsk;
$("askno").onclick = closeAsk;
addEventListener("keydown", (e) => {
  if ($("ask").hidden) return;
  if (e.key === "Escape") closeAsk();
  else if (e.key === "Enter" && !e.shiftKey && !e.isComposing && e.target.id === "question") { e.preventDefault(); $("ask").querySelector("form").requestSubmit(); }
});
$("ask").querySelector("form").onsubmit = (e) => {
  e.preventDefault();
  const text = $("question").value.trim();
  if (text && card) send({ type: "ask", text, note: card.note, deck: card.deck, screen: seen });
  closeAsk();
};
function askSaved(m) {
  const b = $("askbtn"); b.textContent = m.ok ? "Question saved" : "Could not save the question"; setTimeout(() => (b.textContent = "Ask a question (Q)"), 2500);
  if (m.ok && card) { card.asked.push({ text: m.text, answer: "" }); asked(); }
}

setupLeave(() => card?.exit, () => $("card").focus());

function message(text, button, answers = []) {
  $("askbtn").hidden = $("asked").hidden = $("ask").hidden = true;
  card = null; $("card").hidden = true; $("bar").replaceChildren(); $("read").hidden = true; $("leave").hidden = true; $("msg").hidden = false;
  $("msg").textContent = text;
  if (answers.length) { const l = document.createElement("div"); l.className = "list"; l.append(answers.length === 1 ? "Your question got an answer:" : "Your questions got answers:", ...answers.map((q) => entry(q, q.screen.replace(/\s+/g, " ").slice(0, 60)))); $("msg").append(l); }
  if (button) { const b = document.createElement("button"); b.className = "main"; b.textContent = "Back to what I was doing"; b.onclick = () => send({ type: "finish" }); $("msg").append(b); b.focus(); }
}
host.addEventListener("message", (e) => {
  const m = e.data;
  if (m.kind === "card") { card = m; lastParts = m.parts; back = false; typed = ""; render(); return; }
  if (m.kind === "asked") return askSaved(m);
  if (m.kind === "voice") return voiceArrived(m);
  if (m.kind === "done" && !m.count) { $("exit").hidden = true; message("Nothing left to study in Anki right now.", true, m.answers); return; }
  if (m.kind === "done") { if (lastParts) progress(lastParts.map((p) => ({ ...p, done: p.total })), -1); $("exit").hidden = true; message(`Done. ${m.count} ${m.count === 1 ? "card" : "cards"} saved in Anki.`, true, m.answers); return; }
  message(m.locked ? `Something went wrong, so the break ends here. ${m.text}` : m.text);
});
send({ type: "ready" });
