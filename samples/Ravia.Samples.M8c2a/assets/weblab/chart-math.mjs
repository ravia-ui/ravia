export function normalizeSeries(values) {
  if (!Array.isArray(values) || values.length === 0) {
    return [];
  }

  const max = Math.max(...values, 1);
  return values.map((value, index) => ({
    index,
    value,
    percent: Math.max(12, Math.round((value / max) * 100)),
  }));
}

export function summarizeSeries(values) {
  if (!Array.isArray(values) || values.length === 0) {
    return { count: 0, avg: 0, peak: 0 };
  }

  let sum = 0;
  let peak = values[0];
  for (const v of values) {
    sum += v;
    if (v > peak) {
      peak = v;
    }
  }

  return {
    count: values.length,
    avg: Math.round((sum / values.length) * 10) / 10,
    peak,
  };
}
