// Customers who want to pay. 1 of 12 has a card with 19 digits (many domestic cards do), the others have 16 digits.
import http from 'k6/http';
import { Counter } from 'k6/metrics';

export const options = {
  scenarios: { customers: { executor: 'constant-arrival-rate', rate: Number(__ENV.RATE || 200), timeUnit: '1s', duration: '20m', preAllocatedVUs: 200 } },
};
const counts = {};
for (const release of ['old', 'new']) for (const what of ['paid', 'bank', 'card', 'error']) counts[`${release}_${what}`] = new Counter(`${release}_${what}`);

export default function () {
  const customer = 1 + Math.floor(Math.random() * 5000);
  const card = customer % 12 === 0 ? '9704360000000000018' : '4111111111111111';
  const answer = http.post(`${__ENV.SHOP}/checkout`, JSON.stringify({ customer: `c${customer}`, card, amount: 100 }), { headers: { 'Content-Type': 'application/json' }, timeout: '5s' });
  const release = answer.headers['X-Release'] === __ENV.NEW ? 'new' : 'old';
  counts[`${release}_${answer.status !== 200 ? 'error' : answer.json('reason') || 'paid'}`].add(1);
}

export function handleSummary(data) {
  const numbers = Object.keys(counts).map((name) => `${name}=${data.metrics[name] ? data.metrics[name].values.count : 0}`);
  return { stdout: `SUMMARY ${numbers.join(' ')}\n` };
}
