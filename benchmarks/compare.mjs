import fs from "node:fs/promises";

const [beforeFile, afterFile, environmentFile, output, browserBefore, browserAfter, phasesBefore, phasesAfter, importBefore, importAfter] = process.argv.slice(2);
if (!output) throw new Error("Usage: node benchmarks/compare.mjs before.json after.json environment.json output.json [browser-before.json browser-after.json] [phases-before.json phases-after.json] [import-before.json import-after.json]");
const read = async file => JSON.parse(await fs.readFile(file, "utf8"));
const [before, after, hardware] = await Promise.all([read(beforeFile), read(afterFile), read(environmentFile)]);

function flatten(object, path = "", values = new Map()) {
  for (const [key, value] of Object.entries(object ?? {})) {
    const field = path ? `${path}.${key}` : key;
    if (typeof value === "number") values.set(field, value);
    else if (value && typeof value === "object" && !Array.isArray(value)) flatten(value, field, values);
  }
  return values;
}
function group(samples) {
  const grouped = new Map();
  for (const row of samples) {
    const fields = flatten(row);
    if (row.cpuMs > 0 && row.elapsedMs > 0) fields.set("cpuEquivalentLogicalCores", row.cpuMs / row.elapsedMs);
    for (const [key, value] of fields) {
      if (!grouped.has(key)) grouped.set(key, []);
      grouped.get(key).push(value);
    }
  }
  return grouped;
}
function stats(values) {
  const sorted = values.toSorted((a, b) => a - b);
  return { median: (sorted[Math.floor((sorted.length - 1) / 2)] + sorted[Math.floor(sorted.length / 2)]) / 2,
    min: sorted[0], max: sorted.at(-1), repetitions: sorted.length };
}
function unit(field) {
  if (field.includes("Ms")) return "ms";
  if (field.includes("Bytes")) return "bytes";
  if (/\.(TaskDuration|ScriptDuration|LayoutDuration)$/.test(field)) return "s";
  if (field.endsWith(".JSHeapUsedSize")) return "bytes";
  if (field.endsWith("commandsPerSecond")) return "commands/s";
  if (field === "cpuEquivalentLogicalCores") return "logical-core equivalents";
  if (field.endsWith("Duration")) return "s";
  return "count";
}
function compare(left, right) {
  const a = group(left), b = group(right);
  return Object.fromEntries([...a].flatMap(([key, values]) => {
    if (!b.has(key)) return [];
    const old = stats(values), current = stats(b.get(key));
    const difference = current.median - old.median;
    return [[key, { unit: unit(key), before: old, after: current, difference,
      percent: old.median === 0 ? null : difference / old.median * 100,
      rangesOverlap: !(old.max < current.min || current.max < old.min) }]];
  }));
}
const scenarios = {};
for (const name of new Set([...Object.keys(before.results), ...Object.keys(after.results)])) {
  const a = before.results[name], b = after.results[name];
  const rows = values => Array.isArray(values) ? values : [values];
  scenarios[name] = { before: a ?? null, after: b ?? null, differences: a && b ? compare(rows(a), rows(b)) : null };
  if (name === "churn" && a && b) {
    scenarios[name].cycleDifferences = compare(a.cycles.map(cycle => cycle.sample), b.cycles.map(cycle => cycle.sample));
  }
}
let browser = null;
if (browserBefore && browserAfter) {
  const [a, b] = await Promise.all([read(browserBefore), read(browserAfter)]);
  const comparable = value => ({
    catalog: value.catalog,
    history: value.history,
    reload: value.reload,
    socketRecoveryMs: value.socketRecoveryMs,
    performanceByContext: Object.fromEntries((value.history?.performanceAfter ?? []).map((end, i) => [
      i === 0 ? "actor" : "peer",
      Object.fromEntries(Object.entries(end).map(([key, measured]) => [key,
        key.endsWith("Duration") ? measured - value.history.performanceBefore[i][key] : measured]))
    ]))
  });
  browser = { before: a, after: b, differences: compare([comparable(a)], [comparable(b)]), modality: "real Edge WebSocket and Blazor circuits" };
}
const meta = ({ results, plans, ...fields }) => fields;
let importRetest = null;
if (importBefore && importAfter) {
  const [a, b] = await Promise.all([read(importBefore), read(importAfter)]);
  importRetest = { before: meta(a), after: meta(b),
    fullRunNote: "The full comparative run used 64-row value lists. These trials are retained separately from the final import comparison.",
    fullRun: {} };
  for (const [name, rows] of Object.entries(a.results)) {
    importRetest.fullRun[name] = scenarios[name];
    scenarios[name] = { before: rows, after: b.results[name], differences: compare(rows, b.results[name]) };
  }
}
let phases = null;
if (phasesBefore && phasesAfter) {
  const [a, b] = await Promise.all([read(phasesBefore), read(phasesAfter)]);
  phases = { before: meta(a), after: meta(b), samples: Object.fromEntries(Object.entries(a.results).map(([name, rows]) =>
    [name, { before: rows, after: b.results[name], differences: compare(rows, b.results[name]) }])) };
}
await fs.writeFile(output, JSON.stringify({ schemaVersion: 1, dateUtc: before.startedUtc, hardware, before: meta(before), after: meta(after),
  plans: { before: before.plans, after: after.plans }, scenarios, browser, phases, importRetest,
  limitations: ["Host and direct SignalR clients share the benchmark process. Process CPU and memory include both.",
    "Transport bytes are LongPolling HTTP bodies. Browser bytes are WebSocket payloads observed by DevTools, excluding transport headers.",
    "Project/serialization microbenchmarks omit board cards to isolate log scaling. No private fixtures or tokens are exported.",
    "Percentiles use nearest rank at 20 samples for p95 and 100 for p99. Overlapping ranges are not asserted as gains.",
    "Comparisons describe this workstation, not production capacity. Synthetic backpressure is covered by the deterministic integration suite."] }, null, 2) + "\n");
