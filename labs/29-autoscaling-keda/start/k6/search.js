// A few customers search all the time. From second 15 on there is a wave of them.
import http from 'k6/http';

const wave = Number(__ENV.WAVE || 10);
const always = { executor: 'constant-arrival-rate', rate: 10, timeUnit: '1s', duration: `${15 + wave + 15}s`, preAllocatedVUs: 50, maxVUs: 100 };
const crowd = { executor: 'constant-arrival-rate', rate: Number(__ENV.RATE || 200), timeUnit: '1s', startTime: '15s', duration: `${wave}s`, preAllocatedVUs: 1000 };
export const options = { noConnectionReuse: true, scenarios: { always, crowd } };

export default function () {
  const second = Math.floor((Date.now() - __ENV.STARTED * 1000) / 1000);
  const answer = http.get(`${__ENV.CATALOG}/search?q=grean%20tee%20cup`, { timeout: '5s' });
  if (answer.status !== 200) console.warn(`BAD failed ${second}`);
  else if (answer.timings.duration > 1000) console.warn(`BAD slow ${second}`);
}

export function handleSummary(data) {
  const dropped = data.metrics.dropped_iterations ? data.metrics.dropped_iterations.values.count : 0;
  return { stdout: `SUMMARY ${data.metrics.http_reqs.values.count} ${dropped} ${Math.round(data.metrics.http_req_duration.values['p(95)'])}\n` };
}
