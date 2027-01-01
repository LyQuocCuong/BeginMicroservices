import http from 'k6/http';
import { Counter, Trend } from 'k6/metrics';

const seconds = Number(__ENV.SECONDS || 20);
export const options = {
  scenarios: { customers: { executor: 'constant-arrival-rate', rate: Number(__ENV.RATE || 200), timeUnit: '1s', duration: `${seconds}s`, preAllocatedVUs: 100, maxVUs: 400 } },
  summaryTrendStats: ['med', 'p(95)', 'p(99)', 'max'],
};
const good = new Counter('good'), bad = new Counter('bad'), payment = new Trend('payment', true);

export default function () {
  const answer = http.post(`${__ENV.SHOP}/orders`, JSON.stringify({ customer: 'load@example.com', card: '4111111111111111', amount: 10 }), { headers: { 'Content-Type': 'application/json' }, timeout: '10s' });
  (answer.status === 201 ? good : bad).add(1);
  const time = /dur=([\d.]+)/.exec(answer.headers['Server-Timing'] || '');
  if (time) payment.add(Number(time[1]));
}

export function handleSummary({ metrics }) {
  const count = (name) => (metrics[name] ? metrics[name].values.count : 0);
  const times = (name) => ['med', 'p(95)', 'p(99)', 'max'].map((q) => (metrics[name] ? metrics[name].values[q].toFixed(2) : '-')).join(' ');
  return { stdout: `SUMMARY ${count('good')} ${count('bad')} ${times('http_req_duration')} ${times('payment')}\n` };
}
