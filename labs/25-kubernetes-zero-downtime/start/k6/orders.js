// Customers who keep ordering while something happens to the cluster. An open model: they do not wait for each other (Lab 22).
// Two ways in: through the gateway, and straight to the Service, as another service in the cluster would do it.
import http from 'k6/http';

const way = (name) => ({ executor: 'constant-arrival-rate', rate: 50, timeUnit: '1s', duration: __ENV.DURATION || '40s',
  preAllocatedVUs: 120, maxVUs: 600, exec: name });
export const options = {
  scenarios: { gateway: way('gateway'), service: way('service') },
  summaryTrendStats: ['med', 'p(95)', 'max'],
};

// The app explains itself in "detail" (problem+json), Envoy in plain text, and without any answer k6 names the error.
function reason(answer) {
  if (answer.status === 0) return answer.error.replace(/^.*: /, '');
  const body = answer.body || '';
  const text = body.startsWith('{') ? JSON.parse(body).detail : body;
  return `${answer.status} ${text}`.slice(0, 160).replace(/["\\\s]+/g, ' ');
}
function order(name, address, params) {
  const answer = http.post(`${address}/orders`, '', { timeout: '10s', ...params });
  if (answer.status !== 201) console.warn(`${name} | ${reason(answer)}`);
}
export function gateway() { order('gateway', 'http://sf25-control-plane:30080'); }
// A new connection for every call, so that every call chooses a pod again.
export function service() { order('service', 'http://sf25-control-plane:30081', { headers: { Connection: 'close' } }); }

export function handleSummary(data) {
  const dropped = data.metrics.dropped_iterations;
  return { stdout: `SUMMARY ${data.metrics.http_reqs.values.count} ${data.metrics.http_req_failed.values.passes} ${dropped ? dropped.values.count : 0}\n` };
}
