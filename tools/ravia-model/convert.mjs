#!/usr/bin/env node
// Entry point. Checks the version of Node before anything is loaded that an old one cannot parse.
if (Number(process.versions.node.split('.')[0]) < 20) {
  console.error(`ravia-model : error RAVM002: Node ${process.versions.node} is too old for the model optimizer; install Node 20 or later, or set Optimize="false"`);
  process.exitCode = 1;
} else {
  const { main } = await import('./main.mjs');
  process.exitCode = await main(process.argv.slice(2));
}
