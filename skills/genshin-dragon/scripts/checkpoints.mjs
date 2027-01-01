// Session-only clock. The caller supplies an authorized read-only view.
// Does not access windows, devices, files or network, or run a background job.
export function createCheckpoints({
  now = () => performance.now(),
  sleep, // optional fake clock for offline tests
} = {}) {
  const period = 10_000, reviewMargin = 3_000;
  let due = now(), stopped = false, busy = false, pending = null;
  let fresh = false, generation = 0, immediate = true, wake = null;
  const guided = new Set();
  let routeReviewed = false;
  const delay = () => Math.max(0, due - now());

  // A release can arrive while the observer is waiting for its next tick.
  // Interrupt that wait without moving the next scheduled deadline.
  async function wait(ms) {
    let timer;
    const signal = new Promise(resolve => { wake = resolve });
    try {
      const timeout = sleep ? sleep(ms) : new Promise(resolve => { timer = setTimeout(resolve, ms) });
      await Promise.race([signal, timeout]);
    } finally {
      if (timer !== undefined) clearTimeout(timer);
      wake = null;
    }
  }

  function stop() {
    stopped = true;
    fresh = false;
    wake?.();
  }

  async function check(readOnlyView, mode = 'tick') {
    if (stopped) return { state: 'stopped' };
    if (busy || !['tick', 'now'].includes(mode)) throw Error('Invalid or overlapping check');
    busy = true;
    fresh = false;
    try {
      let refreshed = false, skippedTicks = 0, lateMs = 0;
      for (;;) {
        while (!stopped && !immediate && (mode === 'tick' || refreshed) && delay() > 0) {
          await wait(delay());
        }
        if (stopped) return { state: 'stopped' };
        const at = now(), version = generation;
        if (at >= due) {
          const missed = Math.floor((at - due) / period);
          skippedTicks += missed;
          lateMs = Math.max(lateMs, at - due);
          due += (1 + missed) * period;
        }
        immediate = false;
        if (await readOnlyView() !== true) stop();
        if (stopped) return { state: 'stopped' };
        // Never use a frame begun before release, or skip a tick during capture.
        const nextMs = delay();
        // A lost interval may conceal a takeover, a new objective or a fall.
        // Return the first view for comparison only. A separate check must
        // establish the new scene. Don't move the grid or replay any inputs.
        if (skippedTicks > 0 && !pending) {
          immediate = true;
          return { state: 'recheck', lateMs, skippedTicks, nextMs, refreshed };
        }
        const valid = pending === null && version === generation && nextMs > 0;
        if (valid && nextMs < reviewMargin && !refreshed) {
          refreshed = true; // one extra read at most, never an extra input
          continue;
        }
        fresh = valid && nextMs >= reviewMargin;
        routeReviewed = false;
        const state = pending ? 'pending' : fresh ? 'review' : 'recheck';
        return { state, lateMs, skippedTicks, nextMs, refreshed };
      }
    } catch (error) {
      stop();
      throw error;
    } finally {
      busy = false;
    }
  }

  function requireReview() {
    if (stopped || busy || pending || !fresh || !delay()) throw Error('Fresh view required');
  }

  function consumeReview() {
    requireReview();
    fresh = false;
  }

  // Only record the boundary of a separate controller call.
  function register(count) {
    consumeReview();
    pending = { id: ++generation, count };
    return pending.id;
  }

  function begin(count = 1) {
    if (!Number.isInteger(count) || count < 1 || count > 12) throw Error('Invalid step count');
    return register(count);
  }

  function beginCombat() {
    if (arguments.length) throw Error('Combat count is determined locally');
    return register(null);
  }

  function beginStory() {
    if (arguments.length) throw Error('Story count is determined locally');
    return register('story');
  }

  // The caller classifies the last reviewed frame. Only "track" registers a
  // controller call. Other decisions leave the frame usable for a non-V action.
  function route({stage, scene, trail, prompt, stalled = 0, observation} = {}) {
    requireReview();
    if (routeReviewed) throw Error('Route already reviewed on this frame');
    routeReviewed = true;
    const key = typeof stage === 'string' ? stage.trim().replace(/\s+/g, ' ') : '';
    if (!key || /\d\s*(?:米|m\b)/i.test(key)) return {decision: 'verify-quest'};
    if (scene === 'journal-off' || scene === 'journal-on') {
      // Independent evidence in J, never inferred from missing breadcrumbs.
      if (scene === 'journal-on') guided.add(key);
      else guided.delete(key);
      return {decision: 'recheck'};
    }
    if (trail === 'visible') guided.add(key);
    if (scene === 'clock' || scene === 'interaction' || scene === 'search') {
      return {decision: scene};
    }
    if (scene !== 'travel') return {decision: 'recheck'};
    if (!Number.isInteger(stalled) || stalled < 0 || stalled >= 2) {
      return {decision: 'verify-quest'};
    }
    // Only a fresh reviewed frame plus an independent read-only route receipt.
    // The network can suppress a V tap, never grant one on its own.
    if (observation !== undefined) {
      const v = observation?.vision;
      if (observation?.mode !== 'route' || observation.ok !== true ||
          observation.submitted !== 0 || observation.completed !== 0 || observation.released !== null ||
          ('board' in observation) || ('port' in observation) ||
          (observation.stop_unconfirmed ?? false) !== false || v?.model !== 'hud-trail-cnn-v1' ||
          v.shadow !== true || v.frames !== 3 || !Number.isInteger(v.max_frame_ms) ||
          v.max_frame_ms < 0 || v.max_frame_ms > 120 || !Number.isInteger(v.elapsed_ms) ||
          v.elapsed_ms < v.max_frame_ms || v.elapsed_ms > 440) return {decision: 'recheck'};
      if (v.trail === 'visible' && v.reason === 'stable_chain' && Number.isInteger(v.support) &&
          v.support >= 4 && Number.isInteger(v.dots) && v.support <= v.dots && v.dots <= 48 &&
          Number.isInteger(v.candidates) && v.candidates >= v.dots && v.candidates <= 96 &&
          Number.isInteger(v.x) && v.x >= 120 && v.x <= 1432 && v.reference === '1600x900' &&
          Number.isInteger(v.y) && v.y >= 348 && v.y <= 792 &&
          v.direction === (v.x < 715 ? 'left' : v.x > 885 ? 'right' : 'straight')) {
        guided.add(key);
        return {decision: trail === 'visible' ? 'follow' : 'inspect', direction: v.direction};
      }
      if (v.trail !== 'absent' || v.reason !== 'no_marks' || trail !== 'absent' ||
          v.dots !== 0 || v.support !== 0 || v.candidates !== 0 || v.direction !== null ||
          v.x !== null || v.y !== null) {
        return {decision: 'inspect'};
      }
    }
    if (trail === 'visible') return {decision: 'follow'};
    if (trail !== 'absent' || guided.has(key) || prompt !== true) {
      return {decision: 'inspect'};
    }
    const ticket = register(1);
    guided.add(key);
    return {decision: 'track', ticket};
  }

  function matches(receipt) {
    if (receipt?.ok !== true || receipt.mode !== 'run' ||
        (receipt.stop_unconfirmed !== undefined && receipt.stop_unconfirmed !== false)) return false;
    if (typeof pending.count === 'number') {
      return receipt.vision === undefined && receipt.released === true &&
        receipt.submitted === pending.count && receipt.completed === pending.count;
    }
    const {vision, submitted, completed, released} = receipt;
    if (pending.count === 'story') {
      if (vision?.model !== 'story-cnn-v1' || typeof vision.handoff !== 'boolean' ||
          !Number.isInteger(vision.dialogues) || vision.dialogues < 0 ||
          !Number.isInteger(vision.replies) || vision.replies < 0 ||
          vision.dialogues + vision.replies !== submitted) return false;
    } else if (vision?.model === 'story-cnn-v1') return false;
    return vision?.shadow === false && typeof vision.reason === 'string' && !!vision.reason.trim() &&
      Number.isInteger(submitted) && submitted >= 0 && submitted <= 8 &&
      vision.decisions === submitted && completed === submitted &&
      released === (submitted === 0 ? null : true);
  }

  function finish(id, receipt) {
    if (typeof receipt === 'string') {
      try { receipt = JSON.parse(receipt) }
      catch { receipt = null }
    }
    if (!pending || pending.id !== id || !matches(receipt)) {
      stop();
      throw Error('Unconfirmed action. Do not resend.');
    }
    const handoff = pending.count === 'story' && receipt.vision.handoff;
    pending = null;
    ++generation;
    immediate = true;
    wake?.();
    return stopped ? 'stopped' : handoff ? 'handoff' : 'recheck';
  }

  // For a cutscene or confirmed auto-travel, discard this frame's permission
  // to register an action. This neither releases keys nor decides the scene.
  return { check, observeOnly: consumeReview, route, begin, beginCombat, beginStory, finish, stop };
}
