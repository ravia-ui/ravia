import {
  DiagnosticsHttpRecord,
  DiagnosticsMemoMissSnapshot,
  DiagnosticsNetworkSnapshot,
  DiagnosticsProfilerFramesSnapshot,
  DiagnosticsVramBreakdown,
} from '../inspector/protocol';
import {
  buildVramBucketRows,
  classifyHttpStatus,
  computeFramePhaseBreakdown,
  formatBytes,
  formatFrameFxSummary,
  formatRendererBackendBadge,
  truncateUrl,
} from '../inspector/profilerHelpers';

export interface ProfilerViewCallbacks {
  onRefresh: () => void;
  onResetProfiler: () => void;
  onClearNetwork: () => void;
}

export function renderProfilerTab(
  container: HTMLElement,
  connected: boolean,
  framesSnap: DiagnosticsProfilerFramesSnapshot | null,
  memoSnap: DiagnosticsMemoMissSnapshot | null,
  callbacks: ProfilerViewCallbacks,
): void {
  container.innerHTML = '';
  const actions = createSubToolbar(
    framesSnap
      ? `FPS: ${framesSnap.currentFps.toFixed(1)} · Samples: ${framesSnap.frames.length} · Memo Hits: ${memoSnap?.totalMemoHitCount ?? 0} · Misses: ${memoSnap?.totalMemoMissCount ?? 0}`
      : connected
        ? 'Waiting for frames…'
        : 'Attach to a live Ravia app to profile frames.',
    [
      { label: 'Refresh', onClick: callbacks.onRefresh },
      { label: 'Reset', onClick: callbacks.onResetProfiler },
    ],
  );
  container.appendChild(actions);

  const frames = framesSnap?.frames ?? [];
  if (frames.length === 0) {
    container.appendChild(emptyState(connected ? 'No frame samples recorded yet.' : 'Disconnected.'));
    return;
  }

  const timelineTitle = sectionHeader('Frame Phase Timeline (Build · Layout · GPU)');
  container.appendChild(timelineTitle);

  const timeline = document.createElement('div');
  timeline.className = 'phase-timeline';
  const recent = frames.slice(-48);
  const maxMs = Math.max(16.67, ...recent.map((f) => f.totalMs));
  for (const frame of recent) {
    const bd = computeFramePhaseBreakdown(frame);
    const barWrap = document.createElement('div');
    barWrap.className = `phase-bar-col ${bd.budgetClass}`;
    const fxLabel = formatFrameFxSummary(frame);
    barWrap.title =
      `Frame #${frame.frameNumber}: Total ${frame.totalMs.toFixed(2)}ms ` +
      `(Build ${frame.buildMs.toFixed(2)}ms, Layout ${frame.layoutMs.toFixed(2)}ms, GPU ${frame.gpuMs.toFixed(2)}ms` +
      `${frame.layoutIncludedInGpu ? ' [incl. layout]' : ''}) · GC ${frame.allocBytes}B · Draws ${frame.drawCalls}` +
      `${fxLabel !== '—' ? ` · FX ${fxLabel}` : ''}`;
    const totalHeightPct = Math.min(100, Math.max(6, (frame.totalMs / maxMs) * 100));
    const stack = document.createElement('div');
    stack.className = 'phase-bar-stack';
    stack.style.height = `${totalHeightPct.toFixed(1)}%`;

    stack.appendChild(makePhaseSegment('phase-build', bd.buildPct));
    stack.appendChild(makePhaseSegment('phase-layout', bd.layoutPct));
    stack.appendChild(makePhaseSegment('phase-gpu', bd.gpuPct));
    barWrap.appendChild(stack);
    timeline.appendChild(barWrap);
  }
  container.appendChild(timeline);

  const legend = document.createElement('div');
  legend.className = 'phase-legend';
  legend.innerHTML =
    '<span><i class="swatch phase-build"></i>Build</span>' +
    '<span><i class="swatch phase-layout"></i>Layout</span>' +
    '<span><i class="swatch phase-gpu"></i>GPU</span>';
  container.appendChild(legend);

  container.appendChild(sectionHeader('Recent Frames'));
  const frameTable = document.createElement('table');
  frameTable.className = 'data-table';
  frameTable.appendChild(
    tableHead(['Frame', 'Step', 'Build', 'Layout', 'GPU', 'Total', 'GC', 'Draws', 'FX', 'Memo H/M']),
  );
  const frameBody = document.createElement('tbody');
  for (const f of frames.slice(-20).reverse()) {
    const tr = document.createElement('tr');
    const cells = [
      `#${f.frameNumber}`,
      f.stepKind,
      `${f.buildMs.toFixed(2)}ms`,
      f.layoutIncludedInGpu ? 'in GPU' : `${f.layoutMs.toFixed(2)}ms`,
      `${f.gpuMs.toFixed(2)}ms`,
      `${f.totalMs.toFixed(2)}ms`,
      `${f.allocBytes} B`,
      String(f.drawCalls),
      formatFrameFxSummary(f),
      `${f.memoHits}/${f.memoMisses}`,
    ];
    for (const c of cells) {
      const td = document.createElement('td');
      td.textContent = c;
      tr.appendChild(td);
    }
    frameBody.appendChild(tr);
  }
  frameTable.appendChild(frameBody);
  container.appendChild(frameTable);

  container.appendChild(sectionHeader('Memoization-Miss Attribution'));
  const misses = memoSnap?.misses ?? [];
  if (misses.length === 0) {
    container.appendChild(emptyState('Zero memoization misses captured.'));
    return;
  }

  const missTable = document.createElement('table');
  missTable.className = 'data-table';
  missTable.appendChild(tableHead(['Frame', 'Component', 'Reason', 'Nodes']));
  const missBody = document.createElement('tbody');
  for (const m of misses.slice(-30).reverse()) {
    const tr = document.createElement('tr');
    const tdFrame = document.createElement('td');
    tdFrame.textContent = `#${m.frameNumber}`;
    const tdComp = document.createElement('td');
    tdComp.textContent = `${m.componentTypeName} (#${m.componentId})`;
    const tdReason = document.createElement('td');
    const pill = document.createElement('span');
    pill.className = `reason-pill reason-${m.reason.toLowerCase()}`;
    pill.textContent = m.reason;
    tdReason.appendChild(pill);
    const tdNodes = document.createElement('td');
    tdNodes.textContent = String(m.nodeCount);
    tr.append(tdFrame, tdComp, tdReason, tdNodes);
    missBody.appendChild(tr);
  }
  missTable.appendChild(missBody);
  container.appendChild(missTable);
}

export function renderVramTab(
  container: HTMLElement,
  connected: boolean,
  vram: DiagnosticsVramBreakdown | null,
  callbacks: ProfilerViewCallbacks,
): void {
  container.innerHTML = '';
  const summary = vram
    ? vram.activeBackend === 'BuiltInCpu'
      ? `Renderer: ${formatRendererBackendBadge(vram.activeBackend)} · CPU Buffers: ${formatBytes(vram.cpuPixelBufferBytes ?? 0)} (${vram.cpuPixelBufferCount ?? 0}) · Process Physical RAM: ${formatBytes(vram.processFootprintBytes)}`
      : `Estimated GPU VRAM: ${formatBytes(vram.totalGpuEstimatedBytes)} · Process Physical RAM: ${formatBytes(vram.processFootprintBytes)}`
    : connected
      ? 'Click Refresh to sample live GPU VRAM.'
      : 'Attach to a live Ravia app to inspect VRAM.';
  container.appendChild(createSubToolbar(summary, [{ label: 'Refresh', onClick: callbacks.onRefresh }]));

  if (!vram) {
    container.appendChild(emptyState(connected ? 'No VRAM snapshot yet.' : 'Disconnected.'));
    return;
  }

  const list = document.createElement('div');
  list.className = 'vram-list';
  for (const row of buildVramBucketRows(vram)) {
    const card = document.createElement('div');
    card.className = 'vram-card';

    const header = document.createElement('div');
    header.className = 'vram-row-header';
    const title = document.createElement('span');
    title.className = 'vram-label';
    title.textContent = row.label;
    const val = document.createElement('span');
    val.className = 'vram-value';
    val.textContent =
      row.budgetBytes > 0
        ? `${formatBytes(row.usedBytes)} / ${formatBytes(row.budgetBytes)} (${row.utilizationPct.toFixed(1)}%)`
        : formatBytes(row.usedBytes);
    header.append(title, val);

    const meter = document.createElement('div');
    meter.className = 'vram-meter';
    const fill = document.createElement('div');
    fill.className = 'vram-meter-fill';
    fill.style.width = `${Math.min(100, row.utilizationPct).toFixed(1)}%`;
    meter.appendChild(fill);

    const meta = document.createElement('div');
    meta.className = 'vram-meta';
    meta.textContent = row.detail;

    card.append(header, meter, meta);
    list.appendChild(card);
  }
  container.appendChild(list);
}

export function renderNetworkTab(
  container: HTMLElement,
  connected: boolean,
  network: DiagnosticsNetworkSnapshot | null,
  selectedSeq: number | null,
  onSelectSeq: (seq: number) => void,
  callbacks: ProfilerViewCallbacks,
): void {
  container.innerHTML = '';
  const requests = network?.requests ?? [];
  const summary = network
    ? `Captured: ${network.totalCapturedCount} · Buffered: ${requests.length}`
    : connected
      ? 'Wrap HttpClient with RaviaDiagnosticsRegistry.WrapHttpHandler to inspect HTTP traffic.'
      : 'Attach to a live Ravia app to inspect HTTP traffic.';
  container.appendChild(
    createSubToolbar(summary, [
      { label: 'Refresh', onClick: callbacks.onRefresh },
      { label: 'Clear', onClick: callbacks.onClearNetwork },
    ]),
  );

  if (requests.length === 0) {
    container.appendChild(emptyState(connected ? 'No HTTP requests captured.' : 'Disconnected.'));
    return;
  }

  const split = document.createElement('div');
  split.className = 'net-split';

  const listPane = document.createElement('div');
  listPane.className = 'net-list-pane';
  const tbl = document.createElement('table');
  tbl.className = 'data-table';
  tbl.appendChild(tableHead(['Method', 'Status', 'Duration', 'Size', 'URL']));
  const tbody = document.createElement('tbody');

  let selectedRecord: DiagnosticsHttpRecord | null = null;
  for (const req of [...requests].reverse()) {
    if (req.sequence === selectedSeq) {
      selectedRecord = req;
    }
    const tr = document.createElement('tr');
    tr.className = req.sequence === selectedSeq ? 'net-row selected' : 'net-row';
    tr.addEventListener('click', () => onSelectSeq(req.sequence));

    const tdMethod = document.createElement('td');
    tdMethod.textContent = req.method;
    const tdStatus = document.createElement('td');
    const chip = document.createElement('span');
    chip.className = `status-chip ${classifyHttpStatus(req.statusCode, req.error)}`;
    chip.textContent = req.error ? 'ERR' : String(req.statusCode);
    tdStatus.appendChild(chip);
    const tdDur = document.createElement('td');
    tdDur.textContent = `${req.durationMs.toFixed(1)}ms`;
    const tdSize = document.createElement('td');
    tdSize.textContent = formatBytes(req.responseBytes);
    const tdUrl = document.createElement('td');
    tdUrl.textContent = truncateUrl(req.url, 64);
    tdUrl.title = req.url;

    tr.append(tdMethod, tdStatus, tdDur, tdSize, tdUrl);
    tbody.appendChild(tr);
  }
  tbl.appendChild(tbody);
  listPane.appendChild(tbl);
  split.appendChild(listPane);

  const detailPane = document.createElement('div');
  detailPane.className = 'net-detail-pane';
  if (!selectedRecord) {
    selectedRecord = requests[requests.length - 1] ?? null;
  }
  if (selectedRecord) {
    renderNetworkDetail(detailPane, selectedRecord);
  }
  split.appendChild(detailPane);
  container.appendChild(split);
}

function renderNetworkDetail(pane: HTMLElement, rec: DiagnosticsHttpRecord): void {
  const title = document.createElement('div');
  title.className = 'section-title';
  title.textContent = `${rec.method} ${rec.url}`;
  pane.appendChild(title);

  if (rec.error) {
    const errEl = document.createElement('div');
    errEl.className = 'error-inline';
    errEl.textContent = `Error: ${rec.error}`;
    pane.appendChild(errEl);
  }

  pane.appendChild(sectionHeader(`Request Headers (${rec.requestHeaders.length})`));
  pane.appendChild(buildHeaderTable(rec.requestHeaders));

  pane.appendChild(sectionHeader(`Response Headers (${rec.responseHeaders.length})`));
  pane.appendChild(buildHeaderTable(rec.responseHeaders));

  if (rec.requestBodyPreview) {
    pane.appendChild(sectionHeader('Request Body Preview'));
    const pre = document.createElement('pre');
    pre.className = 'body-preview';
    pre.textContent = rec.requestBodyPreview;
    pane.appendChild(pre);
  }

  if (rec.responseBodyPreview) {
    pane.appendChild(sectionHeader(rec.bodyTruncated ? 'Response Body Preview (truncated)' : 'Response Body Preview'));
    const pre = document.createElement('pre');
    pre.className = 'body-preview';
    pre.textContent = rec.responseBodyPreview;
    pane.appendChild(pre);
  }
}

function buildHeaderTable(headers: Array<{ name: string; value: string }>): HTMLElement {
  if (headers.length === 0) {
    return emptyState('None');
  }
  const tbl = document.createElement('table');
  tbl.className = 'kv-table';
  for (const h of headers) {
    const tr = document.createElement('tr');
    const tdK = document.createElement('td');
    tdK.className = 'kv-key';
    tdK.textContent = h.name;
    const tdV = document.createElement('td');
    tdV.textContent = h.value;
    tr.append(tdK, tdV);
    tbl.appendChild(tr);
  }
  return tbl;
}

function makePhaseSegment(cls: string, pct: number): HTMLElement {
  const seg = document.createElement('div');
  seg.className = `phase-seg ${cls}`;
  seg.style.height = `${Math.max(0, pct).toFixed(1)}%`;
  return seg;
}

function createSubToolbar(summary: string, buttons: Array<{ label: string; onClick: () => void }>): HTMLElement {
  const bar = document.createElement('div');
  bar.className = 'sub-toolbar';
  const span = document.createElement('span');
  span.className = 'sub-summary';
  span.textContent = summary;
  bar.appendChild(span);

  const group = document.createElement('div');
  group.className = 'sub-actions';
  for (const b of buttons) {
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.className = 'btn';
    btn.textContent = b.label;
    btn.addEventListener('click', b.onClick);
    group.appendChild(btn);
  }
  bar.appendChild(group);
  return bar;
}

function sectionHeader(text: string): HTMLElement {
  const d = document.createElement('div');
  d.className = 'section-title';
  d.textContent = text;
  return d;
}

function tableHead(cols: string[]): HTMLElement {
  const thead = document.createElement('thead');
  const tr = document.createElement('tr');
  for (const c of cols) {
    const th = document.createElement('th');
    th.textContent = c;
    tr.appendChild(th);
  }
  thead.appendChild(tr);
  return thead;
}

function emptyState(text: string): HTMLElement {
  const d = document.createElement('div');
  d.className = 'empty-inline';
  d.textContent = text;
  return d;
}
