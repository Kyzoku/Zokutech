// ==UserScript==
// @name         Steam: Header & Store Tweaks
// @version      2026.12.03
// @license      none
// @description  Part: Compacts the Steam header and hides broadcast/sale banners (store + community).
//               Part: Adult-only store pages get a 🔞 banner and a purple theme (Steam blues recoloured).
//               Part: Theme can be switched on/off from the Violentmonkey menu.
//               (Converted from Stylus style "store.steampowered.com".)
// @author       Kryzalin
// @match        *://store.steampowered.com/*
// @match        *://*.steamcommunity.com/*
// @grant        GM_addStyle
// @grant        GM_getValue
// @grant        GM_setValue
// @grant        GM_registerMenuCommand
// @run-at       document-start
// @downloadURL  https://raw.githubusercontent.com/Kyzoku/Zokutech/main/Userscripts/Steam-%20Header%20%26%20Store%20Tweaks.user.js
// @updateURL    https://raw.githubusercontent.com/Kyzoku/Zokutech/main/Userscripts/Steam-%20Header%20%26%20Store%20Tweaks.user.js
// ==/UserScript==

(function () {
    'use strict';

    const host = location.hostname;
    const isStore = host === 'store.steampowered.com';
    const isCommunity = host === 'steamcommunity.com' || host.endsWith('.steamcommunity.com');

    // Adult store pages are detected by Steam's mature content notice.
    const ADULT = 'body:has(.mature_content_notice)';

    // =====================================================
    // Settings (Violentmonkey menu)
    // =====================================================

    // Purple theme on/off. The 🔞 banner stays either way.
    const THEME_ON = GM_getValue('adultTheme', true);

    // App IDs seen with the mature notice, learned automatically. Used to hide
    // those pages until the recolour has run, so they don't flash blue.
    const KNOWN_KEY = 'knownAdultApps';
    const KNOWN_MAX = 1000;
    const appId = (location.pathname.match(/^\/app\/(\d+)/) || [])[1] || null;

    if (isStore) {
        GM_registerMenuCommand(`Adult theme: ${THEME_ON ? 'ON' : 'OFF'} (click to turn ${THEME_ON ? 'off' : 'on'})`, () => {
            GM_setValue('adultTheme', !THEME_ON);
            location.reload();
        });
    }

    // =====================================================
    // Shared (Store + Community)
    // =====================================================

    GM_addStyle(`
        div#broadcast,
        a.saleEventBannerLink,
        .mature_content_notice {
            display: none !important;
        }

        /* Header rules are scoped to Steam's header (#global_header): the bare
           "div.content" also matched forum posts, sidebar boxes and the key
           activation page/popup, squashing them to 56px. */
        #global_header div.logo,
        #global_header div.supernav_container {
            margin-top: -24px !important;
        }

        #global_header > div.content {
            height: 56px !important;
        }

        #as-menu {
            margin-right: 8px !important;
            position: relative !important;
            right: 50px !important;
            top: 7px !important;
        }

        #as-menu button {
            font-size: 0 !important;
        }

        #as-menu button::after {
            content: "AS" !important;
            font-size: 12px !important;
        }

        #header_wallet_balance {
            position: relative !important;
            top: -14px !important;
        }

        #global_header a[aria-label="View your profile"] {
            position: relative !important;
            top: 6px !important;
        }
    `);

    // =====================================================
    // Store Only
    // =====================================================

    if (isStore) {
        GM_addStyle(`
            #header_notification_area,
            #account_pulldown {
                margin-right: 8px !important;
                position: relative !important;
                right: 50px !important;
                top: 10px !important;
            }

            div.game_description_snippet {
                margin-bottom: 6px;
                margin-top: -6px;
            }

            /* ---- Adult Only banner (fits the header image exactly) ---- */
            ${ADULT} #gameHeaderImageCtn::after {
                align-items: center;
                background: #BC3163;
                border: 1px solid #000000;
                box-sizing: border-box;
                color: white;
                content: "🔞 Adult Only 🔞";
                display: flex;
                font-weight: bold;
                gap: 8px;
                height: 40px;
                justify-content: center;
                margin: -3px 0 0 0;
                width: 100%;
            }
        `);
    }

    // =====================================================
    // Store Only: Adult theme CSS (only when the theme is on)
    // =====================================================

    if (isStore && THEME_ON) {
        GM_addStyle(`
            /* ---- No blue flash on load ----
               Known adult pages (html.kz-wait, set below from the learned list)
               are hidden from the start; any other page is hidden as soon as
               the mature notice appears. Both are shown again (html.kz-ready)
               once the first recolour pass is done. */
            html.kz-wait:not(.kz-ready) body,
            html:not(.kz-ready) ${ADULT} {
                visibility: hidden !important;
            }

            /* ---- Adult page base tint (sits over Steam's #1b2838 body) ---- */
            ${ADULT} .responsive_page_frame {
                background: rgba(246, 74, 138, 0.3) !important;
            }

            /* Base text colour (Steam's #c6d4df shifted to lavender). The body
               itself is skipped by the recolour pass so its #1b2838 background
               stays under the tint above. */
            ${ADULT} {
                color: rgb(220, 200, 217) !important;
            }

            /* Second radial "glow" Steam draws at the wishlist row; it made the
               background look like it restarted there. */
            ${ADULT} .game_background_lighten {
                display: none !important;
            }

            /* Blue glow at the top of the page */
            ${ADULT} .game_page_background_ctn {
                background-image: radial-gradient(1000px 500px at 23% 0%, rgba(150, 50, 120, 0.55), rgba(0, 0, 0, 0)) !important;
            }

            /* Section heading underline (a blue PNG) */
            ${ADULT} h2.gradientbg,
            ${ADULT} .game_page_autocollapse_ctn h2,
            ${ADULT} #game_area_description h2 {
                background-image: linear-gradient(to right, rgba(220, 110, 190, 0.6) 0%, rgba(220, 110, 190, 0) 100%) !important;
                background-position: bottom left !important;
                background-repeat: no-repeat !important;
                background-size: 100% 1px !important;
            }

            /* "READ MORE" fade over long descriptions: Steam uses a navy PNG.
               Fade into the tinted page colour instead (#1b2838 + the pink tint
               above = rgb(93, 50, 81)), so it blends in. */
            ${ADULT} .game_page_autocollapse_fade {
                background-image: linear-gradient(to bottom, rgba(93, 50, 81, 0) 0px, rgb(93, 50, 81) 52px, rgb(93, 50, 81) 100%) !important;
                background-repeat: no-repeat !important;
                background-size: 100% 100% !important;
            }

            /* Blue UI icon images (report flag, Ignore dropdown arrow, etc.).
               These are pictures, so they're hue-rotated instead of recoloured. */
            ${ADULT} #ReportAppBtn i,
            ${ADULT} [class*="btnv6_blue"] i[class*="ico"],
            ${ADULT} [class*="btnv6_blue"] img,
            ${ADULT} .queue_ignore_menu_arrow img,
            ${ADULT} .queue_btn_ignore_menu img,
            ${ADULT} img[src*="btn_arrow_down"] {
                filter: hue-rotate(105deg) saturate(0.9) !important;
            }

        `);
    }

    // =====================================================
    // Store Only: Adult page recolour
    // Steam's newer sections (reviews, carousels, menus) use generated class
    // names that change between builds, so instead of per-selector CSS this
    // walks the page and shifts any Steam blue/slate colour to purple.
    // Only colours are touched; images and videos are left alone.
    // =====================================================

    (function SteamAdultRecolor() {
        if (!isStore || !THEME_ON) return;

        // ---- No blue flash on load ----
        const root = document.documentElement;
        function reveal() {
            root.classList.add('kz-ready');
            root.classList.remove('kz-wait');
        }
        function knownList() {
            const v = GM_getValue(KNOWN_KEY, []);
            return Array.isArray(v) ? v : [];
        }
        if (appId && knownList().includes(appId)) root.classList.add('kz-wait');
        // Never hide a page for longer than this, even if the recolour isn't
        // done yet: a bit of blue is better than a slow page.
        const MAX_HIDE_MS = 1000;
        setTimeout(reveal, MAX_HIDE_MS);

        const HUE_SHIFT = 105;      // Steam blue (~205°) -> purple/pink (~310°)
        const HUE_MIN = 175;        // range treated as "Steam blue"
        const HUE_MAX = 245;
        const MIN_CHROMA = 12;      // ignore near-neutral greys (0–255 scale)
        const BRIGHT_SAT = 0.8;     // tone down bright accents a little

        const PROPS = [
            'color',
            'background-color',
            'background-image',
            'border-top-color',
            'border-right-color',
            'border-bottom-color',
            'border-left-color',
            'outline-color',
            'box-shadow',
            'text-shadow',
            'fill',
            'stroke'
        ];
        const BORDER_WIDTH = {
            'border-top-color': 'border-top-width',
            'border-right-color': 'border-right-width',
            'border-bottom-color': 'border-bottom-width',
            'border-left-color': 'border-left-width'
        };
        // Inherited properties: if a child has the same value as its parent it
        // just inherits, so only the parent needs rewriting.
        const INHERITED = new Set(['color', 'text-shadow', 'fill', 'stroke']);
        const SKIP_TAGS = new Set(['HTML', 'BODY', 'IMG', 'VIDEO', 'CANVAS', 'IFRAME', 'PICTURE', 'SOURCE', 'SCRIPT', 'STYLE', 'LINK', 'META', 'NOSCRIPT', 'BR']);

        const RGB_RE = /rgba?\(\s*([\d.]+)[\s,]+([\d.]+)[\s,]+([\d.]+)\s*(?:[,/]\s*([\d.]+%?)\s*)?\)/g;

        function shiftRGB(r, g, b) {
            const max = Math.max(r, g, b);
            const min = Math.min(r, g, b);
            const d = max - min;
            if (d < MIN_CHROMA) return null;

            let h;
            if (max === r) h = ((g - b) / d) % 6;
            else if (max === g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h = (h * 60 + 360) % 360;
            if (h < HUE_MIN || h > HUE_MAX) return null;

            const l = (max + min) / 510;
            let s = d / 255 / (1 - Math.abs(2 * l - 1));
            if (l > 0.5) s *= BRIGHT_SAT;

            h = (h + HUE_SHIFT) % 360;
            const c = (1 - Math.abs(2 * l - 1)) * s;
            const x = c * (1 - Math.abs((h / 60) % 2 - 1));
            const m = l - c / 2;
            let rgb;
            if (h < 60) rgb = [c, x, 0];
            else if (h < 120) rgb = [x, c, 0];
            else if (h < 180) rgb = [0, c, x];
            else if (h < 240) rgb = [0, x, c];
            else if (h < 300) rgb = [x, 0, c];
            else rgb = [c, 0, x];
            return rgb.map(v => Math.round((v + m) * 255));
        }

        function shiftValue(value) {
            let changed = false;
            const out = value.replace(RGB_RE, (match, r, g, b, a) => {
                const s = shiftRGB(+r, +g, +b);
                if (!s) return match;
                changed = true;
                return a !== undefined ? `rgba(${s.join(', ')}, ${a})` : `rgb(${s.join(', ')})`;
            });
            return changed ? out : null;
        }

        // ---- Where the new colours go ----
        // Everything is written as rules in one stylesheet, keyed by a
        // data-kzp attribute on the element, not as inline styles. Hover
        // rules can then outrank the resting colours (inline !important can't
        // be beaten). Selectors are boosted with :not(#_) so they beat Steam's
        // own !important rules.
        const BOOST = ':not(#_):not(#_)';
        const BOOST_HOVER = ':not(#_):not(#_):not(#_)';
        const PSEUDOS = ['', '::before', '::after']; // '' = the element itself
        const rules = new Map();    // "id|pseudo" -> { prop: value }
        const orig = new Map();     // id -> { prop: original value } (element only)
        const hoverRules = new Map(); // hover id -> css text
        let nextId = 0;
        let hoverId = 0;
        let sheet = null;

        function idOf(el) {
            if (!el.dataset.kzp) el.dataset.kzp = String(++nextId);
            return el.dataset.kzp;
        }
        function decl(obj) {
            return Object.entries(obj).map(([p, v]) => `${p}: ${v} !important;`).join(' ');
        }
        function sync() {
            if (!sheet) {
                sheet = document.createElement('style');
                sheet.id = 'kz-adult-recolor';
                document.head.appendChild(sheet);
            }
            let css = '';
            for (const [key, obj] of rules) {
                const [id, ps] = key.split('|');
                css += `html body [data-kzp="${id}"]${BOOST}${ps}{${decl(obj)}}\n`;
            }
            for (const text of hoverRules.values()) css += text;
            sheet.textContent = css;
        }
        function clearRules(el) {
            const id = el.dataset && el.dataset.kzp;
            if (!id) return false;
            let any = false;
            for (const ps of PSEUDOS) any = rules.delete(`${id}|${ps}`) || any;
            orig.delete(id);
            return any;
        }

        // ---- Transitions ----
        // Many Steam buttons fade their colours. Reading mid-fade gives a
        // half-way value, so colour transitions are finished before reading.
        const PROP_SET = new Set(PROPS);
        function finishColorTransitions() {
            if (!document.getAnimations) return;
            for (const a of document.getAnimations()) {
                if (typeof CSSTransition !== 'undefined' && a instanceof CSSTransition && PROP_SET.has(a.transitionProperty)) {
                    try { a.finish(); } catch (e) { /* ignore */ }
                }
            }
        }

        // Collect the changes needed for one element or pseudo-element.
        // Returns true if something matched its parent and was deferred.
        function check(cs, pcs, out, originals) {
            let defer = false;
            for (const p of PROPS) {
                const v = cs.getPropertyValue(p);
                if (!v || v === 'none') continue;
                if (p === 'background-image' && !v.includes('gradient')) continue;
                if (BORDER_WIDTH[p] && parseFloat(cs.getPropertyValue(BORDER_WIDTH[p])) === 0) continue;
                if (p === 'outline-color' && cs.getPropertyValue('outline-style') === 'none') continue;
                const n = shiftValue(v);
                if (!n) continue;
                if (pcs && INHERITED.has(p) && pcs.getPropertyValue(p) === v) {
                    defer = true;
                    continue;
                }
                out[p] = n;
                if (originals) originals[p] = v;
            }
            return defer;
        }

        // ---- Hover ----
        // Recolouring a hovered link/button would save its hover colours as
        // its normal colours, so those are skipped and re-checked once the
        // mouse has left.
        const INTERACTIVE = 'a, button, summary, label, [role="button"], [tabindex], .Focusable, [class*="btn"]';
        // Soft pink used for white buttons that appear inside a hovered card
        // (e.g. the card's "..." button). Set to null to keep Steam's white.
        const WHITE_BUTTON_TINT = 'rgb(240, 196, 230)';

        // A "hover root" is anything with its own hover look: links/buttons,
        // small pointer elements, or the outermost element of a pointer-cursor
        // run (cursor is inherited, so only where it starts counts).
        function isHoverRoot(el) {
            if (el.matches(INTERACTIVE)) return true;
            if (getComputedStyle(el).cursor !== 'pointer') return false;
            // Small pointer elements are buttons (e.g. a "..." inside a card)
            // even though they inherit the card's pointer cursor.
            const r = el.getBoundingClientRect();
            if (r.width > 0 && r.width <= 64 && r.height <= 48) return true;
            const p = el.parentElement;
            return !p || getComputedStyle(p).cursor !== 'pointer';
        }

        // Skip elements whose colours currently depend on hover: they sit in
        // (or are) a hovered link/button. Re-checked once the mouse has left.
        const hoverPending = new Set();
        function hoverLocked(el) {
            for (let p = el; p && p !== document.body; p = p.parentElement) {
                if (p.matches(':hover') && isHoverRoot(p)) return true;
            }
            return false;
        }

        // Hover states themselves: each time the mouse moves onto a different
        // set of links/buttons, our rules are switched off for a moment for
        // each of them, Steam's real hover colours are read, and they're saved
        // as ":hover" rules (blue -> purple; other changes such as white text
        // kept). Reading every time, rather than once per element, keeps up
        // with Steam rebuilding cards and their buttons.
        let lastHoverKey = '';
        function themeHover(target, force) {
            if (!target || !target.closest) return;
            const roots = [];
            for (let el = target; el && el !== document.body; el = el.parentElement) {
                if (isHoverRoot(el)) roots.push(el); // innermost first
            }
            const key = roots.map(r => idOf(r)).join(',');
            if (!force && key === lastHoverKey) return;
            lastHoverKey = key;
            for (const r of roots) themeHoverRoot(r, roots);
        }

        function luminance(v) {
            const m = /rgba?\(\s*([\d.]+)[\s,]+([\d.]+)[\s,]+([\d.]+)\s*(?:[,/]\s*([\d.]+))?/.exec(v);
            if (!m) return null;
            const a = m[4] === undefined ? 1 : +m[4];
            return { l: (Math.max(+m[1], +m[2], +m[3]) + Math.min(+m[1], +m[2], +m[3])) / 510, a, chroma: Math.max(+m[1], +m[2], +m[3]) - Math.min(+m[1], +m[2], +m[3]) };
        }

        function themeHoverRoot(i, hoveredRoots) {
            if (!i.isConnected || !i.matches(':hover')) return;

            // Leave out nested hover roots that are hovered themselves (and
            // their contents): their values right now are their own hover
            // state, not this element's. They get their own rules.
            const inner = hoveredRoots.slice(0, hoveredRoots.indexOf(i));
            const els = [i, ...i.querySelectorAll('*')].filter(e =>
                !SKIP_TAGS.has(e.tagName) && !inner.some(r => r.contains(e)));

            // Switch all our rules off for these elements while reading: both
            // resting (data-kzp) and hover (data-kzi) rules. Reading with our
            // own hover rule active saw "no blue" and deleted it, so the next
            // hover was blue again (the on/off flicker between hovers).
            const saved = els.map(e => [e, e.dataset.kzp, e.dataset.kzi]);
            for (const [e, id, hid] of saved) {
                if (id) delete e.dataset.kzp;
                if (hid) delete e.dataset.kzi;
            }
            finishColorTransitions();

            const found = [];
            for (const [el, id] of saved) {
                const cs = getComputedStyle(el);
                const before = (id && orig.get(id)) || {};
                const out = {};
                for (const p of PROPS) {
                    const v = cs.getPropertyValue(p);
                    if (!v) continue;
                    const n = shiftValue(v);
                    if (p in before) {
                        // We recolour this prop at rest: on hover use Steam's
                        // hover value if it differs (shifted if blue).
                        if (v !== before[p]) out[p] = n || v;
                    } else if (n) {
                        if (p === 'background-image' && !v.includes('gradient')) continue;
                        if (BORDER_WIDTH[p] && parseFloat(cs.getPropertyValue(BORDER_WIDTH[p])) === 0) continue;
                        if (p === 'outline-color' && cs.getPropertyValue('outline-style') === 'none') continue;
                        out[p] = n;
                    }
                }
                // White button shown inside a hovered card -> soft pink.
                if (WHITE_BUTTON_TINT && el !== i && !out['background-color']) {
                    const r = el.getBoundingClientRect();
                    const bg = luminance(cs.backgroundColor);
                    if (bg && bg.a > 0.8 && bg.l > 0.9 && bg.chroma < 20 && r.width <= 64 && r.height <= 48 && isHoverRoot(el)) {
                        out['background-color'] = WHITE_BUTTON_TINT;
                    }
                }
                if (Object.keys(out).length) found.push([el, out]);
            }

            for (const [e, id, hid] of saved) {
                if (id) e.dataset.kzp = id;
                if (hid) e.dataset.kzi = hid;
            }
            if (!i.dataset.kzi) i.dataset.kzi = String(++hoverId);
            const hid = i.dataset.kzi;
            let css = '';
            for (const [el, out] of found) {
                const id = idOf(el);
                const sel = el === i
                    ? `html body [data-kzi="${hid}"]${BOOST_HOVER}:hover`
                    : `html body [data-kzi="${hid}"]${BOOST_HOVER}:hover [data-kzp="${id}"]`;
                css += `${sel}{${decl(out)}}\n`;
            }
            // Replace (not add to) this element's hover rules, so a re-read
            // also drops anything recorded wrongly before.
            if ((hoverRules.get(hid) || '') !== css) {
                hoverRules.set(hid, css);
                sync();
            }
            finishColorTransitions();
        }

        // Reads and writes are done in separate phases: interleaving them makes
        // the browser recalculate styles after every write (seconds on Steam).
        function recolor(elements, reset) {
            if (reset) {
                // Drop our earlier values so a class change is re-evaluated.
                let dirty = false;
                for (const el of elements) dirty = clearRules(el) || dirty;
                if (dirty) sync();
            }

            // Children that matched their (blue) parent are re-checked after the
            // parent is fixed: most just inherit, but some set the same blue
            // explicitly. A few rounds covers nested cases.
            let list = elements;
            for (let round = 0; round < 4 && list.length; round++) {
                finishColorTransitions();
                const writes = [];
                const deferred = [];
                for (const el of list) {
                    if (SKIP_TAGS.has(el.tagName) || !el.isConnected) continue;
                    if (hoverLocked(el)) {
                        hoverPending.add(el);
                        continue;
                    }
                    const cs = getComputedStyle(el);
                    const parent = el.parentElement;
                    const pcs = parent && parent !== document.body ? getComputedStyle(parent) : null;
                    let defer = false;
                    for (const ps of PSEUDOS) {
                        let target = cs;
                        let inheritFrom = pcs;
                        if (ps) {
                            target = getComputedStyle(el, ps);
                            const content = target.getPropertyValue('content');
                            if (!content || content === 'none' || content === 'normal') continue;
                            inheritFrom = cs;
                        }
                        const out = {};
                        const originals = ps ? null : {};
                        if (check(target, inheritFrom, out, originals)) defer = true;
                        if (Object.keys(out).length) writes.push([el, ps, out, originals]);
                    }
                    if (defer) deferred.push(el);
                }

                for (const [el, ps, out, originals] of writes) {
                    const id = idOf(el);
                    const key = `${id}|${ps}`;
                    rules.set(key, Object.assign(rules.get(key) || {}, out));
                    if (originals) orig.set(id, Object.assign(orig.get(id) || {}, originals));
                }
                if (!writes.length) break;
                sync();
                list = deferred;
            }
            // Jump straight to the new colours (no fade from blue to purple).
            finishColorTransitions();
        }

        function collect(roots) {
            const out = new Set();
            for (const r of roots) {
                if (r.nodeType !== 1 || !r.isConnected) continue;
                out.add(r);
                for (const el of r.querySelectorAll('*')) out.add(el);
            }
            return [...out];
        }

        // Batch mutations so React re-renders don't trigger a pass per node.
        const added = new Set();
        const changed = new Set();
        let timer = 0;
        let fullTimer = 0;
        function flush() {
            timer = 0;
            // Hovered elements whose mouse has left are re-checked now.
            for (const el of hoverPending) {
                if (!el.isConnected) hoverPending.delete(el);
                else if (!hoverLocked(el)) {
                    hoverPending.delete(el);
                    changed.add(el);
                }
            }
            const c = collect([...changed]);
            const a = collect([...added]);
            added.clear();
            changed.clear();
            if (c.length) recolor(c, true);
            if (a.length) recolor(a, false);
            // Content added under the mouse (e.g. a card's "..." button) needs
            // its hover colours read too; mouseover won't fire again for it.
            if (a.length) {
                recheckHover(true);
                // The browser marks new content under a still mouse as hovered
                // only a moment later, so look again shortly after.
                setTimeout(recheckHover, 150);
                setTimeout(recheckHover, 400);
            }
        }
        function recheckHover(force) {
            const hovered = document.querySelectorAll(':hover');
            if (hovered.length) themeHover(hovered[hovered.length - 1], force === true);
        }
        function schedule(delay = 120) {
            if (!timer) timer = setTimeout(flush, delay);
        }
        function full() {
            recolor([...document.body.querySelectorAll('*')], false);
        }
        // Full pass: Steam lazy-loads CSS for some sections (reviews), so
        // elements can turn blue after they were first checked.
        function scheduleFull(delay = 300) {
            clearTimeout(fullTimer);
            fullTimer = setTimeout(full, delay);
        }

        function start() {
            const known = knownList();
            if (!document.querySelector('.mature_content_notice')) {
                // Not adult (or no longer): show it and forget it if listed.
                reveal();
                if (appId && known.includes(appId)) GM_setValue(KNOWN_KEY, known.filter(id => id !== appId));
                return;
            }
            document.documentElement.classList.add('kz-adult');

            // Remember this page so next time it's hidden until recoloured.
            if (appId && !known.includes(appId)) {
                known.push(appId);
                GM_setValue(KNOWN_KEY, known.slice(-KNOWN_MAX));
            }

            try {
                full();
            } finally {
                reveal();
            }

            new MutationObserver(muts => {
                let newCss = false;
                for (const m of muts) {
                    if (m.type === 'childList') {
                        for (const n of m.addedNodes) {
                            if (n.nodeType !== 1) continue;
                            if (n.tagName === 'LINK' || n.tagName === 'STYLE') {
                                if (n !== sheet) newCss = true;
                            } else {
                                added.add(n);
                            }
                        }
                    } else {
                        changed.add(m.target);
                    }
                }
                if (newCss) scheduleFull();
                schedule();
            }).observe(document.body, {
                childList: true,
                subtree: true,
                attributes: true,
                attributeFilter: ['class'] // never 'style', or our own writes would loop
            });

            // New stylesheets -> re-check everything.
            new MutationObserver(muts => {
                if (muts.some(m => [...m.addedNodes].some(n => (n.tagName === 'LINK' || n.tagName === 'STYLE') && n !== sheet))) scheduleFull();
            }).observe(document.head, { childList: true });

            // Mouse left something we skipped while hovered.
            document.addEventListener('mouseout', () => {
                if (hoverPending.size) schedule(250);
            }, { capture: true, passive: true });

            document.addEventListener('mouseover', e => themeHover(e.target), { capture: true, passive: true });

            window.addEventListener('load', () => scheduleFull(500), { once: true });

            // Safety net for late styles that arrive some other way (~40 ms each).
            for (const t of [1500, 4000, 8000]) setTimeout(full, t);
        }

        if (document.readyState === 'loading') {
            document.addEventListener('DOMContentLoaded', start, { once: true });
        } else {
            start();
        }
    })();

    // =====================================================
    // Community Only
    // =====================================================

    if (isCommunity) {
        GM_addStyle(`
            #header_notification_area {
                margin-right: 8px !important;
                position: relative !important;
                right: 50px !important;
                top: 11px !important;
            }

            #account_pulldown {
                margin-right: 8px !important;
                position: relative !important;
                right: 50px !important;
                top: 10px !important;
            }
        `);
    }

})();
