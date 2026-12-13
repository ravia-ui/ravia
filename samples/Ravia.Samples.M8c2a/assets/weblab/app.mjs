import { normalizeSeries, summarizeSeries } from './chart-math.mjs';

const series = [24, 58, 41, 86, 63, 95, 72];
const points = normalizeSeries(series);
const stats = summarizeSeries(series);

let selectedIndex = 0;

const originEl = document.getElementById('origin');
const bridgeEl = document.getElementById('bridge');
const summaryEl = document.getElementById('summary');
const barsEl = document.getElementById('bars');
const logEl = document.getElementById('rpc-log');
const nextBtn = document.getElementById('select-next');

originEl.textContent = location.origin;
bridgeEl.textContent = window.ravia && typeof window.ravia.postMessage === 'function' ? 'ready' : 'unavailable';
summaryEl.textContent = `${stats.count} samples · avg ${stats.avg} · peak ${stats.peak}`;

function renderBars() {
  barsEl.innerHTML = '';
  for (const pt of points) {
    const bar = document.createElement('div');
    bar.className = pt.index === selectedIndex ? 'bar active' : 'bar';
    bar.style.height = `${pt.percent}%`;
    bar.textContent = String(pt.value);
    bar.setAttribute('role', 'listitem');
    bar.addEventListener('click', () => selectPoint(pt.index, 'click'));
    barsEl.appendChild(bar);
  }
}

function selectPoint(index, source) {
  selectedIndex = ((index % points.length) + points.length) % points.length;
  renderBars();
  const payload = {
    index: selectedIndex,
    value: points[selectedIndex].value,
    source,
  };
  logEl.textContent = `web -> ravia: ${JSON.stringify(payload)}`;
  if (window.ravia && typeof window.ravia.postMessage === 'function') {
    window.ravia.postMessage(JSON.stringify(payload));
  }
}

nextBtn.addEventListener('click', () => selectPoint(selectedIndex + 1, 'button'));

window.addEventListener('ravia-message', (event) => {
  try {
    const cmd = JSON.parse(event.data);
    logEl.textContent = `ravia -> web: ${event.data}`;
    if (cmd && cmd.action === 'highlight' && typeof cmd.index === 'number') {
      selectedIndex = ((cmd.index % points.length) + points.length) % points.length;
      renderBars();
    }
  } catch {
    logEl.textContent = `ravia -> web (raw): ${String(event.data)}`;
  }
});

renderBars();
