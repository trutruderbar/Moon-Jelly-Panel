const flushers = new Set();
let pending = null;

export function registerFlush(fn) {
  flushers.add(fn);
  return () => flushers.delete(fn);
}

/** Wait for every writer, even if one fails, so no writes outlive the closing handshake. */
export function flushAll() {
  if (pending) return pending;
  pending = Promise.allSettled([...flushers].map(fn => Promise.resolve().then(fn))).then(results => {
    const failures = results.filter(r => r.status === 'rejected');
    if (failures.length) throw new Error(failures.map(r => r.reason?.message || String(r.reason)).join('；'));
  }).finally(() => { pending = null; });
  return pending;
}
