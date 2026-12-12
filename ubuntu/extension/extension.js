// Claude Usage Notch for GNOME 46. The rules for what it says live in model.js.
import Clutter from 'gi://Clutter';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import GObject from 'gi://GObject';
import Pango from 'gi://Pango';
import Shell from 'gi://Shell';
import St from 'gi://St';
import Cairo from 'cairo';

import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';

import {view} from './model.js';

Gio._promisify(Gio.File.prototype, 'query_info_async');
Gio._promisify(Gio.File.prototype, 'load_contents_async');

const CORAL = '#e07a55', GREY = '#b9b9c0';
const LEVEL = {ok: '#3dff8a', warn: '#ffb02e', stop: '#ff5147'};
const SHOULDER = 40;
const DATA = GLib.build_filenamev([GLib.get_user_data_dir(), 'claude-usage-notch']);
// These put their own notch in the middle of the top bar. We sit beside them.
const OTHER_NOTCHES = ['notch@glasdock', 'macnotch@aman.local'];
const WORKING_S = 8;
const STATS_EVERY_S = 600;

const rgb = hex => [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16) / 255);
const nowS = () => GLib.get_real_time() / 1e6;

function readJson(name) {
    try {
        const [, bytes] = GLib.file_get_contents(`${DATA}/${name}`);
        return JSON.parse(new TextDecoder().decode(bytes));
    } catch {
        return null;
    }
}

const Notch = GObject.registerClass(
class ClaudeUsageNotch extends St.Widget {
    _init(ext) {
        super._init({
            name: 'claudeUsageNotch', reactive: true, track_hover: true,
            clip_to_allocation: true, layout_manager: new Clutter.BinLayout(), visible: false,
        });
        this._ext = ext;
        this._glow = null;
        this._glass = new St.DrawingArea({x_expand: true, y_expand: true});
        this._glass.add_constraint(new Clutter.BindConstraint({
            source: this, coordinate: Clutter.BindCoordinate.SIZE,
        }));
        this._glass.connect('repaint', a => this._paintGlass(a));
        this.add_child(this._glass);
        this.connect('notify::hover', () => ext.hoverChanged());
        this.connect('button-press-event', () => ext.pressed());
        this.connect('key-press-event', (_a, e) => {
            if (e.get_key_symbol() !== Clutter.KEY_Escape)
                return Clutter.EVENT_PROPAGATE;
            ext.releaseKeys();
            return Clutter.EVENT_STOP;
        });
    }

    get f() {
        return St.ThemeContext.get_for_stage(global.stage).scale_factor;
    }

    // Same curve as the Glasdock notch: the bar flows down into the body.
    _paintGlass(area) {
        const cr = area.get_context();
        const [w, d] = area.get_surface_size();
        const f = this.f, s = SHOULDER * f, xl = s, xr = w - s;
        const h = Math.min(d / 2, 34 * f), k = Math.max(0, Math.min(1, (d / f - 50) / 50));
        const b = Math.min(40 * f, (xr - xl) * 0.3), tx = (1 - k) * 22 * f, ty = h * 0.55;
        cr.moveTo(0, 0);
        cr.lineTo(w, 0);
        cr.curveTo(xr + s / 2, 0, xr + tx, h - ty, xr, h);
        cr.lineTo(xr, d - h);
        cr.curveTo(xr - tx, d - h + ty, xr - b / 2, d, xr - b, d);
        cr.lineTo(xl + b, d);
        cr.curveTo(xl + b / 2, d, xl + tx, d - h + ty, xl, d - h);
        cr.lineTo(xl, h);
        cr.curveTo(xl - tx, h - ty, xl - s / 2, 0, 0, 0);
        cr.closePath();
        cr.setSourceRGBA(0.02, 0.02, 0.024, 1);
        cr.fillPreserve();
        if (this._glow) {
            const [r, g, bl] = rgb(this._glow[0]);
            cr.clip();
            cr.translate(w / 2, d);
            cr.scale(1, 0.6);
            const grad = new Cairo.RadialGradient(0, 0, 0, 0, 0, (xr - xl) * 0.62);
            grad.addColorStopRGBA(0, r, g, bl, this._glow[1]);
            grad.addColorStopRGBA(1, r, g, bl, 0);
            cr.setSource(grad);
            cr.paint();
        }
        cr.$dispose();
    }

    /** Replace the content. `fill(p)` draws with a Page whose x=0 is the notch's centre. */
    show_(w, h, glow, fill) {
        this._glow = glow;
        this._glass.queue_repaint();
        this._page?.destroy();
        this._page = new Page(w, h, this.f);
        this.add_child(this._page);
        fill(this._page);
        this.dims = [w + 2 * SHOULDER, h];
    }

    place(x, animate) {
        const mon = Main.layoutManager.primaryMonitor;
        const [w, h] = this.dims.map(v => Math.round(v * this.f));
        const to = {x: Math.round(x - w / 2), y: mon.y, width: w, height: h};
        const key = JSON.stringify(to);
        if (key === this._to)
            return;
        this._to = key;
        this.remove_all_transitions();
        if (animate)
            this.ease({...to, duration: 360, mode: Clutter.AnimationMode.EASE_OUT_CUBIC});
        else
            this.set(to);
    }
});

// A fixed-size sheet that takes the coordinates used in the design files.
const Page = GObject.registerClass(
class ClaudeUsageNotchPage extends St.Widget {
    _init(w, h, f) {
        super._init({
            layout_manager: new Clutter.FixedLayout(), width: w * f, height: h * f,
            x_expand: true, y_expand: true,
            x_align: Clutter.ActorAlign.CENTER, y_align: Clutter.ActorAlign.START,
        });
        this._w = w;
        this._f = f;
        this._shapes = [];
        const art = new St.DrawingArea({width: w * f, height: h * f});
        art.connect('repaint', a => {
            const cr = a.get_context();
            cr.scale(f, f);
            cr.translate(w / 2, 0);
            for (const draw of this._shapes) {
                cr.save();
                draw(cr);
                cr.restore();
            }
            cr.$dispose();
        });
        this.add_child(art);
    }

    _put(actor, x, y, w, h) {
        const f = this._f;
        actor.set_position(Math.round((x + this._w / 2) * f), Math.round(y * f));
        if (w)
            actor.set_size(Math.round(w * f), Math.round(h * f));
        this.add_child(actor);
        return actor;
    }

    /** y is the text baseline; align is start, middle or end. */
    text(x, y, s, size, weight = 500, color = '#ffffff', align = 'start', max = 0) {
        const l = new St.Label({
            text: s, style_class: 'cun-text',
            style: `font-size:${size}px; font-weight:${weight}; color:${color};`,
        });
        l.clutter_text.ellipsize = Pango.EllipsizeMode.NONE;
        this._put(l, x, y);
        l.ensure_style();
        const f = this._f;
        if (max) {
            l.clutter_text.ellipsize = Pango.EllipsizeMode.END;
            l.width = Math.min(l.get_preferred_width(-1)[1], max * f);
        }
        const width = l.get_preferred_width(-1)[1];
        const base = l.clutter_text.get_layout().get_baseline() / Pango.SCALE;
        const shift = align === 'end' ? width : align === 'middle' ? width / 2 : 0;
        l.set_position(Math.round((x + this._w / 2) * f - shift), Math.round(y * f - base));
        return l;
    }

    box(x, y, w, h, cls) {
        return this._put(new St.Widget({style_class: cls}), x, y, w, h);
    }

    button(x, y, w, h, s, cls, size, onClick, color = '#ffffff') {
        const mono = s.startsWith('/');
        const b = new St.Button({
            style_class: `cun-button ${cls}`, can_focus: true, accessible_name: s,
            child: new St.Label({
                text: s, style_class: mono ? 'cun-text cun-mono' : 'cun-text',
                style: `font-size:${size}px; font-weight:700; color:${color};`,
                x_align: Clutter.ActorAlign.CENTER, y_align: Clutter.ActorAlign.CENTER,
            }),
        });
        b.connect('clicked', () => onClick(b));
        return this._put(b, x, y, w, h);
    }

    rect(x, y, w, h, r, color, alpha = 1, dashed = false) {
        this._shapes.push(cr => {
            const q = Math.max(0, Math.min(r, w / 2, h / 2));
            cr.newSubPath();
            cr.arc(x + w - q, y + q, q, -Math.PI / 2, 0);
            cr.arc(x + w - q, y + h - q, q, 0, Math.PI / 2);
            cr.arc(x + q, y + h - q, q, Math.PI / 2, Math.PI);
            cr.arc(x + q, y + q, q, Math.PI, Math.PI * 1.5);
            cr.closePath();
            cr.setSourceRGBA(...rgb(color), alpha);
            if (dashed) {
                cr.setLineWidth(1);
                cr.setDash([3, 3], 0);
                cr.stroke();
            } else {
                cr.fill();
            }
        });
    }

    meter(x, y, w, pct, color) {
        this.rect(x, y, w, 6, 3, '#ffffff', 0.16);
        if (pct > 0)
            this.rect(x, y, Math.max(6, w * pct / 100), 6, 3, color);
    }

    ring(x, y, r, pct, color, width) {
        this._shapes.push(cr => {
            cr.setLineWidth(width);
            cr.setSourceRGBA(1, 1, 1, 0.16);
            cr.arc(x, y, r, 0, 2 * Math.PI);
            cr.stroke();
            if (pct > 0) {
                cr.setLineCap(Cairo.LineCap.ROUND);
                cr.setSourceRGBA(...rgb(color), 1);
                cr.arc(x, y, r, -Math.PI / 2, -Math.PI / 2 + 2 * Math.PI * Math.min(pct, 100) / 100);
                cr.stroke();
            }
        });
    }

    spark(x, y, r) {
        this._shapes.push(cr => {
            cr.setSourceRGBA(...rgb(CORAL), 1);
            cr.setLineWidth(r * 0.24);
            cr.setLineCap(Cairo.LineCap.ROUND);
            for (let i = 0; i < 8; i++) {
                const a = i * Math.PI / 4 + Math.PI / 8;
                cr.moveTo(x + Math.cos(a) * r * 0.28, y + Math.sin(a) * r * 0.28);
                cr.lineTo(x + Math.cos(a) * r, y + Math.sin(a) * r);
            }
            cr.stroke();
        });
    }

    dots(x, y) {
        for (let i = 0; i < 3; i++) {
            const d = this.box(x - 10 + i * 8, y - 2, 4, 4, '');
            d.set_style(`background-color:${CORAL}; border-radius:2px;`);
            d.opacity = 70;
            d.ease({
                opacity: 255, duration: 450, delay: i * 150, repeatCount: -1, autoReverse: true,
                mode: Clutter.AnimationMode.EASE_IN_OUT_SINE,
            });
        }
    }
});

export default class ClaudeUsageNotchExtension extends Extension {
    enable() {
        GLib.mkdir_with_parents(DATA, 0o700);
        this._timers = new Map();
        this._mtimes = {};
        this._status = null;
        this._stats = null;
        this._saved = {draft: '', notify: 0, warned: 0, stopped: 0, greeted: 0, ...readJson('notch.json')};
        this._panel = null;     // null, usage, save, warn, stop, back
        this._tab = 'usage';
        this._work = {active: false, added: 0, base: 0};
        this._statsAsked = 0;
        this._cancel = new Gio.Cancellable();

        this._moveClock();
        this.notch = new Notch(this);
        Main.layoutManager.addTopChrome(this.notch, {affectsInputRegion: true, trackFullscreen: true});
        Main.layoutManager.connectObject('monitors-changed', () => this._render(true), this);
        Main.panel.connectObject('notify::height', () => this._render(true), this);
        Main.extensionManager.connectObject('extension-state-changed', () => this._watchOther(), this);
        this._watchOther();
        this._every('tick', 2000, () => this._tick());
        this._tick();
    }

    disable() {
        this.releaseKeys();
        this._cancel.cancel();
        for (const id of this._timers.values())
            GLib.source_remove(id);
        this._timers.clear();
        this._other?.disconnectObject(this);
        this._other = null;
        Main.extensionManager.disconnectObject(this);
        Main.layoutManager.disconnectObject(this);
        Main.panel.disconnectObject(this);
        this.notch.destroy();
        this.notch = null;
        this._restoreClock();
        this._status = this._stats = this._view = this._saved = this._cancel = null;
        this._key = '';
    }

    // ------------------------------------------------------------- timers
    _clear(name) {
        const id = this._timers.get(name);
        if (id)
            GLib.source_remove(id);
        this._timers.delete(name);
    }

    _after(name, ms, fn) {
        this._clear(name);
        this._timers.set(name, GLib.timeout_add(GLib.PRIORITY_DEFAULT, ms, () => {
            this._timers.delete(name);
            fn();
            return GLib.SOURCE_REMOVE;
        }));
    }

    _every(name, ms, fn) {
        this._clear(name);
        this._timers.set(name, GLib.timeout_add(GLib.PRIORITY_DEFAULT, ms, () => {
            fn();
            return GLib.SOURCE_CONTINUE;
        }));
    }

    // -------------------------------------------------------------- top bar
    _moveClock() {
        const clock = Main.panel.statusArea.dateMenu?.container;
        if (clock?.get_parent() !== Main.panel._centerBox)
            return;
        this._clockIndex = Main.panel._centerBox.get_children().indexOf(clock);
        Main.panel._centerBox.remove_child(clock);
        Main.panel._rightBox.add_child(clock);
        this._clock = clock;
    }

    _restoreClock() {
        if (this._clock && this._clock.get_parent() === Main.panel._rightBox) {
            Main.panel._rightBox.remove_child(this._clock);
            Main.panel._centerBox.insert_child_at_index(this._clock, this._clockIndex);
        }
        this._clock = null;
    }

    _watchOther() {
        const found = OTHER_NOTCHES
            .map(id => Main.extensionManager.lookup(id)?.stateObj?.notch)
            .find(n => n) ?? null;
        if (found === this._other)
            return;
        this._other?.disconnectObject(this);
        this._other = found;
        found?.connectObject('notify::width', () => this._render(),
            'notify::height', () => this._render(),
            'destroy', () => {
                this._other = null;     // the next tick moves us back to the middle
            }, this);
        this._render();
    }

    // ----------------------------------------------------------------- data
    async _mtime(path) {
        try {
            const info = await Gio.File.new_for_path(path).query_info_async(
                'time::modified,time::modified-usec', Gio.FileQueryInfoFlags.NONE,
                GLib.PRIORITY_DEFAULT, this._cancel);
            return info.get_attribute_uint64('time::modified') +
                info.get_attribute_uint32('time::modified-usec') / 1e6;
        } catch {
            return 0;
        }
    }

    async _load(name) {
        const path = `${DATA}/${name}`;
        const m = await this._mtime(path);
        if (!this._cancel || m === this._mtimes[name])
            return undefined;
        this._mtimes[name] = m;
        if (!m)
            return null;
        try {
            const [bytes] = await Gio.File.new_for_path(path).load_contents_async(this._cancel);
            return JSON.parse(new TextDecoder().decode(bytes));
        } catch {
            return undefined;
        }
    }

    async _tick() {
        if (this._busy)
            return;
        this._busy = true;
        try {
            const status = await this._load('status.json');
            const stats = await this._load('stats.json');
            const path = (status ?? this._status)?.transcript_path;
            const wrote = path ? await this._mtime(path) : 0;
            if (!this.notch)
                return;
            if (status !== undefined)
                this._status = status;
            if (stats !== undefined)
                this._stats = stats;
            const active = wrote > 0 && nowS() - wrote < WORKING_S;
            const chat = this._status?.chat_tokens ?? 0;
            if (active && !this._work.active)
                this._work.base = chat;
            this._work.active = active;
            this._work.added = active ? Math.max(0, chat - this._work.base) : 0;
            if (active || this._panel)
                this._refreshStats();
            this._autoOpen();
            this._render();
        } catch (e) {
            console.error(`[claude-usage-notch] ${e}`);
        } finally {
            this._busy = false;
        }
    }

    _refreshStats() {
        if (nowS() - this._statsAsked < STATS_EVERY_S)
            return;
        this._statsAsked = nowS();
        try {
            Gio.Subprocess.new(['nice', '-n', '19', 'python3', `${DATA}/claude_notch.py`, 'stats'],
                Gio.SubprocessFlags.STDOUT_SILENCE | Gio.SubprocessFlags.STDERR_SILENCE);
        } catch (e) {
            console.error(`[claude-usage-notch] stats: ${e}`);
        }
    }

    _save() {
        try {
            GLib.file_set_contents(`${DATA}/notch.json`, JSON.stringify(this._saved));
        } catch (e) {
            console.error(`[claude-usage-notch] save: ${e}`);
        }
    }

    _autoOpen() {
        const s = this._saved, now = nowS();
        const v = view(this._status, this._stats, now, this._work);
        const five = this._status?.five_hour;
        if (s.notify && now >= s.notify) {
            s.notify = 0;
            this._save();
            Main.notify('Your Claude window has reset',
                s.draft ? 'Your saved prompt is ready in the notch.' : 'You can carry on now.');
        }
        if (v.resetAt && v.pct >= 100 && s.stopped !== v.resetAt) {
            s.stopped = v.resetAt;
            this._save();
            this._popup('stop');
        } else if (v.state === 'warn' && v.resetAt && v.pct >= 80 && v.pct < 100 && s.warned !== v.resetAt) {
            s.warned = v.resetAt;
            this._save();
            this._popup('warn');
        } else if (five && five.resets_at <= now && s.draft && s.stopped === five.resets_at && s.greeted !== five.resets_at) {
            s.greeted = five.resets_at;
            this._save();
            this._popup('back');
        }
    }

    // ------------------------------------------------------- open and close
    _popup(kind) {
        this._panel = kind;
        this._after('close', 14000, () => this._close());
    }

    _close() {
        if (this._grab || this.notch.hover) {
            this._after('close', 1500, () => this._close());
            return;
        }
        this._panel = null;
        this._tab = 'usage';
        this._render();
    }

    _open() {
        if (this._panel || !this._view)
            return;
        this._panel = this._view.state === 'stop' ? 'stop' : this._tab;
        this._refreshStats();
        this._render();
    }

    hoverChanged() {
        if (this.notch.hover) {
            this._clear('close');
            if (!this._panel)
                this._after('open', 220, () => this.notch.hover && this._open());
        } else {
            this._clear('open');
            if (this._panel)
                this._after('close', 400, () => this._close());
        }
    }

    pressed() {
        this.releaseKeys();
        this._open();
        return Clutter.EVENT_PROPAGATE;
    }

    _takeKeys(entry) {
        if (this._grab)
            return;
        const grab = Main.pushModal(this.notch, {actionMode: Shell.ActionMode.POPUP});
        if (grab.get_seat_state() === Clutter.GrabState.NONE) {
            Main.popModal(grab);
            return;
        }
        this._grab = grab;
        // a click anywhere else gives the keyboard back
        this._outside = global.stage.connect('captured-event', (_s, e) => {
            if (e.type() !== Clutter.EventType.BUTTON_PRESS)
                return Clutter.EVENT_PROPAGATE;
            const [x, y] = e.get_coords();
            const [nx, ny] = this.notch.get_transformed_position();
            if (x < nx || y < ny || x > nx + this.notch.width || y > ny + this.notch.height)
                this.releaseKeys();
            return Clutter.EVENT_PROPAGATE;
        });
        entry.clutter_text.grab_key_focus();
    }

    releaseKeys() {
        if (this._outside)
            global.stage.disconnect(this._outside);
        this._outside = 0;
        if (!this._grab)
            return;
        const grab = this._grab;
        this._grab = null;
        Main.popModal(grab);
        global.stage.set_key_focus(null);
        this._save();
        if (this.notch && !this.notch.hover)
            this._after('close', 400, () => this._close());
    }

    _copy(text, button) {
        St.Clipboard.get_default().set_text(St.ClipboardType.CLIPBOARD, text);
        button.child.text = 'Copied';
    }

    // --------------------------------------------------------------- render
    _render(force = false) {
        if (!this.notch)
            return;
        const v = this._view = view(this._status, this._stats, nowS(), this._work);
        if (v.state === 'idle' && ['usage', 'save'].includes(this._panel) && !this.notch.hover)
            this._panel = null;
        // a rebuild would drop the text cursor, so leave the panel alone while typing
        const key = JSON.stringify([v, this._panel, this._saved.notify, this._saved.draft !== '', this.notch.f]);
        if ((force || key !== this._key) && !this._grab) {
            this._key = key;
            this._draw(v);
        }
        this._place(force);
    }

    _place(force) {
        const n = this.notch, mon = Main.layoutManager.primaryMonitor;
        if (!mon || !n.dims)
            return;
        const other = this._other?.visible ? this._other : null;
        const bar = Math.max(28, Main.panel.height);
        let x = mon.x + mon.width / 2, show = true;
        if (other) {
            if (this._panel)
                n.get_parent()?.set_child_above_sibling(n, other);
            else if (this._view.state === 'idle' || other.height > bar + 20)
                show = false;
            else
                x = mon.x + (mon.width + other.width) / 2 - SHOULDER + (n.dims[0] / 2 - SHOULDER + 14) * n.f;
        }
        const first = !n.visible;
        n.visible = show;
        if (show)
            n.place(x, !first && !force);
    }

    _draw(v) {
        const n = this.notch;
        const colour = LEVEL[v.level];
        switch (this._panel) {
        case 'usage': return n.show_(780, 384, [CORAL, 0.2], p => this._usage(p, v));
        case 'save': return n.show_(780, v.tips.length ? 138 + 69 * v.tips.length : 210, [CORAL, 0.2], p => this._tips(p, v));
        case 'warn': return n.show_(620, 168, [LEVEL.warn, 0.3], p => this._warn(p, v));
        case 'stop': return n.show_(660, 226, [LEVEL.stop, 0.26], p => this._stop(p, v));
        case 'back': return n.show_(620, 168, [LEVEL.ok, 0.26], p => this._back(p));
        }
        const h = Math.round(Main.panel.height / n.f) + 5;
        if (v.state === 'idle')
            return n.show_(200, h, null, () => {});
        const glow = ['calm', 'work'].includes(v.state) ? CORAL : colour;
        return n.show_(362, h, [glow, 0.3], p => {
            const y = h / 2, loud = ['warn', 'stop'].includes(v.state);
            p.spark(-138, y, 8.5);
            p.text(-121, y + 5, v.left, 14, 700, loud ? colour : '#ffffff');
            p.ring(139, y, 7.5, v.state === 'fresh' ? 0 : v.pct, colour, 3.2);
            p.text(124, y + 5, v.right, 14, 600, '#d6d6da', 'end');
            if (this._work.active && v.state !== 'stop')
                p.dots(0, y);
        });
    }

    _header(p, v) {
        p.spark(-345, 46, 11);
        p.text(-324, 52, 'Claude Code', 17, 700);
        p.text(-210, 52, v.model, 14, 500, '#a5a5ad', 'start', 200);
        p.box(140, 30, 216, 34, 'cun-tabs');
        for (const [id, label, x, w] of [['usage', 'Usage', 142, 100], ['save', 'Save tokens', 242, 112]]) {
            const on = this._panel === id;
            p.button(x, 32, w, 30, label, on ? 'tab on' : 'tab', 13, () => {
                this._panel = this._tab = id;
                this._render();
            }, on ? '#111111' : GREY);
        }
    }

    _usage(p, v) {
        const x = -356, r = 356, tx = x + 186;
        this._header(p, v);
        p.ring(x + 76, 172, 64, v.resetAt ? v.pct : 0, LEVEL[v.level], 12);
        p.text(x + 76, 181, v.resetAt ? `${v.pct}%` : '0%', 32, 700, '#ffffff', 'middle');
        p.text(x + 76, 202, 'used', 13, 500, '#a5a5ad', 'middle');
        p.text(tx, 122, v.title, 25, 700);
        p.text(r, 122, v.reset, 15, 600, '#d6d6da', 'end');
        p.text(tx, 146, v.pace, 14, 500, GREY);
        const bw = (r - tx) / 10, top = Math.max(1, ...v.bars);
        for (let i = 0; i < 10; i++) {
            const bx = tx + i * bw;
            if (v.barNow >= 0 && i <= v.barNow) {
                const h = Math.max(3, v.bars[i] / top * 52);
                p.rect(bx, 218 - h, bw - 6, h, 5, i === v.barNow ? CORAL : '#7b7b85');
            } else {
                p.rect(bx, 204, bw - 6, 14, 5, '#5c5c66', 1, true);
            }
        }
        p.text(tx, 238, v.barStart, 12, 500, '#8d8d96');
        if (v.barNow > 0)
            p.text(tx + (v.barNow + 0.5) * bw - 3, 238, 'Now', 12, 700, '#ffffff', 'middle');
        p.rect(x, 262, r - x, 1, 0, '#ffffff', 0.12);
        [['This week', v.week, 'Not reported yet'], ['This chat', v.chat, 'No chat yet']].forEach(([name, d, none], i) => {
            const y = 294 + i * 50;
            p.text(x, y, name, 14, 600);
            p.meter(tx, y - 8, 190, d?.pct ?? 0, LEVEL[d?.level ?? 'ok']);
            p.text(r, y, d?.note ?? none, 13, 500, GREY, 'end');
            if (d)
                p.text(tx - 22, y, d.value, 14, 700, '#ffffff', 'end');
        });
    }

    _tips(p, v) {
        const x = -356, r = 356;
        this._header(p, v);
        if (!v.tips.length) {
            p.text(x, 122, this._stats ? 'No big drains in your last 30 days.' : 'Reading your last 30 days…', 20, 700);
            p.text(x, 150, 'Tips show up here when a habit costs you a lot of tokens.', 14, 500, GREY);
            return;
        }
        p.text(x, 102, 'Your biggest drains, last 30 days', 14, 600, GREY);
        v.tips.forEach((t, i) => {
            const y = 118 + i * 69;
            p.box(x, y, r - x, 61, i ? 'cun-card' : 'cun-card first');
            p.text(x + 18, y + 26, t.title, 15, 700);
            p.text(x + 18, y + 46, t.detail, 13, 500, GREY);
            p.button(r - 154, y + 14, 142, 33, t.button, i ? '' : 'primary', 13, b => this._copy(t.copy, b));
        });
    }

    _warn(p, v) {
        const x = -278, r = 278;
        if (!v.warn)
            return;
        p.ring(x + 38, 76, 33, v.pct, LEVEL[v.level], 8);
        p.text(x + 38, 82, `${v.pct}%`, 16, 700, '#ffffff', 'middle');
        p.text(x + 96, 60, v.warn.title, 18, 700);
        v.warn.lines.forEach((s, i) => p.text(x + 96, 84 + i * 19, s, 14, 500, '#c6c6cd'));
        if (v.warn.copy)
            p.button(r - 264, 118, 84, 32, 'Later', '', 13, () => this._dismiss());
        p.button(r - 172, 118, 172, 32, v.warn.button, 'primary', 13,
            b => v.warn.copy ? this._copy(v.warn.copy, b) : this._dismiss());
    }

    _stop(p, v) {
        const x = -298, r = 298, s = this._saved;
        p.ring(x + 38, 74, 33, v.pct, LEVEL[v.level], 8);
        p.text(x + 38, 79, v.right, v.right.length > 5 ? 12 : 15, 700, '#ffffff', 'middle');
        p.text(x + 96, 64, v.resetAt ? `Limit reached. Back at ${v.reset}.` : 'Your window has reset.', 20, 700);
        p.text(x + 96, 89, 'Write your next prompt now and copy it when the window resets.', 14, 500, '#c6c6cd');
        const entry = new St.Entry({
            style_class: 'cun-entry', text: s.draft, hint_text: 'Your next prompt', can_focus: true,
            reactive: true, track_hover: true, accessible_name: 'Your next prompt',
        });
        p._put(entry, x, 122, r - x, 42);
        const note = p.text(x, 198, s.draft ? 'Draft saved' : 'Nothing saved yet', 13, 500, '#a5a5ad');
        entry.clutter_text.connect('button-press-event', () => {
            this._takeKeys(entry);
            return Clutter.EVENT_PROPAGATE;
        });
        entry.clutter_text.connect('text-changed', () => {
            s.draft = entry.text;
            note.text = s.draft ? 'Draft saved' : 'Nothing saved yet';
            this._after('save', 400, () => this._save());
        });
        entry.clutter_text.connect('activate', () => this.releaseKeys());
        p.button(r - 258, 178, 90, 32, 'Copy', '', 13, b => s.draft && this._copy(s.draft, b));
        const on = s.notify === v.resetAt && s.notify > 0;
        p.button(r - 158, 178, 158, 32, on ? `Will notify at ${v.reset}` : `Notify me at ${v.reset}`,
            on ? '' : 'primary', 13, () => {
                s.notify = on ? 0 : v.resetAt;
                this._save();
                this._render();
            });
    }

    _back(p) {
        const x = -278, r = 278;
        p.ring(x + 38, 76, 33, 100, LEVEL.ok, 8);
        p.spark(x + 38, 76, 13);
        p.text(x + 96, 60, 'Your window has reset', 18, 700);
        p.text(x + 96, 84, this._saved.draft.replace(/\s+/g, ' '), 14, 500, '#c6c6cd', 'start', r - x - 96);
        p.button(r - 264, 118, 84, 32, 'Later', '', 13, () => this._dismiss());
        p.button(r - 172, 118, 172, 32, 'Copy my prompt', 'primary', 13, b => this._copy(this._saved.draft, b));
    }

    _dismiss() {
        this._clear('close');
        this._panel = null;
        this._render();
    }
}
