// The command line of render-goldens.mjs. Everything unknown is an error: a misspelt --out would otherwise render into the
// folder of the committed goldens.
const VALUES = ['--only', '--chrome', '--out'];
const FLAGS = ['--loader', '--gallery'];

export function parseOptions(args) {
  const found = {};
  for (let i = 0; i < args.length; i++) {
    const name = args[i];
    if (!VALUES.includes(name) && !FLAGS.includes(name)) throw new Error(`Unknown option ${name}. Write values after a space: --out DIR`);
    const key = name.slice(2);
    if (key in found) throw new Error(`${name} is given twice`);
    if (FLAGS.includes(name)) {
      found[key] = true;
      continue;
    }

    const value = args[++i]?.trim();
    if (!value || value.startsWith('--')) throw new Error(`${name} needs a value`);
    found[key] = value;
  }

  if (found.loader && (found.only || found.out || found.gallery)) throw new Error('Use --loader on its own');
  if (found.gallery && found.only) throw new Error('Use --gallery with --out only');
  return found;
}
