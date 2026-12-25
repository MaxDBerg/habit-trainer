// The overview. "status" (jar and habits) arrives every few seconds, "cards" (from Anki) on opening and after a session.
const $ = (id) => document.getElementById(id), host = window.chrome.webview, send = (m) => host.postMessage(m);
const RIGHT = "#2f8f57", WRONG = "#c8501f", STAGES = [["New", "#d3d9de"], ["Learning", "#bfdfca"], ["Young", "#7dbd94"], ["Mature", "#2f8f57"]];
let status = null, cards = null, before = "";

function el(tag, props = {}, ...kids) { const e = document.createElement(tag); const { style, ...rest } = props; Object.assign(e, rest); if (style) e.style.cssText = style; e.append(...kids); return e; }
const iso = (d) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
const plus = (day, n) => { const [y, m, d] = day.split("-").map(Number); return iso(new Date(y, m - 1, d + n)); };
const date = (day) => { const [y, m, d] = day.split("-").map(Number); return new Date(y, m - 1, d); };
const short = (day) => date(day).toLocaleDateString("en-GB", { day: "numeric", month: "short" }), long = (day) => date(day).toLocaleDateString("en-GB", { weekday: "long", day: "numeric", month: "long" });
const many = (n, one, more = one + "s") => `${n} ${n === 1 ? one : more}`;

// ---------- tooltip ----------
function tip(e, text) { e.addEventListener("pointermove", (p) => { const t = $("tip"); t.textContent = text; t.hidden = false; const w = t.offsetWidth; t.style.left = `${Math.max(4, Math.min(p.clientX + 14, innerWidth - w - 20))}px`; t.style.top = `${p.clientY > innerHeight - 90 ? p.clientY - t.offsetHeight - 10 : p.clientY + 16}px`; }); e.addEventListener("pointerleave", () => { $("tip").hidden = true; }); return e; }

// ---------- calendar: twelve weeks, Monday on top ----------
function calendar(today, level, text) {
  const back = (date(today).getDay() + 6) % 7, first = plus(today, -back - 77), box = el("div", { className: "cal" });
  box.append(el("span"), ...["Mon", "", "Wed", "", "Fri", "", "Sun"].map((t) => el("span", { textContent: t })));
  let month = "";
  for (let w = 0; w < 12; w++) {
    const m = date(plus(first, w * 7)).toLocaleDateString("en-GB", { month: "short" });
    box.append(el("span", { textContent: m !== month && (w === 0 || w < 11) ? m : "" })); month = m;
    for (let d = 0; d < 7; d++) { const day = plus(first, w * 7 + d), i = el("i", { className: day > today ? "none" : `l${level(day)}${day === today ? " today" : ""}` }); if (day <= today) tip(i, `${text(day)}\n${long(day)}`); box.append(i); }
  }
  return box;
}

// ---------- the habits on top ----------
function habitBox(name, next, now, detail, button, act, meter, cal) {
  const start = el("button", { textContent: button, className: now ? "main" : "", onclick: act });
  return el("section", { className: "box habit" }, el("div", { className: "top" }, el("h2", { textContent: name }), start), el("div", { className: "next" + (now ? " now" : ""), textContent: next }), el("p", { className: "quiet", textContent: detail }),
    el("div", { className: "meter", style: meter === null ? "visibility:hidden" : "" }, el("i", { style: `width:${Math.round((meter ?? 0) * 100)}%` })), cal);
}
function drawHabits() {
  const boxes = [], byDay = cards?.days ?? {};
  if (status.cards) {
    const n = byDay[cards?.today]?.reduce((a, b) => a + b, 0), due = cards?.decks?.reduce((a, d) => a + d.due, 0);
    const sum = (d) => (byDay[d] ?? [0, 0])[0] + (byDay[d] ?? [0, 0])[1];
    boxes.push(habitBox(status.cards.name, status.cards.next, status.cards.now, cards?.decks ? `${many(n ?? 0, "answer")} today, ${many(due, "card")} still due` : " ", "Study", () => send({ type: "study" }), status.cards.fraction,
      calendar(cards?.today ?? status.today, (d) => { const c = sum(d); return !c ? 0 : c < 25 ? 1 : c < 75 ? 2 : c < 150 ? 3 : 4; }, (d) => many(sum(d), "answer"))));
  }
  for (const h of status.habits) {
    const done = {}, other = {}; for (const s of h.sessions) { const d = s.at.slice(0, 10); if (s.result === "done") done[d] = (done[d] ?? 0) + 1; else (other[d] ??= []).push(s.result); }
    const week = Array.from({ length: 7 }, (_, i) => done[plus(status.today, -i)] ?? 0).reduce((a, b) => a + b, 0);
    boxes.push(habitBox(h.name, h.next, h.now, `${h.planned || done[status.today] ? `${done[status.today] ?? 0} of ${h.times} today` : "Not today"}, ${week} in the last 7 days`, "Start", () => send({ type: "habit", name: h.name }), null,
      calendar(status.today, (d) => { const c = done[d] ?? 0; return !c ? 0 : c < h.times ? 2 : 4; }, (d) => [`${done[d] ?? 0} done`, ...(other[d] ?? []).map((r) => ({ hurts: "stopped: it hurt", skipped: "left early", missed: "one missed" })[r] ?? r)].join("\n"))));
  }
  $("deckbox").hidden = $("cardcharts").hidden = !status.cards;
  if (!boxes.length) boxes.push(el("section", { className: "box" }, el("h2", { textContent: "Nothing set up yet" }), el("p", { className: "quiet", textContent: "Open Setup to add a habit or connect your Anki decks." })));
  $("habits").replaceChildren(...boxes);
}

// ---------- charts ----------
const nice = (max) => { if (max <= 4) return Math.max(1, Math.ceil(max)); const p = 10 ** Math.floor(Math.log10(max)); return [1, 1.2, 1.6, 2, 3, 4, 5, 6, 8, 10].map((x) => x * p).find((x) => x >= max); };
function frame(title, sub, key, body, head, rows, cls = "") {
  const box = el("section", { className: "box " + cls }), table = el("div", { className: "tablebox", hidden: true });
  const make = (t, cells) => el("tr", {}, ...cells.map((c) => el(t, { textContent: c }))); table.append(el("table", {}, make("th", head), ...rows.map((r) => make("td", r))));
  const swap = el("button", { className: "link", textContent: "Numbers", onclick: () => { table.hidden = !table.hidden; body.hidden = !table.hidden; swap.textContent = table.hidden ? "Numbers" : "Graph"; } });
  box.append(el("div", { className: "head" }, el("h2", { textContent: title }), swap), el("p", { className: "quiet", textContent: sub }), ...(key ? [el("div", { className: "key", style: "margin-top:6px" }, ...key.map(([n, c]) => el("b", {}, el("i", { style: `background:${c}` }), n)))] : []), body, table);
  return box;
}
function grid(max) { return [max, max / 2, 0].filter((v) => Number.isInteger(v) || max < 2).map((v) => el("div", { className: "grid", style: `top:${100 - v / max * 100}%` }, el("span", { textContent: v }))); }
/** @param data [{label, tick, parts:[[value,colour],…] from top to bottom}] */
function columns(data) {
  const max = nice(Math.max(1, ...data.map((d) => d.parts.reduce((a, [v]) => a + v, 0))));
  return el("div", { className: "chart" }, ...grid(max), el("div", { className: "cols" }, ...data.map((d) => tip(el("div", { className: "col" }, ...d.parts.filter(([v]) => v).map(([v, c]) => el("i", { style: `height:${v / max * 100}%;background:${c}` })), el("em", { textContent: d.tick })), d.label))));
}
const NS = "http://www.w3.org/2000/svg", svg = (t, a) => { const e = document.createElementNS(NS, t); for (const k in a) e.setAttribute(k, a[k]); return e; };
/** One line. Points sit at their real time, so a pause shows as a pause. */
function line(points, top) {
  const max = nice(top ?? Math.max(1, ...points.map((p) => p.v))), box = el("div", { className: "chart" }, ...grid(max)), s = svg("svg", {}); box.append(s);
  const t0 = points[0].t, span = Math.max(1, points.at(-1).t - t0), draw = () => {
    const w = s.clientWidth, h = s.clientHeight; if (!w) return; const x = (p) => points.length === 1 ? w / 2 : 6 + (p.t - t0) / span * (w - 40), y = (p) => h - p.v / max * h;
    s.replaceChildren(svg("path", { d: points.map((p, i) => `${i ? "L" : "M"}${x(p)} ${y(p)}`).join(""), fill: "none", stroke: RIGHT, "stroke-width": 2, "stroke-linejoin": "round" }));
    for (const p of points) { if (points.length <= 20 || p === points.at(-1)) s.append(svg("circle", { cx: x(p), cy: y(p), r: 4, fill: RIGHT, stroke: "#fff", "stroke-width": 2 })); s.append(tip(svg("circle", { cx: x(p), cy: y(p), r: 12, fill: "transparent" }), p.text)); }
    const e = points.at(-1), t = svg("text", { x: x(e) + 9, y: y(e) + 4, "font-size": 13, fill: "#1b1f24" }); t.textContent = e.v; s.append(t);
  }; new ResizeObserver(draw).observe(box); return box;
}

function drawCards() {
  const c = cards; $("cardcharts").replaceChildren();
  if (c.error || !c.decks) { $("decks").textContent = c.error ?? "No decks chosen yet. Open the setup to choose some."; $("stagekey").replaceChildren(); return; }
  $("stagekey").replaceChildren(...STAGES.map(([n, col]) => tip(el("b", {}, el("i", { style: `background:${col}` }), n), { New: "Never seen", Learning: "Still coming back within hours", Young: "Comes back within 3 weeks", Mature: "Comes back after 3 weeks or more" }[n])));
  const cell = (tag, t, cls = "") => el(tag, { textContent: t, className: cls });
  $("decks").className = ""; $("decks").replaceChildren(el("table", {}, el("tr", {}, ...["Deck", "Due now", "New today", ...STAGES.map((s) => s[0]), "", "Seen"].map((t) => cell("th", t))), ...c.decks.map((d) => {
    const all = d.stages.reduce((a, b) => a + b, 0) || 1;
    return el("tr", {}, cell("td", d.name.split("::").at(-1)), cell("td", d.due), cell("td", d.fresh), ...d.stages.map((n) => cell("td", n)), el("td", { className: "b" }, el("div", { className: "stages" }, ...d.stages.map((n, i) => n ? tip(el("i", { style: `flex:${n};background:${STAGES[i][1]}` }), `${STAGES[i][0]}: ${n} of ${all}`) : ""))), cell("td", `${Math.round((all - d.stages[0]) / all * 100)}%`));
  })));
  const last = Array.from({ length: 30 }, (_, i) => plus(c.today, i - 29)), of = (d) => c.days[d] ?? [0, 0], right = last.reduce((a, d) => a + of(d)[0], 0), total = right + last.reduce((a, d) => a + of(d)[1], 0);
  $("cardcharts").append(
    frame("Answers per day", total ? `Last 30 days: ${total} answers, ${Math.round(right / total * 100)}% right` : "Last 30 days: nothing yet", [["Right", RIGHT], ["Didn't know", WRONG]],
      columns(last.map((d, i) => ({ label: `${of(d)[0]} right\n${of(d)[1]} didn't know\n${long(d)}`, tick: (29 - i) % 7 === 0 ? short(d) : "", parts: [[of(d)[1], WRONG], [of(d)[0], RIGHT]] }))), ["Day", "Right", "Didn't know"], [...last].reverse().map((d) => [short(d), ...of(d)])),
    frame("Coming up", "Cards due over the next two weeks. New cards and wrong answers will add more.", null,
      columns(c.ahead.map((n, i) => ({ label: `${many(n, "card")}\n${i ? long(plus(c.today, i)) : "Today, including late ones"}`, tick: i === 0 ? "Today" : i % 3 === 0 && i < 13 ? short(plus(c.today, i)) : "", parts: [[n, RIGHT]] }))), ["Day", "Cards"], c.ahead.map((n, i) => [i ? short(plus(c.today, i)) : "Today", n])));
}

/** Everything written down in the sessions: a small graph per number, and what was typed as a list by date. */
function drawSessions() {
  const clocked = (p) => p.type === "timer" && !p.minutes; // a countdown is always the same length
  $("more").replaceChildren(...status.habits.filter((h) => h.screen.some((p) => p.type !== "text") || h.sessions.some((s) => s.texts)).map((h) => {
    const done = h.sessions.filter((s) => s.result !== "missed"), box = el("div", { className: "row small" });
    for (const p of h.screen.filter((p) => p.type === "number" || p.type === "scale" || clocked(p))) {
      const what = p.label || "Timer", unit = clocked(p) ? "minutes" : p.unit, pts = done.filter((s) => p.key in s.values).slice(-60).map((s) => ({ t: new Date(s.at).getTime(), v: s.values[p.key], text: `${s.values[p.key]}${unit ? " " + unit : ""}\n${long(s.at.slice(0, 10))} ${s.at.slice(11, 16)}` }));
      if (!pts.length) continue;
      box.append(frame(`${h.name}: ${what}`, `${unit ? unit[0].toUpperCase() + unit.slice(1) + ", " : ""}${short(iso(new Date(pts[0].t)))} to ${short(iso(new Date(pts.at(-1).t)))}`, null, line(pts, p.type === "scale" || /10\)$/.test(what) ? 10 : undefined), ["Session", what], [...pts].reverse().map((q) => [new Date(q.t).toLocaleString("en-GB", { day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" }), q.v])));
    }
    const notes = done.filter((s) => s.texts).reverse(); if (notes.length) box.append(notesBox(h, notes));
    if (!box.children.length) box.append(el("section", { className: "box" }, el("h2", { textContent: h.name }), el("p", { className: "quiet", textContent: "What you write down shows up here after your first session." })));
    return box;
  }));
}
const allNotes = new Set(); // habits whose whole list is open
/** Newest first. Short answers and numbers on one line, long texts below. */
function notesBox(h, notes) {
  const FEW = 5, open = allNotes.has(h.name), part = (k) => h.screen.find((p) => p.key === k), longs = h.screen.filter((p) => p.type === "long").length;
  const box = el("section", { className: "box notes" }, el("h2", { textContent: `${h.name}: what you wrote` }));
  for (const s of open ? notes : notes.slice(0, FEW)) {
    const day = s.at.slice(0, 10), facts = el("p", { className: "facts" }), texts = [];
    const fact = (name, value) => facts.append(el("span", {}, el("i", { textContent: name + " " }), value));
    const isLong = (k, v) => part(k) ? part(k).type === "long" : v.length > 60;
    // in the order of the screen; answers to parts that are gone come last
    const order = (o) => Object.entries(o).sort(([a], [b]) => (h.screen.findIndex((p) => p.key === a) + 1 || 99) - (h.screen.findIndex((p) => p.key === b) + 1 || 99));
    for (const [k, v] of order(s.texts)) isLong(k, v) ? texts.push([part(k)?.label ?? k, v]) : fact(part(k)?.label ?? k, v.split("\n").join(", "));
    for (const [k, v] of order(s.values)) { const p = part(k); if (p && !(p.type === "timer" && p.minutes) && p.type !== "holds") fact(p.label || "Timer", `${v}${p.type === "timer" ? " minutes" : p.unit ? " " + p.unit : ""}`); }
    box.append(el("article", {}, el("h3", { textContent: date(day).toLocaleDateString("en-GB", { weekday: "short", day: "numeric", month: "long", ...(day.slice(0, 4) === status.today.slice(0, 4) ? {} : { year: "numeric" }) }) }), ...(facts.children.length ? [facts] : []), ...texts.flatMap(([n, v]) => [...(longs > 1 ? [el("i", { textContent: n })] : []), el("p", { className: "long", textContent: v })])));
  }
  if (notes.length > FEW) box.append(el("button", { className: "link", textContent: open ? "Show fewer" : `Show all ${notes.length}`, onclick: () => { open ? allNotes.delete(h.name) : allNotes.add(h.name); drawSessions(); } }));
  return box;
}

host.addEventListener("message", (e) => {
  const m = e.data;
  if (m.kind === "status") { const s = JSON.stringify(m); if (s === before) return; const old = status && JSON.stringify(status.habits.map((h) => [h.name, h.screen, h.sessions])); before = s; status = m; $("date").textContent = long(m.today); drawHabits(); if (old !== JSON.stringify(m.habits.map((h) => [h.name, h.screen, h.sessions]))) drawSessions(); }
  else if (m.kind === "cards") { cards = m; drawHabits(); drawCards(); }
  $("tip").hidden = true;
});
$("setup").onclick = () => send({ type: "setup" });
send({ type: "ready" });
