import http from 'k6/http';
import { check } from 'k6';

// Open model: requests ARRIVE at a fixed rate, whether or not the shop keeps up (Lab 22 explains why this matters).
export const options = {
  scenarios: {
    checkout: {
      executor: 'constant-arrival-rate',
      rate: Number(__ENV.RATE || 500), timeUnit: '1s', duration: __ENV.DURATION || '20s',
      preAllocatedVUs: 100, maxVUs: 1000,
    },
  },
  summaryTrendStats: ['avg', 'p(50)', 'p(95)', 'p(99)', 'max'],
};

const body = JSON.stringify({ sku: 'PHONE', quantity: 1 });
const params = { headers: { 'Content-Type': 'application/json' } };

export default function () {
  const res = http.post(`${__ENV.TARGET}/checkout`, body, params);
  check(res, { 'order placed': r => r.status === 200 });
}
