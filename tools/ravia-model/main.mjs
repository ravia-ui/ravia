// The two ways to run the tool: over the list that the build writes, or on one file by hand.
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, readdirSync, renameSync, rmSync, rmdirSync, statSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { ModelError, inside, reallyInside, readModel } from './gltf.mjs';
import { optimize } from './optimize.mjs';

const USAGE = `usage: node convert.mjs <model.gltf|model.glb> <output.glb> [--max-texture-size 1024] [--no-textures]
       node convert.mjs --list <models.list> --project <folder> --output <folder>`;

const HERE = path.dirname(fileURLToPath(import.meta.url));
const sha256 = bytes => createHash('sha256').update(bytes).digest('hex');

/** The tool's own files: a new version of the tool or of a library makes every model stale. */
function toolHash() {
  const hash = createHash('sha256');
  const files = [...readdirSync(HERE).filter(name => name.endsWith('.mjs')).sort(), 'package-lock.json', 'vendor/basis_encoder.cjs', 'vendor/basis_encoder.wasm'];
  for (const name of files) {
    const file = path.join(HERE, name);
    hash.update(`${name}\0${existsSync(file) ? sha256(readFileSync(file)) : '-'}\0`);
  }
  return hash.digest('hex');
}

function parseOptions(job) {
  const size = Number(job.maxTextureSize || 1024);
  if (!Number.isInteger(size) || size < 4 || size > 16384 || (size & (size - 1)) !== 0) throw new ModelError(`MaxTextureSize must be a power of two from 4 to 16384, not "${job.maxTextureSize}"`);
  const textures = String(job.textures || 'true').toLowerCase();
  if (textures !== 'true' && textures !== 'false') throw new ModelError(`Textures must be true or false, not "${job.textures}"`);
  return { maxTextureSize: size, textures: textures === 'true' };
}

/** Two names that differ only in case are one file on macOS and Windows, and so are two forms of an accent on macOS. */
const key = file => file.normalize('NFC').toLowerCase();

function sameFile(a, b) {
  if (!existsSync(b)) return false;
  const [one, two] = [statSync(a), statSync(b)];
  return one.dev === two.dev && one.ino === two.ino;
}

/** Writes beside the target first, so that a stopped or parallel build never leaves half a file. */
function replaceFile(file, bytes) {
  const partial = `${file}.${process.pid}.tmp`;
  try {
    writeFileSync(partial, bytes);
    renameSync(partial, file);
  } finally {
    rmSync(partial, { force: true });
  }
}

const kib = n => (n < 1024 * 1024 ? `${(n / 1024).toFixed(1)} KiB` : `${(n / 1024 / 1024).toFixed(2)} MiB`);

function describe(name, report) {
  const lines = [`${name}: ${kib(report.input)} -> ${kib(report.output)}`];
  for (const { name: image, role, from, to } of report.images) lines.push(`  ${image} (${role}): ${from[0]}x${from[1]}, ${kib(from[2])} -> ${to[0]}x${to[1]}, ${kib(to[2])}`);
  return lines.join('\n');
}

/** Outputs and records have folders of their own, so that no name of a model can be that of a record. */
const outputOf = (folder, name) => path.resolve(folder, 'files', name);
const recordOf = (folder, name) => path.join(folder, 'records', `${sha256(name)}.json`);

/** Converts one model unless its record says that nothing has changed. */
async function convert({ source, folder, name, options, roots, tool }) {
  const model = readModel(source, roots);
  const fingerprint = sha256(JSON.stringify([tool, name, options, model.files.map(file => [path.relative(path.dirname(source), file.path).replaceAll('\\', '/'), sha256(file.bytes)])]));
  const output = outputOf(folder, name);
  const recordFile = recordOf(folder, name);
  let record = null;
  try {
    record = JSON.parse(readFileSync(recordFile, 'utf8'));
  } catch {
    // No record, or one that was cut off: convert again.
  }
  if (record?.fingerprint === fingerprint && existsSync(output) && sha256(readFileSync(output)) === record.output) return { warnings: record.warnings, text: null };

  const { glb, warnings, report } = await optimize(model, options);
  const keep = more => replaceFile(recordFile, `${JSON.stringify({ name, ...more }, null, 2)}\n`);
  mkdirSync(path.dirname(output), { recursive: true });
  mkdirSync(path.dirname(recordFile), { recursive: true });
  if (!record) keep({}); // first, so that a build that stops here leaves no output that nobody knows
  replaceFile(output, glb);
  keep({ fingerprint, output: sha256(glb), warnings, report });
  return { warnings, text: describe(name, report) };
}

/**
 * Deletes the outputs of models that are no longer in the list, and folders that are empty then. Runs before anything is
 * written: a new name may be the old one in other letters, or a folder that was a file. Files without a record stay.
 */
function sweep(folder, wanted) {
  const records = path.join(folder, 'records');
  if (!existsSync(records)) return;
  const root = path.join(folder, 'files');
  for (const entry of readdirSync(records, { withFileTypes: true })) {
    // Only what this tool writes there, also half of it: anything else belongs to someone.
    if (!entry.isFile() || !/^[0-9a-f]{64}\.json(\.\d+\.tmp)?$/.test(entry.name)) continue;
    const file = path.join(records, entry.name);
    let name = null;
    try {
      ({ name } = JSON.parse(readFileSync(file, 'utf8')));
    } catch {
      // Cut off: its output is written again, or is not known.
    }
    if (typeof name !== 'string' || recordOf(folder, name) !== file) {
      rmSync(file, { force: true });
      continue;
    }
    if (wanted.has(name)) continue;
    const output = outputOf(folder, name);
    if (output !== root && inside(root, output)) {
      rmSync(output, { force: true });
      for (let parent = path.dirname(output); parent !== root && inside(root, parent); parent = path.dirname(parent)) {
        if (!existsSync(parent)) continue;
        if (readdirSync(parent).length) break;
        rmdirSync(parent);
      }
    }
    rmSync(file, { force: true });
  }
}

/** MSBuild reads errors and warnings in this form and shows them with the file. */
const say = (file, kind, code, text) => console.error(`${file} : ${kind} ${code}: ${text.replaceAll(/\s*\n\s*/g, ' ')}`);

function explain(error) {
  if (error instanceof ModelError) return ['RAVM001', error.message];
  if (error?.code === 'ERR_MODULE_NOT_FOUND' || error?.code === 'MODULE_NOT_FOUND' || (error?.code === 'ENOENT' && String(error.path).includes('vendor'))) {
    return ['RAVM002', `the libraries of the model optimizer are missing; run "npm ci" and "npm run fetch" in ${HERE}, or set Optimize="false"`];
  }
  return ['RAVM001', `could not be optimized: ${error?.message ?? error}`];
}

async function runList(listFile, project, folder) {
  const tool = toolHash();
  // One model per line, separated by tabs: a path may hold quotes and backslashes, which MSBuild cannot escape for JSON.
  const jobs = readFileSync(listFile, 'utf8').split(/\r?\n/).filter(Boolean).map(line => {
    const [source, logicalName, link, maxTextureSize, textures, ...more] = line.split('\t');
    if (textures === undefined || more.length) throw new ModelError(`has a line that is not a model: ${line}`);
    return { source, logicalName, link, maxTextureSize, textures };
  });
  // All names first: what the list no longer wants has to go before a new output can take its place.
  const root = path.join(folder, 'files');
  const taken = new Map(); // portable path -> source
  const wanted = new Set();
  for (const job of jobs) {
    job.source = path.resolve(project, job.source);
    try {
      if (!(inside(project, job.source) && reallyInside(project, job.source)) && !job.link) throw new ModelError('is outside the project; add Link="folder/name.glb" to say where it belongs');
      const output = outputOf(folder, job.logicalName);
      if (output === root || !inside(root, output)) throw new ModelError(`has the name "${job.logicalName}", which leads out of the project; use Link or LogicalName`);
      const name = key(output);
      if (taken.has(name)) throw new ModelError(`has the same name (${job.logicalName}) as ${taken.get(name)}`);
      for (const [other, source] of taken) {
        if (inside(other, name) || inside(name, other)) throw new ModelError(`has the name ${job.logicalName}, which is also a folder in the name of another model or the other way round (${source})`);
      }
      taken.set(name, job.source);
      wanted.add(job.logicalName);
    } catch (error) {
      job.error = error;
    }
  }
  sweep(folder, wanted);

  let failed = false;
  for (const { source, logicalName, error, ...options } of jobs) {
    try {
      if (error) throw error;
      const { warnings, text } = await convert({ source, folder, name: logicalName, options: parseOptions(options), roots: [project, path.dirname(source)], tool });
      if (text) console.log(text);
      for (const warning of warnings) say(source, 'warning', 'RAVM010', warning);
    } catch (problem) {
      failed = true;
      say(source, 'error', ...explain(problem));
    }
  }
  return failed ? 1 : 0;
}

async function runOne(args) {
  const job = {};
  const files = [];
  for (let i = 0; i < args.length; i++) {
    if (args[i] === '--no-textures') job.textures = 'false';
    else if (args[i] === '--max-texture-size') job.maxTextureSize = args[++i] ?? '';
    else if (args[i].startsWith('--')) return usage();
    else files.push(path.resolve(args[i]));
  }
  if (files.length !== 2 || job.maxTextureSize === '') return usage();
  const [source, output] = files;
  try {
    const model = readModel(source, [path.dirname(source)]);
    if (model.files.some(file => sameFile(file.path, output))) throw new ModelError('would be overwritten; choose another output file');
    const { glb, warnings, report } = await optimize(model, parseOptions(job));
    mkdirSync(path.dirname(output), { recursive: true });
    replaceFile(output, glb);
    console.log(describe(path.basename(output), report));
    for (const warning of warnings) say(source, 'warning', 'RAVM010', warning);
    return 0;
  } catch (error) {
    say(source, 'error', ...explain(error));
    return 1;
  }
}

function usage() {
  console.error(USAGE);
  return 2;
}

export async function main(args) {
  if (args[0] !== '--list') return runOne(args);
  if (args.length !== 6 || args[2] !== '--project' || args[4] !== '--output') return usage();
  try {
    return await runList(args[1], path.resolve(args[3]), path.resolve(args[5]));
  } catch (error) {
    say('ravia-model', 'error', ...explain(error));
    return 1;
  }
}
