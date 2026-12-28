// Customers order and look at their order right away, while something happens to the environment.
import http from 'k6/http';

export const options = {
  // A new connection for every call. An open one stays with its pod until that pod leaves; a gateway would take care of that (Lab 25).
  noConnectionReuse: true,
  scenarios: { customers: { executor: 'constant-arrival-rate', rate: 30, timeUnit: '1s', duration: __ENV.DURATION || '60s', preAllocatedVUs: 50, maxVUs: 300 } },
};
const contact = '+84 900 000 000';
const headers = { 'Content-Type': 'application/json' };

function complain(what, answer) { console.warn(`${what} | ${answer.status} ${answer.error || ''}`); }

export default function () {
  const order = http.post(`${__ENV.SHOP}/orders`, JSON.stringify({ contact }), { timeout: '10s', headers });
  if (order.status !== 201) return complain('order', order);
  const seen = http.get(`${__ENV.SHOP}/orders/${order.json('id')}`, { timeout: '10s', tags: { name: 'order' } });
  if (seen.status !== 200) return complain('look', seen);
  if (seen.json('contact') !== contact) console.warn('look | the contact is missing');
}

export function handleSummary(data) {
  const dropped = data.metrics.dropped_iterations;
  return { stdout: `SUMMARY ${data.metrics.iterations.values.count} ${dropped ? dropped.values.count : 0}\n` };
}
