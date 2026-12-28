// Customers look at the products and order one, all the time. After BURST seconds, 100 of them come at the same moment.
import http from 'k6/http';

const seconds = Number(__ENV.SECONDS || 60);
const burst = Number(__ENV.BURST || 0);
const customers = { executor: 'constant-arrival-rate', rate: 30, timeUnit: '1s', duration: `${seconds}s`, preAllocatedVUs: 50, maxVUs: 300 };
const crowd = { executor: 'per-vu-iterations', vus: 100, iterations: 3, startTime: `${burst}s`, maxDuration: '20s' };
export const options = { noConnectionReuse: true, scenarios: burst ? { customers, crowd } : { customers } };

const headers = { 'Content-Type': 'application/json' };

function complain(what, answer) { console.warn(`FAILED ${what} ${answer.status} after ${Math.floor((Date.now() - __ENV.STARTED * 1000) / 1000)}`); }

export default function () {
  const products = http.get(`${__ENV.CATALOG}/products`, { timeout: '10s' });
  if (products.status !== 200) complain('look', products);
  const order = http.post(`${__ENV.ORDERING}/orders`, JSON.stringify({ product: 'tea cup', email: 'an@example.com' }), { timeout: '10s', headers });
  if (order.status !== 201) complain('order', order);
}

export function handleSummary(data) { return { stdout: `SUMMARY ${data.metrics.http_reqs.values.count}\n` }; }
