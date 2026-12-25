// Draws one part of a habit's screen. Used by the screen itself and, without any answers, by the builder.
const PARTS = {
  text: { name: "Text", make: { label: "Something to remember", wide: true } },
  short: { name: "Short answer", ask: true, make: { label: "Your question" } },
  number: { name: "Number", ask: true, make: { label: "How many?" } },
  long: { name: "Long text", ask: true, make: { label: "How did it go?", wide: true } },
  scale: { name: "Scale 0-10", ask: true, make: { label: "How hard was it?", low: "very easy", high: "very hard", wide: true } },
  checklist: { name: "Checklist", ask: true, make: { label: "What's done?", items: ["First thing", "Second thing"] } },
  timer: { name: "Timer", clock: true, make: { label: "Timer", minutes: 20, wide: true, required: true } },
  holds: { name: "Timed holds", clock: true, make: { label: "Holds", wide: true, required: true } },
};
const newPart = (type, own = {}) => ({ type, label: "", key: "", wide: false, required: false, fill: false, unit: "", low: "", high: "", warn: 0, items: [], minutes: 0, rounds: 5, holdSeconds: 30, restSeconds: 30, bothHands: false, switchSeconds: 10, ...structuredClone(PARTS[type].make), ...own });
const plural = (n, one) => `${n} ${one}${n === 1 ? "" : "s"}`;
const holdsMinutes = (p) => Math.ceil((p.rounds * (p.bothHands ? 2 * p.holdSeconds + p.switchSeconds : p.holdSeconds) + (p.rounds - 1) * p.restSeconds) / 60);

/**
 * @param last the previous answer, if any   @param changed called after every change   @param start called with the view when a timer is started
 * @returns { part, box, get, set, filled, focus }  get() is undefined while there is no answer
 */
function partView(p, { last, changed = () => {}, start = () => {} } = {}) {
  const el = (tag, cls = "", text = "") => { const e = document.createElement(tag); if (cls) e.className = cls; e.textContent = text; return e; };
  const box = el("div", `part ${p.type}${p.wide ? " wide" : ""}`), label = el("div", "label", p.label), hint = el("div", "hint");
  const view = { part: p, box, get: () => undefined, set() {}, filled: () => view.get() !== undefined, focus() {} };
  if (p.type === "text") { box.textContent = p.label; return view; }
  if (p.label) box.append(label);
  const group = (e) => { e.setAttribute("role", "group"); e.setAttribute("aria-label", p.label); return e; };

  if (p.type === "short" || p.type === "long" || p.type === "number") {
    const i = el(p.type === "long" ? "textarea" : "input"); i.setAttribute("aria-label", p.label);
    if (p.type !== "long") i.type = p.type === "number" ? "number" : "text";
    if (p.type === "number") { i.min = 0; i.step = "any"; const row = el("div", "num"); row.append(i, el("span", "", p.unit)); box.append(row); } else box.append(i);
    if (last !== undefined && p.type !== "long") { if (p.fill) i.value = last; hint.textContent = `Last time: ${last}`; }
    box.append(hint); i.oninput = changed; view.input = i;
    view.get = () => i.value.trim() === "" ? undefined : p.type === "number" ? +i.value : i.value.trim();
    view.set = (v) => { i.value = v; }; view.focus = () => i.focus();
  } else if (p.type === "scale") {
    const row = group(el("div", "scale")), ends = el("div", "ends"), warn = el("div", "warn"); let value; warn.setAttribute("role", "status");
    const pick = (n) => {
      value = n; [...row.children].forEach((b, k) => b.setAttribute("aria-pressed", k === n));
      warn.textContent = !p.warn ? "" : n > p.warn ? "Go lighter next time: that's more than it should be." : last !== undefined && n > last ? `Go lighter next time: more than last time (${last}).` : "";
    };
    row.append(...Array.from({ length: 11 }, (_, n) => { const b = el("button", "", n); b.type = "button"; b.setAttribute("aria-pressed", false); b.onclick = () => { pick(n); changed(); }; return b; }));
    ends.append(el("span", "", p.low), el("span", "", p.high)); if (last !== undefined) hint.textContent = `Last time: ${last}`;
    box.append(row, ...(p.low || p.high ? [ends] : []), hint, warn);
    view.get = () => value; view.set = pick; view.focus = () => row.firstChild.focus();
  } else if (p.type === "checklist") {
    const list = group(el("div")), boxes = p.items.map((t) => { const l = el("label", "tick"), i = el("input"); i.type = "checkbox"; i.value = t; i.onchange = changed; l.append(i, t); list.append(l); return i; });
    box.append(list);
    view.get = () => boxes.some((b) => b.checked) ? boxes.filter((b) => b.checked).map((b) => b.value).join("\n") : undefined;
    view.set = (v) => { const on = v.split("\n"); for (const b of boxes) b.checked = on.includes(b.value); };
    view.filled = () => boxes.every((b) => b.checked); view.focus = () => boxes[0]?.focus();
  } else {
    const row = el("div", "clock"), b = el("button", "", "Start"), big = el("b"), text = el("span"); let value, finished = false; b.type = "button"; b.onclick = () => start(view);
    if (p.type === "timer") { big.textContent = p.minutes ? `${p.minutes}:00` : "0:00"; text.textContent = p.minutes ? "Counts down in the corner of the screen" : "Counts up in the corner, until you stop it"; row.append(big); }
    else text.textContent = `${plural(p.rounds, "hold")} of ${plural(p.holdSeconds, "second")}${p.bothHands ? ` per hand: right, ${plural(p.switchSeconds, "second")}, left, ${plural(p.restSeconds, "second")} of rest` : `, ${plural(p.restSeconds, "second")} of rest between them`}. About ${plural(holdsMinutes(p), "minute")}, in the corner of the screen.`;
    row.append(text, b); box.append(row);
    view.get = () => value; view.filled = () => finished; view.focus = () => b.focus(); view.button = b;
    /** What was reached so far, e.g. rounds. */
    view.reached = (v) => { value = v; };
    view.set = (v) => { value = v; finished = true; big.textContent = "Done"; text.textContent = p.type === "timer" ? plural(v, "minute") : plural(v, "hold"); if (p.type === "holds") row.prepend(big); b.textContent = "Start again"; };
  }
  return view;
}
