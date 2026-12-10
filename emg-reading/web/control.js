// Control tab: the gesture model with the control layer (control.py) on its output. The server steps the
// controller inside the model's loop and sends its state with the rest; the page draws it and posts setting changes.
// Settings are split in basic and advanced (only the ones the mode uses), the mapping (rules mode's rule list) has
// its own page. Profiles (settings and haptics) and mappings are saved apart; picking either applies it, edits
// apply live until saved.

const ALL_MODES = ["lock", "blend", "trigger", "rules"];
const CONTROL_PARAMS = [
  { key: "mode", basic: true, label: "Mode", options: ["rules", "trigger", "lock", "blend"], help: "" },
  { key: "pulse_level", basic: true, modes: ["trigger", "rules"], label: "Clench level", min: 0.02, max: 0.8, step: 0.01, help: "effort that counts as a clench" },
  { key: "gap_s", modes: ["trigger", "rules"], label: "Clench pause s", min: 0.2, max: 2, step: 0.05, help: "pause after the last short clench that ends the count" },
  { key: "rules_gap_s", modes: ["rules"], label: "Flick pause s", min: 0.2, max: 2, step: 0.05, help: "how long a trigger can stay off between flicks of one repeat; a repeat at the highest count fires straight away, lower counts wait this long" },
  { key: "long_s", modes: ["trigger"], label: "Long clench s", min: 0.2, max: 2, step: 0.05, help: "a clench held this long is fist, shorter ones are counted" },
  { key: "release_with", modes: ["trigger"], label: "Release with", options: ["point", "open"], help: "two flicks of this gesture go back to picking a grip. point keeps the open hand for opening only" },
  { key: "pinch_clenches", modes: ["trigger"], label: "Pinch clenches", min: 1, max: 2, step: 1, help: "clenches for pinch, tripod and key are this, +1 and +2. 2 means a single clench picks nothing, most false picks were single clenches" },
  { key: "double_s", modes: ["trigger"], label: "Double flick s", min: 0.3, max: 2, step: 0.05, help: "two flicks within this time go back to picking a grip" },
  { key: "still_gate", modes: ["lock", "blend", "trigger", "rules"], label: "Arm still only", help: "no grip is picked, switched or released while the arm moves (accelerometer or gyro, limits from the model's session); closing and opening still follow effort. Cut false picks during arm activity by about 2.5x in the replay" },
  { key: "smooth_s", modes: ["blend"], label: "Smoothing s", min: 0, max: 1.5, step: 0.05, help: "how long the grip probabilities are averaged over, longer is steadier but slower to change shape" },
  { key: "rules_smooth_s", modes: ["rules"], label: "Smoothing s", min: 0, max: 0.5, step: 0.05, help: "how long the class probabilities are averaged over before the rules read them; 0.05 halved false locks and releases in the replay, longer also swallows quick flicks" },
  { key: "lock_s", modes: ["blend"], label: "Lock after s", min: 0, max: 2, step: 0.05, help: "one grip above the threshold this long locks the shape, 0 never locks" },
  { key: "threshold", label: "Threshold", min: 0, max: 0.99, step: 0.01, help: "probability at which a class counts (a vote, or a rule's class being on)" },
  { key: "vote_n", modes: ["lock", "trigger"], label: "Votes", min: 1, max: 15, step: 1, help: "steps in a row (50 ms each) the same grip has to win to start" },
  { key: "start_level", modes: ["lock", "blend"], label: "Start level", min: 0.01, max: 0.6, step: 0.01, help: "effort that counts as a rise from rest" },
  { key: "onset_s", modes: ["lock"], label: "Onset s", min: 0.1, max: 5, step: 0.05, help: "time after crossing the start level in which a grip can still be picked" },
  { key: "closure_mode", modes: ["lock"], label: "Closure", options: ["position", "speed"], help: "position: effort sets how far the hand is closed. speed: effort above the hold level closes, below opens" },
  { key: "gain", label: "Gain", min: 0, max: 10, step: 0.1, help: "closure per unit of effort (position) or per second (speed, trigger, rules)" },
  { key: "hold_level", modes: ["lock", "trigger", "rules"], label: "Hold level", min: 0, max: 0.6, step: 0.01, help: "effort above this closes, below it the hand holds (speed closure, trigger, rules)" },
  { key: "hold_on_relax", modes: ["lock", "blend"], label: "Hold on relax", help: "relaxing keeps the hand where it is instead of opening it" },
  { key: "release_mode", modes: ["lock", "blend"], label: "Release", options: ["rest_or_class", "either", "open_class", "rest"], help: "rest_or_class: rest or the open hand wins, or effort stays low. open_class: the open hand gesture. rest: effort stays low. either: open hand or low effort" },
  { key: "release_n", modes: ["lock", "blend"], label: "Release votes", min: 1, max: 10, step: 1, help: "steps in a row the open hand (or rest, in rest_or_class) has to win to release" },
  { key: "release_level", modes: ["lock", "blend"], label: "Release level", min: 0, max: 0.5, step: 0.01, help: "effort below which the hand counts as at rest" },
  { key: "release_s", modes: ["lock", "blend"], label: "Release s", min: 0, max: 3, step: 0.05, help: "time below the release level before the grip lets go" },
  { key: "max_distance", lda: true, label: "Max distance", min: 0, max: 15, step: 0.5, help: "LDA models only: windows farther than this from the grip they won count as rest, lower is stricter. 6 tested, 0 turns it off" },
  { key: "spring_w", label: "Spring", min: 0, max: 30, step: 0.5, help: "how fast the hand follows its target, 0 jumps straight there" },
];
// The mode's help line only describes the chosen mode
const MODE_HELP = {
  rules: "the mapping picks the pose; then squeezing closes, open opens, relaxing holds",
  trigger: "the fixed version of rules: long clench fist, 1 short pinch, 2 tripod, 3 key, point from the model, two point flicks go back",
  lock: "votes pick a grip while effort rises from rest, then it locks until a release",
  blend: "the hand closes with effort straight away towards a mix of the likely grips, the shape settles as the model firms up",
};
// The haptics that run with it (haptics.py), each setting only shown for the haptics mode that uses it
const HAPTIC_PARAMS = [
  { key: "haptic_floor", label: "Lowest duty", min: 0, max: 90, step: 1, help: "duty the outputs start at above 0, so a light touch is felt. Coin motors don't turn under about 30 to 40 %, set it to the lowest duty you feel" },
  { key: "haptic_strength", label: "Pattern strength", min: 10, max: 100, step: 5, help: "duty of the selection patterns" },
  { key: "haptic_full_force", label: "Full force N", min: 2, max: 100, step: 1, help: "force of the hand in 3D contact on what it touches that runs the motors at full duty" },
];
// Each surface's pulse rate (haptics.SURFACE_DEFAULTS), the help only under the first
const SURFACE_PARAMS = [
  { key: "hz", label: "Pulses Hz", min: 0.5, max: 8, step: 0.5, help: "pulses per second, on at the force's duty and off in between: fast for slippery, slow for rough" },
];

function showSurfaces() {
  showContactSurface();
}
// A rule's haptic as settings (haptics.haptic_settings). The smart settings (times, length, speed) set the ms, the
// advanced ones show them; times play in steps of config.haptic_codes.step_ms
const HAPTIC_NAMES = { buzz: "buzz", fade: "fading buzz", sweep: "sweep", none: "none", default: "default" };
const codeHaptic = (code) => ({ pattern: "buzz", strength: 100,
  pulses: [...code].map((c) => [c === "L" ? config.haptic_codes.long_ms : config.haptic_codes.short_ms, config.haptic_codes.gap_ms]) });

// What an action played before rules had their own pattern, as haptics.rule_haptic: new rules start with it
function ruleHaptic(action) {
  const c = config.haptic_codes;
  if (action === "lock" || action === "unlock") return { pattern: "default" };
  if (action === "release") return { ...c.fade };
  if (["open", "close", "wider", "narrower"].includes(action)) return { pattern: "none" };
  return codeHaptic(c.grips[action] || c.other);
}

// short or long when every pulse is that preset with the usual gap, custom otherwise
function buzzLength(h) {
  const c = config.haptic_codes;
  for (const [name, ms] of [["short", c.short_ms], ["long", c.long_ms]]) {
    if (h.pulses.every(([on, off]) => on === ms && off === c.gap_ms)) return name;
  }
  return "custom";
}
const fadeLength = (h) => (h.ms === config.haptic_codes.fade.ms ? "long" : h.ms === config.haptic_codes.fade.ms / 2 ? "short" : "custom");
const sweepSpeed = (h) => (h.step_ms === config.haptic_codes.sweep.step_ms ? "fast" : h.step_ms === 2 * config.haptic_codes.sweep.step_ms ? "slow" : "custom");

function hapticLabel(h) {
  if (h.pattern === "buzz") {
    const len = buzzLength(h);
    if (len !== "custom") return `${h.pulses.length} ${len}`;
    const c = config.haptic_codes;
    const codes = h.pulses.map(([on, off]) => (off !== c.gap_ms ? null : on === c.long_ms ? "long" : on === c.short_ms ? "short" : null));
    return codes.every(Boolean) ? codes.join(", ") : `${h.pulses.length} custom`;
  }
  if (h.pattern === "fade") return `fade ${h.ms} ms`;
  if (h.pattern === "sweep") return `sweep ${h.direction}${h.rounds > 1 ? ` x${h.rounds}` : ""}`;
  return h.pattern;
}

// The settings row under a rule: pattern, its smart settings and strength, Advanced for the ms
function hapticEditor(h) {
  const num = (k, v, min, max, step, label, p = "") => `<label>${label} <input type="number" data-h="${k}" ${p} min="${min}" max="${max}" step="${step}" value="${v}"></label>`;
  const sel = (k, v, opts, label) => `<label>${label} <select data-h="${k}">${Object.entries(opts)
    .map(([o, t]) => `<option value="${o}" ${o === String(v) ? "selected" : ""}>${t}</option>`).join("")}</select></label>`;
  const lengths = (v) => ({ short: "short", long: "long", ...(v === "custom" ? { custom: "custom" } : {}) });
  const step = config.haptic_codes.step_ms;
  let smart = sel("pattern", h.pattern, HAPTIC_NAMES, "Pattern"), adv = "";
  if (h.pattern === "buzz") {
    smart += num("times", h.pulses.length, 1, 8, 1, "Times") + sel("length", buzzLength(h), lengths(buzzLength(h)), "Length");
    adv = h.pulses.map(([on, off], i) => num("on", on, step, 2000, step, `Pulse ${i + 1} on ms`, `data-p="${i}"`)
      + num("off", off, 0, 2000, step, "off ms", `data-p="${i}"`)).join("");
  } else if (h.pattern === "fade") {
    smart += sel("length", fadeLength(h), lengths(fadeLength(h)), "Length");
    adv = num("ms", h.ms, 2 * step, 3000, step, "Length ms") + num("end", h.end, 0, 100, 5, "Ends at % of start");
  } else if (h.pattern === "sweep") {
    const speed = sweepSpeed(h);
    smart += sel("direction", h.direction, { round: "round", back: "back" }, "Direction")
      + sel("speed", speed, { fast: "fast", slow: "slow", ...(speed === "custom" ? { custom: "custom" } : {}) }, "Speed")
      + num("rounds", h.rounds, 1, 5, 1, "Rounds");
    adv = num("step_ms", h.step_ms, step, 500, step, "Ms per motor");
  }
  if (adv) smart += num("strength", h.strength, 10, 100, 5, "Strength %");
  const note = h.pattern === "default" ? `<small>The event's own pattern: picks play the grip's code, lock sweeps round the band and unlock sweeps back.</small>`
    : h.pattern === "none" ? "<small>Nothing plays when this rule fires.</small>" : "";
  // One line: the pattern, its settings, Advanced and Play; the exact times go on a second line when Advanced is on
  return `<div class="haptic-edit"><div class="haptic-line">${smart}
    ${adv ? `<label class="check" title="exact times, in ${step} ms steps"><input type="checkbox" data-h="advanced" ${ctl.hapticAdvanced ? "checked" : ""}> Advanced</label>` : ""}
    ${h.pattern !== "none" ? `<button data-h="play">Play</button>` : ""}</div>${note}
    ${adv && ctl.hapticAdvanced ? `<div class="haptic-line">${adv}</div>` : ""}</div>`;
}

const clampNum = (v, min, max) => Math.min(max, Math.max(min, Number(v) || min));

// One change in the settings row: the smart settings rewrite the ms, the advanced ones set them directly
function editHaptic(h, key, value, p) {
  const c = config.haptic_codes;
  if (key === "pattern") return value === "buzz" ? codeHaptic("S") : value === "fade" ? { ...c.fade } : value === "sweep" ? { ...c.sweep } : { pattern: value };
  h = { ...h, pulses: h.pulses && h.pulses.map((x) => [...x]) };
  if (key === "times") {
    const n = clampNum(Math.round(value), 1, 8);
    h.pulses = Array.from({ length: n }, (_, i) => [...(h.pulses[i] || h.pulses.at(-1))]);
  } else if (key === "length" && h.pattern === "buzz" && value !== "custom") {
    h.pulses = h.pulses.map(() => [value === "long" ? c.long_ms : c.short_ms, c.gap_ms]);
  } else if (key === "length" && value !== "custom") {
    h.ms = value === "long" ? c.fade.ms : c.fade.ms / 2;
  } else if (key === "speed" && value !== "custom") {
    h.step_ms = value === "slow" ? 2 * c.sweep.step_ms : c.sweep.step_ms;
  } else if (key === "on" || key === "off") {
    h.pulses[p][key === "on" ? 0 : 1] = clampNum(Math.round(value / c.step_ms) * c.step_ms, key === "on" ? c.step_ms : 0, 2000);
  } else if (key === "direction") {
    h.direction = value;
  } else if (key in { strength: 1, rounds: 1, ms: 1, end: 1, step_ms: 1 }) {
    const [min, max] = { strength: [10, 100], rounds: [1, 5], ms: [2 * c.step_ms, 3000], end: [0, 100], step_ms: [c.step_ms, 500] }[key];
    h[key] = clampNum(key === "rounds" || key === "strength" || key === "end" ? Math.round(value) : Math.round(value / c.step_ms) * c.step_ms, min, max);
  }
  return h;
}
const BASIC_PARAMS = CONTROL_PARAMS.filter((d) => d.basic);
const ADVANCED_PARAMS = CONTROL_PARAMS.filter((d) => !d.basic);
const TRACE_STEPS = 200;
const ctlView = { yaw: 25, pitch: -20 };
const ctl = { params: null, rules: null, mappingName: "", profile: null, changed: false, mapping: null, mappingChanged: false, models: [], presets: {}, mappings: {}, trace: [], lastStep: null, starts: 0, releases: 0 };

function showControlParams() {
  showParams(BASIC_PARAMS, "ctl-", ctl.params);
  showParams(ADVANCED_PARAMS, "ctl-", ctl.params);
  showParams(HAPTIC_PARAMS, "ctl-", ctl.params);
  showSurfaces();
  showParamsForMode();
}

// Only the settings the mode uses, and max distance only for LDA models (networks have no distance)
function showParamsForMode() {
  const network = $("ctl-model").value.endsWith(".pt");
  for (const d of CONTROL_PARAMS) {
    const visible = (d.modes || ALL_MODES).includes(ctl.params.mode) && !(d.lda && network);
    $(`ctl-${d.key}`).closest(".param").hidden = !visible;
  }
  $("ctl-mode").closest(".param").querySelector("small").textContent = MODE_HELP[ctl.params.mode] || "";
}

function editedParams() {
  ctl.changed = true;
  showProfileState();
  sendControlParams();
}

function sendControlParams() {
  showParamsForMode();
  postShowing("/api/control/params", ctl.params, "ctl-error");
}

function selectedModel() {
  return ctl.models.find((m) => m.name === $("ctl-model").value);
}

const filterValue = (name) => document.querySelector(`input[name=${name}]:checked`).value;

// Saved profiles, all of them or only those built on the chosen model. Before one is picked the settings in use
// are nobody's
function fillProfiles() {
  const model = $("ctl-model").value;
  const names = Object.keys(ctl.presets).filter((n) => n === "default" || n === ctl.profile
    || filterValue("ctl-profile-filter") === "all" || ctl.presets[n].model === model);
  $("ctl-preset").innerHTML = (ctl.profile ? "" : "<option value=''>settings in use, not saved</option>")
    + names.map((n) => `<option>${n}</option>`).join("");
  $("ctl-preset").value = ctl.profile || "";
}

// Every saved mapping; before one is picked the rules in use are the model's default or unsaved edits
function fillMappings() {
  const unsaved = ctl.mappingName === "default" ? "default for this model" : "rules in use, not saved";
  $("ctl-mapping-select").innerHTML = (ctl.mapping ? "" : `<option value=''>${unsaved}</option>`)
    + Object.keys(ctl.mappings).map((n) => `<option>${n}</option>`).join("");
  $("ctl-mapping-select").value = ctl.mapping || "";
}

async function loadControlLists() {
  const [lda, networks, presets, mappings] = await Promise.all(["/api/models", "/api/networks", "/api/control/presets", "/api/control/mappings"]
    .map((u) => fetch(u).then((x) => x.json())));
  // Calibrated networks take their effort levels from the session they were calibrated on. Sign networks also run
  // uncalibrated, with the levels of their newest training session
  ctl.models = [...lda, ...networks.filter((n) => n.calibrated_on || n.kind === "signs")];
  fillModels($("ctl-model"), ctl.models);
  const running = state?.tools?.predictor?.running && state.tools.predictor.control && state.tools.predictor.model;
  if (running && ctl.models.some((m) => m.name === running)) $("ctl-model").value = running;
  ctl.presets = presets;
  ctl.mappings = mappings;
  fillProfiles();
  fillMappings();
  if (ctl.params) showParamsForMode();
  if ($("ctl-model").value !== protocolModel) {
    protocolModel = $("ctl-model").value;
    $("ctl-protocol").value = modelProtocol(selectedModel());
  }
  drawRules();
  followModelDefault();
}

let protocolModel = null;
$("ctl-protocol").addEventListener("change", drawRules);

// A mapping nobody has touched (the default, never edited, loaded or saved) follows the chosen model's default, so a
// sign model doesn't start with rules on classes it doesn't have
let defaultModel = null;
async function followModelDefault() {
  const model = $("ctl-model").value;
  if (!ctl.rules || !model || model === defaultModel || ctl.mapping) return;
  if (ctl.mappingName && ctl.mappingName !== "default") return;
  const generic = await post("/api/control/default_rules", config.gesture_set);
  const wasDefault = ctl.mappingName === "default" || JSON.stringify(ctl.rules) === JSON.stringify(generic);
  if (!wasDefault) return;
  defaultModel = model;
  const rules = await post("/api/control/default_rules", selectedModel()?.classes || config.gesture_set);
  await setRules(rules, "default");
}

$("ctl-model").addEventListener("change", loadControlLists);
document.querySelectorAll("input[name=ctl-profile-filter]").forEach((r) => r.addEventListener("change", fillProfiles));

// The server forgets the rules and settings when the app restarts while this page stays open, so starting sends
// what the page shows
async function sendControlSetup() {
  if (!ctl.rules || !ctl.params) return true;
  return (await sendRules()) && !!(await postShowing("/api/control/params", ctl.params, "ctl-error"));
}

$("ctl-start").addEventListener("click", async () => {
  $("ctl-haptics").textContent = "";
  if (!(await sendControlSetup())) return;
  const r = await postShowing("/api/control/start", { name: $("ctl-model").value, ...linkBody() }, "ctl-error");
  if (r) $("ctl-haptics").textContent = r.haptics || "";
});
$("ctl-stop").addEventListener("click", () => post("/api/model/stop").catch(() => {}));

// Simulate: the page plays the model, so every mode can be tried without the band
const SIM_PARAMS = [
  { key: "effort", label: "Effort", min: 0, max: 1, step: 0.01, help: "what the band would give, 0 at the rest level, 1 at the max level" },
  { key: "sure", label: "Sure", min: 0, max: 1, step: 0.01, help: "probability of the picked class, the others share the rest; under the threshold it counts as unsure" },
  { key: "moving", label: "Arm moving", help: "what the accelerometer would say, for Arm still only" },
];
ctl.sim = { label: null, sure: 1, effort: 0, moving: false };
ctl.clench = false;
buildParams($("ctl-sim-params"), SIM_PARAMS, "ctl-sim-", () => ctl.sim, () => { showSimParams(); sendSim(); });
// The 3D contact page has the effort, the pressure on what the hand holds
const CONTACT_SIM_PARAMS = SIM_PARAMS.slice(0, 1);
buildParams($("ctl-contact-sim-params"), CONTACT_SIM_PARAMS, "ctl-csim-", () => ctl.sim, () => { showSimParams(); sendSim(); });
showSimParams();

function showSimParams() {
  showParams(SIM_PARAMS, "ctl-sim-", ctl.sim);
  showParams(CONTACT_SIM_PARAMS, "ctl-csim-", ctl.sim);
}

function sendSim() {
  post("/api/control/sim", { ...ctl.sim, effort: ctl.clench ? 1 : ctl.sim.effort }).catch((err) => { $("ctl-error").textContent = err.message; });
}

function simulating() {
  const p = state?.tools?.predictor;
  return !!(p?.running && p.simulated);
}

function pickSim(label) {
  ctl.sim.label = label;
  sendSim();
}

async function simulate(errorId, noteId) {
  $(noteId).textContent = "";
  if (!(await sendControlSetup())) return;
  const classes = selectedModel()?.classes || config.gesture_set;
  const r = await postShowing("/api/control/simulate", { classes, ...linkBody() }, errorId);
  if (r) {
    $(noteId).textContent = r.haptics || "";
    ctl.sim.label = null;
    sendSim();
  }
}
$("ctl-simulate").addEventListener("click", () => simulate("ctl-error", "ctl-haptics"));
$("ctl-contact-simulate").addEventListener("click", () => simulate("ctl-contact-error", "ctl-contact-run"));
$("ctl-contact-stop").addEventListener("click", () => post("/api/model/stop").catch(() => {}));

$("ctl-sim-classes").addEventListener("click", (e) => {
  const button = e.target.closest("button[data-class]");
  if (button) pickSim(button.dataset.class || null);
});

document.addEventListener("keydown", (e) => {
  if (currentTab !== "control" || !simulating() || e.target.closest("input, select, textarea")) return;
  if (e.key === " ") {
    e.preventDefault();
    if (!ctl.clench) { ctl.clench = true; sendSim(); }
  } else if (e.key === "r" || e.key === "f") {
    ctl.sim.effort = Math.round(Math.min(1, Math.max(0, ctl.sim.effort + (e.key === "r" ? 0.1 : -0.1))) * 10) / 10;
    showSimParams();
    sendSim();
  } else if (/^[0-9]$/.test(e.key)) {
    const button = $("ctl-sim-classes").querySelectorAll("button")[Number(e.key)];
    if (button) pickSim(button.dataset.class || null);
  }
});
document.addEventListener("keyup", (e) => {
  if (e.key === " " && ctl.clench) { ctl.clench = false; sendSim(); }
});

function drawSim(p) {
  const on = !!(p.running && p.simulated);
  $("ctl-sim").hidden = !on;
  $("ctl-contact-sim-params").hidden = !on;
  $("ctl-contact-simulate").disabled = !!p.running;
  $("ctl-contact-stop").disabled = !p.running;
  if (!on) return;
  const classes = p.classes.filter((c) => c !== "rest");
  const key = classes.join(",");
  if (ctl.simClasses !== key) {
    ctl.simClasses = key;
    $("ctl-sim-classes").innerHTML = [`<button data-class="">0 rest</button>`]
      .concat(classes.map((c, i) => `<button data-class="${c}">${i < 9 ? `${i + 1} ` : ""}${nice(c)}</button>`)).join("");
  }
  for (const b of $("ctl-sim-classes").querySelectorAll("button")) b.classList.toggle("active", (b.dataset.class || null) === ctl.sim.label);
}
$("ctl-reset").addEventListener("click", () => post("/api/control/reset").catch(() => {}));

// Marks for the run's log while testing on the arm: wrong (the hand did something not meant), missed (nothing happened)
function markRun(kind) {
  postShowing("/api/control/mark", { kind }, "ctl-error");
  flashOnChange($(`ctl-mark-${kind}`), String(Date.now()));
}
$("ctl-mark-wrong").addEventListener("click", () => markRun("wrong"));

// Cued test: pick each pose the relaxed list picks, hold it, release, stay relaxed. Timed on the control layer's
// state as it arrives, so a cue is done when the hand shows it
const CUE_HOLD_S = 2, CUE_RELAX_S = 4;
let cue = null;

function cuePoses() {
  const poses = [];
  for (const r of ctl.rules?.relaxed || []) if (!ACTIONS[r.action] && !poses.some((p) => p.pose === r.action)) poses.push({ pose: r.action, trigger: r.trigger, how: r.how, value: r.value });
  return poses;
}

function startCues() {
  const poses = cuePoses();
  if (!poses.length) {
    $("ctl-error").textContent = "the mapping picks no pose while relaxed, nothing to ask for";
    return;
  }
  const rounds = Math.min(10, Math.max(1, Number($("ctl-cue-rounds").value) || 1));
  const plan = [];
  for (let r = 0; r < rounds; r++) plan.push(...[...poses].sort(() => Math.random() - 0.5));
  cue = { plan, at: -1, phase: null, until: 0, began: 0, starts: null, results: poses.map((p) => ({ ...p, tries: 0, hits: 0, times: [], wrong: 0, drops: 0, released: 0, releaseTimes: [] })),
    falsePicks: 0, relaxS: 0 };
  $("ctl-cue-result").hidden = true;
  nextCue();
}

// The headset's board shows the same title and line while the test runs
function cuePhase(phase, seconds, title, sub) {
  cue.phase = phase;
  cue.began = performance.now();
  cue.until = cue.began + seconds * 1000;
  $("ctl-cue").innerHTML = `${title}<small>${sub}</small>`;
  flashOnChange($("ctl-cue"), `${cue.at} ${phase}`);
  post("/api/control/cue", { cue: `${phase} ${cue.plan[cue.at]?.pose ?? ""}`.trim(), title, sub }).catch(() => {});
}

function nextCue() {
  cue.at++;
  if (cue.at >= cue.plan.length) return endCues(true);
  const p = cue.plan[cue.at];
  cue.result = cue.results.find((r) => r.pose === p.pose);
  cue.result.tries++;
  const how = p.how === "held" ? "held" : p.value === 1 ? "once" : `${p.value} times`;
  cuePhase("pick", Number($("ctl-cue-s").value) || 6, actionLabel(p.pose), `${cue.at + 1} of ${cue.plan.length}: ${className(p.trigger)}, ${how}`);
}

function cueRelease() {
  cuePhase("release", Number($("ctl-cue-s").value) || 6, "release", "back to relaxed");
}

function cueRelax() {
  cuePhase("relax", CUE_RELAX_S, "relax", "nothing should be picked, the arm may move");
}

function endCues(finished) {
  if (!cue) return;
  const rows = cue.results.map((r) => ({ pose: r.pose, tries: r.tries, hits: r.hits, median_s: median(r.times), wrong: r.wrong,
    dropped: r.drops, released: r.released, release_s: median(r.releaseTimes) }));
  const result = { finished, poses: rows, false_picks: cue.falsePicks, relaxed_s: Math.round(cue.relaxS) };
  post("/api/control/cue", { cue: "end", result }).catch(() => {});
  const fmt = (v) => (v == null ? "-" : v.toFixed(1));
  $("ctl-cue-result").innerHTML = "<tr><th>Pose</th><th>Picked</th><th>Pick s</th><th>Wrong</th><th>Dropped</th><th>Released</th><th>Release s</th></tr>"
    + rows.map((r) => `<tr><td>${actionLabel(r.pose)}</td><td>${r.hits} / ${r.tries}</td><td>${fmt(r.median_s)}</td><td>${r.wrong}</td>
      <td>${r.dropped}</td><td>${r.released} / ${r.hits}</td><td>${fmt(r.release_s)}</td></tr>`).join("")
    + `<tr><td colspan="7">${cue.falsePicks} false pick${cue.falsePicks === 1 ? "" : "s"} in ${Math.round(cue.relaxS)} s relaxed${finished ? "" : ", stopped early"}</td></tr>`;
  $("ctl-cue-result").hidden = false;
  $("ctl-cue").innerHTML = finished ? "done<small>scores below, also in the run's log</small>" : "";
  cue = null;
}

function median(xs) {
  if (!xs.length) return null;
  const s = [...xs].sort((a, b) => a - b);
  return s.length % 2 ? s[(s.length - 1) / 2] : (s[s.length / 2 - 1] + s[s.length / 2]) / 2;
}

function cueTick(c, running) {
  $("ctl-cue-start").disabled = !running || !!cue;
  $("ctl-cue-stop").disabled = !cue;
  $("ctl-cue-progress").hidden = !cue;
  if (!cue) return;
  if (!running) return endCues(false);
  const now = performance.now();
  const started = cue.starts != null && c.starts > cue.starts;
  cue.starts = c.starts;
  const r = cue.result, s = (now - cue.began) / 1000;
  $("ctl-cue-bar").style.width = `${100 * Math.min(1, (now - cue.began) / (cue.until - cue.began))}%`;
  const active = c.state === "active";
  if (cue.phase === "pick") {
    if (active && c.grip === r.pose) {
      r.hits++;
      r.times.push(Math.round(s * 100) / 100);
      return cuePhase("hold", CUE_HOLD_S, `hold ${actionLabel(r.pose)}`, "keep it");
    }
    if (started) r.wrong++;
    if (now > cue.until) return active ? cueRelease() : cueRelax();
  } else if (cue.phase === "hold") {
    if (!active) {
      r.drops++;
      return cueRelax();
    }
    if (now > cue.until) cueRelease();
  } else if (cue.phase === "release") {
    if (!active) {
      r.released++;
      r.releaseTimes.push(Math.round(s * 100) / 100);
      return cueRelax();
    }
    if (now > cue.until) cueRelax();
  } else if (cue.phase === "relax") {
    if (started) cue.falsePicks++;
    if (now > cue.until) {
      cue.relaxS += CUE_RELAX_S;
      nextCue();
    }
  }
}

$("ctl-cue-start").addEventListener("click", startCues);
$("ctl-cue-stop").addEventListener("click", () => endCues(false));
$("ctl-mark-missed").addEventListener("click", () => markRun("missed"));
document.addEventListener("keydown", (e) => {
  if (currentTab !== "control" || e.repeat || e.ctrlKey || e.metaKey || e.altKey || e.target.closest("input, select, textarea")) return;
  // The 3D contact page drives the hand with W, A, S, D
  if ($("ctl-mark-wrong").disabled || !$("ctl-contact-page").hidden || !$("ctl-mapping-page").hidden) return;
  if (e.key === "w") markRun("wrong");
  else if (e.key === "m") markRun("missed");
});

// Saving under a name that exists takes a second click, the button turns into Overwrite until the name changes
function overwriteOk(button, saved, name, note) {
  if (!saved[name] || button.dataset.armed === name) {
    disarm(button);
    return true;
  }
  button.dataset.armed = name;
  button.textContent = "Overwrite";
  button.classList.add("danger");
  $(note).textContent = `${name} already exists, press Overwrite to replace it`;
  return false;
}

function disarm(button) {
  delete button.dataset.armed;
  button.textContent = "Save as new";
  button.classList.remove("danger");
}

$("ctl-preset-name").addEventListener("input", () => disarm($("ctl-save-as")));
$("ctl-mapping-save-name").addEventListener("input", () => disarm($("ctl-mapping-save-as")));

// Profiles: the settings and haptics. Profiles saved before 2026-11-05 also hold a mapping, picking one leaves the
// mapping alone

async function applyProfile(name) {
  const preset = ctl.presets[name];
  if (!preset || !ctl.params) return;
  ctl.params = { ...ctl.params, ...preset.params };
  showControlParams();
  sendControlParams();
  ctl.profile = name;
  ctl.changed = false;
  fillProfiles();
  showProfileState(`applied ${name}`);
}

$("ctl-preset").addEventListener("change", () => applyProfile($("ctl-preset").value));

function showProfileState(note) {
  $("ctl-preset-note").textContent = note || (ctl.changed && ctl.profile ? `${ctl.profile} changed, Save keeps the changes` : "");
}

async function saveProfile(name) {
  try {
    await post("/api/control/presets", { name, params: ctl.params, model: $("ctl-model").value || null });
  } catch (err) {
    showProfileState(err.message);
    return;
  }
  ctl.profile = name;
  ctl.changed = false;
  await loadControlLists();
  showProfileState(`saved ${name}`);
}

// Save writes the changes into the profile in use; default is fixed
$("ctl-save").addEventListener("click", () => {
  if (!ctl.profile || ctl.profile === "default") showProfileState("default is fixed: type a new name and press Save as new");
  else saveProfile(ctl.profile);
});

$("ctl-save-as").addEventListener("click", async () => {
  const name = $("ctl-preset-name").value.trim();
  if (!name) return showProfileState("type a name for the new profile first");
  if (!overwriteOk($("ctl-save-as"), ctl.presets, name, "ctl-preset-note")) return;
  await saveProfile(name);
  $("ctl-preset-name").value = "";
});

$("ctl-delete").addEventListener("click", async () => {
  const name = $("ctl-preset").value;
  if (!name || name === "default") return;
  const res = await fetch(`/api/control/presets/${encodeURIComponent(name)}`, { method: "DELETE" });
  const detail = res.ok ? null : (await res.json()).detail;
  if (res.ok && ctl.profile === name) ctl.profile = null;
  await loadControlLists();
  showProfileState(detail || `deleted ${name}, its settings stay in use until another profile is picked`);
});

// Mappings: picked on the Control page, edited on the mapping page

async function applyMapping(name) {
  const m = ctl.mappings[name];
  if (!m) return;
  if (m.protocol) $("ctl-protocol").value = m.protocol;
  if (!(await setRules(m.rules, name))) return;
  ctl.mapping = name;
  ctl.mappingChanged = false;
  fillMappings();
  showMappingState(`applied ${name}`);
}

$("ctl-mapping-select").addEventListener("change", () => applyMapping($("ctl-mapping-select").value));

function showMappingState(note) {
  $("ctl-mapping-note").textContent = note || (ctl.mappingChanged && ctl.mapping ? `${ctl.mapping} changed, Save keeps the changes` : "");
  $("ctl-mapping-current").textContent = ctl.mapping ? `${ctl.mapping}${ctl.mappingChanged ? " (changed)" : ""}`
    : "not saved yet, Save as new keeps it";
  showMappingName();
}

async function saveMapping(name) {
  try {
    await post("/api/control/mappings", { name, rules: ctl.rules, model: $("ctl-model").value || null, protocol: $("ctl-protocol").value });
  } catch (err) {
    showMappingState(err.message);
    return;
  }
  ctl.mapping = name;
  ctl.mappingName = name;
  ctl.mappingChanged = false;
  await loadControlLists();
  showMappingState(`saved ${name}`);
}

$("ctl-mapping-save").addEventListener("click", () => {
  if (!ctl.mapping) showMappingState("not saved yet: type a name and press Save as new");
  else saveMapping(ctl.mapping);
});

$("ctl-mapping-save-as").addEventListener("click", async () => {
  const name = $("ctl-mapping-save-name").value.trim();
  if (!name) return showMappingState("type a name for the new mapping first");
  if (!overwriteOk($("ctl-mapping-save-as"), ctl.mappings, name, "ctl-mapping-note")) return;
  await saveMapping(name);
  $("ctl-mapping-save-name").value = "";
});

$("ctl-mapping-delete").addEventListener("click", async () => {
  const name = ctl.mapping;
  if (!name) return;
  const res = await fetch(`/api/control/mappings/${encodeURIComponent(name)}`, { method: "DELETE" });
  const detail = res.ok ? null : (await res.json()).detail;
  if (res.ok) ctl.mapping = null;
  await loadControlLists();
  showMappingState(detail || `deleted ${name}, its rules stay in use until another mapping is picked`);
});

// Mapping page

function showMappingPage(on) {
  closePicker();
  $("ctl-main").hidden = on;
  $("ctl-mapping-page").hidden = !on;
  if (on) drawRules();
}

$("ctl-mapping-open").addEventListener("click", () => showMappingPage(true));
$("ctl-mapping-back").addEventListener("click", () => showMappingPage(false));

// A mapping is two lists: the rules used while relaxed (no grip) and while holding a grip
const SECTIONS = ["relaxed", "holding"];
const copyRules = (rules) => Object.fromEntries(SECTIONS.map((s) => [s, rules[s].map((r) => ({ ...r }))]));
const ruleAt = (cell) => ctl.rules[cell.closest("table").dataset.section][Number(cell.closest("tr").dataset.i)];

async function setRules(rules, name) {
  ctl.rules = copyRules(rules);
  ctl.mappingName = name;
  drawRules();
  fillMappings();
  return sendRules();
}

async function sendRules() {
  $("ctl-mapping-error").textContent = "";
  try {
    await post("/api/control/rules", ctl.rules);
    return true;
  } catch (err) {
    $("ctl-mapping-error").textContent = err.message;
    return false;
  }
}

function changedRules() {
  ctl.mappingChanged = true;
  showMappingState();
  sendRules();
}

function showMappingName() {
  const n = ctl.rules ? ctl.rules.relaxed.length + ctl.rules.holding.length : 0;
  $("ctl-mapping-name").textContent = `${ctl.mappingChanged && ctl.mapping ? "changed, " : ""}${n} rule${n === 1 ? "" : "s"}`;
}

const nice = (s) => s.replaceAll("_", " ");

// The classes a protocol trains, without rest; notsign is only there to reject wrist bends, never a trigger
function protocolClasses(protocol) {
  return protocol === "grips" ? config.gesture_set.filter((c) => c !== "rest") : config.sign_sets[protocol];
}

// Grips for a grip model, F for any sign model
function modelProtocol(model) {
  const classes = (model?.classes || []).filter((c) => c !== "rest" && c !== "notsign");
  return classes.every((c) => config.gesture_set.includes(c)) ? "grips" : "F";
}

// Triggers: the chosen protocol's classes only, plus clench for the grips (fist is one of them, E and F have no
// clench). A loaded rule on a trigger outside the protocol keeps it in its own row, so the row still shows what it does
function triggerOptions(current) {
  const protocol = $("ctl-protocol").value;
  const options = [...(protocol === "grips" ? ["clench"] : []), ...protocolClasses(protocol)];
  if (current && !options.includes(current)) options.push(current);
  return options.map((t) => `<option value="${t}" ${t === current ? "selected" : ""}>${config.library[t]?.name || nice(t)}</option>`).join("");
}

// Then: the actions, the grips, then the protocol C library by category. A list of our own instead of a dropdown,
// since a dropdown can't tell which item the mouse is over and the hovered pose is drawn beside the list
const ACTIONS = { close: "close grip (while it stays on)", open: "open grip (while it stays on)", release: "release (back to choosing)",
  lock: "lock position (again to unlock, ignores everything else)", unlock: "unlock position",
  wider: "wider grip (while it stays on, up to 30 % towards open)", narrower: "narrower grip (while it stays on, up to 30 % towards fist)" };

function actionGroups() {
  const groups = [["Actions", Object.entries(ACTIONS)], ["Grips", config.gesture_set.filter((g) => g !== "rest").map((g) => [g, nice(g)])]];
  for (const [cat, title] of Object.entries(config.categories)) {
    const items = Object.entries(config.library).filter(([, m]) => m.category === cat).map(([k, m]) => [k, m.name]);
    if (items.length) groups.push([title, items]);
  }
  return groups;
}

function actionLabel(action) {
  return ACTIONS[action] || config.library[action]?.name || nice(action);
}

// Grips take the drawn pose of the grip set, the library its own
function poseAngles(action) {
  if (ACTIONS[action]) return null;
  return config.gesture_set.includes(action) ? config.gestures[action].angles : config.library[action]?.angles;
}

function drawPosePreview(action) {
  const ctx = $("ctl-pose-preview").getContext("2d");
  ctx.clearRect(0, 0, ctx.canvas.width, ctx.canvas.height);
  const angles = poseAngles(action);
  $("ctl-pose-name").textContent = action ? actionLabel(action) : "";
  if (angles) drawSolidHand(ctx, anglesByName(angles), { view: ctlView, mirror: mirrored(), color: TRACKED_COLOR });
  else if (action) drawIdle(ctx, "an action, no pose of its own");
}

let pickerRule = null;
function openPicker(button) {
  pickerRule = ruleAt(button);
  const current = pickerRule.action;
  $("ctl-pose-list").innerHTML = actionGroups().map(([title, items]) => `<div class="pick-group">${title}</div>`
    + items.map(([k, label]) => `<div class="pick-item${k === current ? " current" : ""}" data-action="${k}">${label}</div>`).join("")).join("");
  const box = $("ctl-pose-picker");
  const r = button.getBoundingClientRect();
  box.hidden = false;
  box.style.left = `${Math.min(r.left, window.innerWidth - box.offsetWidth - 8)}px`;
  box.style.top = `${Math.max(8, Math.min(r.bottom + 4, window.innerHeight - box.offsetHeight - 8))}px`;
  drawPosePreview(current);
  $("ctl-pose-list").querySelector(".current")?.scrollIntoView({ block: "center" });
}

function closePicker() {
  $("ctl-pose-picker").hidden = true;
  pickerRule = null;
}

$("ctl-pose-list").addEventListener("mouseover", (e) => {
  const item = e.target.closest(".pick-item");
  if (item) drawPosePreview(item.dataset.action);
});
$("ctl-pose-list").addEventListener("mouseleave", () => pickerRule != null && drawPosePreview(pickerRule.action));
$("ctl-pose-list").addEventListener("click", (e) => {
  const item = e.target.closest(".pick-item");
  if (!item || pickerRule == null) return;
  // A haptic still at the old action's pattern follows the new action, one picked by hand stays
  if (JSON.stringify(pickerRule.haptic) === JSON.stringify(ruleHaptic(pickerRule.action))) pickerRule.haptic = ruleHaptic(item.dataset.action);
  pickerRule.action = item.dataset.action;
  closePicker();
  drawRules();
  changedRules();
});
document.addEventListener("mousedown", (e) => {
  if (!$("ctl-pose-picker").hidden && !e.target.closest("#ctl-pose-picker, .pose-pick")) closePicker();
});
document.addEventListener("keydown", (e) => { if (e.key === "Escape") closePicker(); });

function drawRules() {
  if (!ctl.rules) return;
  showMappingName();
  if ($("ctl-mapping-page").hidden) return;
  for (const table of document.querySelectorAll(".ctl-rules")) {
    table.innerHTML = "<tr><th></th><th>If</th><th>How</th><th>Seconds or times</th><th>Then</th><th>Haptic</th><th></th><th></th></tr>"
      + ctl.rules[table.dataset.section].map((r, i) => `<tr data-i="${i}">
        <td class="drag" draggable="true" title="drag to move">&#8801;</td>
        <td><select data-k="trigger">${triggerOptions(r.trigger)}</select></td>
        <td><select data-k="how"><option ${r.how === "held" ? "selected" : ""}>held</option><option ${r.how === "repeated" ? "selected" : ""}>repeated</option></select></td>
        <td><input data-k="value" type="number" min="${r.how === "held" ? 0 : 1}" max="${r.how === "held" ? 5 : 6}" step="${r.how === "held" ? 0.05 : 1}" value="${r.value}"></td>
        <td><button class="pose-pick">${actionLabel(r.action)} &#9662;</button></td>
        <td><button class="haptic-pick${ctl.hapticOpen === r ? " open" : ""}">${hapticLabel(r.haptic)} &#9662;</button></td>
        <td class="order"><button data-move="-1" title="up" ${table.dataset.section === "relaxed" && i === 0 ? "disabled" : ""}>&#8593;</button><button data-move="1" title="down" ${table.dataset.section === "holding" && i === ctl.rules.holding.length - 1 ? "disabled" : ""}>&#8595;</button></td>
        <td><button data-remove="${i}">Remove</button></td></tr>${ctl.hapticOpen === r
          ? `<tr class="haptic-row"><td colspan="8">${hapticEditor(r.haptic)}</td></tr>` : ""}`).join("");
    table.querySelectorAll("tr[data-i]").forEach((row) => rowRule.set(row, ctl.rules[table.dataset.section][Number(row.dataset.i)]));
  }
  // Slides open only when it was just opened, not on every redraw while editing
  if (ctl.hapticOpening) slideHaptic(document.querySelector(".haptic-edit"), true);
  ctl.hapticOpening = false;
}

// The settings row slides open and shut: its height between 0 and its own, about a quarter second (Noah, 2026-11-05)
function slideHaptic(el, open) {
  if (!el || matchMedia("(prefers-reduced-motion: reduce)").matches) return Promise.resolve();
  const shut = { height: "0px", paddingTop: "0px", paddingBottom: "0px", opacity: 0 };
  const full = { height: `${el.offsetHeight}px`, opacity: 1 };
  el.style.overflow = "hidden";
  const anim = el.animate(open ? [shut, full] : [full, shut], { duration: open ? 260 : 220, easing: open ? "ease-out" : "ease-in", fill: "forwards" });
  return anim.finished.then(() => { if (open) { anim.cancel(); el.style.overflow = ""; } });
}

// Rules move by dragging the handle, the other rows making room as it passes, or with the arrows. Order is priority
const rowRule = new WeakMap();
let dragRow = null, dragStart = null, dropped = false;

// Runs a change to the rows and slides every row that moved from where it was on screen to its new place
function slideAfter(change) {
  const rows = () => [...document.querySelectorAll(".ctl-rules tr[data-i]")];
  const before = new Map(rows().map((row) => [rowRule.get(row), row.getBoundingClientRect().top]));
  rows().forEach((row) => row.getAnimations().forEach((a) => a.cancel()));
  change();
  if (matchMedia("(prefers-reduced-motion: reduce)").matches) return;
  for (const row of rows()) {
    const dy = before.get(rowRule.get(row)) - row.getBoundingClientRect().top;
    if (row !== dragRow && dy) row.animate([{ transform: `translateY(${dy}px)` }, { transform: "none" }], { duration: 160, easing: "ease-out" });
  }
}

function moveRule(section, i, step) {
  const list = ctl.rules[section];
  slideAfter(() => {
    const [rule] = list.splice(i, 1);
    // Up from the top of holding goes to the end of relaxed, down from the end of relaxed to the top of holding
    if (i + step < 0) ctl.rules.relaxed.push(rule);
    else if (i + step > list.length) ctl.rules.holding.unshift(rule);
    else list.splice(i + step, 0, rule);
    drawRules();
  });
  changedRules();
}

document.addEventListener("dragend", () => {
  if (!dragRow) return;
  dragRow.classList.remove("dragging");
  dragRow = null;
  const tables = [...document.querySelectorAll(".ctl-rules")];
  if (dropped) tables.forEach((t) => { ctl.rules[t.dataset.section] = [...t.querySelectorAll("tr[data-i]")].map((row) => rowRule.get(row)); });
  const moved = SECTIONS.some((s) => ctl.rules[s].length !== dragStart[s].length || ctl.rules[s].some((r, i) => r !== dragStart[s][i]));
  dropped = false;
  // Dropped: the rows are already in place. Cancelled: they slide back to where they were
  slideAfter(drawRules);
  if (moved) changedRules();
});

for (const table of document.querySelectorAll(".ctl-rules")) {
  table.addEventListener("dragstart", (e) => {
    const handle = e.target.closest(".drag");
    if (!handle) return;
    closePicker();
    // The settings row isn't a rule, it would be carried along with the rows
    document.querySelector(".haptic-row")?.remove();
    ctl.hapticOpen = null;
    dragRow = handle.closest("tr");
    dragStart = Object.fromEntries(SECTIONS.map((s) => [s, [...ctl.rules[s]]]));
    e.dataTransfer.effectAllowed = "move";
    e.dataTransfer.setData("text/plain", "");
    // The drag image held where the row was grabbed, so it lines up with the gap the rows open for it
    const grab = dragRow.getBoundingClientRect();
    e.dataTransfer.setDragImage(dragRow, e.clientX - grab.left, e.clientY - grab.top);
    // After the drag image is taken, so the image isn't faded too
    requestAnimationFrame(() => dragRow?.classList.add("dragging"));
  });
  table.addEventListener("dragover", (e) => {
    if (!dragRow) return;
    e.preventDefault();
    // No new move while rows are still sliding from the last one, or a row passing the pointer can send it back
    if ([...document.querySelectorAll(".ctl-rules tr[data-i]")].some((row) => row.getAnimations().length)) return;
    // Layout positions (offsetTop), not the sliding ones
    const top = table.getBoundingClientRect().top;
    const next = [...table.querySelectorAll("tr[data-i]")].filter((row) => row !== dragRow)
      .find((row) => top + row.offsetTop + row.offsetHeight / 2 > e.clientY) || null;
    const parent = next ? next.parentNode : table.tBodies[0];
    if (dragRow.parentNode === parent && dragRow.nextElementSibling === next) return;
    slideAfter(() => parent.insertBefore(dragRow, next));
  });
  table.addEventListener("drop", (e) => {
    if (!dragRow) return;
    e.preventDefault();
    dropped = true;
  });
  table.addEventListener("change", (e) => {
    const hk = e.target.dataset.h;
    if (hk && ctl.hapticOpen) {
      if (hk === "advanced") ctl.hapticAdvanced = e.target.checked;
      else ctl.hapticOpen.haptic = editHaptic(ctl.hapticOpen.haptic, hk, e.target.value, Number(e.target.dataset.p));
      drawRules();
      if (hk !== "advanced") changedRules();
      return;
    }
    const key = e.target.dataset.k;
    if (!e.target.closest("tr") || !key) return;
    const rule = ruleAt(e.target);
    rule[key] = key === "value" ? Number(e.target.value) : e.target.value;
    // A count is a whole number of times, a time can be fractional
    if (key === "how") rule.value = rule.how === "held" ? 0.5 : 2;
    drawRules();
    changedRules();
  });

  table.addEventListener("click", (e) => {
    const hapticPick = e.target.closest(".haptic-pick");
    if (hapticPick) {
      const rule = ruleAt(hapticPick);
      if (ctl.hapticOpen === rule) {
        slideHaptic(document.querySelector(".haptic-edit"), false).then(() => {
          if (ctl.hapticOpen !== rule) return;
          ctl.hapticOpen = null;
          drawRules();
        });
        return;
      }
      ctl.hapticOpening = true;
      ctl.hapticOpen = rule;
      // Advanced starts open when the settings aren't one of the smart presets
      ctl.hapticAdvanced = hapticLabel(rule.haptic).includes("custom") || (rule.haptic.pattern === "sweep" && sweepSpeed(rule.haptic) === "custom");
      drawRules();
      return;
    }
    const h = e.target.dataset.h && ctl.hapticOpen;
    if (h && e.target.dataset.h === "play") {
      post("/api/control/play_haptic", { haptic: ctl.hapticOpen.haptic })
        .then(() => { $("ctl-mapping-note").textContent = "played"; })
        .catch((err) => { $("ctl-mapping-note").textContent = err.message; });
      return;
    }
    const pick = e.target.closest(".pose-pick");
    if (pick) {
      if (pickerRule === ruleAt(pick)) closePicker();
      else openPicker(pick);
      return;
    }
    if (e.target.dataset.move) {
      moveRule(table.dataset.section, Number(e.target.closest("tr").dataset.i), Number(e.target.dataset.move));
      return;
    }
    if (e.target.dataset.remove == null) return;
    ctl.rules[table.dataset.section].splice(Number(e.target.dataset.remove), 1);
    drawRules();
    changedRules();
  });
}

for (const button of document.querySelectorAll(".ctl-rule-add")) {
  button.addEventListener("click", () => {
    const protocol = $("ctl-protocol").value;
    const trigger = protocol === "grips" ? "clench" : protocolClasses(protocol)[0];
    const holding = button.dataset.section === "holding";
    ctl.rules[button.dataset.section].push({ trigger, how: holding ? "repeated" : "held", value: holding ? 2 : 0.5, action: holding ? "release" : "fist", haptic: ruleHaptic(holding ? "release" : "fist") });
    drawRules();
    changedRules();
  });
}

// Replaces the rules of the mapping being edited, Save keeps it
$("ctl-mapping-default").addEventListener("click", async () => {
  const rules = await post("/api/control/default_rules", selectedModel()?.classes || config.gesture_set);
  if (await setRules(rules, "default")) {
    ctl.mappingChanged = true;
    showMappingState("default mapping for this model");
  }
});

// Drawing

function drawControlHand(c, running) {
  const { ctx } = sharpen($("ctl-hand"), false);
  ctx.clearRect(0, 0, ctx.canvas.width, ctx.canvas.height);
  const angles = running && c.angles ? c.angles : config.gestures.rest.angles;
  drawSolidHand(ctx, anglesByName(angles), { view: ctlView, mirror: mirrored(), color: running ? TRACKED_COLOR : TARGET_COLOR });
}

attachRotate($("ctl-hand"), ctlView, () => state?.tools && drawControlHand(state.tools.control, state.tools.predictor.running && state.tools.predictor.control));

function drawTrace() {
  const { ctx, w, h } = sharpen($("ctl-trace"));
  ctx.clearRect(0, 0, w, h);
  ctx.fillStyle = COLORS.bg;
  ctx.fillRect(0, 0, w, h);
  const xOf = (i) => (w * i) / (TRACE_STEPS - 1);
  const yOf = (v) => h - 6 - (h - 12) * Math.min(Math.max(v, 0), 1);
  ctx.lineWidth = 2;
  ctl.trace.forEach((s, i) => {
    if (!s.start && !s.release) return;
    ctx.strokeStyle = s.start ? COLORS.good : COLORS.bad;
    ctx.beginPath(); ctx.moveTo(xOf(i), 0); ctx.lineTo(xOf(i), h); ctx.stroke();
  });
  if (ctl.params) {
    ctx.setLineDash([6, 4]);
    const clenches = ctl.params.mode === "trigger" || ctl.params.mode === "rules";
    const lines = clenches ? [["pulse_level", COLORS.warn], ["hold_level", COLORS.muted]]
      : [["start_level", COLORS.warn], ["hold_level", COLORS.muted], ["release_level", COLORS.bad]];
    for (const [key, color] of lines) {
      if (key === "hold_level" && ctl.params.closure_mode !== "speed" && !clenches) continue;
      ctx.strokeStyle = color;
      ctx.beginPath(); ctx.moveTo(0, yOf(ctl.params[key])); ctx.lineTo(w, yOf(ctl.params[key])); ctx.stroke();
    }
    ctx.setLineDash([]);
  }
  for (const [key, color] of [["effort", TRACKED_COLOR], ["closure", COLORS.accent]]) {
    ctx.strokeStyle = color;
    ctx.beginPath();
    ctl.trace.forEach((s, i) => (i ? ctx.lineTo(xOf(i), yOf(s[key])) : ctx.moveTo(xOf(i), yOf(s[key]))));
    ctx.stroke();
  }
}

function drawControl(c, p) {
  if (!c) return;
  if (!ctl.params) {
    ctl.params = { ...c.params };
    buildParams($("ctl-basic"), BASIC_PARAMS, "ctl-", () => ctl.params, editedParams);
    buildParams($("ctl-params"), ADVANCED_PARAMS, "ctl-", () => ctl.params, editedParams);
    buildParams($("ctl-haptic-params"), HAPTIC_PARAMS, "ctl-", () => ctl.params, editedParams);
    buildContactSurface();
    showControlParams();
  }
  if (!ctl.rules && c.rules) {
    ctl.rules = copyRules(c.rules);
    drawRules();
    showMappingState();
    followModelDefault();
  }
  const running = !!(p.running && p.control);
  $("ctl-output").hidden = !running;
  $("ctl-stop").disabled = !running;
  $("ctl-reset").disabled = !running;
  $("ctl-mark-wrong").disabled = $("ctl-mark-missed").disabled = !running;
  drawSim(p);
  const logged = c.log ? `. Logged to data/control-runs/${c.log}${c.marks ? `, ${c.marks} marked` : ""}` : "";
  $("ctl-status").textContent = running && p.simulated ? `Simulating, the inputs under the hand play the model${logged}`
    : running ? `Running ${p.model}, effort levels from ${c.levels_from}${logged}`
    : p.running ? `${p.model} is running without the control layer (started from another tab)` : "Stopped";
  if (p.error && running) $("ctl-error").textContent = p.error;
  if (running && c.step != null && c.step !== ctl.lastStep) {
    // A restart begins the step count again
    if (ctl.lastStep == null || c.step < ctl.lastStep) ctl.trace = [];
    else ctl.trace.push({ effort: c.effort, closure: c.closure, start: c.starts > ctl.starts, release: c.releases > ctl.releases });
    ctl.trace = ctl.trace.slice(-TRACE_STEPS);
    ctl.lastStep = c.step;
  }
  if (!running) ctl.lastStep = null;
  ctl.starts = c.starts ?? 0;
  ctl.releases = c.releases ?? 0;
  cueTick(c, running);
  const counting = ctl.params.mode === "trigger" || ctl.params.mode === "rules";
  $("ctl-label").innerHTML = !running ? "<small>not running</small>"
    : c.state === "active" && c.locked ? `${nice(c.grip)} ${Math.round(100 * c.closure)} %<small>position locked, only unlock works</small>`
    : c.state === "active" ? `${nice(c.grip)} ${Math.round(100 * c.closure)} %<small>${ctl.params.still_gate && c.moving ? "arm moving, grip held" : "locked, closure"}${c.shape ? `, ${Math.round(100 * Math.abs(c.shape))} % ${c.shape > 0 ? "wider" : "narrower"}` : ""}</small>`
    : c.locked ? "relaxed<small>locked, no grip is picked, only unlock works</small>"
    : c.state === "blend" ? `${c.grip ? nice(c.grip) : "relaxed"} ${Math.round(100 * c.closure)} %<small>blending, closest grip and closure</small>`
    : counting ? `relaxed<small>${ctl.params.still_gate && c.moving ? "arm moving, clenches ignored" : c.pulses ? `${c.pulses} clench${c.pulses > 1 ? "es" : ""} so far` : "waiting for a pattern"}</small>`
    : "relaxed<small>waiting for a grip</small>";
  flashOnChange($("ctl-label"), running ? `${c.state} ${c.grip} ${c.locked}` : "");
  $("ctl-readout").innerHTML = running ? `<div>${Math.round(100 * c.effort)} %<small>effort</small></div>
    <div>${Math.round(100 * c.closure)} %<small>closure</small></div><div>${c.starts}<small>starts</small></div>
    <div>${c.releases}<small>releases</small></div><div>${c.opens}<small>open hand picked</small></div>
    <div>${c.distance == null ? "n/a" : c.distance.toFixed(1)}<small>distance${c.distance != null && ctl.params.max_distance > 0
      && c.distance > ctl.params.max_distance ? ", counted as rest" : ""}</small></div>` : "";
  if (currentTab !== "control") return;
  drawControlHand(c, running);
  drawTrace();
  drawProbs({ ...p, running, label: c.grip, threshold: ctl.params.threshold }, "ctl-probs");
}

// Recorded surface settings (app.SURFACE_LOG), newest first
const tryText = (s) => s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
let surfaceTries = [];

async function loadSurfaceTries() {
  try {
    surfaceTries = await (await fetch("/api/surface-tries")).json();
  } catch {
    return;
  }
  showContactTries();
}

// A whole-set record shows its four rates, slippery to rough
const tryHz = (t) => t.surface === "all" ? Object.values(t.surfaces).map((s) => s.hz).join(" / ") : t.settings.hz;

function triesTable(rows) {
  return "<tr><th>When</th><th>Surface</th><th>Hz</th><th>Note</th><th></th></tr>"
    + rows.map(([t, i]) => `<tr><td>${t.at.slice(5, 16)}</td><td>${t.surface}</td><td>${tryHz(t)}</td>
      <td>${tryText(t.note)}</td>
      <td><button data-use="${i}">Use</button> <button data-delete="${i}" class="danger">Delete</button></td></tr>`).join("");
}

async function recordSurface(s, noteId, errorId) {
  if (!s || !ctl.params?.surfaces || (s !== "all" && !ctl.params.surfaces[s])) return;
  const body = { surface: s, surfaces: ctl.params.surfaces, profile: ctl.profile, note: $(noteId).value };
  if (await postShowing("/api/surface-tries", body, errorId)) {
    $(noteId).value = "";
    loadSurfaceTries();
  }
}

$("ctl-contact-record").addEventListener("click", () => recordSurface($("ctl-contact-surface").value, "ctl-contact-note", "ctl-contact-try-error"));
$("ctl-contact-record-all").addEventListener("click", () => recordSurface("all", "ctl-contact-note", "ctl-contact-try-error"));

// A first click arms the button, the second deletes
async function deleteTry(button) {
  if (!button.classList.contains("armed")) {
    button.classList.add("armed");
    button.textContent = "Sure?";
    return;
  }
  const t = surfaceTries[button.dataset.delete];
  if (t) await postShowing("/api/surface-tries/delete", { index: Number(button.dataset.delete), at: t.at }, "ctl-contact-try-error");
  loadSurfaceTries();
}

function useTry(e) {
  if (e.target.dataset.delete != null) return deleteTry(e.target);
  const t = surfaceTries[e.target.dataset.use];
  if (!t || !ctl.params?.surfaces) return;
  if (t.surface === "all") {
    for (const [s, v] of Object.entries(t.surfaces)) if (ctl.params.surfaces[s]) ctl.params.surfaces[s] = { hz: v.hz };
  } else {
    ctl.params.surfaces[t.surface] = { hz: t.settings.hz };
  }
  showSurfaces();
  editedParams();
}
$("ctl-contact-tries").addEventListener("click", useTry);

loadSurfaceTries();

$("ctl-contact-tries-csv").addEventListener("click", () => { window.location.href = "/api/surface-tries.csv"; });

// Test touch (app /api/contact/test-touch): the 3D hand grips the rail at a section number (0 slippery to 3 rough,
// fractions between) at a pressure
ctl.test = { on: false, pressure: 0.5, pos: 2, slide: false };
// The rail's kind from the contact frames (sim.rail_geoms): "steps" or "gradient"
ctl.rail = "steps";
// Shift and an arrow slide this far per key repeat (about 30 a second)
const SLIDE_STEP = 0.02;

function showTestTouch(at) {
  const t = ctl.test;
  const names = config.surfaces?.names || [];
  const where = at ?? t.pos;
  const surface = names[Math.min(names.length - 1, Math.max(0, Math.round(where)))] || "";
  $("ctl-contact-test").classList.toggle("active", t.on);
  const gradient = ctl.rail === "gradient";
  $("ctl-contact-gradient").classList.toggle("active", gradient);
  $("ctl-contact-test-state").innerHTML = t.on ? `<span class="${surface}">${gradient ? `${where.toFixed(2)} along` : surface} at ${Math.round(100 * t.pressure)} %</span>` : "";
}

// One request at a time, then the newest state if it changed meanwhile: two in flight can arrive the wrong way round
async function sendTestTouch() {
  ctl.testSent = performance.now();
  showTestTouch();
  if (ctl.testSending) {
    ctl.testAgain = true;
    return;
  }
  ctl.testSending = true;
  do {
    ctl.testAgain = false;
    if (!(await postShowing("/api/contact/test-touch", { ...ctl.test }, "ctl-contact-try-error"))) ctl.test.on = false;
  } while (ctl.testAgain);
  ctl.testSending = false;
  showTestTouch();
}

$("ctl-contact-test").addEventListener("click", () => {
  ctl.test.on = !ctl.test.on;
  sendTestTouch();
});

function rub() {
  Object.assign(ctl.test, { on: true, pos: ctl.test.pos < 1.5 ? 3 : 0, slide: true });
  sendTestTouch();
}
$("ctl-contact-rub").addEventListener("click", rub);
// Swaps the rail for one whose friction runs smoothly from section to section, or back to steps
function toggleGradient() {
  ctl.rail = ctl.rail === "gradient" ? "steps" : "gradient";
  ctl.railSent = performance.now();
  postShowing("/api/contact/params", { rail: ctl.rail }, "ctl-contact-error");
  showTestTouch();
}
$("ctl-contact-gradient").addEventListener("click", toggleGradient);

// From each contact frame: the page turned it off another way (a Ready or Reset hand button), where the hand is, and
// the rail's kind
function followTestTouch(on, at, rail) {
  if (rail && rail !== ctl.rail && performance.now() - (ctl.railSent || 0) > 1000) {
    ctl.rail = rail;
    showTestTouch();
  }
  // A frame made before the server took the last change still says off
  if (ctl.test.on && !on && performance.now() - (ctl.testSent || 0) > 1000) {
    ctl.test.on = false;
    showTestTouch();
  } else if (on && at != null) {
    showTestTouch(at);
  }
}

document.addEventListener("keydown", (e) => {
  if (currentTab !== "control" || $("ctl-contact-page").hidden || e.target.closest("input, select, textarea") || e.ctrlKey || e.metaKey || e.altKey) return;
  const t = ctl.test;
  const key = e.key.toLowerCase();
  const last = (config.surfaces?.names || []).length - 1;
  if (key === "t") {
    t.on = !t.on;
  } else if (key === "b") {
    e.preventDefault();
    return rub();
  } else if (key === "g") {
    e.preventDefault();
    return toggleGradient();
  } else if (!t.on || !e.key.startsWith("Arrow")) {
    return;
  } else if (e.key === "ArrowUp" || e.key === "ArrowDown") {
    t.pressure = Math.round(Math.min(1, Math.max(0, t.pressure + (e.key === "ArrowUp" ? 0.1 : -0.1))) * 10) / 10;
  } else {
    const dir = e.key === "ArrowRight" ? 1 : -1;
    t.slide = e.shiftKey;
    // A jump goes to the next whole section; a slide creeps from wherever it is
    const next = e.shiftKey ? t.pos + dir * SLIDE_STEP : (dir > 0 ? Math.floor(t.pos + 1e-6) + 1 : Math.ceil(t.pos - 1e-6) - 1);
    t.pos = Math.round(Math.min(last, Math.max(0, next)) * 1000) / 1000;
  }
  e.preventDefault();
  sendTestTouch();
});

// The 3D contact page's haptics: what the motors play, and the settings of the surface being felt to tune and record
function buildContactSurface() {
  const names = Object.keys(ctl.params.surfaces || {});
  const of = config.surfaces?.of || {};
  $("ctl-contact-surface").innerHTML = names.map((s) => {
    const things = Object.keys(of).filter((k) => of[k] === s).join(", ");
    return `<option value="${s}">${s}${things ? `: ${things}` : ""}</option>`;
  }).join("");
  $("ctl-contact-surface").value = "normal";
  buildParams($("ctl-contact-surface-params"), SURFACE_PARAMS, "ctl-csurf-", () => ctl.params.surfaces[$("ctl-contact-surface").value], () => {
    showSurfaces();
    editedParams();
  });
  showContactSurface();
}

function showContactSurface() {
  const s = $("ctl-contact-surface").value;
  if (ctl.params?.surfaces?.[s]) showParams(SURFACE_PARAMS, "ctl-csurf-", ctl.params.surfaces[s]);
  showContactTries();
}

function showContactTries() {
  const s = $("ctl-contact-surface").value;
  $("ctl-contact-tries").innerHTML = triesTable(surfaceTries.map((t, i) => [t, i]).filter(([t]) => t.surface === s || t.surface === "all").slice(0, 5));
}

$("ctl-contact-surface").addEventListener("change", showContactSurface);

function drawContactHaptics(h) {
  if ($("ctl-contact-page").hidden || !ctl.params) return;
  const on = !!(h?.running && h.mode === "combined");
  const touch = on ? h.touch : null;
  // The settings follow what is felt; a surface picked by hand stays until another one is felt
  if (touch?.surface && touch.surface !== ctl.felt) {
    $("ctl-contact-surface").value = touch.surface;
    showContactSurface();
  }
  ctl.felt = touch?.surface || ctl.felt;
  const duty = on ? Math.max(...(h.duties || [0])) : 0;
  $("ctl-contact-haptics").innerHTML = !on
    ? `<p class="muted">${h?.running ? "The haptics run in effort mode (System > Haptics), not with the 3D contact."
      : h?.error || "Haptics not running: Simulate with an ESP32 link (or Start on Grip control)."}</p>`
    : `<div class="contact-force"><b>${touch?.surface ? `${touch.force.toFixed(1)} N` : "none"}</b>
        <span>${touch?.surface ? `${touch.surface}${ctl.test.on ? ", test touch" : ""}` : "touch"}</span></div>
      <div class="contact-force"><b>${touch?.surface ? `${touch.hz} Hz` : "n/a"}</b><span>pulses${touch?.friction != null ? `, friction ${touch.friction.toFixed(2)}` : ""}</span></div>
      <div class="contact-force"><b>${duty} %</b><span>motor duty now</span></div>
      ${h.error ? `<p class="error">${h.error}</p>` : ""}`;
}
