// Stand-ins for Ollama and Basalt with invented models and answers, plus an invented history for LLM-PILOT.
// Only used by New-Screenshots.ps1. Roles: "seed <folder> <work folder>", "server", "basalt", "runner", "client".
const http = require('http'), fs = require('fs'), path = require('path'), { spawn } = require('child_process');
const [, , role, ...args] = process.argv;
const PORT = 11434, BASALT_PORT = 8080, GiB = 1024 ** 3;
const busy = () => Math.floor(Date.now() / 1000) % 40 < 26; // same clock as nvml.c
const json = (res, value) => { res.setHeader('Content-Type', 'application/json'); res.end(JSON.stringify(value)); };

const model = (name, family, parameters, quantization, gib, context) => ({
    name, model: name, size: Math.round(gib * GiB), modified_at: '2026-12-01T09:00:00Z', digest: name,
    details: { format: 'gguf', family, families: [family], parameter_size: parameters, quantization_level: quantization, context_length: context },
    capabilities: ['completion', 'tools'],
});
const installed = [
    model('qwen3-coder:30b', 'qwen3moe', '30.5B', 'Q4_K_M', 17.3, 262144),
    model('mistral-small3.2:24b', 'mistral3', '24.0B', 'Q4_K_M', 14.1, 131072),
    model('gemma3:12b', 'gemma3', '12.2B', 'Q4_K_M', 7.6, 131072),
    model('llama3.1:8b', 'llama', '8.0B', 'Q4_K_M', 4.6, 131072),
];
// The second model does not fit completely, so a part of it runs on the CPU.
let loaded = [[0, 19.6, 19.6, 32768], [1, 16.8, 7.4, 32768]].map(([i, size, vram, context]) => ({
    ...installed[i], size: Math.round(size * GiB), size_vram: Math.round(vram * GiB), context_length: context,
}));

function server() {
    http.createServer((req, res) => {
        if (req.url === '/api/version') return json(res, { version: '0.40.21' });
        if (req.url === '/api/tags') return json(res, { models: installed });
        if (req.url === '/api/ps') return json(res, { models: loaded.map(m => ({ ...m, expires_at: new Date(Date.now() + 1.2e6).toISOString() })) });
        if (req.url === '/example/unload') { loaded = []; return json(res, {}); } // frees the invented VRAM for Basalt
        if (!['/api/generate', '/api/show', '/api/pull'].includes(req.url)) { res.statusCode = 404; return res.end(); }
        let body = '';
        req.on('data', d => body += d).on('end', () => {
            if (req.url === '/api/show') return json(res, { capabilities: ['completion'], model_info: { 'general.architecture': 'x', 'x.block_count': 40,
                'x.attention.head_count': 32, 'x.attention.head_count_kv': 8, 'x.embedding_length': 4096, 'x.context_length': 131072 } });
            if (req.url === '/api/pull') {
                const total = Math.round(8.6 * GiB);
                let completed = 0.4 * total;
                const timer = setInterval(() => res.write(JSON.stringify({ status: 'pulling a1b2', digest: 'sha256:a1b2', total, completed: Math.round(completed += total / 2000) }) + '\n'), 100);
                return res.on('close', () => clearInterval(timer));
            }
            const request = JSON.parse(body), speed = request.model.includes('24b') ? 21.7 : 118.4, tokens = 64;
            const result = {
                model: request.model, response: '', done: true, done_reason: 'stop', load_duration: 21e6, prompt_eval_count: 26,
                prompt_eval_duration: 38e6, eval_count: tokens, eval_duration: Math.round(tokens / speed * 1e9), context: Array(tokens + 26).fill(1),
                total_duration: Math.round(tokens / speed * 1e9 + 62e6),
            };
            if (!request.stream) return setTimeout(() => json(res, { ...result, response: 'Example' }), result.total_duration / 1e6);
            let sent = 0;
            setTimeout(function next() {
                if (sent++ < tokens) { res.write(JSON.stringify({ model: request.model, response: 'x ', done: false }) + '\n'); setTimeout(next, 1000 / speed); }
                else res.end(JSON.stringify(result) + '\n');
            }, 59);
        });
    }).listen(PORT, '127.0.0.1');
    const runner = path.join(path.dirname(process.execPath), 'llama-server.exe');
    loaded.forEach((m, i) => spawn(runner, [__filename, 'runner', String(PORT + 1 + i), '--model', 'C:\\models\\example.gguf'], { stdio: 'ignore' }));
}

function basalt() {
    let ready = false;
    http.createServer((req, res) => {
        if (req.url === '/health') return json(res, { status: 'ok', service: 'basalt', loaded: ready, loading: false });
        if (req.url === '/v1/status') return json(res, { service: 'basalt', engine: '0.11.0' });
        if (req.url === '/v1/models') return json(res, { object: 'list', data: [{ id: 'qwen4', object: 'model', status: { value: ready ? 'loaded' : 'unloaded' }, asleep: false, context_length: 65536 }] });
        if (req.url === '/metrics') return json(res, { hardware: { gpus: [{ index: 0, vram_parts: ready ? { experts: Math.round(18.4 * GiB), kv: Math.round(1.2 * GiB) } : {} }] } });
        if (req.url === '/slots') return json(res, [{ id: 0, is_processing: false }]);
        if (req.url === '/v1/load' || req.url === '/v1/unload') { ready = req.url === '/v1/load'; req.resume(); return json(res, { status: ready ? 'loaded' : 'unloaded' }); }
        res.statusCode = 404;
        json(res, { error: { message: 'not found' } });
    }).listen(BASALT_PORT, '127.0.0.1');
}

function runner() {
    const working = Number(args[0]) === PORT + 1, memory = Buffer.alloc(0.6 * GiB, 1);
    http.createServer((req, res) => {
        const now = Date.now() / 1000, on = working && busy();
        json(res, [{ id: 0, id_task: working ? Math.floor(now / 40) : 1, is_processing: on, n_prompt_tokens: on ? 1840 : memory[0], next_token: [{ n_decoded: on ? Math.round(now % 40 * 117) : 0 }] }]);
    }).listen(Number(args[0]), '127.0.0.1');
}

function client() {
    const agent = new http.Agent({ keepAlive: true });
    setInterval(() => http.get({ port: PORT, host: '127.0.0.1', path: '/api/version', agent }, r => r.resume()).on('error', () => { }), 1000);
}

function seed() {
    const folder = args[0], day = 864e5, now = new Date();
    const write = (name, value) => fs.writeFileSync(path.join(folder, name), JSON.stringify(value));
    let state = 7;
    const random = () => (state = state * 16807 % 2147483647) / 2147483647;
    fs.mkdirSync(folder, { recursive: true });
    write('config.json', { Backends: [{ Kind: 'ollama', Endpoint: `http://127.0.0.1:${PORT}`, Active: true }, { Kind: 'basalt', Endpoint: `http://127.0.0.1:${BASALT_PORT}` }], BasaltFolder: 'C:\\Basalt', Language: 'en', Theme: 'Dark', ChartWindowMinutes: 1, PowerPricePerKwh: 0.35, Currency: 'EUR', AnthropicBalance: { Amount: 60, SetAt: new Date(now - 4 * day).toISOString(), SpentThatDay: 0 }, OpenAiBalance: { Amount: 20, SetAt: new Date(now - 4 * day).toISOString(), SpentThatDay: 0 }, MonthlyBudget: 25, MinimizeToTray: false, WindowLeft: 0, WindowTop: 0, WindowWidth: 1180, WindowHeight: 1000 });

    const hours = [];
    for (let t = Math.floor(now / 36e5) * 36e5 - 90 * day; t < now - 36e5; t += 36e5) {
        const hour = new Date(t).getHours(), work = hour >= 8 && hour < 23 ? random() * (hour > 17 ? 85 : 60) : random() * 4;
        const value = (average, max) => ({ Average: average, Max: max, Seconds: 3600 });
        hours.push({ Start: new Date(t).toISOString(), Values: {
            GpuUtilization: value(work, work > 5 ? 97 : 6), VramUsed: value(work > 5 ? 62 + random() * 27 : 8, 91), GpuTemperature: value(40 + work * 0.3, 45 + work * 0.3),
            GpuPower: value(30 + work * 4.4, work > 5 ? 505 : 48), CpuUtilization: value(6 + work * 0.2, 60), RamUsed: value(38 + random() * 9, 52), MemoryController: value(work * 0.7, 74),
            PcieThroughput: value(work * 5, 640), FanSpeed: value(30 + work * 0.2, 48), PowerLimited: value(work * 0.05, 100), ThermalLimited: value(0, 0), CommittedMemory: value(44 + random() * 6, 55),
            ModelBusy: value(work, 100), OllamaMemory: value(1.3, 1.5), ModelDriveRead: value(random() * 12, 2900) } });
    }
    write('metric-history.json', { Version: 1, Hours: hours });

    // Energy per local day, summed into the week, month and year keys the application uses.
    const pad = n => String(n).padStart(2, '0'), entries = new Map();
    const isoWeek = d => {
        const thursday = new Date(Date.UTC(d.getFullYear(), d.getMonth(), d.getDate()));
        thursday.setUTCDate(thursday.getUTCDate() + 4 - (thursday.getUTCDay() || 7));
        return `${thursday.getUTCFullYear()}-W${pad(Math.ceil(((thursday - Date.UTC(thursday.getUTCFullYear(), 0, 1)) / day + 1) / 7))}`;
    };
    for (let back = 89; back >= 0; back--) {
        const start = new Date(now.getFullYear(), now.getMonth(), now.getDate() - back), y = start.getFullYear(), m = pad(start.getMonth() + 1);
        const active = 900 + random() * 1500, idle = 180 + random() * 160, empty = 150 + random() * 60;
        for (const [period, key] of [['Day', `${y}-${m}-${pad(start.getDate())}`], ['Week', isoWeek(start)], ['Month', `${y}-${m}`], ['Year', `${y}`]]) {
            const e = entries.get(key) ?? { Period: period, Key: key, Start: start.toISOString(), EnergyWh: 0, PricePerKwh: 0.35, Currency: 'EUR',
                Segments: [{ PricePerKwh: 0.35, Currency: 'EUR', Wh: 0, ActiveWh: 0, IdleLoadedWh: 0, IdleEmptyWh: 0, ActiveSeconds: 0, IdleLoadedSeconds: 0, IdleEmptySeconds: 0 }] };
            const s = e.Segments[0];
            e.EnergyWh += active + idle + empty; s.Wh = e.EnergyWh;
            s.ActiveWh += active; s.IdleLoadedWh += idle; s.IdleEmptyWh += empty;
            s.ActiveSeconds += active * 8; s.IdleLoadedSeconds += idle * 90; s.IdleEmptySeconds += empty * 110;
            e.End = e.UpdatedAt = new Date(Math.min(+start + day - 1000, +now)).toISOString();
            entries.set(key, e);
        }
    }
    write('energy-history.json', { Version: 1, Entries: [...entries.values()] });

    const samples = [];
    for (let i = 60; i > 0; i--) {
        const large = i % 3 === 0, cold = i % 12 === 0, load = cold ? 4.2 + random() : 0.02, speed = (large ? 21 : 114) + random() * 6;
        samples.push({ Model: large ? 'mistral-small3.2:24b' : 'qwen3-coder:30b', BackendId: '127.0.0.1:11434', Timestamp: new Date(now - i * 36e5).toISOString(),
            TotalSeconds: load + 64 / speed + 0.05, LoadSeconds: load, TokensPerSecond: speed, TtftSeconds: load + 0.05 + random() * 0.03, Streamed: true, Phase: cold ? 'Cold' : 'Warm', Outcome: 'stop' });
    }
    write('inference-samples.json', { Version: 2, Samples: samples });

    // Tokens and costs of the last days: local models, both providers and the logs of Claude Code and Codex.
    const daysBack = back => new Date(now.getFullYear(), now.getMonth(), now.getDate() - back, back ? 12 : 0, 1);
    const localDay = d => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`, utcDay = back => new Date(now - back * day).toISOString().slice(0, 10);
    const tokenDays = {};
    for (let back = 95; back > 0; back--) {
        const models = [['qwen3-coder:30b', 61000, 24000], ['mistral-small3.2:24b', 18000, 9000]].map(([Model, input, output]) =>
            ({ Backend: 'Ollama', Model, Input: Math.round(input * (0.5 + random())), Output: Math.round(output * (0.5 + random())) }));
        tokenDays[localDay(daysBack(back))] = { Input: models.reduce((s, m) => s + m.Input, 0), Output: models.reduce((s, m) => s + m.Output, 0), Models: models };
    }
    write('token-history.json', tokenDays);
    const billed = (name, until, lines) => write(name, { FetchedAt: now.toISOString(), DataUntil: until, Since: utcDay(364), Rows: [...Array(95).keys()].flatMap(back => lines.map(([Program, Model, input, output, cached, cost]) => {
        const share = (back ? 0.6 : 0.3) + random() * 0.5;
        return { Day: utcDay(back), Program, Model, Tokens: { Input: Math.round(input * share), Output: Math.round(output * share), CacheRead: Math.round(cached * share) }, Cost: cost * share, Currency: 'USD' };
    })) });
    billed('usage-anthropic.json', new Date(now - 40 * 6e4).toISOString(), [['Editor', 'claude-example-large', 310000, 42000, 980000, 2.9], ['Editor', 'claude-example-small', 120000, 11000, 150000, 0.2], ['Mail assistant', 'claude-example-small', 64000, 8500, 0, 0.11]]);
    billed('usage-openai.json', null, [['Script · Home', 'gpt-example', 88000, 15000, 30000, 0.37], ['Translator · Work', 'gpt-example-mini', 41000, 39000, 0, 0.05]]);

    write('exchange-rates.json', { Day: utcDay(0), PerEuro: { USD: 1.1 }, FetchedAt: now.toISOString() });

    const log = (folder, name, line) => {
        fs.mkdirSync(path.join(args[1], folder), { recursive: true });
        fs.writeFileSync(path.join(args[1], folder, name), line.map(l => JSON.stringify({ timestamp: now.toISOString(), ...l }) + '\n').join(''));
    };
    log('claude/projects/example', 'example.jsonl', [{ type: 'assistant', cwd: 'C:\\Projects\\Website', requestId: 'r', message: { id: 'm', model: 'claude-example', usage: { input_tokens: 4210, cache_creation_input_tokens: 381400, cache_read_input_tokens: 9127300, output_tokens: 96840 } } },
        ...[1, 2, 3].map(back => ({ type: 'assistant', timestamp: daysBack(back).toISOString(), requestId: 'r' + back, message: { id: 'm' + back, model: 'claude-example', usage: { input_tokens: 9100, cache_creation_input_tokens: 512300, cache_read_input_tokens: 8027300, output_tokens: 71200 } } }))]);
    log('claude/projects/second', 'second.jsonl', [{ type: 'assistant', timestamp: daysBack(1).toISOString(), cwd: 'C:\\Projects\\Invoices', requestId: 's', message: { id: 's', model: 'claude-example-small', usage: { input_tokens: 2400, cache_creation_input_tokens: 90400, cache_read_input_tokens: 1127300, output_tokens: 18300 } } }]);
    log('codex/sessions/2026/12/28', 'rollout-example.jsonl', [{ type: 'session_meta', payload: { id: '1', cwd: 'C:\\Projects\\Website' } }, { type: 'turn_context', payload: { turn_id: '1', model: 'gpt-example' } }, { type: 'event_msg', payload: { type: 'token_count', rate_limits: { limit_id: 'codex', primary: { used_percent: 38, window_minutes: 300, resets_at: Math.floor(now / 1000) + 7200 }, secondary: { used_percent: 21, window_minutes: 10080, resets_at: Math.floor(now / 1000) + 4 * 86400 }, credits: { has_credits: true, unlimited: false, balance: '250' } }, info: { last_token_usage: { input_tokens: 2418600, cached_input_tokens: 2201100, output_tokens: 41730 } } } }]);
}

({ seed, server, basalt, runner, client })[role]();
