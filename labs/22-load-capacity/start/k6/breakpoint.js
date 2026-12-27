// Where does it break? More customers every second, until the promise is broken.
// TODO Lab 22 (3):
//   - ramping-arrival-rate: startRate 1, timeUnit '1s', and one stage that climbs to `to` visits per second in `seconds` seconds.
//   - k6 computes a percentile over the WHOLE test, so the good first half hides that the second half is broken. Cut the climb
//     into 10 steps: exec.scenario.progress (0 to 1, from 'k6/execution') tells which one it is, and before each visit
//     exec.vu.metrics.tags.rate = '60' marks the customers who came when there were up to 60 per second.
//   - Each step keeps the promise by itself: thresholds 'http_req_duration{name:browse,rate:60}' and the same for checkout.
//   - These, and dropped_iterations 'count==0', stop the test: { threshold: '...', abortOnFail: true, delayAbortEval: '10s' }.
import { visit, promise, manyReplicas, report } from './lib/visit.js';

const to = Number(__ENV.TO || 200);
const seconds = Number(__ENV.SECONDS || 60);

export const options = {
  ...manyReplicas,
  scenarios: {
    customers: { executor: 'ramping-vus', startVUs: 1, stages: [{ target: to, duration: `${seconds}s` }] },
  },
  thresholds: promise,
};

export default visit;
export const handleSummary = report('breakpoint');
