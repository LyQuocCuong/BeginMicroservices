// Where does it break? More customers every second, until the promise is broken. Then stop: what comes after that is known.
import exec from 'k6/execution';
import { visit, promise, manyReplicas, report } from './lib/visit.js';

const to = Number(__ENV.TO || 200);
const seconds = Number(__ENV.SECONDS || 60);

// k6 computes a percentile over the WHOLE test. The good first half would hide for a long time that the second half is broken.
// So every customer gets a label, "I came when there were up to 60 per second", and each label has to keep the promise by itself.
const steps = 10;
const rateOf = (step) => Math.round((to * (step + 1)) / steps);
const orStop = (thresholds) => thresholds.map((threshold) => ({ threshold, abortOnFail: true, delayAbortEval: '10s' }));

const thresholds = { ...promise, dropped_iterations: orStop(['count==0']) };
for (let step = 0; step < steps; step++) {
  for (const name of ['browse', 'checkout']) {
    thresholds[`http_req_duration{name:${name},rate:${rateOf(step)}}`] = orStop(promise[`http_req_duration{name:${name}}`]);
  }
}

export const options = {
  ...manyReplicas,
  scenarios: {
    customers: {
      executor: 'ramping-arrival-rate',
      startRate: 1,
      timeUnit: '1s',
      stages: [{ target: to, duration: `${seconds}s` }],
      preAllocatedVUs: to * 10,
    },
  },
  thresholds,
};

export default function () {
  exec.vu.metrics.tags.rate = String(rateOf(Math.min(steps - 1, Math.floor(exec.scenario.progress * steps))));
  visit();
}

export const handleSummary = report('breakpoint');
