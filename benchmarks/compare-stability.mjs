import fs from "node:fs";

const [suiteFile, soakFile, browserFile, hardwareFile, previousFile, destination] = process.argv.slice(2);
if (!destination) throw Error("Usage: node compare-stability.mjs suite.json soak.json browser.json hardware.json task07.json output.json");
const read = path => JSON.parse(fs.readFileSync(path, "utf8"));
const [suite, soak, browser, hardware, previous] = [suiteFile, soakFile, browserFile, hardwareFile, previousFile].map(read);

function summary(values) {
  const sorted = values.filter(value => Number.isFinite(value)).toSorted((a, b) => a - b);
  if (!sorted.length) return null;
  const center = (sorted.length - 1) / 2;
  return { median: (sorted[Math.floor(center)] + sorted[Math.ceil(center)]) / 2,
    min: sorted[0], max: sorted.at(-1), repetitions: sorted.length };
}

const selectors = {
  commandMedianMs: row => row.commandsMs.median,
  commandP95Ms: row => row.commandsMs.p95,
  commandP99Ms: row => row.commandsMs.p99,
  deliveryP95Ms: row => row.actionToUpdateMs.p95,
  deliveryP99Ms: row => row.actionToUpdateMs.p99,
  syncP95Ms: row => row.syncMs.p95,
  reconnectMedianMs: row => row.reconnectMs.median,
  reconnectP95Ms: row => row.reconnectMs.p95,
  commandsPerSecond: row => row.commandsPerSecond,
  activeMs: row => row.activeMs,
  setupMs: row => row.setupMs,
  pushJsonBytes: row => row.pushJsonBytes,
  pollResponseBytes: row => row.transport === "LongPolling" ? row.pollResponseBytes : null,
  serverCpuMs: row => row.serverEnd.cpuMs - row.serverStart.cpuMs,
  clientCpuMs: row => row.client.cpuMs,
  serverAllocBytes: row => row.serverEnd.allocatedBytes - row.serverStart.allocatedBytes,
  clientAllocBytes: row => row.client.allocatedBytes,
  serverWorkingPeakBytes: row => row.serverPeak.workingSetBytes,
  serverManagedPeakBytes: row => row.serverPeak.managedBytes,
  clientWorkingBytes: row => row.client.workingSetBytes,
  clientManagedBytes: row => row.client.managedBytes,
  serverGen0: row => row.serverEnd.gen0 - row.serverStart.gen0,
  serverGen1: row => row.serverEnd.gen1 - row.serverStart.gen1,
  serverGen2: row => row.serverEnd.gen2 - row.serverStart.gen2,
  sql: row => row.serverEnd.sql - row.serverStart.sql,
  sqlMs: row => row.serverEnd.sqlMs - row.serverStart.sqlMs,
  sessionSql: row => row.serverEnd.sessionSql - row.serverStart.sessionSql,
  sessionSqlMs: row => row.serverEnd.sessionSqlMs - row.serverStart.sessionSqlMs,
  threadPoolPending: row => row.serverPeak.threadPoolPending,
  heldGates: row => row.serverPeak.heldGates,
  maxQueuedPerConnection: row => row.serverPeak.maxQueued,
  maxHistory: row => row.maxHistory
};
function describe(rows) {
  const totals = {
    runs: rows.length,
    attemptedRooms: rows.reduce((sum, row) => sum + row.rooms, 0),
    completedRooms: rows.reduce((sum, row) => sum + row.completed, 0),
    commands: rows.reduce((sum, row) => sum + row.commands, 0),
    reconnects: rows.reduce((sum, row) => sum + row.reconnectMs.samples, 0),
    errors: rows.reduce((sum, row) => sum + row.errors.length, 0)
  };
  return { totals, failuresPerRoom: totals.errors / totals.attemptedRooms,
    metrics: Object.fromEntries(Object.entries(selectors).map(([name, select]) => [name, summary(rows.map(select))])) };
}
const groups = Object.groupBy(suite.rows, row => row.name.replace(/\/\d+$/, ""));
const scenarios = Object.fromEntries(Object.entries(groups).map(([name, rows]) => [name, describe(rows)]));
const before = scenarios["poll/25/burst"], after = scenarios["ws/25/burst"];
const comparison = Object.fromEntries(Object.keys(selectors).flatMap(key => {
  const a = before?.metrics[key], b = after?.metrics[key];
  if (!a || !b) return [];
  const change = b.median - a.median;
  return [[key, { longPolling: a, webSockets: b, change, percent: a.median ? change / a.median * 100 : null,
    overlap: a.min <= b.max && b.min <= a.max }]];
}));
const task07Context = Object.fromEntries([25, 50, 100].map(level => {
  const old = previous.scenarios["load/" + level + "/burst"];
  return [level, old.after.map(row => ({ commandP95Ms: row.result.invocationMs.p95,
    deliveryP95Ms: row.result.actionToUpdateMs.p95, commandsPerSecond: row.result.commandsPerSecond,
    errors: row.result.failures }))];
}));

fs.writeFileSync(destination, JSON.stringify({
  task: "07.1", dateUtc: suite.startedUtc, hardware, suite, soak, browser, scenarios,
  soakSummary: describe(soak.rows), transportComparison25: comparison, task07Context,
  units: { suffixMs: "ms", suffixBytes: "bytes", durationSeconds: "s", commandsPerSecond: "commands/s",
    failuresPerRoom: "fraction", unnamedCountMetrics: "count" },
  limitations: [
    "Direct clients exercise Kestrel and SignalR. Full Blazor and renderer metrics come from the independent two-player Edge scenario.",
    "SQL time sums command durations, which may overlap. Session SQL is an observational classification by UserSessions references.",
    "Runtime and queue peaks are sampled every 600 ms and can understate transient peaks. Gates are observed as held; individual wait durations are not measured.",
    "Push and command bytes are JSON payloads. LongPolling response bodies and the throttled link's TCP bytes are distinct metrics.",
    "Task 07 used co-located TestServer clients and a different workload. Those rows are diagnostic context, not a controlled product before/after comparison."
  ]
}, null, 2) + "\n");
