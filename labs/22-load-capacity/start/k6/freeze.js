// The same shop, the same pause of 3 seconds, the same 50 requests per second on paper. Only the model differs: MODEL=closed or MODEL=open.
import http from 'k6/http';
import { sleep } from 'k6';
import { report } from './lib/visit.js';

const shop = __ENV.SHOP || 'http://shop:8080';

const scenarios = {
  closed: { executor: 'constant-vus', vus: 10, duration: '30s', exec: 'polite' },
  open: { executor: 'constant-arrival-rate', rate: 50, timeUnit: '1s', duration: '30s', preAllocatedVUs: 300, exec: 'impatient' },
};

export const options = {
  scenarios: {
    requests: scenarios[__ENV.MODEL || 'open'],
    pause: { executor: 'shared-iterations', vus: 1, iterations: 1, startTime: '15s', exec: 'pause' },
  },
  summaryTrendStats: ['med', 'p(95)', 'p(99)', 'max'],
  thresholds: { 'http_req_duration{name:page}': ['p(99)<500'] },
};

const page = () => http.get(`${shop}/products/1`, { tags: { name: 'page' } });

export function impatient() { page(); }

export function polite() {                                 // 10 users, each 5 times per second: 50 per second, as long as nothing is slow
  const took = page().timings.duration / 1000;
  sleep(Math.max(0, 0.2 - took));
}

export function pause() { http.put(`${shop}/admin/freeze/3000`, null, { tags: { name: 'pause' } }); }

export const handleSummary = report(`freeze-${__ENV.MODEL || 'open'}`);
