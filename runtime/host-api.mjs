// Adapter for the *only* Node APIs imported by this pinned DSH composition.
// No filesystem, module loader, subprocess or host objects are exposed.
// One worker per request, one agent, serial tools and no child agents. This
// scoped stack is not a general-purpose implementation of node:async_hooks.
export class AsyncLocalStorage {
  #scope;
  getStore() { return this.#scope?.value; }
  disable() { this.#scope = undefined; }
  run(value, fn, ...args) {
    const entry = {value, parent:this.#scope};
    this.#scope = entry;
    const release = () => {
      entry.done = true;
      while (this.#scope?.done) this.#scope = this.#scope.parent;
    };
    try {
      const result = fn(...args);
      if (isPromise(result)) result.then(release,release);
      else release();
      return result;
    } catch (e) { release(); throw e; }
  }
}
export const isPromise = value => value instanceof Promise;
export const randomUUID = () => crypto.randomUUID();
export const isAbsolute = value => /^(?:\/|[A-Za-z]:[\\/])/.test(value);
export const createRequire = () => name => {
  if (name !== '../package.json') throw Error('Dynamic module loading disabled');
  return {version:DSH_VERSION};
};
