// One chat message per iteration, against Fors, Bifrost, eneo, or the fake LLM directly (the floor).
//
//   TARGET   fors | bifrost | eneo | fake
//   STREAM   true | false
//   VUS      concurrent clients        DURATION  e.g. 30s
//   OUT      results file name         KEY       Fors or Bifrost virtual key (TARGET=fors|bifrost)
//   BIFROST_MODEL  model sent to Bifrost (default fake-chat: no provider prefix, so the virtual key's providers route it)
//   ENEO_KEY, ENEO_ASSISTANT   eneo service API key and its assistant (lib.sh with ENEO_AUTH=apikey): messages are sent
//            the way an external application sends them. Without them: as the signed-in default user, like eneo's web app.
//   FORS_TARGETS  comma-separated gateway base URLs (scale-out.sh): client n sends to URL n mod count. Default: one gateway.
//   PROMPT_KB  size of the conversation sent before the question, about (default 0: only the question). Not for eneo.
//   NO_REUSE true: a new connection per message. eneo's gunicorn workers each accept a burst of new connections, so
//            with kept-alive connections a few workers can end up with every client while the rest stay idle.
//
// Every response is checked: status 200 and the fake LLM's answer in the body, so a platform that fails fast (or
// returns an error inside an SSE stream) cannot look faster than it is.
import http from 'k6/http';
import { check, fail } from 'k6';

const TARGET = __ENV.TARGET;
const STREAM = __ENV.STREAM === 'true';
const QUESTION = 'Vilka handlingar behöver jag skicka in för att ansöka om bygglov för ett uterum, och hur lång är handläggningstiden?';
const ANSWER_MARKER = 'testsvar'; // one word: streamed answers arrive one word per event

// Turns of about 2 KB with Swedish letters, quotes and line breaks, as pasted documents and long conversations have.
const PARAGRAPH = 'Kommunfullmäktige beslutade att anta detaljplanen för området med ändringar enligt "samrådsredogörelsen".\n'.repeat(20);
const HISTORY = Array.from({ length: Math.ceil(Number(__ENV.PROMPT_KB || 0) / 2) }, (_, i) => (
  { role: i % 2 ? 'assistant' : 'user', content: `Dokument ${i}: ${PARAGRAPH}`.slice(0, 2000) }));

const BASE = {
  fors: 'http://fors-gateway:8080',
  bifrost: 'http://bifrost:8080',
  eneo: 'http://eneo-backend:8000/api/v1',
  fake: 'http://fake-llm:8080',
}[TARGET];

const FORS_BASES = (__ENV.FORS_TARGETS || '').split(',').filter(Boolean);

export const options = {
  scenarios: {
    load: {
      executor: 'constant-vus',
      vus: Number(__ENV.VUS || 1),
      duration: __ENV.DURATION || '30s',
      gracefulStop: '30s',
    },
  },
  summaryTrendStats: ['avg', 'min', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
  discardResponseBodies: false,
  noConnectionReuse: __ENV.NO_REUSE === 'true',
};

export function setup() {
  if (!BASE) {
    fail(`Unknown TARGET '${TARGET}'`);
  }

  if (TARGET !== 'eneo') {
    // Bifrost's bare proxy (bifrost/config-bare.json) has no virtual keys: a key it does not know is refused, so none is sent.
    return { headers: TARGET === 'fors' || (TARGET === 'bifrost' && __ENV.KEY) ? { Authorization: `Bearer ${__ENV.KEY}` } : {} };
  }

  // eneo through a service API key: no login, the key's assistant.
  if (__ENV.ENEO_KEY) {
    return { headers: { 'X-API-Key': __ENV.ENEO_KEY }, assistantId: __ENV.ENEO_ASSISTANT };
  }

  // eneo as a signed-in user: one password login (OAuth2 password flow), then the user's personal assistant.
  const login = http.post(`${BASE}/users/login/token/`, { username: 'compare@example.com', password: 'ComparePassword123!' });
  if (login.status !== 200) {
    fail(`eneo login failed: ${login.status} ${login.body}`);
  }

  const headers = { Authorization: `Bearer ${login.json('access_token')}` };
  const space = http.get(`${BASE}/spaces/type/personal/`, { headers });
  const assistantId = space.json('default_assistant.id');
  if (!assistantId) {
    fail(`eneo personal assistant not found: ${space.status} ${space.body}`);
  }

  return { headers, assistantId };
}

export default function (data) {
  const headers = { ...data.headers, 'Content-Type': 'application/json' };
  const body = TARGET === 'eneo'
    // A new conversation per message, like a single gateway call (continuing one would grow the prompt every turn).
    ? { assistant_id: data.assistantId, question: QUESTION, stream: STREAM }
    : { model: { fors: 'fors/chat', bifrost: __ENV.BIFROST_MODEL || 'fake-chat' }[TARGET] || 'fake-chat', messages: [...HISTORY, { role: 'user', content: QUESTION }], max_tokens: 400, stream: STREAM };
  const path = TARGET === 'eneo' ? '/conversations/' : '/v1/chat/completions';

  const base = TARGET === 'fors' && FORS_BASES.length > 0 ? FORS_BASES[(__VU - 1) % FORS_BASES.length] : BASE;
  const res = http.post(`${base}${path}`, JSON.stringify(body), { headers, timeout: '60s' });
  check(res, {
    'status 200': (r) => r.status === 200,
    'answer from fake LLM': (r) => typeof r.body === 'string' && r.body.includes(ANSWER_MARKER),
  });
}

export function handleSummary(data) {
  const trend = (name) => {
    const m = data.metrics[name];
    return m ? m.values : null;
  };
  const result = {
    target: TARGET,
    stream: STREAM,
    vus: Number(__ENV.VUS || 1),
    duration: __ENV.DURATION || '30s',
    requests: data.metrics.http_reqs ? data.metrics.http_reqs.values.count : 0,
    rps: data.metrics.http_reqs ? data.metrics.http_reqs.values.rate : 0,
    checksFailed: data.metrics.checks ? data.metrics.checks.values.fails : 0,
    // Share of requests that failed a check (wrong status, missing answer, or timed out after 60 s).
    errorRate: data.metrics.checks ? 1 - data.metrics.checks.values.rate : 0,
    duration_ms: trend('http_req_duration'),
    ttfb_ms: trend('http_req_waiting'),
  };
  return {
    [`/results/${__ENV.OUT}.json`]: JSON.stringify(result, null, 2),
    stdout: `${__ENV.OUT}: ${result.requests} requests, ${result.rps.toFixed(1)} req/s, median ${result.duration_ms.med.toFixed(2)} ms, p95 ${result.duration_ms['p(95)'].toFixed(2)} ms, failed checks ${result.checksFailed}\n`,
  };
}
