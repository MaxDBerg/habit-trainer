// The emergency exit, shared by every window that can lock: always there, just not effortless.
const PHRASE = "I need to stop now";
/** @param mode () => "gentle" | "normal" | "strict"   @param back what to do when staying */
function setupLeave(mode, back) {
  let wait = 0;
  $("exit").onclick = () => {
    const strict = mode() === "strict";
    $("leave").hidden = false; $("phrase").hidden = !strict; $("phrase").value = ""; $("go").disabled = true; clearInterval(wait);
    if (strict) { $("why").textContent = `To leave, type: ${PHRASE}`; $("phrase").focus(); return; }
    let n = 5; const tick = () => { $("why").textContent = n ? `You can leave in ${n} seconds.` : "The next break comes at its normal time."; if (!n) { $("go").disabled = false; clearInterval(wait); } n--; };
    tick(); wait = setInterval(tick, 1000); $("stay").focus();
  };
  $("phrase").oninput = () => { $("go").disabled = $("phrase").value.trim().toLowerCase() !== PHRASE.toLowerCase(); };
  $("stay").onclick = () => { $("leave").hidden = true; clearInterval(wait); back(); };
  $("leave").querySelector("form").onsubmit = (e) => { e.preventDefault(); if (!$("go").disabled) send({ type: "exit" }); };
}
