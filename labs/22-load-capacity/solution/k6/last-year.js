// The test of last year, as it was found. "Black Friday brings 100 customers per second, so we test with 100 users."
// Closed model: 100 people sit in the shop, and a new one comes in only when another one leaves.
import { visit, promise, manyReplicas, report } from './lib/visit.js';

export const options = {
  ...manyReplicas,
  scenarios: {
    users: { executor: 'constant-vus', vus: Number(__ENV.VUS || 100), duration: __ENV.DURATION || '40s' },
  },
  thresholds: promise,
};

export default visit;
export const handleSummary = report('last-year');
