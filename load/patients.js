// Patients who fill forms, for k6. load/run.sh starts it, and docs/15-load-tests.md has the results.
import { check } from 'k6';
import exec from 'k6/execution';
import http from 'k6/http';
import { Counter } from 'k6/metrics';

const PATIENTS = Number(__ENV.PATIENTS || 500);
const RATE = Number(__ENV.RATE || 50);
const DURATION = __ENV.DURATION || '30m';
const URL = __ENV.URL || 'http://web:8080';
/** One patient saves about 60 times in 10 minutes, and then submits. */
const SAVES = 60;
const TARGET_BYTES = 10 * 1024;

const steps = (...stages) => stages.map(([target, duration]) => ({ target, duration }));
const profiles = {
  // The load model of docs/08-scalability.md.
  target: { executor: 'constant-arrival-rate', rate: RATE, timeUnit: '1s', duration: DURATION },
  // Each step is long enough for a stable p95.
  limit: {
    executor: 'ramping-arrival-rate',
    startRate: 50,
    timeUnit: '1s',
    stages: [100, 200, 300, 400, 500, 600, 700, 800].flatMap((rate) =>
      steps([rate, '1s'], [rate, __ENV.STEP || '40s']),
    ),
  },
  spike: {
    executor: 'ramping-arrival-rate',
    startRate: RATE,
    timeUnit: '1s',
    stages: steps([RATE, '1m'], [RATE * 5, '1s'], [RATE * 5, '1m'], [RATE, '1s'], [RATE, '1m']),
  },
};
const profile = profiles[__ENV.PROFILE || 'target'];

export const options = {
  scenarios: {
    // An arrival rate, so a slow answer does not make the load smaller.
    patients: { ...profile, preAllocatedVUs: PATIENTS, maxVUs: PATIENTS * 4 },
  },
  // One patient keeps one session over many iterations.
  noCookiesReset: true,
  summaryTrendStats: ['med', 'p(95)', 'p(99)', 'max'],
  thresholds: {
    'http_req_duration{name:definition}': ['p(95)<100'],
    'http_req_duration{name:save}': ['p(95)<200'],
    // They pass always. k6 reports the time of a request type only when it has a threshold.
    'http_req_duration{name:start}': ['p(95)<60000'],
    'http_req_duration{name:submit}': ['p(95)<60000'],
    'http_req_duration{name:search}': ['p(95)<60000'],
    'http_reqs{name:save}': ['count>=0'],
    'http_reqs{name:submit}': ['count>=0'],
    http_req_failed: ['rate<0.001'],
  },
};

/** Refused and failed requests by status. 0 means no answer. */
const statuses = {};
for (const status of [0, 400, 401, 404, 409, 412, 422, 428, 429, 500, 502, 503, 504]) {
  statuses[`status_${status}`] = new Counter(`status_${status}`);
}

/** The state of one patient. Each k6 user has its own copy of this module. */
let form = null;
let started = 0;

const params = (name, headers = {}) => ({ tags: { name }, headers, timeout: '30s' });
const count = (reply) => {
  statuses[`status_${reply.status}`]?.add(1);
  return reply;
};
const succeeded = ({ status }) => status >= 200 && status < 300;
const JSON_TYPE = { 'Content-Type': 'application/json' };

export default function () {
  if (form === null) start();
  else if (form.saves >= SAVES) submit();
  else {
    save();
    // Four searches for each hundred saves: two medications in a form.
    if (Math.random() < 0.04) search();
  }
}

function start() {
  const forms = count(http.get(`${URL}/api/forms`, params('forms')));
  if (forms.status !== 200) return;
  // The seeded forms. Another one can be there from a test of the studio.
  const choices = forms
    .json()
    .filter(({ title }) => /^(Cardiology|Dermatology) intake$/.test(title));
  const choice = choices[(exec.vu.idInTest + started) % choices.length];
  const reply = count(
    http.post(
      `${URL}/api/responses`,
      JSON.stringify({ formId: choice.id }),
      params('start', JSON_TYPE),
    ),
  );
  if (!check(reply, { started: succeeded })) return;
  const current = count(http.get(`${URL}/api/responses/current`, params('resume')));
  if (current.status !== 200) return;
  const definition = count(
    http.get(`${URL}/api/form-versions/${current.json('formVersionId')}`, params('definition')),
  );
  if (definition.status !== 200) return;
  form = {
    items: definition.json('item'),
    etag: current.headers.Etag,
    // The first forms are at different places, so the submissions come at an even rate.
    saves: started === 0 ? Math.floor(Math.random() * SAVES) : 0,
  };
  started++;
}

function save() {
  form.saves++;
  const body = JSON.stringify({ answers: answersOf(form.items, `Save ${form.saves}. `) });
  const reply = count(
    http.put(
      `${URL}/api/responses/current/answers`,
      body,
      params('save', { ...JSON_TYPE, 'If-Match': form.etag }),
    ),
  );
  if (check(reply, { saved: succeeded })) form.etag = reply.headers.Etag;
  // The page loads the form again after a conflict, for example when an answer to a save got lost.
  else if (reply.status === 412 || reply.status === 409) reload();
  else if (reply.status === 401) form = null;
}

function submit() {
  const reply = count(
    http.post(
      `${URL}/api/responses/current/submit`,
      null,
      params('submit', { 'If-Match': form.etag }),
    ),
  );
  if (check(reply, { submitted: succeeded })) form = null;
  else if (reply.status === 412 || reply.status === 409) reload();
}

function reload() {
  const current = count(http.get(`${URL}/api/responses/current`, params('resume')));
  if (current.status !== 200) return;
  if (current.json('submittedAt')) form = null;
  else form.etag = current.headers.Etag;
}

const DRUGS = ['ibuprofen', 'aspirin', 'metformin', 'lisinopril', 'amoxicillin', 'omeprazole'];
function search() {
  const drug = DRUGS[Math.floor(Math.random() * DRUGS.length)];
  const typed = drug.slice(0, 3 + Math.floor(Math.random() * (drug.length - 2)));
  const reply = count(http.get(`${URL}/api/lookups/medications?q=${typed}`, params('search')));
  check(reply, { 'search answered': ({ status }) => status === 200 });
}

/** Valid answers to every question that appears, in a document of the size in the load model. */
function answersOf(items, start) {
  const texts = [];
  const given = {};
  const walk = (list) =>
    list.flatMap((item) => {
      if (!appears(item, given)) return [];
      if (item.type === 'group') {
        const inside = walk(item.item || []);
        return inside.length > 0 ? [{ linkId: item.linkId, item: inside }] : [];
      }
      const answer = answerOf(item, start, texts);
      given[item.linkId] = answer;
      return answer ? [{ linkId: item.linkId, answer }] : [];
    });
  const answers = walk(items);
  let missing = TARGET_BYTES - JSON.stringify(answers).length;
  for (const { value, max } of texts) {
    if (missing <= 0) break;
    // Three bytes for each character.
    const size = Math.min(max - value.valueString.length, Math.ceil(missing / 3));
    value.valueString += 'あ'.repeat(size);
    missing -= size * 3;
  }
  return answers;
}

/** Only the operators in the demo forms. */
function appears({ enableWhen, enableBehavior }, given) {
  if (!enableWhen) return true;
  const holds = ({ question, operator, answerBoolean, answerInteger, answerCoding }) =>
    (given[question] || []).some(({ valueBoolean, valueInteger, valueCoding }) =>
      operator === '>='
        ? valueInteger >= answerInteger
        : answerCoding
          ? valueCoding?.code === answerCoding.code
          : valueBoolean === answerBoolean,
    );
  return enableBehavior === 'any' ? enableWhen.some(holds) : enableWhen.every(holds);
}

function answerOf(item, start, texts) {
  switch (item.type) {
    case 'boolean':
      return [{ valueBoolean: true }];
    case 'integer':
      return [{ valueInteger: allowed(item, 20) }];
    case 'decimal':
      return [{ valueDecimal: allowed(item, 60.5) }];
    case 'date':
      return [{ valueDate: '1980-02-03' }];
    case 'choice':
      return [item.answerOption[item.answerOption.length - 1]];
    case 'string':
    case 'text':
    case 'open-choice': {
      const count = item.repeats ? 10 : 1;
      return Array.from({ length: count }, (_, index) => {
        const value = { valueString: `${start}Answer ${index + 1} ` };
        texts.push({ value, max: item.maxLength || 200 });
        return value;
      });
    }
    default:
      return null;
  }
}

/** The nearest value inside the limits of the question. */
function allowed(item, value) {
  const limit = (name, other) => {
    const found = (item.extension || []).find(({ url }) => url.endsWith(`/${name}`));
    return found ? (found.valueInteger ?? found.valueDecimal) : other;
  };
  return Math.max(limit('minValue', value), Math.min(limit('maxValue', value), value));
}

export function handleSummary({ metrics }) {
  const lines = ['request       median      p95      p99      max   (ms)'];
  for (const name of ['definition', 'save', 'start', 'submit', 'search']) {
    const { values } = metrics[`http_req_duration{name:${name}}`] || {};
    if (!values) continue;
    const cells = ['med', 'p(95)', 'p(99)', 'max'].map((key) => values[key].toFixed(1).padStart(8));
    lines.push(`${name.padEnd(11)} ${cells.join(' ')}`);
  }
  const count = (name) => metrics[name]?.values.count ?? 0;
  const failed = Object.keys(statuses)
    .filter((name) => metrics[name]?.values.count > 0)
    .map((name) => `${name} ${metrics[name].values.count}`);
  if (failed.length > 0) lines.push(`problems: ${failed.join(', ')}`);
  lines.push(
    `saves ${count('http_reqs{name:save}')}, submissions ${count('http_reqs{name:submit}')}, ` +
      `requests ${count('http_reqs')} (${metrics.http_reqs.values.rate.toFixed(1)}/s)`,
    `failed ${(metrics.http_req_failed.values.rate * 100).toFixed(3)}%, ` +
      `iterations not started ${count('dropped_iterations')}`,
  );
  for (const [name, { thresholds }] of Object.entries(metrics)) {
    for (const [limit, { ok }] of Object.entries(thresholds || {})) {
      if (!ok) lines.push(`MISSED ${name} ${limit}`);
    }
  }
  return { stdout: `${lines.join('\n')}\n` };
}
