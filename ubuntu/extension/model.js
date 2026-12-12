// Turns saved numbers into what the notch says. No GNOME imports, so Node can test it.
// windows/ClaudeNotch/Model.cs follows the same rules; tests/cases.json checks both.

export const WINDOW = 5 * 3600;
const ALIVE = 30 * 60;
const FRESH = 4;

export const TEMPLATE = 'File: \nChange: 1. \n        2. \nKeep: \nDone when: ';

const two = n => String(n).padStart(2, '0');
const DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

export function clock(t) {
    const d = new Date(t * 1000);
    return `${two(d.getHours())}:${two(d.getMinutes())}`;
}

export function tokens(n) {
    if (n >= 999500)
        return `${(Math.floor(n / 1e5 + 0.5) / 10).toFixed(1)}M`;
    return n >= 1000 ? `${Math.floor(n / 1000 + 0.5)}K` : `${Math.floor(n)}`;
}

export function duration(seconds, long = false) {
    const m = Math.max(1, Math.ceil(seconds / 60));
    const h = Math.floor(m / 60), r = m % 60;
    if (long)
        return h ? (r ? `${h} h ${r} min` : `${h} h`) : `${m} min`;
    return h ? (r ? `${h}h ${r}m` : `${h}h`) : `${m}m`;
}

const level = p => p >= 100 ? 'stop' : p >= 70 ? 'warn' : 'ok';

function pace(p, reset, now) {
    const elapsed = WINDOW - (reset - now);
    if (p >= 100)
        return {text: 'Claude Code is paused until then.', eta: 0};
    if (elapsed < 900 || p <= 0)
        return {text: 'This window has just started.', eta: 0};
    const end = p * WINDOW / elapsed;
    if (end < 100)
        return {text: `On pace for ${Math.floor(end + 0.5)}% by then, so keep this speed.`, eta: 0};
    const eta = now + (100 - p) * elapsed / p;
    return {text: `At this speed you'll reach the limit around ${clock(eta)}.`, eta};
}

function tips(h) {
    const pct = (a, b) => b ? Math.floor(a * 100 / b + 0.5) : 0;
    if (!h)
        return [];
    const out = [];
    const long = pct(h.long, h.input), quick = pct(h.quick, h.prompts), opus = pct(h.opus, h.calls);
    if (long >= 20)
        out.push(['Compact long chats', `${long}% of your input came from chats past 200K.`, '/compact', '/compact']);
    if (h.returns >= 5)
        out.push(['Start new tasks clean', `${h.returns} returns after an hour away reloaded ${tokens(h.reloaded)} tokens.`, '/clear', '/clear']);
    if (quick >= 15)
        out.push(['Put follow-ups in one message', `${quick}% of your prompts came within 3 min of the last.`, 'Copy template', TEMPLATE]);
    if (opus >= 50)
        out.push(['Use Sonnet for small fixes', `Opus handled ${opus}% of your calls.`, '/model sonnet', '/model sonnet']);
    return out.map(([title, detail, button, copy]) => ({title, detail, button, copy}));
}

/** status/stats: parsed files or null. work: {active, added} for a reply in progress. */
export function view(status, stats, now, work = {active: false, added: 0}) {
    const v = {
        state: 'idle', left: '', right: '', pct: 0, level: 'ok', model: status?.model ?? '',
        title: 'No limits to show yet', pace: 'They appear after your first reply on a paid Claude plan.',
        reset: '', resetAt: 0, bars: [], barStart: '', barNow: -1,
        week: null, chat: null, tips: tips(stats?.habits), warn: null,
    };
    if (!status)
        return v;
    const five = status.five_hour;
    const alive = work.active || now - status.updated_at < ALIVE;
    const open = !!five && five.resets_at > now;
    const p = open ? Math.max(0, Math.min(100, Math.floor(five.used_percentage))) : 0;

    const size = status.chat_size || 200000, chat = status.chat_tokens || 0;
    const chatPct = Math.min(100, Math.floor(chat * 100 / size));
    const long = chat >= 200000 || chatPct >= 70, mid = chat >= 100000;
    v.chat = {
        value: tokens(chat), pct: chatPct, level: long ? 'warn' : 'ok',
        note: long ? 'Long. Every reply re-reads all of it.'
            : mid ? 'Getting long. Compact at a good stopping point.' : 'Light. Nothing to do.',
    };
    const week = status.seven_day;
    if (week && week.resets_at > now) {
        const wp = Math.max(0, Math.min(100, Math.floor(week.used_percentage)));
        v.week = {
            value: `${wp}%`, pct: wp, level: level(wp),
            note: `Resets ${DAYS[new Date(week.resets_at * 1000).getDay()]} ${clock(week.resets_at)}`,
        };
    }

    const start = open ? five.resets_at - WINDOW : now - WINDOW;
    v.bars = new Array(10).fill(0);
    for (const [t, n] of stats?.slots ?? []) {
        const i = Math.floor((t - start) / 1800);
        if (i >= 0 && i < 10)
            v.bars[i] += n;
    }
    v.barStart = clock(start);
    v.barNow = open ? Math.min(9, Math.floor((now - start) / 1800)) : 9;

    if (open) {
        v.pct = p;
        v.level = level(p);
        v.reset = clock(five.resets_at);
        v.resetAt = five.resets_at;
        v.title = `Resets in ${duration(five.resets_at - now, true)}`;
        const {text, eta} = pace(p, five.resets_at, now);
        v.pace = text;
        v.left = p >= 100 ? 'Limit' : `${p}%`;
        v.right = duration(five.resets_at - now);
        v.warn = {
            title: eta ? `You'll reach the limit around ${clock(eta)}` : `You've used ${p}% of this window`,
            lines: mid || long
                ? [`It resets at ${v.reset}. This chat is ${v.chat.value} tokens,`, 'so compacting makes every next reply lighter.']
                : [`It resets at ${v.reset}. This chat is still light,`, 'so save any big task for after the reset.'],
            button: mid || long ? 'Copy /compact' : 'OK',
            copy: mid || long ? '/compact' : '',
        };
    } else if (five) {
        v.title = 'A new window is ready';
        v.pace = 'It starts with your next message.';
        v.left = '0%';
        v.right = '5h';
    } else {
        v.left = v.chat.value;
        v.right = 'chat';
        v.pct = chatPct;
        v.level = v.chat.level;
    }

    if (five && !open && now - five.resets_at < FRESH) {
        v.state = 'fresh';
        v.left = 'Reset';
    } else if (open && p >= 100) {
        v.state = 'stop';
    } else if (!alive) {
        v.state = 'idle';
    } else if (v.level !== 'ok') {
        v.state = 'warn';
    } else if (work.active) {
        v.state = 'work';
        if (work.added >= 500)
            v.right = `+${tokens(work.added)}`;
    } else {
        v.state = 'calm';
    }
    return v;
}
