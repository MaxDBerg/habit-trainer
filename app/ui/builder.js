// The screen builder: arrange the parts of one habit's screen. Works on a copy; "Use this screen" hands it back.
/** Ready-made screens. Common habits in the setup start from these too. */
const READY = {
  "Just a Done button": () => ({ screen: [] }),
  "Reading": () => ({ screen: [newPart("short", { label: "Which book?", fill: true }), newPart("number", { label: "Pages read", unit: "pages" }), newPart("timer", { label: "Reading time", minutes: 0, required: false }), newPart("long", { label: "What did you think?" })] }),
  "Timer": () => ({ screen: [newPart("timer", { minutes: 30 })] }),
  "Exercise with reps": () => ({ needAnswer: true, screen: [newPart("number", { label: "Push-ups", unit: "reps" }), newPart("number", { label: "Squats", unit: "reps" })] }),
  "Timed holds": () => ({ screen: [newPart("holds")] }),
  "Journal": () => ({ screen: [newPart("scale", { label: "How was your day?", low: "bad", high: "great" }), newPart("long", { label: "What happened?", required: true })] }),
};

const builder = (() => {
  let work = null, at = -1, use = null, back = null;
  const el = (tag, props = {}, ...kids) => { const e = Object.assign(document.createElement(tag), props); e.append(...kids); return e; };
  const button = (text, onclick, more = {}) => el("button", { type: "button", textContent: text, onclick, ...more });

  function open(habit, done) {
    use = done; back = document.activeElement; at = -1;
    work = structuredClone({ screen: habit.screen, needAnswer: habit.needAnswer, pain: habit.pain });
    $("btitle").textContent = habit.name ? `Screen for ${habit.name}` : "Screen"; $("bnote").textContent = ""; $("ready").value = "";
    $("builder").hidden = false; document.querySelector("main").inert = true; document.body.classList.add("building"); draw(); $("tools").firstChild.focus();
  }
  function close() { $("builder").hidden = true; document.querySelector("main").inert = false; document.body.classList.remove("building"); back?.focus(); }

  function card(i) {
    const p = work.screen[i], view = partView(p), c = el("div", { className: "card" + (p.wide ? " wide" : "") + (i === at ? " on" : ""), tabIndex: 0 });
    view.box.inert = true; view.box.classList.remove("wide"); if (!p.label && p.type !== "text") view.box.prepend(el("div", { className: "label quiet", textContent: PARTS[p.type].name })); if (p.type === "text" && !p.label) view.box.textContent = "Text";
    c.dataset.i = i; c.setAttribute("role", "button"); c.setAttribute("aria-label", `${PARTS[p.type].name}: ${p.label}`); c.append(view.box);
    c.onfocus = () => { if (at !== i) select(i); };
    c.onkeydown = (e) => { const d = { ArrowUp: -1, ArrowLeft: -1, ArrowDown: 1, ArrowRight: 1 }[e.key]; if (d && e.altKey) { e.preventDefault(); move(i, i + d); } else if (e.key === "Delete") remove(i); };
    return c;
  }
  function draw() {
    $("canvas").replaceChildren(...(work.screen.length ? work.screen.map((_, i) => card(i)) : [el("p", { className: "quiet wide empty", textContent: "Nothing here yet: this habit is just a Done button. Add a part above." })]));
    settings();
  }
  function select(i) { at = i; [...$("canvas").children].forEach((c, k) => c.classList.toggle("on", k === i)); settings(); }
  /** Only the part that changed is drawn again, so the field you type in stays. */
  function redraw() { $("canvas").children[at].replaceWith(card(at)); }
  function move(from, to) {
    to = Math.max(0, Math.min(work.screen.length - 1, to)); if (to === from) return;
    work.screen.splice(to, 0, ...work.screen.splice(from, 1)); at = to; draw(); $("canvas").children[at].focus();
  }
  function remove(i) { work.screen.splice(i, 1); at = Math.min(i, work.screen.length - 1); draw(); $("canvas").children[at]?.focus?.(); }
  function add(type) {
    const i = at < 0 ? work.screen.length : at + 1; work.screen.splice(i, 0, newPart(type)); at = i; draw();
    $("canvas").children[at].scrollIntoView({ block: "nearest" }); const first = $("props").querySelector("input, textarea"); first?.focus(); first?.select();
  }

  // ---------- the settings beside it ----------
  function settings() {
    const box = $("props"), p = work.screen[at], out = [];
    const field = (label, key, type = "text", more = {}) => {
      const i = el(type === "lines" || type === "area" ? "textarea" : "input");
      if (type === "lines") { i.value = p[key].join("\n"); i.oninput = () => { p[key] = i.value.split("\n").map((x) => x.trim()).filter(Boolean); redraw(); }; }
      else if (type === "number") { i.type = type; i.value = p[key]; i.oninput = () => { if (i.value !== "") { p[key] = Math.round(Math.min(more.max ?? 1e6, Math.max(more.min ?? 0, +i.value))); redraw(); } }; }
      else { if (type === "text") i.type = type; i.value = p[key]; i.oninput = () => { p[key] = i.value; redraw(); }; }
      Object.assign(i, more); out.push(el("label", { className: "f" }, label, i));
    };
    const check = (label, on, set) => { const i = el("input", { type: "checkbox", checked: on }); i.onchange = () => set(i.checked); out.push(el("label", { className: "c" }, i, label)); };
    const flag = (label, key) => check(label, p[key], (v) => { p[key] = v; redraw(); });
    if (!p) {
      out.push(el("h3", { textContent: "The whole screen" }));
      check("Done needs at least one answer", work.needAnswer, (v) => { work.needAnswer = v; });
      check("Show an \"It hurts, stop\" button", work.pain, (v) => { work.pain = v; });
      out.push(el("p", { className: "quiet", textContent: "Click a part to change it. Drag it to move it. The Done button is always there." }));
      return box.replaceChildren(...out);
    }
    const t = p.type; out.push(el("h3", { textContent: PARTS[t].name }));
    field(t === "text" ? "Text" : "Label", "label", t === "text" ? "area" : "text");
    if (t === "number") field("Unit (optional)", "unit", "text", { placeholder: "pages, kg, reps" });
    if (t === "scale") { field("0 means", "low"); field("10 means", "high"); field("Say \"go lighter\" above (0 = never)", "warn", "number", { min: 0, max: 10 }); }
    if (t === "checklist") field("Items, one per line", "items", "lines");
    if (t === "timer") {
      const s = el("select"); s.append(new Option("Count down", "down"), new Option("Count up until stopped", "up")); s.value = p.minutes ? "down" : "up";
      s.onchange = () => { p.minutes = s.value === "up" ? 0 : 20; redraw(); settings(); }; out.push(el("label", { className: "f" }, "Direction", s));
      if (p.minutes) field("Minutes", "minutes", "number", { min: 1, max: 240 });
    }
    if (t === "holds") {
      field("Holds", "rounds", "number", { min: 1, max: 60 }); field("Seconds per hold", "holdSeconds", "number", { min: 1, max: 300 }); field("Seconds of rest", "restSeconds", "number", { min: 1, max: 600 });
      check("Right hand, then left hand", p.bothHands, (v) => { p.bothHands = v; redraw(); settings(); }); if (p.bothHands) field("Seconds between the hands", "switchSeconds", "number", { min: 1, max: 600 });
    }
    if (t === "short" || t === "number") flag("Start with last time's answer", "fill");
    if (t !== "text") flag(PARTS[t].clock ? "Must be finished before Done" : t === "checklist" ? "Everything must be ticked before Done" : "Must be answered before Done", "required");
    const width = el("div", { className: "two" }); width.setAttribute("role", "group"); width.setAttribute("aria-label", "Width");
    for (const [name, wide] of [["Half width", false], ["Full width", true]]) { const b = button(name, () => { p.wide = wide; redraw(); settings(); }); b.setAttribute("aria-pressed", p.wide === wide); width.append(b); }
    out.push(width, el("div", { className: "two" }, button("Move earlier", () => move(at, at - 1), { disabled: at === 0 }), button("Move later", () => move(at, at + 1), { disabled: at === work.screen.length - 1 })), button("Remove this part", () => remove(at)));
    box.replaceChildren(...out);
  }

  // ---------- dragging ----------
  let drag = null;
  const cards = () => [...$("canvas").querySelectorAll(".card")], unmark = () => cards().forEach((c) => c.classList.remove("before", "after", "side"));
  /** The nearest other card, and which side of it. */
  function target(x, y) {
    let best = null, near = Infinity;
    for (const c of cards()) {
      if (c === drag.card) continue;
      const r = drag.rects.get(c), dy = y + $("canvas").scrollTop - drag.scroll, dx = Math.max(r.left - x, 0, x - r.right), d = Math.hypot(dx, Math.max(r.top - dy, 0, dy - r.bottom));
      if (d < near) { near = d; const side = !work.screen[c.dataset.i].wide; best = { c, i: +c.dataset.i, side, after: side ? x > (r.left + r.right) / 2 : dy > (r.top + r.bottom) / 2 }; }
    }
    return best;
  }
  function init() {
    $("tools").append(...Object.entries(PARTS).map(([type, p]) => button(p.name, () => add(type))));
    $("ready").append(new Option("Start over from…", ""), ...Object.keys(READY).map((n) => new Option(n)));
    $("ready").onchange = () => { const r = READY[$("ready").value]; if (r) { Object.assign(work, { needAnswer: false }, r()); at = -1; draw(); } $("ready").value = ""; };
    const canvas = $("canvas");
    canvas.onpointerdown = (e) => {
      if (e.button) return; const c = e.target.closest(".card");
      if (!c) { select(-1); return; }
      select(+c.dataset.i); drag = { card: c, x: e.clientX, y: e.clientY, on: false }; canvas.setPointerCapture(e.pointerId);
    };
    canvas.onpointermove = (e) => {
      if (!drag) return; const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
      if (!drag.on) { if (Math.hypot(dx, dy) < 6) return; drag.on = true; drag.scroll = canvas.scrollTop; drag.rects = new Map(cards().map((c) => [c, c.getBoundingClientRect()])); drag.card.classList.add("dragging"); }
      drag.card.style.transform = `translate(${dx}px, ${dy}px)`; unmark(); drag.to = target(e.clientX, e.clientY);
      if (drag.to) drag.to.c.classList.add(drag.to.after ? "after" : "before", ...(drag.to.side ? ["side"] : []));
    };
    const drop = (keep) => {
      if (!drag) return; const d = drag, from = +d.card.dataset.i; drag = null; unmark(); d.card.classList.remove("dragging"); d.card.style.transform = "";
      if (keep && d.on && d.to) { const to = d.to.i + (d.to.after ? 1 : 0); move(from, to > from ? to - 1 : to); }
    };
    canvas.onpointerup = () => drop(true); canvas.onpointercancel = () => drop(false);
    $("builder").addEventListener("keydown", (e) => { if (e.key === "Escape") drag ? drop(false) : select(-1); });
    $("bcancel").onclick = close;
    $("buse").onclick = () => {
      const bad = work.screen.findIndex((p) => (!p.label.trim() && !PARTS[p.type].clock) || (p.type === "checklist" && !p.items.length));
      if (bad >= 0) { select(bad); $("bnote").textContent = work.screen[bad].label.trim() ? "Give this checklist at least one item." : work.screen[bad].type === "text" ? "Write the text, or remove this part." : "Give this part a label."; $("props").querySelector(work.screen[bad].label.trim() ? "textarea" : "input, textarea")?.focus(); return; }
      close(); use(work);
    };
  }
  return { open, init };
})();
