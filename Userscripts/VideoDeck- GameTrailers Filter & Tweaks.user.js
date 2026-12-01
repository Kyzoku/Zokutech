// ==UserScript==
// @name          VideoDeck: GameTrailers Filter & Tweaks
// @namespace     https://youtube.videodeck.net/
// @version       2026.11.30.10
// @license       none
// @description   GameTrailers Filter:
//                "Hide game" button on GameTrailers tiles. Trailers for hidden games are marked as watched in
//                Video Deck itself (before they are drawn), so they stay hidden even with the script off.
//                Matches "Game - Official ...", "Game Season N", and "Game *" (any title starting with Game).
//                Undo for "Hide game" and for the deck's own "mark as watched". Hidden-games list synced
//                between PCs through GitHub (additions and removals).
//                Channel filters: hide videos whose title contains some words in one column (F, or the
//                tile's "..." menu); synced like hidden games.
//                Hide movie on Rotten Tomatoes Trailers (and other "... Trailers" channels): button or H;
//                only titles with exactly that movie name ("Name Trailer #2 (2026)", "Name Teaser"), so a
//                sequel with a different name stays.
//
//                Tweaks:
//                Show/hide watched videos button in the top bar, columns with nothing unwatched collapse,
//                GameTrailers keeps loading older videos until the column is filled, column count,
//                Watchlist logo, "scroll to last video" button on each column (loads to the end), lighter rendering of long columns,
//                PgUp/PgDn scroll the column under the mouse, refresh icon with "Refresh" / "Refresh & keep
//                place" (always there; breathes orange instead of the deck's 4-hour auto-reload),
//                missing thumbnails loaded, unwatched count on each column's channel picture,
//                keyboard shortcuts for the video under the mouse (W, Shift+W, H, F; ? or the keyboard icon
//                lists them), "Watched from here down" in the tile's "..." menu,
//                visible warning if a Video Deck update breaks the script.
//
//                Live & upcoming: streams show LIVE / their start time instead of "NaN:NaN"; scheduled ones
//                are hidden until they start.
//
//                Shorts: YouTube Shorts are hidden in every channel column (Violentmonkey menu: Hide Shorts ON/OFF).
// @author        Kryzalin
// @match         https://youtube.videodeck.net/*
// @icon          https://www.google.com/s2/favicons?sz=64&domain=videodeck.net
// @grant         GM_getValue
// @grant         GM_setValue
// @grant         GM_registerMenuCommand
// @grant         GM_addStyle
// @grant         unsafeWindow
// @run-at        document-start
// @downloadURL   https://raw.githubusercontent.com/Kyzoku/Zokutech/main/Userscripts/VideoDeck-%20GameTrailers%20Filter%20%26%20Tweaks.user.js
// @updateURL     https://raw.githubusercontent.com/Kyzoku/Zokutech/main/Userscripts/VideoDeck-%20GameTrailers%20Filter%20%26%20Tweaks.user.js
// ==/UserScript==

// ————————————————————————————————————————————————————————————
// Shared
// ————————————————————————————————————————————————————————————

const VD = (() => {
    'use strict';

    const W = typeof unsafeWindow !== 'undefined' ? unsafeWindow : window;
    const GT_ID = 'UCJx5KP-pCUmL9eZUv-mIcNw';   // GameTrailers column / channel id
    const DEBUG = false;

    const log = (...a) => DEBUG && console.log('[VD]', ...a);

    function onReady(fn) {
        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', fn, { once: true });
        else fn();
    }

    // Run fn at most once per animation frame.
    function throttleFrame(fn) {
        let queued = false;
        return () => {
            if (queued) return;
            queued = true;
            requestAnimationFrame(() => { queued = false; fn(); });
        };
    }

    // ============================================================
    // Video Deck's app object (window.YTVD) and a health check
    // ============================================================

    // The parts of Video Deck the script relies on. If an update renames them, the script switches to
    // plain hiding and shows a warning instead of failing silently.
    const NEEDED = ['Ga', 'Kb', 'Dc', 'ke', 'fc'];
    let deckOk = null;          // null = not checked yet

    function checkDeck(deck) {
        const missing = NEEDED.filter(k => typeof deck[k] !== 'function');
        if (!deck.H || typeof deck.H !== 'object') missing.push('H');
        if (!deck.b || typeof deck.b !== 'object') missing.push('b');
        return missing;
    }

    function whenDeck(cb) {
        const run = () => {
            if (deckOk === null) {
                const missing = checkDeck(W.YTVD);
                deckOk = !missing.length;
                if (!deckOk) {
                    problem(`Video Deck seems to have been updated (missing: ${missing.join(', ')}). ` +
                        'Hidden games are only being hidden on this page, not marked as watched, and auto-loading is off.');
                }
            }
            cb(W.YTVD);
        };
        if (W.YTVD && W.$) return run();
        const started = Date.now();
        const t = setInterval(() => {
            if (W.YTVD && W.$) { clearInterval(t); run(); }
            else if (Date.now() - started > 30000 && document.querySelector('#columns')) {
                clearInterval(t);
                problem("Video Deck's app wasn't found on the page. The script can't hide or mark trailers.");
            }
        }, 25);
    }

    const isDeckOk = () => deckOk === true;

    // ============================================================
    // Toasts (undo notices) and problem banner
    // ============================================================

    let toastBox = null;
    function toastContainer() {
        if (!toastBox || !toastBox.isConnected) {
            toastBox = document.createElement('div');
            toastBox.className = 'vd-toasts';
            document.body.append(toastBox);
        }
        return toastBox;
    }

    // toast('Hidden "X"', { action: 'Undo', onAction, timeout: 10000, kind: 'error', sticky: true })
    function toast(text, opts = {}) {
        if (!document.body) return void onReady(() => toast(text, opts));
        const el = document.createElement('div');
        el.className = 'vd-toast' + (opts.kind ? ` vd-toast-${opts.kind}` : '');
        const msg = document.createElement('span');
        msg.className = 'vd-toast-text';
        msg.textContent = text;
        el.append(msg);
        const close = () => { clearTimeout(timer); el.remove(); };
        if (opts.action) {
            const b = document.createElement('button');
            b.textContent = opts.action;
            b.addEventListener('click', () => { close(); opts.onAction && opts.onAction(); });
            el.append(b);
        }
        const x = document.createElement('button');
        x.className = 'vd-toast-close';
        x.textContent = '×';
        x.title = 'Close';
        x.addEventListener('click', close);
        el.append(x);
        const box = toastContainer();
        box.append(el);
        while (box.children.length > 4) box.firstElementChild.remove();
        const timer = opts.sticky ? null : setTimeout(close, opts.timeout || 10000);
        return { el, close, setText: t => { msg.textContent = t; } };
    }

    const shownProblems = new Set();
    function problem(text) {
        if (shownProblems.has(text)) return;
        shownProblems.add(text);
        console.warn('[VideoDeck script]', text);
        toast(`⚠ VideoDeck script: ${text}`, { kind: 'error', sticky: true });
    }

    // ============================================================
    // Watched marks (Video Deck's own data + server)
    // ============================================================

    // Video Deck's tooltips only close when the mouse leaves their button. A tile that is hidden the
    // moment it's marked never gets that "leave", so its tooltip would stay stuck on the page.
    function clearTooltips() {
        try {
            if (W.YTVD && typeof W.YTVD.wd === 'function') W.YTVD.wd();     // the deck's own "remove tooltips"
            else if (W.$) W.$('.tipsy').remove();
        } catch (e) { /* ignore */ }
    }

    // Backup for any that still get stuck (e.g. when the next tile slides up under the mouse and Chrome
    // reports "mouse entered" after the cleanup ran): when the mouse moves and a tooltip is showing but
    // the mouse isn't over anything with a tooltip, remove it. At most once per frame.
    function startTooltipSweep() {
        let queued = false;
        const sweep = () => {
            queued = false;
            if (!document.querySelector('.tipsy') || document.querySelector('.tooltip:hover')) return;
            document.querySelectorAll('.tipsy').forEach(t => t.remove());
        };
        const queue = () => { if (!queued) { queued = true; requestAnimationFrame(sweep); } };
        document.addEventListener('mousemove', queue, { passive: true, capture: true });
        document.addEventListener('wheel', queue, { passive: true, capture: true });
    }
    onReady(startTooltipSweep);

    function setTileWatched(id, watched) {
        document.querySelectorAll(`article.video-template[data-id="${CSS.escape(id)}"]`).forEach(tile => {
            tile.classList.toggle('watched-video', watched);
            const eye = tile.querySelector('.video-watched-toggle');
            if (eye) {
                eye.classList.toggle('watched', watched);
                eye.setAttribute('original-title', watched ? 'Mark video as unwatched' : 'Mark video as watched');
            }
        });
    }

    // Mark videos watched: one server request per batch. Returns the ids that were newly marked.
    function markWatched(deck, columnId, ids) {
        if (!ids.length) return [];
        const list = deck.H[columnId] || (deck.H[columnId] = []);
        const have = new Set(list);
        const fresh = ids.filter(id => !have.has(id));
        if (!fresh.length) return [];
        list.push(...fresh);
        deck.ke(columnId, fresh, true);                     // POST /watched/<column>
        fresh.forEach(id => setTileWatched(id, true));
        clearTooltips();
        log('marked watched', columnId, fresh.length);
        return fresh;
    }

    function unmarkWatched(deck, columnId, ids) {
        if (!ids.length) return;
        const remove = new Set(ids);
        const list = deck.H[columnId] || [];
        deck.H[columnId] = list.filter(id => !remove.has(id));
        deck.ke(columnId, ids, false);                      // POST /watchedRemove/<column>
        ids.forEach(id => setTileWatched(id, false));
        clearTooltips();
    }

    // YouTube API through the deck (its key and sign-in). The deck never calls back for some failures
    // (e.g. a channel with no Shorts playlist, 404), so give up after `ms` and answer null.
    function api(deck, endpoint, params, cb, ms = 12000) {
        let answered = false;
        const timer = setTimeout(() => { if (!answered) { answered = true; cb(null); } }, ms);
        try {
            deck.A(endpoint, params, res => {
                if (answered) return;
                answered = true;
                clearTimeout(timer);
                cb(res);
            });
        } catch (e) {
            if (!answered) { answered = true; clearTimeout(timer); cb(null); }
        }
    }

    return {
        W, GT_ID, log, onReady, throttleFrame, whenDeck, isDeckOk,
        toast, problem, markWatched, unmarkWatched, clearTooltips, api
    };
})();

// ————————————————————————————————————————————————————————————
// VideoDeck Events (one shared observer for the other parts)
// ————————————————————————————————————————————————————————————

const VD_Events = (() => {
    'use strict';

    const tileListeners = new Map();    // column id -> [fn]
    const columnListeners = [];         // fn(section)
    const dirty = new Set();
    let started = false;

    const flush = VD.throttleFrame(() => {
        const sections = [...dirty];
        dirty.clear();
        for (const s of sections) {
            if (!s.isConnected) continue;
            (tileListeners.get(s.id) || []).forEach(fn => fn(s));
            columnListeners.forEach(fn => fn(s));
        }
    });

    const markDirty = node => {
        const s = node && node.closest && node.closest('#columns > section.column');
        if (s) { dirty.add(s); flush(); }
    };

    function start() {
        if (started) return;
        const columns = document.getElementById('columns');
        if (!columns) return void setTimeout(start, 200);
        started = true;
        new MutationObserver(mutations => {
            for (const m of mutations) {
                if (m.type === 'attributes') {
                    // only a tile's own class (watched / unwatched), not changes inside it
                    if (m.target.matches('article.video-template')) markDirty(m.target);
                    else if (m.target.matches('#columns > section.column')) markDirty(m.target);
                    continue;
                }
                // tiles added to or removed from a column
                if (m.target.classList && (m.target.classList.contains('mCSB_container') || m.target.classList.contains('column-container'))) {
                    markDirty(m.target);
                } else if (m.target.id === 'columns') {
                    m.addedNodes.forEach(n => n.nodeType === 1 && markDirty(n));
                }
            }
        }).observe(columns, { childList: true, subtree: true, attributes: true, attributeFilter: ['class'] });
        document.querySelectorAll('#columns > section.column').forEach(s => dirty.add(s));
        flush();
    }

    VD.onReady(start);

    return {
        onTilesAdded(columnId, fn) {
            if (!tileListeners.has(columnId)) tileListeners.set(columnId, []);
            tileListeners.get(columnId).push(fn);
        },
        onColumnChange(fn) { columnListeners.push(fn); },
        columnChanged(id) { markDirty(document.getElementById(id)); }
    };
})();

// ————————————————————————————————————————————————————————————
// VideoDeck GameTrailers Filter
// ————————————————————————————————————————————————————————————

(function VD_Filter() {
    'use strict';

    if (window.top !== window.self) return;
    const { W, GT_ID, log, whenDeck, isDeckOk, onReady, toast, problem, markWatched, unmarkWatched, clearTooltips } = VD;

    // ============================================================
    // Hidden games list
    // ============================================================

    // Every game has a timestamp; a removal is kept as "removed at time X" (d: 1). That lets two PCs
    // be merged: for each game, the newer change wins. Old entries without a known time get t = 0.
    //   hiddenGamesMeta = { <match key>: { n: name, t: ms, d?: 1 } }
    //   hiddenGames     = plain sorted list of names (kept for older versions / easy reading)

    const normalizeForMatch = str => (str || '')
        .toLowerCase()
        .replace(/[^a-z0-9\s]/g, ' ')
        .replace(/\s+/g, ' ')
        .trim();

    // Channel filters live in the same list (so they sync and merge the same way), as names like
    // "@UCxxxx (Duncan): Mad Jeff" = in that column, hide videos whose title contains "Mad Jeff".
    // Older script versions just see an odd game name that never matches anything.
    const CF_RE = /^@([\w-]{10,}) \(([^)]*)\): (.+)$/;
    const parseChannelFilter = n => {
        const m = CF_RE.exec(n || '');
        return m ? { col: m[1], channel: m[2], phrase: m[3].trim() } : null;
    };
    const channelFilterName = (col, channel, phrase) =>
        `@${col} (${String(channel || '').replace(/[()]/g, '')}): ${phrase.trim()}`;

    let entries = loadEntries();
    let hiddenList = [];
    let hiddenSet = new Set();
    let prefixKeys = [];        // names ending in "*": hide every title that starts with them
    let channelFilters = new Map();     // column id -> [{ n, phrase, norm }]
    rebuild();

    function loadEntries() {
        const meta = GM_getValue('hiddenGamesMeta', null);
        if (meta && typeof meta === 'object') return meta;
        const out = {};                                     // first run: migrate the plain list
        for (const name of GM_getValue('hiddenGames', [])) {
            const key = normalizeForMatch(name);
            if (key && !out[key]) out[key] = { n: String(name).trim(), t: 0 };
        }
        return out;
    }

    function rebuild() {
        const live = Object.keys(entries).filter(k => !entries[k].d);
        const games = live.filter(k => !parseChannelFilter(entries[k].n));
        hiddenList = games.map(k => entries[k].n)
            .sort((a, b) => normalizeForMatch(a).localeCompare(normalizeForMatch(b)));
        hiddenSet = new Set(games);
        prefixKeys = games.filter(k => /\*\s*$/.test(entries[k].n));
        channelFilters = new Map();
        for (const k of live) {
            const f = parseChannelFilter(entries[k].n);
            if (!f) continue;
            // "=Name": a movie (trailer channels): the title's name before "Trailer", "Teaser", ... must be
            // exactly this ("Name *": or start with it). Otherwise: the title contains these words.
            const exact = f.phrase.startsWith('=');
            const phrase = exact ? f.phrase.slice(1).trim() : f.phrase;
            const prefix = exact && /\*\s*$/.test(phrase);
            const norm = normalizeForMatch(phrase);
            if (!norm) continue;
            if (!channelFilters.has(f.col)) channelFilters.set(f.col, []);
            channelFilters.get(f.col).push({ n: entries[k].n, phrase, channel: f.channel, norm, exact, prefix });
        }
    }

    // Whole words, any case: "mad jeff" matches "Mad Jeff - Day 3" but not "Madjeffrey".
    // Exact (movie) filters compare the title's name: "Street Fighter" matches "Street Fighter Trailer #2
    // (2026)" and "Street Fighter Teaser (2026)", not "Street Fighter: The Next Tournament Trailer #1".
    function channelFilterMatch(col, title) {
        const list = channelFilters.get(col);
        if (!list || !title) return null;
        const t = ` ${normalizeForMatch(title)} `;
        let name = null;
        return list.find(f => {
            if (!f.exact) return t.includes(` ${f.norm} `);
            if (name === null) name = normalizeForMatch(trailerName(title));
            return name === f.norm || (f.prefix && name.startsWith(f.norm + ' '));
        }) || null;
    }

    // Name of the movie/show in a trailer channel's title: the part before "Trailer", "Teaser",
    // "Featurette", "Clip", " - " ..., without the year. Also "NEW FEATURETTE for 'Name' - ...".
    const TRAILER_KINDS = ['Official', 'Final Trailer', 'New Trailer', 'Teaser Trailer', 'Trailer', 'Teaser',
        'Featurette', 'Clip', 'TV Spot', 'Spot', 'Sneak Peek', 'Exclusive', 'Red Band', 'Behind the Scenes', 'Get Tickets']
        .map(k => new RegExp(`\\s${k.replace(/ /g, '\\s+')}(?=$|[\\s#:!,.\\-–])`, 'i'));
    function trailerName(title) {
        let t = String(title || '').trim();
        const m = /^new\s+\w+(?:\s+\w+)?\s+for\s+['"‘’“”](.+?)['"‘’“”]/i.exec(t);
        if (m) return m[1].trim();
        t = t.replace(/\s*\((?:19|20)\d\d\)\s*$/, '');
        let cut = -1;
        for (const re of TRAILER_KINDS) {
            const x = re.exec(t);
            if (x && x.index > 0 && (cut === -1 || x.index < cut)) cut = x.index;
        }
        for (const sep of [' - ', ' – ', ' — ', ' | ']) {
            const i = t.indexOf(sep);
            if (i > 0 && (cut === -1 || i < cut)) cut = i;
        }
        return (cut === -1 ? t : t.slice(0, cut)).trim();
    }

    function persist() {
        rebuild();
        GM_setValue('hiddenGamesMeta', entries);
        GM_setValue('hiddenGames', hiddenList);
    }

    // Local change: add and/or remove names, then back up.
    function changeGames(add = [], remove = []) {
        const now = Date.now();
        for (const name of add) {
            const key = normalizeForMatch(name);
            if (key) entries[key] = { n: name.trim(), t: now };
        }
        for (const name of remove) {
            const key = normalizeForMatch(name);
            if (key && entries[key] && !entries[key].d) entries[key] = { n: entries[key].n, t: now, d: 1 };
        }
        persist();
        GitHub.scheduleSync();
    }

    // Newer change wins; on a tie, keeping the game hidden wins.
    function mergeEntries(a, b) {
        const out = { ...a };
        for (const [k, e] of Object.entries(b)) {
            const mine = out[k];
            if (!mine || e.t > mine.t || (e.t === mine.t && mine.d && !e.d)) out[k] = e;
        }
        return out;
    }

    // ============================================================
    // Game name from a trailer title
    // ============================================================

    // A title matches a listed game when:
    //  - the part before the first marker matches: "Game - Official Trailer", "Game: Gameplay Overview",
    //    "Game Official Teaser" ... (so "Game: Another Game - Official Trailer" and "Game - Expansion -
    //    Official Trailer" are NOT the same game and still show up),
    //  - the part before "Season N" (optionally "Chapter N Season N") matches: "Fortnite Season 41 - Trailer",
    //  - the whole title matches, or
    //  - the listed name ends in "*" and the title starts with it ("Game *" hides every "Game ..." title).
    const WORDS = ['Official', 'Announcement', 'Announce', 'Cinematic', 'Demo', 'Developer', 'Gameplay',
                   'Launch', 'Overview', 'Reveal', 'Teaser', 'Trailer'];
    const MARKERS = [];
    for (const w of WORDS) {
        MARKERS.push(` - ${w}`, ` – ${w}`, ` -  ${w}`, `: ${w}`);
        if (w !== 'Official') MARKERS.push(` Official ${w}`);
    }
    const SEASON = /^(.+?)\s*(?:[-–:|]\s*)?(?:chapter\s+\d+\s*[-–:|]?\s*)?season\s+\d+\b/i;

    function cutAtMarker(title) {
        let cut = -1;
        for (const m of MARKERS) {
            const i = title.indexOf(m);
            if (i > 0 && (cut === -1 || i < cut)) cut = i;
        }
        return cut === -1 ? null : title.substring(0, cut).trim();
    }

    function beforeSeason(title) {
        const m = SEASON.exec(title);
        return m ? m[1].trim() : null;
    }

    // Name suggested by the "Hide game" prompt.
    function gameNameFromTitle(title) {
        if (!title) return '';
        return beforeSeason(title) || cutAtMarker(title) || title.trim();
    }

    function isHiddenTitle(title) {
        if (!title) return false;
        const full = normalizeForMatch(title);
        if (hiddenSet.has(full)) return true;
        const a = cutAtMarker(title);
        if (a && hiddenSet.has(normalizeForMatch(a))) return true;
        const s = beforeSeason(title);
        if (s && hiddenSet.has(normalizeForMatch(s))) return true;
        for (const k of prefixKeys) if (full === k || full.startsWith(k + ' ')) return true;
        return false;
    }
    VD.isHiddenTitle = isHiddenTitle;      // used by "Scroll to last video" to skip hidden games when scanning

    // ============================================================
    // Mark hidden games as watched before Video Deck draws them
    // ============================================================

    const checkedByCol = new Map();     // column id -> video ids already compared with the lists

    function itemTitle(deck, item) {
        return item.videoTitle || (deck.o && deck.o[item.videoId] || {}).videoTitle || '';
    }

    // Hidden game (GameTrailers) or channel filter (any column).
    function isFilteredTitle(col, title) {
        return (col === GT_ID && isHiddenTitle(title)) || !!channelFilterMatch(col, title);
    }
    VD.isFilteredTitle = isFilteredTitle;
    const needsSweep = col => col === GT_ID || channelFilters.has(col);

    // Look through the video list Video Deck has fetched so far for a column. Returns ids marked.
    function sweepColumn(deck, col, recheckAll) {
        if (!isDeckOk() || !needsSweep(col)) return [];
        const items = deck.b[col];
        if (!items) return [];
        if (!checkedByCol.has(col)) checkedByCol.set(col, new Set());
        const checked = checkedByCol.get(col);
        const watched = new Set(deck.H[col] || []);
        const ids = [];
        for (const item of items) {
            const id = item.videoId;
            if (!id || (!recheckAll && checked.has(id))) continue;
            const title = itemTitle(deck, item);
            if (!title) continue;           // details not loaded yet, try again next time
            checked.add(id);
            if (!watched.has(id) && isFilteredTitle(col, title)) ids.push(id);
        }
        return markWatched(deck, col, ids);
    }
    const sweepList = (deck, recheckAll) => sweepColumn(deck, GT_ID, recheckAll);
    function sweepAll(deck, recheckAll) {
        for (const col of [GT_ID, ...channelFilters.keys()]) {
            try { sweepColumn(deck, col, recheckAll); }
            catch (e) { problem(`Marking filtered videos failed (${e.message}).`); }
        }
    }

    // Wrap the deck's render functions: Ga draws the next batch, Kb draws new videos at the top.
    function hookDeck(deck) {
        if (!isDeckOk()) return;
        for (const name of ['Ga', 'Kb']) {
            const orig = deck[name];
            if (orig.__vdWrapped) continue;
            const wrapped = function (columnId) {
                if (needsSweep(columnId)) {
                    try { sweepColumn(deck, columnId, false); }
                    catch (e) { problem(`Marking hidden videos failed (${e.message}).`); }
                }
                return orig.apply(this, arguments);
            };
            wrapped.__vdWrapped = true;
            deck[name] = wrapped;
        }
        log('deck hooked');
    }

    // ============================================================
    // "Hide game" button on GameTrailers tiles (+ undo)
    // ============================================================

    function tileTitle(tile) {
        const a = tile.querySelector('.video-title a');
        return a ? (a.getAttribute('title') || a.textContent || '').trim() : '';
    }

    function addHideButton(tile, title) {
        if (tile.querySelector('.vd-hide-game-btn')) return;
        const btn = document.createElement('div');
        btn.className = 'vd-hide-game-btn rounded-corners3';
        btn.title = title;
        const icon = document.createElement('i');
        icon.className = 'icon-eye-disabled';
        btn.append(icon);
        const container = tile.querySelector('.video-container > div') || tile;
        container.append(btn);
    }

    function hideGame(tile, deck) {
        const name = gameNameFromTitle(tileTitle(tile));
        if (!name) return;
        let edited = prompt('Hide all trailers for this game?\n\nEdit the name if needed:', name);
        edited = (edited || '').trim();
        if (!edited) return;

        const key = normalizeForMatch(edited);
        const wasHidden = hiddenSet.has(key);
        changeGames([edited]);

        let marked = [];
        if (isDeckOk()) {
            marked = markWatched(deck, GT_ID, [tile.dataset.id]).concat(sweepList(deck, true));
        } else {
            fallbackHide();
        }
        VD_Events.columnChanged(GT_ID);

        toast(`Hidden "${edited}"${marked.length > 1 ? ` (${marked.length} trailers)` : ''}`, {
            action: 'Undo',
            onAction: () => {
                if (!wasHidden) changeGames([], [edited]);
                if (marked.length) unmarkWatched(deck, GT_ID, marked);
                if (!isDeckOk()) fallbackHide();
                VD_Events.columnChanged(GT_ID);
            }
        });
    }

    // When Video Deck's internals are missing: hide matching tiles with a class instead.
    function fallbackHide() {
        document.querySelectorAll(`#${GT_ID} article.video-template`).forEach(tile => {
            tile.classList.toggle('vd-filter-hidden', isHiddenTitle(tileTitle(tile)));
        });
    }

    // ============================================================
    // "Hide movie" on trailer channels other than GameTrailers (e.g. Rotten Tomatoes Trailers)
    // ============================================================

    const isTrailerColumn = section => !!section && section.id !== GT_ID &&
        /\btrailers?\b/i.test(columnTitle(section));

    function hideMovie(tile, deck) {
        const section = tile && tile.closest('#columns > section.column');
        if (!isTrailerColumn(section)) return;
        const col = section.id;
        const channel = columnTitle(section);
        const name = trailerName(tileTitle(tile));
        let edited = prompt('Hide all videos for this movie?\n\nEdit the name if needed. Only titles with exactly ' +
            'this name are hidden (a sequel with a different name stays). End with * to also hide names that start with it:', name);
        edited = (edited || '').replace(/^=+/, '').trim();
        if (!normalizeForMatch(edited)) return;
        const filterName = channelFilterName(col, channel, '=' + edited);
        const existed = (channelFilters.get(col) || []).some(f => f.n === filterName);
        changeGames([filterName]);
        let marked = [];
        if (isDeckOk()) marked = markWatched(deck, col, [tile.dataset.id]).concat(sweepColumn(deck, col, true));
        VD_Events.columnChanged(col);
        toast(`Hidden "${edited}"${marked.length > 1 ? ` (${marked.length} videos)` : ''}`, {
            action: 'Undo',
            onAction: () => {
                if (!existed) changeGames([], [filterName]);
                if (marked.length) unmarkWatched(deck, col, marked);
                VD_Events.columnChanged(col);
            }
        });
    }

    // Button / H key: game on GameTrailers, movie on other trailer channels.
    function hideTitle(tile, deck) {
        if (!tile) return;
        if (tile.closest(`#${GT_ID}`)) hideGame(tile, deck);
        else hideMovie(tile, deck);
    }

    // ============================================================
    // "Hide videos like this": a title filter for one column (+ undo)
    // ============================================================

    // Suggested phrase: the part before the first " | ", " - ", ": ", " (" or " #" (a series name is
    // usually first), else the whole title.
    function suggestPhrase(title) {
        const sel = String(window.getSelection && window.getSelection() || '').trim();
        if (sel && sel.length < 80 && title.toLowerCase().includes(sel.toLowerCase())) return sel;
        let cut = -1;
        for (const sep of [' | ', ' - ', ' – ', ' — ', ': ', ' (', ' [', ' #']) {
            const i = title.indexOf(sep);
            if (i >= 3 && (cut === -1 || i < cut)) cut = i;
        }
        return (cut === -1 ? title : title.slice(0, cut)).trim();
    }

    function columnTitle(section) {
        return section.dataset.vdTitle ||
            (section.querySelector('.column-header strong[title]') || {}).title || 'this channel';
    }

    function addChannelFilter(tile, deck) {
        const section = tile && tile.closest('#columns > section.column');
        if (!section) return;
        const col = section.id;
        const channel = columnTitle(section);
        let phrase = prompt(
            `Hide videos in ${channel} whose title contains:\n\n` +
            '(whole words, any case; they\'re marked as watched, like hidden games)',
            suggestPhrase(tileTitle(tile)));
        phrase = (phrase || '').replace(/[\r\n]+/g, ' ').trim();
        if (!normalizeForMatch(phrase)) return;
        const name = channelFilterName(col, channel, phrase);
        const existed = !!(channelFilters.get(col) || []).some(f => f.norm === normalizeForMatch(phrase));
        changeGames([name]);
        let marked = [];
        if (isDeckOk()) marked = sweepColumn(deck, col, true);
        VD_Events.columnChanged(col);
        toast(`Hiding "${phrase}" in ${channel}` + (marked.length ? ` (${marked.length} video${marked.length > 1 ? 's' : ''})` : ''), {
            action: 'Undo',
            onAction: () => {
                if (!existed) changeGames([], [name]);
                if (marked.length) unmarkWatched(deck, col, marked);
                VD_Events.columnChanged(col);
            }
        });
    }

    function removeChannelFilter(name, deck) {
        changeGames([], [name]);
        const f = parseChannelFilter(name);
        if (f && isDeckOk()) checkedByCol.delete(f.col);
    }

    const seenTiles = new WeakSet();

    function setupTiles(deck) {
        const process = section => {
            const isGT = section.id === GT_ID;
            if (!isGT && !isTrailerColumn(section)) return;
            section.querySelectorAll('article.video-template').forEach(tile => {
                if (seenTiles.has(tile)) return;
                seenTiles.add(tile);
                if (tile.classList.contains('channel') || tile.classList.contains('playlist')) return;
                addHideButton(tile, isGT ? 'Hide this game (all its trailers)' : 'Hide this movie (all its videos)');
                if (isGT && !isDeckOk() && isHiddenTitle(tileTitle(tile))) tile.classList.add('vd-filter-hidden');
            });
        };

        document.addEventListener('click', e => {
            const btn = e.target.closest && e.target.closest('.vd-hide-game-btn');
            if (!btn) return;
            e.preventDefault();
            e.stopPropagation();
            hideTitle(btn.closest('article.video-template'), deck);
        }, true);

        VD_Events.onColumnChange(process);
        document.querySelectorAll('#columns > section.column').forEach(process);
    }

    // ============================================================
    // Undo for the deck's own "Mark video as watched" eye
    // ============================================================

    function setupWatchedUndo() {
        document.addEventListener('click', e => {
            const eye = e.target.closest && e.target.closest('article.video-template .video-watched-toggle');
            if (!eye) return;
            const tile = eye.closest('article.video-template');
            const wasWatched = eye.classList.contains('watched');
            setTimeout(() => {          // after the deck's own handler has run
                clearTooltips();
                if (tile.classList.contains('channel') || tile.classList.contains('playlist')) return;
                if (wasWatched || !eye.classList.contains('watched')) return;
                const title = tileTitle(tile);
                toast(`Marked as watched: ${title.length > 60 ? title.slice(0, 57) + '…' : title}`, {
                    action: 'Undo',
                    onAction: () => {
                        if (eye.classList.contains('watched')) W.$(eye).trigger('click');   // the deck's own toggle
                    }
                });
            }, 0);
        }, true);
    }

    // ============================================================
    // Manage dialog
    // ============================================================

    function el(tag, props = {}, ...children) {
        const e = Object.assign(document.createElement(tag), props);
        e.append(...children);
        return e;
    }

    function showManageDialog() {
        const textarea = el('textarea', { value: hiddenList.join('\n'), spellcheck: false });
        textarea.style.height = '220px';
        const count = el('span', { className: 'vd-count', textContent: `${hiddenList.length} games` });
        textarea.addEventListener('input', () => {
            count.textContent = `${textarea.value.split('\n').filter(s => s.trim()).length} games`;
        });
        const status = el('p', { className: 'vd-sync-status', textContent: GitHub.statusText() });

        const overlay = el('div', { className: 'vd-dialog-overlay' });
        const close = () => overlay.remove();

        const button = (text, onClick, cls = '') => {
            const b = el('button', { textContent: text, className: cls });
            b.addEventListener('click', onClick);
            return b;
        };

        const exportBtn = button('Export', () => {
            const url = URL.createObjectURL(new Blob([textarea.value], { type: 'text/plain' }));
            el('a', { href: url, download: 'Hidden Games.txt' }).click();
            setTimeout(() => URL.revokeObjectURL(url), 1000);
        });

        const syncBtn = button('Sync now', async () => {
            status.textContent = 'Syncing…';
            await GitHub.sync(true);
            status.textContent = GitHub.statusText();
            textarea.value = hiddenList.join('\n');
            textarea.dispatchEvent(new Event('input'));
        });

        // Channel filters: listed with a remove button (applied on Save).
        const removedFilters = new Set();
        const cfList = el('div', { className: 'vd-cf-list' });
        const allFilters = [...channelFilters.values()].flat()
            .sort((a, b) => (a.channel + a.phrase).toLowerCase().localeCompare((b.channel + b.phrase).toLowerCase()));
        for (const f of allFilters) {
            const row = el('div', { className: 'vd-cf-row' },
                el('span', { className: 'vd-cf-ch', textContent: f.channel }),
                el('span', { className: 'vd-cf-phrase', textContent: f.exact ? `${f.phrase}  (movie: exact title)` : f.phrase }));
            const x = button('×', () => {
                const on = !removedFilters.has(f.n);
                if (on) removedFilters.add(f.n); else removedFilters.delete(f.n);
                row.classList.toggle('vd-cf-removed', on);
                x.title = on ? 'Keep this filter' : 'Remove this filter';
            });
            x.title = 'Remove this filter';
            row.append(x);
            cfList.append(row);
        }

        const saveBtn = button('Save', () => {
            const lines = textarea.value.split('\n').map(s => s.trim()).filter(Boolean)
                .filter(n => !parseChannelFilter(n));
            const newKeys = new Map(lines.map(n => [normalizeForMatch(n), n]));
            const add = [...newKeys].filter(([k]) => !hiddenSet.has(k)).map(([, n]) => n);
            const remove = hiddenList.filter(n => !newKeys.has(normalizeForMatch(n))).concat([...removedFilters]);
            if (add.length || remove.length) {
                changeGames(add, remove);
                checkedByCol.clear();
                whenDeck(deck => sweepAll(deck, true));
                toast(`Saved (${add.length} added, ${remove.length} removed).`);
            }
            close();
        }, 'vd-primary');

        const dialog = el('div', { className: 'vd-dialog' },
            el('h2', { textContent: 'Hidden Games (GameTrailers)' }),
            el('p', { textContent: 'One game name per line. Trailers whose game name matches are marked as watched ' +
                '(also "Name Season N"). End a name with * to hide every title that starts with it. ' +
                'Removing a game here also removes it on your other PCs.' }),
            textarea,
            el('h3', { textContent: `Channel filters (${allFilters.length})` }),
            el('p', { textContent: 'Videos in that column whose title contains the words are marked as watched. ' +
                'Add one with F on a video, or "Hide videos like this…" in its ••• menu. ' +
                'Removing a filter doesn\'t unmark videos it already marked.' }),
            cfList,
            status,
            el('div', { className: 'vd-dialog-buttons' },
                el('div', {}, exportBtn, syncBtn, count),
                el('div', {}, button('Cancel', close), saveBtn)));

        overlay.append(dialog);
        overlay.addEventListener('mousedown', e => { if (e.target === overlay) close(); });
        document.body.append(overlay);
        textarea.focus();
    }

    // ============================================================
    // GitHub sync (token kept in Violentmonkey storage, not in this file)
    // ============================================================

    // File "VideoDeck/Hidden Games.json": { format: 2, updated, games: [[name, time, removed?], ...] }.
    // If it doesn't exist yet, the older files ("Hidden Games Sync v2.json", then the plain list
    // "Hidden Games Sync.json") are read once and their games carried over.
    const GitHub = (() => {
        const BASE = 'https://api.github.com/repos/Kyzoku/Zokutech/contents/';
        const FILE_MAIN = BASE + 'VideoDeck/Hidden%20Games.json';
        const FILE_V2 = BASE + 'Hidden%20Games%20Sync%20v2.json';
        const FILE_OLD = BASE + 'Hidden%20Games%20Sync.json';
        const PULL_EVERY = 10 * 60 * 1000;      // pull again when you come back to the tab after 10 min
        let timer = null;
        let running = null;
        let autoErrorShown = false;

        const token = () => GM_getValue('githubToken', '');
        const headers = () => (token() ? { Authorization: `token ${token()}` } : {});

        const decode = b64 => JSON.parse(new TextDecoder().decode(
            Uint8Array.from(atob(b64.replace(/\n/g, '')), c => c.charCodeAt(0))));
        const encode = obj => {
            const bytes = new TextEncoder().encode(JSON.stringify(obj));
            let bin = '';
            for (let i = 0; i < bytes.length; i += 0x8000) bin += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
            return btoa(bin);
        };

        const toFile = ents => ({
            format: 2,
            updated: new Date().toISOString(),
            games: Object.values(ents)
                .sort((a, b) => normalizeForMatch(a.n).localeCompare(normalizeForMatch(b.n)))
                .map(e => (e.d ? [e.n, e.t, 1] : [e.n, e.t]))
        });

        const fromFile = data => {
            const out = {};
            for (const [n, t, d] of (data && data.games) || []) {
                const key = normalizeForMatch(n);
                if (key) out[key] = d ? { n, t: t || 0, d: 1 } : { n, t: t || 0 };
            }
            return out;
        };

        const sameEntries = (a, b) => {
            const ka = Object.keys(a), kb = Object.keys(b);
            if (ka.length !== kb.length) return false;
            return ka.every(k => b[k] && b[k].t === a[k].t && !!b[k].d === !!a[k].d && b[k].n === a[k].n);
        };

        async function getFile(url) {
            const res = await fetch(url, { headers: headers(), cache: 'no-store' });
            if (res.status === 404) return null;
            if (!res.ok) throw new Error(`GitHub ${res.status}`);
            return res.json();
        }

        // Reading the cloud list (raw content works for files over 1 MB too).
        const readContent = async meta => (meta.content
            ? decode(meta.content)
            : (await fetch(meta.download_url, { cache: 'no-store' })).json());

        async function readCloud() {
            const meta = await getFile(FILE_MAIN);
            if (meta) return { ents: fromFile(await readContent(meta)), sha: meta.sha };
            const v2 = await getFile(FILE_V2);         // not moved yet: carry the older files over
            if (v2) return { ents: fromFile(await readContent(v2)), sha: null };
            const old = await getFile(FILE_OLD);
            const list = old ? decode(old.content) : [];
            const ents = {};
            for (const n of Array.isArray(list) ? list : []) {
                const key = normalizeForMatch(n);
                if (key) ents[key] = { n, t: 0 };
            }
            return { ents, sha: null };
        }

        async function syncOnce() {
            const cloud = await readCloud();
            const merged = mergeEntries(entries, cloud.ents);
            if (!sameEntries(merged, entries)) {
                entries = merged;
                persist();
                // games or channel filters added on another PC: mark their loaded videos too
                whenDeck(deck => sweepAll(deck, true));
            }
            if (cloud.sha !== null && sameEntries(merged, cloud.ents)) return 'up to date';
            if (!token()) return 'pulled (no token, nothing uploaded)';
            const res = await fetch(FILE_MAIN, {
                method: 'PUT',
                headers: { ...headers(), 'Content-Type': 'application/json' },
                body: JSON.stringify({
                    message: 'Update hidden games',
                    content: encode(toFile(merged)),
                    ...(cloud.sha ? { sha: cloud.sha } : {})
                })
            });
            if (res.status === 409 || res.status === 422) throw Object.assign(new Error('conflict'), { retry: true });
            if (!res.ok) throw new Error(`GitHub ${res.status}: ${(await res.text()).slice(0, 200)}`);
            return 'uploaded';
        }

        async function sync(manual) {
            if (running) return running;
            running = (async () => {
                try {
                    let result;
                    try { result = await syncOnce(); }
                    catch (e) {
                        if (!e.retry) throw e;
                        result = await syncOnce();              // another PC saved at the same moment
                    }
                    GM_setValue('githubLastSync', Date.now());
                    GM_setValue('githubLastError', '');
                    log('GitHub sync:', result);
                    if (manual) toast(`GitHub sync: ${result} (${hiddenList.length} games).`);
                } catch (e) {
                    GM_setValue('githubLastError', e.message);
                    console.error('[VD Filter] GitHub sync failed:', e);
                    if (manual || !autoErrorShown) {
                        autoErrorShown = true;
                        toast(`GitHub sync failed: ${e.message}. The list is still saved on this PC.`, { kind: 'error', timeout: 15000 });
                    }
                } finally {
                    running = null;
                }
            })();
            return running;
        }

        function scheduleSync() {
            clearTimeout(timer);
            timer = setTimeout(() => sync(false), 5000);
        }

        function start() {
            setTimeout(() => sync(false), 3000);
            document.addEventListener('visibilitychange', () => {
                if (document.visibilityState === 'visible' && Date.now() - GM_getValue('githubLastSync', 0) > PULL_EVERY) {
                    sync(false);
                }
            });
        }

        function statusText() {
            const last = GM_getValue('githubLastSync', 0);
            const err = GM_getValue('githubLastError', '');
            const when = last ? `${Math.max(1, Math.round((Date.now() - last) / 60000))} min ago` : 'never';
            return `GitHub: ${token() ? 'token set' : 'no token (read-only)'} · last sync ${when}` + (err ? ` · last error: ${err}` : '');
        }

        function setToken() {
            const current = token();
            const value = prompt(
                'GitHub token for the hidden-games sync (Kyzoku/Zokutech).\n' +
                'Leave empty to turn uploading off.' + (current ? '\n\nA token is already saved.' : ''),
                '');
            if (value === null) return;
            GM_setValue('githubToken', value.trim());
            alert(value.trim() ? 'Token saved.' : 'Token removed. The list is only read from GitHub now.');
            if (value.trim()) sync(true);
        }

        return { sync, scheduleSync, start, statusText, setToken };
    })();

    // ============================================================
    // Init
    // ============================================================

    // For the keyboard shortcuts and the tile "..." menu (VD_Tweaks).
    VD.hideGameTile = tile => whenDeck(deck => hideTitle(tile, deck));
    VD.addChannelFilter = tile => whenDeck(deck => addChannelFilter(tile, deck));
    VD.showManage = () => onReady(showManageDialog);

    GM_registerMenuCommand('Manage Hidden Games & Filters', () => onReady(showManageDialog));
    GM_registerMenuCommand('Sync Hidden Games with GitHub now', () => GitHub.sync(true));
    GM_registerMenuCommand('Set GitHub token', GitHub.setToken);

    whenDeck(deck => {
        hookDeck(deck);
        onReady(() => {
            if (isDeckOk()) sweepAll(deck, false);
            setupTiles(deck);
            setupWatchedUndo();
            GitHub.start();
        });
    });
})();

// ————————————————————————————————————————————————————————————
// VideoDeck Shorts
// ————————————————————————————————————————————————————————————

// YouTube keeps a hidden playlist of each channel's Shorts: the channel id with "UUSH" instead of "UC".
// Read it through Video Deck's own YouTube connection (YTVD.A, one cheap request per channel) and hide
// those videos. Known Shorts are remembered, so they're hidden at once on the next visit.
(function VD_Shorts() {
    'use strict';

    if (window.top !== window.self) return;
    const { W, whenDeck, isDeckOk, onReady, problem, log } = VD;

    const ENABLED = GM_getValue('hideShorts', true);
    GM_registerMenuCommand(`Hide Shorts: ${ENABLED ? 'ON (click to turn off)' : 'OFF (click to turn on)'}`, () => {
        GM_setValue('hideShorts', !ENABLED);
        location.reload();
    });
    if (!ENABLED) return;

    const RECHECK_MS = 30 * 60 * 1000;      // re-read a channel's Shorts list at most every 30 min (and when new videos arrive)
    const MAX_KNOWN = 50000;
    const MAX_PAGES = 100;                  // 50 Shorts per page: up to 5,000 Shorts per channel (read only as needed)
    const SHORT_MAX_SECONDS = 180;          // Shorts are at most 3 minutes; longer videos are never checked

    const markRoot = () => {
        if (document.documentElement) document.documentElement.classList.add('vd-hide-shorts');
        else setTimeout(markRoot, 0);
    };
    markRoot();

    let known = GM_getValue('shortIds', {});            // video id -> 1
    let checkedAt = GM_getValue('shortsCheckedAt', {}); // channel id -> time of last check
    const complete = GM_getValue('shortsComplete', {}); // channel id -> 1 once its whole Shorts list was read
    const state = {};       // channel id -> { next: pageToken, pages, busy, done, oldest: time of the oldest Short read }
    let saveTimer = null;

    function save() {
        clearTimeout(saveTimer);
        saveTimer = setTimeout(() => {
            const ids = Object.keys(known);
            if (ids.length > MAX_KNOWN) {
                const keep = {};
                ids.slice(-MAX_KNOWN).forEach(id => { keep[id] = 1; });
                known = keep;
            }
            GM_setValue('shortIds', known);
            GM_setValue('shortsCheckedAt', checkedAt);
            GM_setValue('shortsComplete', complete);
        }, 2000);
    }

    const isChannel = id => /^UC[\w-]{22}$/.test(id || '');

    function seconds(iso) {
        const m = /^PT(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?$/.exec(iso || '');
        return m ? (+m[1] || 0) * 3600 + (+m[2] || 0) * 60 + (+m[3] || 0) : null;
    }

    VD.isShort = id => !!known[id];

    // Read every page of a channel's Shorts list (for "Scroll to last video", so Shorts deep in the
    // column are known before it decides where the last unwatched video is). Resolves when done.
    VD.loadAllShorts = channel => new Promise(resolve => whenDeck(deck => {
        if (!isChannel(channel) || typeof deck.A !== 'function') return resolve();
        const started = Date.now();
        let first = !state[channel];
        const step = () => {
            const st = state[channel];
            if (Date.now() - started > 90000) return resolve();
            if (st && st.busy) return void setTimeout(step, 120);
            // Read in full before and the newest page has nothing new: everything older is known already.
            if (st && st.pages >= 1 && complete[channel] && st.lastAdded === 0) return resolve();
            if (st && st.done && !first) return resolve();
            if (st && st.done && first) { first = false; return resolve(); }
            first = false;
            fetchPage(deck, channel, !st || !st.next);
            setTimeout(step, 120);
        };
        step();
    }));

    function tagSection(section) {
        for (const tile of section.querySelectorAll('article.video-template:not(.vd-short)')) {
            if (known[tile.dataset.id]) tile.classList.add('vd-short');
        }
    }

    function fetchPage(deck, channel, fresh) {
        const st = state[channel] || (state[channel] = { next: null, pages: 0, busy: false, done: false, oldest: Infinity });
        if (st.busy) return;
        if (fresh) { st.next = null; st.pages = 0; st.done = false; st.oldest = Infinity; }
        else if (!st.next || st.pages >= MAX_PAGES) return;
        st.busy = true;
        const params = { part: 'contentDetails', maxResults: 50, playlistId: 'UUSH' + channel.slice(2) };
        if (st.next) params.pageToken = st.next;
        try {
            VD.api(deck, 'playlistItems', params, res => {
                st.busy = false;
                if (!res || res.error || !Array.isArray(res.items)) {
                    // 404 = channel has no Shorts at all; anything else: try again on the next check
                    st.next = null;
                    st.done = true;
                    if (res && res.error && res.error.code !== 404) log('Shorts list failed', channel, res.error);
                    return;
                }
                st.pages++;
                st.next = res.nextPageToken || null;
                st.done = !st.next || st.pages >= MAX_PAGES;
                let added = 0;
                if (!st.next) complete[channel] = 1;             // read to the end at least once
                for (const it of res.items) {
                    const cd = it.contentDetails || {};
                    const id = cd.videoId;
                    if (id && !known[id]) { known[id] = 1; added++; }
                    const when = Date.parse(cd.videoPublishedAt || '');
                    if (when < st.oldest) st.oldest = when;
                }
                st.lastAdded = added;
                checkedAt[channel] = Date.now();
                save();
                const section = document.getElementById(channel);
                if (section && added) { tagSection(section); VD_Events.columnChanged(channel); }
                if (section) maybeLoadMore(deck, section);
            });
        } catch (e) {
            st.busy = false;
            log('Shorts list error', e);
        }
    }

    // Deep in a column: read the next page of Shorts when the column has loaded videos older than the
    // oldest Short read so far, or a short-length video that isn't known yet.
    function maybeLoadMore(deck, section) {
        const st = state[section.id];
        if (!st) return fetchPage(deck, section.id, true);     // not read this visit (checked < 30 min ago)
        if (!st.next || st.busy || st.pages >= MAX_PAGES) return;
        const items = deck.b && deck.b[section.id];
        const drawn = section.querySelectorAll('article.video-template').length;
        const lastDrawn = items && items[Math.min(drawn, items.length) - 1];
        const lastWhen = lastDrawn && Date.parse(lastDrawn.videoUpload || ((deck.o[lastDrawn.videoId] || {}).videoUpload) || '');
        if (lastWhen && lastWhen < st.oldest) return fetchPage(deck, section.id, false);
        for (const tile of section.querySelectorAll('article.video-template:not(.vd-short)')) {
            const id = tile.dataset.id;
            const d = deck.o && deck.o[id];
            const sec = d && seconds(d.videoLength);
            if (sec !== null && sec <= SHORT_MAX_SECONDS && !known[id]) return fetchPage(deck, section.id, false);
        }
    }

    function start(deck) {
        if (typeof deck.A !== 'function') {
            problem("Shorts can't be detected: Video Deck seems to have been updated (missing: A).");
            return;
        }
        // first check of every channel column, a few at a time
        const queue = [...document.querySelectorAll('#columns > section.column')].map(s => s.id)
            .filter(id => isChannel(id) && Date.now() - (checkedAt[id] || 0) > RECHECK_MS);
        let i = 0;
        const next = () => {
            if (i >= queue.length) return;
            fetchPage(deck, queue[i++], true);
            setTimeout(next, 250);
        };
        next();

        // New videos at the top (deck's Kb): re-read that channel's newest Shorts.
        const orig = deck.Kb;
        if (typeof orig === 'function' && !orig.__vdShortsWrapped) {
            const wrapped = function (columnId) {
                const r = orig.apply(this, arguments);
                if (isChannel(columnId)) setTimeout(() => fetchPage(deck, columnId, true), 1500);
                return r;
            };
            wrapped.__vdShortsWrapped = true;
            wrapped.__vdWrapped = orig.__vdWrapped;
            deck.Kb = wrapped;
        }

        VD_Events.onColumnChange(section => {
            if (!isChannel(section.id)) return;
            tagSection(section);
            maybeLoadMore(deck, section);
        });
        document.querySelectorAll('#columns > section.column').forEach(s => { if (isChannel(s.id)) tagSection(s); });
    }

    whenDeck(deck => onReady(() => {
        // wait until the columns exist (the deck builds them after signing in)
        const wait = (n = 0) => {
            if (document.querySelector('#columns > section.column article.video-template') || n > 150) start(deck);
            else setTimeout(() => wait(n + 1), 200);
        };
        wait();
    }));
})();

// ————————————————————————————————————————————————————————————
// VideoDeck Live & upcoming
// ————————————————————————————————————————————————————————————

// Video Deck shows live and scheduled streams as "NaN:NaN, 0 views" (their length is zero). Ask YouTube
// which they are (one request for up to 50 videos): live ones get a red LIVE label, scheduled ones are
// hidden until they start (shown with an "Upcoming" label while watched videos are shown). Rechecked
// every 10 minutes, so a stream appears once it goes live.
(function VD_Live() {
    'use strict';

    if (window.top !== window.self) return;
    const { W, whenDeck, onReady, log } = VD;

    const RECHECK_MS = 10 * 60 * 1000;
    const state = new Map();        // video id -> { s: 'live' | 'upcoming' | 'none', start, at }
    const pending = new Set();
    let timer = null;

    VD.isUpcoming = id => (state.get(id) || {}).s === 'upcoming';

    const isStreamTile = (deck, tile) => {
        const d = deck.o && deck.o[tile.dataset.id];
        return d ? d.videoLength === 'P0D' : /NaN/.test((tile.querySelector('.video-length') || {}).textContent || '');
    };

    function label(start) {
        if (!start) return 'Upcoming';
        const d = new Date(start);
        const day = d.toDateString() === new Date().toDateString() ? 'Today'
            : d.toLocaleDateString(undefined, { weekday: 'short' });
        return `${day} ${d.toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' })}`;
    }

    function apply(tile) {
        const st = state.get(tile.dataset.id);
        if (!st) return;
        tile.classList.toggle('vd-live', st.s === 'live');
        tile.classList.toggle('vd-upcoming', st.s === 'upcoming');
        const len = tile.querySelector('.video-length');
        if (!len) return;
        if (st.s === 'live') { len.textContent = 'LIVE'; len.title = 'Live now'; }
        else if (st.s === 'upcoming') {
            len.textContent = label(st.start);
            len.title = st.start ? `Scheduled: ${new Date(st.start).toLocaleString()}` : 'Scheduled stream or premiere';
        } else if (/NaN/.test(len.textContent)) { len.textContent = 'Stream'; len.title = 'Stream (length not known yet)'; }
    }

    function applyAll(ids) {
        for (const id of ids) {
            document.querySelectorAll(`#columns article.video-template[data-id="${CSS.escape(id)}"]`).forEach(apply);
        }
    }

    function flush(deck) {
        timer = null;
        const ids = [...pending].slice(0, 50);
        ids.forEach(id => pending.delete(id));
        if (!ids.length) return;
        try {
            VD.api(deck, 'videos', { part: 'snippet,liveStreamingDetails', id: ids.join(',') }, res => {
                if (!res || res.error || !Array.isArray(res.items)) return log('live check failed', res && res.error);
                const now = Date.now();
                const seen = new Set();
                for (const it of res.items) {
                    seen.add(it.id);
                    const lbc = it.snippet && it.snippet.liveBroadcastContent;
                    const ls = it.liveStreamingDetails || {};
                    state.set(it.id, { s: lbc === 'live' || lbc === 'upcoming' ? lbc : 'none', start: ls.scheduledStartTime || null, at: now });
                }
                ids.filter(id => !seen.has(id)).forEach(id => state.set(id, { s: 'none', at: now }));   // removed/private
                applyAll(ids);
                if (pending.size) queue(deck);
            });
        } catch (e) {
            log('live check error', e);
        }
    }

    function queue(deck) {
        if (!timer) timer = setTimeout(() => flush(deck), 800);
    }

    function check(deck, section) {
        for (const tile of section.querySelectorAll('article.video-template')) {
            const id = tile.dataset.id;
            if (!id || tile.classList.contains('channel') || tile.classList.contains('playlist')) continue;
            const st = state.get(id);
            if (st) { apply(tile); continue; }
            if (isStreamTile(deck, tile)) { pending.add(id); queue(deck); }
        }
    }

    whenDeck(deck => onReady(() => {
        if (typeof deck.A !== 'function') return;
        VD_Events.onColumnChange(section => check(deck, section));
        document.querySelectorAll('#columns > section.column').forEach(s => check(deck, s));
        setInterval(() => {         // live/upcoming ones again: has it started or ended?
            for (const [id, st] of state) if (st.s !== 'none' && Date.now() - st.at >= RECHECK_MS - 5000) pending.add(id);
            if (pending.size) queue(deck);
        }, 60 * 1000);
    }));
})();

// ————————————————————————————————————————————————————————————
// VideoDeck Tweaks
// ————————————————————————————————————————————————————————————

(function VD_Tweaks() {
    'use strict';

    if (window.top !== window.self) return;
    const { W, GT_ID, onReady, whenDeck, isDeckOk, throttleFrame, toast } = VD;

    const WATCHLIST_ID = 'PLh2QIUMkeUlHbkZ4v-E-zSBzrgp0-YvIO';
    const WATCHLIST_LOGO = 'https://i.imgur.com/zVMejrB.png';
    const COLLAPSED_WIDTH = 46;         // px
    const AUTOFILL_COLUMNS = [GT_ID];   // columns that keep loading until they're filled
    const AUTOFILL_MAX = 5;             // GameTrailers / a column you scrolled in: fetch at most this many pages (50 each) in a row without the user scrolling
    const FILL_MAX = 1;                 // other columns: fetch at most one more page (50 videos) to fill the visible column
    // Safety cap for "Scroll to last video" / "Watched from here down". (Video Deck itself has no limit:
    // it loaded 1,400+ into one column in a test; an earlier version wrongly stopped at 1,000.)
    const MAX_VIDEOS = 10000;
    let loadAllJob = null;              // "Scroll to last video" loading run (autofill pauses meanwhile)

    let showWatched = GM_getValue('showWatched', false);

    // ============================================================
    // Styles
    // ============================================================

    GM_addStyle(`
        /* Watched videos (and hidden games, which are marked watched) */
        html:not(.vd-show-watched) #columns article.video-template.watched-video,
        html:not(.vd-show-watched) #columns article.video-template.vd-filter-hidden { display: none !important; }

        /* Long columns: skip layout/paint for tiles that are off screen */
        #columns article.video-template {
            content-visibility: auto;
            contain-intrinsic-size: auto 89px;
        }

        /* Collapsed columns (nothing unwatched left) */
        html:not(.vd-show-watched) #columns > section.column.vd-collapsed {
            width: ${COLLAPSED_WIDTH}px !important;
            min-width: ${COLLAPSED_WIDTH}px !important;
            max-width: ${COLLAPSED_WIDTH}px !important;
            flex: 0 0 ${COLLAPSED_WIDTH}px !important;
            overflow: hidden !important;
            position: relative !important;
        }
        html:not(.vd-show-watched) #columns > section.vd-collapsed .column-container,
        html:not(.vd-show-watched) #columns > section.vd-collapsed .column-header > :not(a.column-header-ch-link),
        html:not(.vd-show-watched) #columns > section.vd-collapsed .column-header-ch-link > :not(span) {
            display: none !important;
        }
        html:not(.vd-show-watched) #columns > section.vd-collapsed::after {
            content: attr(data-vd-title);
            position: absolute;
            top: 50%;
            left: 50%;
            transform: translate(-50%, -50%) rotate(90deg);
            white-space: nowrap;
            font-size: 18px;
            color: #aaa;
            pointer-events: none;
            z-index: 10;
        }

        /* Watchlist playlist logo */
        a[href*="list=${WATCHLIST_ID}"] img { content: url("${WATCHLIST_LOGO}"); }

        /* Top bar: column count, refresh buttons */
        .nav-bar .vd-navitem {
            display: inline-block;
            vertical-align: top;
            height: 38px;
            line-height: 38px;
            padding: 0 8px;
            color: #dedede;
            font-size: 15px;
            font-weight: bold;
            user-select: none;
        }
        .nav-bar .btn-search { border-left: 1px solid #212121 !important; }
        /* Refresh icon: same box as the deck's eye button (li.btn-hide-watched: absolute, right 63px, 63×39),
           placed just left of it, with a slow "breathing" glow; click opens a small menu */
        .nav-bar li.vd-refresh {
            position: absolute; top: 0; right: 126px; width: 63px; height: 39px;
            list-style: none; z-index: 30;
        }
        .nav-bar li.vd-refresh .vd-refresh-btn {
            height: 39px; box-sizing: border-box; padding-top: 9px; text-align: center; cursor: pointer;
            border-right: 1px solid #212121; border-left: 1px solid #212121; color: #b2b2b2;
        }
        .nav-bar li.vd-refresh .vd-refresh-btn svg { width: 20px; height: 20px; display: inline-block; }
        .nav-bar li.vd-refresh .vd-refresh-btn:hover { color: #fff; }
        /* Orange and "breathing" only once Video Deck asks for its 4-hour reload */
        .nav-bar li.vd-refresh.vd-wanted .vd-refresh-btn { color: #ffb347; }
        .nav-bar li.vd-refresh.vd-wanted .vd-refresh-btn svg { animation: vd-breathe 2.8s ease-in-out infinite; }
        .nav-bar li.vd-refresh .vd-refresh-btn:hover,
        .nav-bar li.vd-refresh.vd-open .vd-refresh-btn { background: #302f2f; }
        .nav-bar li.vd-refresh .vd-refresh-btn:hover svg,
        .nav-bar li.vd-refresh.vd-open .vd-refresh-btn svg { animation: none; opacity: 1; color: #fff; }
        .nav-bar li.vd-refresh.vd-wanted .vd-refresh-btn:hover svg,
        .nav-bar li.vd-refresh.vd-wanted.vd-open .vd-refresh-btn svg { color: #ffc46b; }
        @keyframes vd-breathe {
            0%, 100% { opacity: .45; filter: none; }
            50%      { opacity: 1;   filter: drop-shadow(0 0 5px rgba(255, 179, 71, .85)); }
        }
        .nav-bar li.vd-refresh .vd-refresh-menu {
            display: none; position: absolute; top: 39px; right: 0; width: 210px;
            background: #302f2f; border-left: 1px solid #212121; border-bottom: 1px solid #212121;
            border-bottom-left-radius: 3px; box-shadow: 0 2px 6px rgba(0,0,0,.5);
        }
        .nav-bar li.vd-refresh.vd-open .vd-refresh-menu { display: block; }
        .nav-bar li.vd-refresh .vd-refresh-menu div {
            padding: 11px 14px; border-top: 1px solid #212121; cursor: pointer;
            color: #dedede; font-size: 13px; font-weight: bold; line-height: 1; text-align: left; white-space: nowrap;
        }
        .nav-bar li.vd-refresh .vd-refresh-menu div:hover { background: #3c3b3b; color: #fff; }
        .nav-bar li.vd-refresh .vd-refresh-menu div.vd-refresh-note {
            cursor: default; color: #8a8a8a; font-weight: normal; font-size: 11px; line-height: 1.35; white-space: normal;
        }
        .nav-bar li.vd-refresh .vd-refresh-menu div.vd-refresh-note:hover { background: none; color: #8a8a8a; }

        /* YouTube Shorts (marked by VD_Shorts) */
        html.vd-hide-shorts #columns article.video-template.vd-short { display: none !important; }

        /* Live and scheduled streams (marked by VD_Live): scheduled ones hidden until they start */
        html:not(.vd-show-watched) #columns article.video-template.vd-upcoming { display: none !important; }
        #columns article.vd-live .video-length { background: #cc0000 !important; color: #fff !important; font-weight: bold; }
        #columns article.vd-upcoming .video-length { background: #1f5fa8 !important; color: #fff !important; }

        /* Unwatched count on each column's channel picture */
        .column-header-ch-link > span { position: relative; display: inline-block; }
        .column-header .vd-unwatched {
            position: absolute; right: -4px; bottom: 6px; z-index: 2;     /* on the picture's corner, inside the header */
            min-width: 16px; height: 16px; padding: 0 4px; box-sizing: border-box; border-radius: 8px;
            background: #cf0000; color: #fff; box-shadow: 0 0 0 2px #292929;
            font: bold 10px/16px system-ui, sans-serif; text-align: center; white-space: nowrap;
        }

        /* Tile "..." menu: dark like the deck's other menus (it's light grey), and wider so the extra
           items fit on one line. Near the right edge (.right) the deck opens submenus to the left. */
        .more-menu, .more-menu li ul, .more-menu li ul li ul {
            background: #302f2f !important; border-color: #212121 !important; box-shadow: 0 2px 8px rgba(0,0,0,.55);
        }
        .more-menu li { color: #dedede !important; }
        .more-menu li:hover { background: #3c3b3b !important; color: #fff !important; }
        .menu-caret { border-bottom-color: #302f2f !important; }
        .more-menu.top .menu-caret { border-top-color: #302f2f !important; }
        .more-menu.more-menu-template { width: 190px; }
        .more-menu.more-menu-template li ul { left: 190px; }
        .more-menu.more-menu-template.right { margin-left: -40px; }
        .more-menu.more-menu-template.right li ul { left: -127px; }
        .more-menu li.vd-menu-item { border-top: 1px solid #444; }
        .more-menu li.vd-menu-item + li.vd-menu-item { border-top: none; }

        /* Keyboard shortcuts button in the top bar */
        .nav-bar li.vd-keys-btn { cursor: pointer; padding: 0 6px; }
        .nav-bar li.vd-keys-btn svg { vertical-align: middle; position: relative; top: -2px; color: #b2b2b2; }
        .nav-bar li.vd-keys-btn:hover svg { color: #fff; }
        #columns .mCustomScrollBox:focus { outline: none; }

        /* "Hide game" button: same box as the deck's own eye / "..." buttons (.video-watched-toggle), red icon */
        #columns .vd-hide-game-btn {
            display: none;
            position: absolute;
            top: 52px;
            right: 60px;
            z-index: 10;
            width: 16px;
            padding: 0 5px;
            line-height: 23px;
            font-size: 15px;
            text-align: center;
            color: #cf0000;
            border: 1px solid transparent;
            cursor: pointer;
        }
        #columns .video-container:hover .vd-hide-game-btn,
        #columns .video-container.hover .vd-hide-game-btn { display: block; }
        #columns .vd-hide-game-btn:hover { color: #8f0000; background-color: #dedede; border: 1px solid #292929; }
        #columns article.video-template.watched-video .vd-hide-game-btn { display: none !important; }

        /* "Scroll to last video" button in every column header: the deck's own icon font and button box
           (like "Mark all videos as watched"), shown on header hover next to the eye */
        header.column-header .vd-last-btn {
            width: 27px; height: 26px; margin-top: 9px; position: relative;
            display: none; float: right; padding: 0; cursor: pointer;
        }
        header.column-header:not(.options-open):hover .vd-last-btn { display: block; }
        header.column-header .vd-last-btn svg {
            position: absolute; left: 4px; top: 2px; width: 21px; height: 21px;
            color: #b2b2b2;
        }
        header.column-header .vd-last-btn:hover svg, header.column-header .vd-last-btn.vd-busy svg { color: #fff; }
        header.column-header:not(.options-open):hover h1 strong { max-width: 193px; }   /* room for one more icon */
        .column.collapsed-column .vd-last-btn, .inactive .vd-last-btn { display: none !important; }

        /* Toasts (undo notices, warnings) */
        .vd-toasts {
            position: fixed; left: 16px; bottom: 16px; z-index: 100000;
            display: flex; flex-direction: column; gap: 8px; max-width: min(560px, 90vw);
        }
        .vd-toast {
            display: flex; align-items: center; gap: 10px;
            padding: 8px 8px 8px 14px; border-radius: 6px;
            background: #2b2b2b; color: #eee; border: 1px solid #444;
            box-shadow: 0 4px 16px rgba(0,0,0,.6);
            font: 13px system-ui, sans-serif;
        }
        .vd-toast-text { flex: 1; overflow-wrap: anywhere; }
        .vd-toast button {
            padding: 3px 10px; border-radius: 4px; cursor: pointer; font: bold 12px system-ui, sans-serif;
            border: 1px solid #4ea1ff; background: transparent; color: #4ea1ff;
        }
        .vd-toast button:hover { background: #4ea1ff; color: #111; }
        .vd-toast button.vd-toast-close { border-color: transparent; color: #999; font-size: 16px; padding: 0 6px; }
        .vd-toast button.vd-toast-close:hover { background: #3a3a3a; color: #fff; }
        .vd-toast-error { background: #4a1414; border-color: #c43c3c; }

        /* Hidden games dialog */
        .vd-dialog-overlay {
            position: fixed; inset: 0; z-index: 99999;
            display: flex; align-items: center; justify-content: center;
            background: rgba(0,0,0,.6);
        }
        .vd-dialog {
            width: 520px; max-width: 95vw; padding: 16px; border-radius: 6px;
            background: #1e1e1e; color: #eee; box-shadow: 0 0 20px rgba(0,0,0,.8);
            font: 13px system-ui, sans-serif;
        }
        .vd-dialog, .vd-dialog * { user-select: text !important; }
        .vd-dialog h2 { margin: 0 0 6px; font-size: 18px; }
        .vd-dialog p { margin: 0 0 10px; color: #aaa; }
        .vd-dialog p.vd-sync-status { margin: 8px 0 0; font-size: 12px; color: #888; }
        .vd-dialog textarea {
            width: 100%; height: 320px; resize: vertical; box-sizing: border-box; padding: 6px;
            background: #111; color: #eee; border: 1px solid #444; border-radius: 4px;
            font: 12px monospace;
        }
        .vd-dialog-buttons { display: flex; justify-content: space-between; align-items: center; margin-top: 10px; }
        .vd-dialog-buttons > div { display: flex; gap: 6px; align-items: center; }
        .vd-dialog button {
            padding: 4px 10px; font-size: 12px; border-radius: 4px; cursor: pointer;
            border: 1px solid #555; background: #2b2b2b; color: #eee;
        }
        .vd-dialog button:hover { background: #3a3a3a; }
        .vd-dialog button.vd-primary { background: #2d7cff; border-color: #2d7cff; color: #fff; }
        .vd-dialog button.vd-primary:hover { background: #1f5fcc; }
        .vd-dialog .vd-count { color: #888; margin-left: 4px; }
        .vd-dialog h3 { margin: 14px 0 4px; font-size: 14px; }
        .vd-cf-list { max-height: 160px; overflow-y: auto; border: 1px solid #444; border-radius: 4px; background: #111; }
        .vd-cf-list:empty::before { content: 'None yet.'; display: block; padding: 6px 8px; color: #777; }
        .vd-cf-row { display: flex; align-items: center; gap: 8px; padding: 3px 4px 3px 8px; border-bottom: 1px solid #262626; }
        .vd-cf-row:last-child { border-bottom: none; }
        .vd-cf-row .vd-cf-ch { color: #9ab; min-width: 120px; }
        .vd-cf-row .vd-cf-phrase { flex: 1; overflow-wrap: anywhere; }
        .vd-cf-row.vd-cf-removed { opacity: .4; text-decoration: line-through; }
        .vd-dialog .vd-cf-row button { padding: 0 7px; font-size: 14px; line-height: 20px; }
        /* Keyboard shortcuts panel */
        .vd-keys { width: 100%; border-collapse: collapse; margin: 4px 0 6px; }
        .vd-keys td { padding: 5px 6px; border-bottom: 1px solid #2a2a2a; vertical-align: top; }
        .vd-keys td:first-child { width: 120px; white-space: nowrap; }
        .vd-keys kbd {
            display: inline-block; min-width: 14px; padding: 1px 6px; margin-right: 3px; text-align: center;
            border: 1px solid #555; border-bottom-width: 2px; border-radius: 4px; background: #2b2b2b;
            font: bold 12px system-ui, sans-serif; color: #eee;
        }
    `);

    // (hidden is the default, so nothing flashes while <html> doesn't exist yet at document-start)
    const applyShowWatched = () => {
        if (document.documentElement) document.documentElement.classList.toggle('vd-show-watched', showWatched);
        else setTimeout(applyShowWatched, 0);
    };
    applyShowWatched();

    function updateScrollbar(section) {
        const cc = section && section.querySelector('.column-container');
        if (cc && W.$ && W.$.fn.mCustomScrollbar && cc.classList.contains('mCustomScrollbar')) {
            W.$(cc).mCustomScrollbar('update');
        }
    }

    // ============================================================
    // Collapse columns with nothing unwatched
    // ============================================================

    function updateCollapse(section) {
        if (!section.classList.contains('shown-column')) return;
        if (!section.dataset.vdTitle) {
            const strong = section.querySelector('.column-header strong[title]');
            if (strong) section.dataset.vdTitle = strong.getAttribute('title');
        }
        const hasTiles = section.querySelector('article.video-template');
        const hasUnwatched = section.querySelector('article.video-template:not(.watched-video):not(.vd-filter-hidden):not(.vd-short):not(.vd-upcoming)');
        const collapse = !!hasTiles && !hasUnwatched;
        if (collapse !== section.classList.contains('vd-collapsed')) {
            section.classList.toggle('vd-collapsed', collapse);
            if (!collapse) updateScrollbar(section);
        }
    }

    // ============================================================
    // Top bar: column count + show/hide watched
    // ============================================================

    // The deck's own eye button (top right) turns on its "hide watched" mode, which stops infinite
    // scrolling. The script takes the button over: it now shows/hides watched videos with CSS instead.
    let countItem = null;

    function setupNavBar() {
        const nav = document.querySelector('.nav-bar');
        if (!nav || countItem) return;

        countItem = document.createElement('li');
        countItem.className = 'vd-navitem vd-column-count';
        const search = nav.querySelector('li.btn-search');
        nav.insertBefore(countItem, search);
        updateCount();

        document.addEventListener('click', e => {
            if (!e.target.closest || !e.target.closest('li.btn-hide-watched')) return;
            e.stopPropagation();
            e.preventDefault();
            showWatched = !showWatched;
            GM_setValue('showWatched', showWatched);
            applyShowWatched();
            refreshEye();
            afterShowWatchedChange();
        }, true);
        refreshEye();
    }

    // The search box is positioned absolutely right after the "+" button: move it past our items.
    function positionSearch() {
        const search = document.querySelector('.nav-bar li.btn-search');
        if (!search) return;
        let w = 0;
        document.querySelectorAll('.nav-bar > li.vd-navitem').forEach(li => { w += li.offsetWidth; });
        search.style.setProperty('margin-left', `${w + 2}px`, 'important');
    }

    function refreshEye() {
        const li = document.querySelector('.nav-bar li.btn-hide-watched');
        if (!li) return;
        li.classList.toggle('checked', !showWatched);
        const icon = li.querySelector('.menu-watched-icon');
        if (icon) {
            icon.classList.toggle('icon-eye', showWatched);
            icon.classList.toggle('icon-eye-slash-close', !showWatched);
        }
        const btn = li.querySelector('.menu-watched-btn');
        if (btn) btn.setAttribute('original-title', showWatched ? 'Hide watched videos' : 'Show watched videos');
    }

    const updateCount = throttleFrame(() => {
        if (!countItem) return;
        const all = document.querySelectorAll('#columns > section.column:not(.hidden-column)').length;
        const open = document.querySelectorAll('#columns > section.column:not(.hidden-column):not(.vd-collapsed)').length;
        countItem.textContent = `📺 ${all}`;
        countItem.title = `${all} columns, ${open} with unwatched videos`;
        positionSearch();
    });

    // Video Deck loads a tile's thumbnail (data-src → src) only when it redraws a column, and only for
    // tiles visible at that moment. New videos arriving in a collapsed column (or watched tiles shown
    // later) were skipped and stayed blank. Load any that are visible now, with the deck's own loader.
    function loadThumbs(section) {
        const deck = W.YTVD;
        if (!deck || typeof deck.hc !== 'function' || !W.$) return;
        const sel = showWatched
            ? '.column-header-ch-link img[data-src], article.video-template:not(.vd-short) .video-thumb img[data-src]'
            : '.column-header-ch-link img[data-src], article.video-template:not(.watched-video):not(.vd-filter-hidden):not(.vd-short):not(.vd-upcoming) .video-thumb img[data-src]';
        for (const img of section.querySelectorAll(sel)) {
            if (img.getClientRects().length) deck.hc(W.$(img));
        }
    }

    function afterShowWatchedChange() {
        document.querySelectorAll('#columns > section.column.shown-column').forEach(s => { updateScrollbar(s); loadThumbs(s); });
        if (!showWatched) {
            document.querySelectorAll('#columns > section.column:not(.hidden-column)').forEach(s => Autofill.check(s.id, true));
        }
    }

    // ============================================================
    // Autofill: keep loading older videos while the column isn't filled
    // ============================================================

    // Is there an unwatched, not hidden video in what the deck has fetched for a column, past `from`?
    function unwatchedBeyond(deck, col, from) {
        const items = deck.b[col] || [];
        if (from >= items.length) return false;
        const sets = {};
        const watchedIn = ch => sets[ch] || (sets[ch] = new Set(deck.H[ch] || []));
        for (let i = from; i < items.length; i++) {
            const it = items[i], id = it.videoId;
            if (!id || it.kind === 'youtube#channel' || it.kind === 'youtube#playlist') continue;
            if (watchedIn(col).has(id) || (it.videoChId && it.videoChId !== col && watchedIn(it.videoChId).has(id))) continue;
            if ((VD.isShort && VD.isShort(id)) || (VD.isUpcoming && VD.isUpcoming(id))) continue;
            if (VD.isFilteredTitle && VD.isFilteredTitle(col, it.videoTitle || (deck.o[id] || {}).videoTitle)) continue;
            return true;
        }
        return false;
    }

    const Autofill = (() => {
        const runs = new Map();     // column id -> loads in a row without user scrolling
        const wheeled = new Set();  // other columns the user scrolled in: fill them as far as GameTrailers

        function check(columnId, reset) {
            if (reset) runs.set(columnId, 0);
            whenDeck(deck => {
                if (!isDeckOk() || Restore.active() || loadAllJob) return;
                const section = document.getElementById(columnId);
                if (!section || showWatched) return;
                const cc = section.querySelector('.column-container');
                const box = section.querySelector('.mCustomScrollBox');
                const content = section.querySelector('.mCSB_container');
                if (!cc || !box || !content || section.querySelector('article.spinner-article')) return;

                // Collapsed (nothing unwatched drawn yet): keep drawing what the deck already fetched if an
                // unwatched video is in there, so it isn't hidden just because it's past the first 15.
                if (section.classList.contains('vd-collapsed')) {
                    const drawnNow = content.querySelectorAll('article.video-template').length;
                    if (unwatchedBeyond(deck, columnId, drawnNow)) deck.Dc(cc);
                    return;
                }

                // bottom of the last visible tile vs. bottom of the visible area
                const tiles = content.querySelectorAll('article.video-template:not(.watched-video):not(.vd-filter-hidden):not(.vd-short):not(.vd-upcoming)');
                const last = tiles[tiles.length - 1];
                const boxRect = box.getBoundingClientRect();
                const bottom = last ? last.getBoundingClientRect().bottom : boxRect.top;
                // GameTrailers (and a column the user just scrolled in): a screen of videos below the view.
                // Any other column: just enough to fill what you see and get a scrollbar, so a column whose
                // videos are mostly hidden (Shorts, watched) doesn't open half empty.
                const full = wants(columnId);
                const target = full ? boxRect.bottom + boxRect.height : boxRect.bottom + 100;
                if (bottom > target) {                                        // filled
                    wheeled.delete(columnId);
                    runs.set(columnId, 0);
                    return;
                }

                // Videos the deck has already fetched but not drawn yet cost nothing: draw them until the
                // column is filled. Only batches that make it fetch more from YouTube count toward the limit.
                const fetched = (deck.b[columnId] || []).length;
                const drawn = content.querySelectorAll('article.video-template').length;
                if (drawn >= fetched) {
                    if (deck.C && deck.C[columnId] === false) return;          // channel has no older videos
                    const n = runs.get(columnId) || 0;
                    if (n >= (full ? AUTOFILL_MAX : FILL_MAX)) { wheeled.delete(columnId); return; }
                    runs.set(columnId, n + 1);
                }
                deck.Dc(cc);        // Video Deck's own "reached the bottom" loader
            });
        }

        // Scrolling in a column resets the limit. Any column (not only AUTOFILL_COLUMNS) then loads older
        // videos if what's left after hiding doesn't fill it: without a scrollbar the deck's own
        // "reached the bottom" loader can never fire.
        document.addEventListener('wheel', e => {
            const s = e.target.closest && e.target.closest('#columns > section.column');
            if (!s || e.deltaY <= 0) return;
            if (!AUTOFILL_COLUMNS.includes(s.id)) wheeled.add(s.id);
            check(s.id, true);
        }, { passive: true, capture: true });

        const wants = columnId => AUTOFILL_COLUMNS.includes(columnId) || wheeled.has(columnId);

        return { check, wants };
    })();

    // ============================================================
    // Auto-refresh: ask instead of reloading; "Keep place" refresh
    // ============================================================

    // Video Deck reloads the whole page 4 hours after it starts (unless a video is open).
    // Catch that one timer: the refresh icon (always in the top bar, with "Refresh" / "Refresh & keep
    // place") turns orange and breathes instead.
    const DECK_RELOAD_MS = 4 * 60 * 60 * 1000;
    let refreshItem = null;
    let refreshNote = null;
    const NOTE = '"Keep place" loads each scrolled column back down to where you are.';

    function deckWantsRefresh() {
        ensureRefreshButton();
        if (!refreshItem) return void setTimeout(deckWantsRefresh, 1000);
        refreshItem.classList.add('vd-wanted');
        const btn = refreshItem.querySelector('.vd-refresh-btn');
        if (btn) btn.setAttribute('original-title', 'Video Deck wants to refresh');
        if (refreshNote) refreshNote.textContent = `Video Deck wants to refresh (it does every 4 hours). ${NOTE}`;
    }

    function ensureRefreshButton() {
        if (refreshItem) return;
        const eye = document.querySelector('.nav-bar li.btn-hide-watched');
        if (!eye) return void setTimeout(ensureRefreshButton, 1000);

        refreshItem = document.createElement('li');
        refreshItem.className = 'vd-refresh';

        const btn = document.createElement('div');
        btn.className = 'vd-refresh-btn tooltip';
        btn.setAttribute('original-title', 'Refresh');
        const ns = 'http://www.w3.org/2000/svg';
        const svg = document.createElementNS(ns, 'svg');
        svg.setAttribute('viewBox', '0 0 24 24');
        svg.setAttribute('fill', 'none');
        svg.setAttribute('stroke', 'currentColor');
        svg.setAttribute('stroke-width', '2.2');
        svg.setAttribute('stroke-linecap', 'round');
        svg.setAttribute('stroke-linejoin', 'round');
        for (const d of ['M20 11a8 8 0 0 0-14.3-4.9L4 8', 'M4 3v5h5', 'M4 13a8 8 0 0 0 14.3 4.9L20 16', 'M20 21v-5h-5']) {
            const path = document.createElementNS(ns, 'path');
            path.setAttribute('d', d);
            svg.append(path);
        }
        btn.append(svg);

        const menu = document.createElement('div');
        menu.className = 'vd-refresh-menu';
        const item = (text, onClick, cls) => {
            const d = document.createElement('div');
            d.textContent = text;
            if (cls) d.className = cls;
            if (onClick) d.addEventListener('click', onClick);
            menu.append(d);
            return d;
        };
        item('↻  Refresh', () => location.reload());
        item('↻  Refresh & keep place', () => Restore.saveAndReload());
        refreshNote = item(NOTE, null, 'vd-refresh-note');

        btn.addEventListener('click', e => {
            e.stopPropagation();
            refreshItem.classList.toggle('vd-open');
            VD.clearTooltips();
        });
        document.addEventListener('click', e => {
            if (refreshItem && !refreshItem.contains(e.target)) refreshItem.classList.remove('vd-open');
        });

        refreshItem.append(btn, menu);
        eye.before(refreshItem);
    }

    (function catchDeckReload() {
        const realSetTimeout = W.setTimeout;
        W.setTimeout = function (fn, ms, ...rest) {
            if (ms === DECK_RELOAD_MS && typeof fn === 'function') {
                return realSetTimeout.call(W, deckWantsRefresh, ms);
            }
            return realSetTimeout.call(W, fn, ms, ...rest);
        };
    })();

    // Before refreshing, remember every column that's scrolled down or has older videos loaded: how many
    // tiles it had and which video was at the top of the view. After the reload, load each one back down
    // to that point (one column at a time) and scroll there.
    const Restore = (() => {
        const KEY = 'vdRestorePlace';
        const BASE_TILES = 15;          // what a column shows before any "load older"
        let running = false;

        const columnName = section =>
            section.dataset.vdTitle || (section.querySelector('.column-header strong[title]') || {}).title || 'column';

        function topVisibleTile(section) {
            const box = section.querySelector('.mCustomScrollBox');
            if (!box) return null;
            const top = box.getBoundingClientRect().top;
            for (const t of section.querySelectorAll('article.video-template:not(.watched-video):not(.vd-filter-hidden):not(.vd-short):not(.vd-upcoming)')) {
                if (t.getBoundingClientRect().bottom > top + 10) return t;
            }
            return null;
        }

        function scrolledBy(section) {
            const content = section.querySelector('.mCSB_container');
            return content ? Math.abs(parseFloat(content.style.top) || 0) : 0;
        }

        function saveAndReload() {
            const cols = [];
            for (const section of document.querySelectorAll('#columns > section.column.shown-column:not(.vd-collapsed)')) {
                const count = section.querySelectorAll('article.video-template').length;
                const scrolled = scrolledBy(section) > 20;
                if (count <= BASE_TILES && !scrolled) continue;
                const tile = scrolled ? topVisibleTile(section) : null;
                cols.push({ col: section.id, count, id: tile ? tile.dataset.id : null });
            }
            if (cols.length) sessionStorage.setItem(KEY, JSON.stringify({ cols, at: Date.now() }));
            location.reload();
        }

        function resume() {
            let saved = null;
            try { saved = JSON.parse(sessionStorage.getItem(KEY) || 'null'); } catch (e) { /* ignore */ }
            sessionStorage.removeItem(KEY);
            if (!saved || Date.now() - saved.at > 5 * 60 * 1000) return;
            if (!saved.cols && saved.count) saved.cols = [{ col: GT_ID, count: saved.count, id: saved.id }];   // older format
            const cols = (saved.cols || []).filter(c => c && c.col);
            if (!cols.length) return;

            whenDeck(deck => {
                if (!isDeckOk()) return;
                running = true;
                let cancelled = false;
                const note = toast('Restoring your place…', {
                    sticky: true, action: 'Stop', onAction: () => { cancelled = true; }
                });
                const sleep = ms => new Promise(r => setTimeout(r, ms));

                (async () => {
                    let restored = 0;
                    for (let ci = 0; ci < cols.length && !cancelled; ci++) {
                        const c = cols[ci];
                        const prefix = cols.length > 1 ? ` (${ci + 1}/${cols.length})` : '';
                        let section = null;
                        for (let i = 0; i < 300 && !section && !cancelled; i++) {     // wait for the column
                            const s = document.getElementById(c.col);
                            if (s && s.querySelector('article.video-template')) section = s;
                            else await sleep(100);
                        }
                        if (!section) continue;
                        const name = columnName(section);
                        const cc = section.querySelector('.column-container');
                        let count = 0, lastGrowth = Date.now();
                        while (!cancelled) {
                            const n = section.querySelectorAll('article.video-template').length;
                            if (n > count) { count = n; lastGrowth = Date.now(); }
                            note.setText(`Restoring your place: ${name}${prefix} – ${Math.min(count, c.count)} / ${c.count}`);
                            if (count >= c.count || Date.now() - lastGrowth > 20000) break;
                            if (!section.querySelector('article.spinner-article')) deck.Dc(cc);
                            await sleep(120);
                        }
                        if (cancelled) break;
                        const target = c.id && section.querySelector(`article.video-template[data-id="${CSS.escape(c.id)}"]`);
                        if (target && W.$) W.$(cc).mCustomScrollbar('scrollTo', target, { scrollInertia: 0 });
                        restored++;
                    }
                    running = false;
                    note.close();
                    if (!cancelled && restored) {
                        toast(restored > 1 ? `Back where you were in ${restored} columns.` : 'Back where you were.', { timeout: 4000 });
                    }
                })();
            });
        }

        return { saveAndReload, resume, active: () => running };
    })();

    // ============================================================
    // Keyboard scrolling: the column under the mouse gets focus
    // ============================================================

    // The deck's scrollbar plugin scrolls a column with PgUp/PgDn/Home/End/arrows once its scroll box
    // has focus. Give that focus to whichever column the mouse is over, unless you're typing somewhere.
    function canTakeFocus() {
        const a = document.activeElement;
        if (!a || a === document.body) return true;
        if (a.matches('input, textarea, select, [contenteditable="true"], [contenteditable=""]')) return false;
        if (a.closest('.modal, .vd-dialog-overlay')) return false;
        return true;
    }

    let lastHovered = null;
    document.addEventListener('mouseover', e => {
        const section = e.target.closest && e.target.closest('#columns > section.column');
        if (!section || section === lastHovered) return;
        lastHovered = section;
        const box = section.querySelector('.mCustomScrollBox');
        if (box && canTakeFocus() && !box.contains(document.activeElement)) box.focus({ preventScroll: true });
    }, { passive: true });

    // ============================================================
    // Unwatched count on the column's channel picture
    // ============================================================

    // From Video Deck's own data (everything it has fetched for the column, drawn or not): not watched,
    // not a Short, not a scheduled stream, not hidden by a game or channel filter.
    function updateUnwatched(section) {
        const deck = W.YTVD;
        const holder = section.querySelector('.column-header-ch-link > span');
        if (!deck || !deck.b || !deck.H || !holder) return;
        const col = section.id;
        const items = deck.b[col];
        let badge = holder.querySelector('.vd-unwatched');
        if (!Array.isArray(items) || !items.length) { if (badge) badge.remove(); return; }
        const sets = {};
        const watchedIn = ch => sets[ch] || (sets[ch] = new Set(deck.H[ch] || []));
        let n = 0;
        for (const it of items) {
            const id = it.videoId;
            if (!id || it.kind === 'youtube#channel' || it.kind === 'youtube#playlist') continue;
            if (watchedIn(col).has(id) || (it.videoChId && it.videoChId !== col && watchedIn(it.videoChId).has(id))) continue;
            if ((VD.isShort && VD.isShort(id)) || (VD.isUpcoming && VD.isUpcoming(id))) continue;
            if (VD.isFilteredTitle && VD.isFilteredTitle(col, it.videoTitle || (deck.o[id] || {}).videoTitle)) continue;
            n++;
        }
        if (!n) { if (badge) badge.remove(); return; }
        if (!badge) {
            badge = document.createElement('span');
            badge.className = 'vd-unwatched';
            holder.append(badge);
        }
        const text = n > 999 ? '999+' : String(n);
        if (badge.textContent !== text) badge.textContent = text;
        badge.title = `${n} unwatched in the newest ${items.length} videos loaded` +
            (deck.C && deck.C[col] ? ' (older ones not loaded yet)' : '');
    }

    // ============================================================
    // Upload list from YouTube (for "from here down" and "last video")
    // ============================================================

    const uploadsPlaylist = (deck, col) => {
        const info = deck.a && deck.a[col];
        return (info && info.uploadsId) || (/^(PL|UU|LL|FL)/.test(col) ? col : null);
    };

    // One page (50) of a playlist: { items: [{ id, owner, title }], next, total } or null.
    // Every entry is kept (private/deleted ones have no owner, a missing id is null), so an entry's
    // position in the list = its position in the column.
    function readPage(deck, playlistId, token) {
        return new Promise(resolve => {
            const params = { part: 'snippet', maxResults: 50, playlistId };
            if (token) params.pageToken = token;
            VD.api(deck, 'playlistItems', params, res => {
                if (!res || res.error || !Array.isArray(res.items)) return resolve(null);
                resolve({
                    items: res.items.map(it => {
                        const sn = it.snippet || {};
                        return { id: (sn.resourceId && sn.resourceId.videoId) || null, owner: sn.videoOwnerChannelId || null, title: sn.title || '' };
                    }),
                    next: res.nextPageToken || null,
                    total: res.pageInfo && res.pageInfo.totalResults
                });
            });
        });
    }

    // The column's video list, newest first, up to MAX_VIDEOS (nothing drawn). `meta` (optional) gets
    // the page bookmarks (`tokens[p]` = token for page p) and the channel's total, for the scan memory.
    // Resolves null if it can't be read.
    async function readUploadList(deck, section, onProgress, isCancelled, meta = {}) {
        const playlistId = uploadsPlaylist(deck, section.id);
        if (!playlistId || typeof deck.A !== 'function') return null;
        const out = [];
        meta.tokens = [null];
        let token = null;
        for (let p = 0; p < MAX_VIDEOS / 50 + 5; p++) {
            if (isCancelled()) return null;
            const page = await readPage(deck, playlistId, token);
            if (!page) return null;
            if (p === 0) meta.total = page.total;
            out.push(...page.items);
            onProgress(Math.min(out.length, MAX_VIDEOS));
            if (!page.next || out.length >= MAX_VIDEOS) break;
            token = page.next;
            meta.tokens[p + 1] = token;
        }
        return out.slice(0, MAX_VIDEOS);
    }

    // ============================================================
    // "Watched from here down": this video and every older one in the column (+ undo)
    // ============================================================

    function markFromHere(tile) {
        const section = tile && tile.closest('#columns > section.column');
        if (!section || markFromHere.busy) return;
        whenDeck(async deck => {
            if (!isDeckOk()) return;
            const col = section.id;
            const id = tile.dataset.id;
            const items = deck.b[col] || [];
            const idx = items.findIndex(it => it.videoId === id);
            if (idx < 0) return;
            const name = section.dataset.vdTitle ||
                (section.querySelector('.column-header strong[title]') || {}).title || 'this column';
            markFromHere.busy = true;
            let cancelled = false;
            // 1) everything Video Deck has fetched below this video: at once
            let marked = VD.markWatched(deck, col, items.slice(idx).map(it => it.videoId).filter(Boolean));
            VD_Events.columnChanged(col);
            const note = toast(`Marked ${marked.length} as watched in ${name}. Checking older videos…`, {
                sticky: true, action: 'Stop', onAction: () => { cancelled = true; }
            });
            // 2) older videos it hasn't fetched yet (up to MAX_VIDEOS), from YouTube's list
            const list = await readUploadList(deck, section,
                n => note.setText(`Marked ${marked.length} as watched in ${name}. Checking older videos… ${n.toLocaleString()}`),
                () => cancelled);
            if (list && !cancelled) {
                const pos = list.findIndex(v => v.id === id);
                if (pos >= 0) {
                    const fetched = new Set(items.map(it => it.videoId));
                    marked = marked.concat(VD.markWatched(deck, col,
                        list.slice(pos).map(v => v.id).filter(v => v && !fetched.has(v))));
                }
            }
            note.close();
            markFromHere.busy = false;
            VD_Events.columnChanged(col);
            toast(`Marked ${marked.length.toLocaleString()} video${marked.length === 1 ? '' : 's'} as watched in ${name} (this one and older).`, {
                action: 'Undo',
                timeout: 20000,
                onAction: () => {
                    VD.unmarkWatched(deck, col, marked);
                    VD_Events.columnChanged(col);
                }
            });
        });
    }

    // ============================================================
    // Tile "..." menu: extra items
    // ============================================================

    function setupMoreMenu() {
        const ul = document.querySelector('.more-menu-template > ul');
        if (!ul) return void setTimeout(setupMoreMenu, 500);
        if (ul.querySelector('.vd-menu-item')) return;
        const add = (text, fn) => {
            const li = document.createElement('li');
            li.className = 'vd-menu-item';
            const span = document.createElement('span');
            span.textContent = text;
            li.append(span);
            li.addEventListener('click', e => {
                e.preventDefault();
                e.stopPropagation();
                const more = document.querySelector('#columns .video-more.show');
                const tile = more && more.closest('article.video-template');
                try { if (W.YTVD && typeof W.YTVD.V === 'function') W.YTVD.V(); } catch (err) { /* ignore */ }
                if (tile) fn(tile);
            });
            ul.append(li);
        };
        add('Watched from here down', markFromHere);
        add('Hide videos like this…', tile => VD.addChannelFilter && VD.addChannelFilter(tile));
    }

    // ============================================================
    // Keyboard shortcuts (act on the video under the mouse) + help
    // ============================================================

    const SHORTCUTS = [
        [['W'], 'Mark the video under the mouse as watched (or unwatched again)'],
        [['Shift', 'W'], 'Mark it and every older video in that column as watched'],
        [['H'], 'Hide this game or movie: all its trailers (GameTrailers, Rotten Tomatoes Trailers and other trailer channels)'],
        [['F'], 'Hide videos like this in this channel (title filter)'],
        [['PgUp'], 'Scroll the column under the mouse (also PgDn)'],
        [['?'], 'Show this list'],
        [['Esc'], 'Close this list or a dialog']
    ];

    let mouseX = -1, mouseY = -1;
    document.addEventListener('mousemove', e => { mouseX = e.clientX; mouseY = e.clientY; }, { passive: true, capture: true });

    function tileUnderMouse() {
        if (mouseX < 0) return null;
        const hit = document.elementFromPoint(mouseX, mouseY);
        const tile = hit && hit.closest && hit.closest('#columns article.video-template');
        if (!tile || ['channel', 'playlist', 'error'].some(c => tile.classList.contains(c))) return null;
        return tile;
    }

    function showShortcuts() {
        if (document.querySelector('.vd-dialog-overlay')) return;
        const el = (tag, props = {}, ...kids) => { const e = Object.assign(document.createElement(tag), props); e.append(...kids); return e; };
        const overlay = el('div', { className: 'vd-dialog-overlay' });
        const close = () => overlay.remove();
        const table = el('table', { className: 'vd-keys' });
        for (const [keys, text] of SHORTCUTS) {
            const k = el('td');
            keys.forEach((key, i) => { if (i) k.append(' + '); k.append(el('kbd', { textContent: key })); });
            table.append(el('tr', {}, k, el('td', { textContent: text })));
        }
        const btn = (text, fn, cls = '') => { const b = el('button', { textContent: text, className: cls }); b.addEventListener('click', fn); return b; };
        const dialog = el('div', { className: 'vd-dialog' },
            el('h2', { textContent: 'Keyboard shortcuts' }),
            el('p', { textContent: 'Point at a video and press a key. The next video slides under the mouse, so you can keep going.' }),
            table,
            el('p', { textContent: 'Also in each video\'s ••• menu: "Watched from here down" and "Hide videos like this…".' }),
            el('div', { className: 'vd-dialog-buttons' },
                el('div', {}, btn('Manage hidden games & filters…', () => { close(); if (VD.showManage) VD.showManage(); })),
                el('div', {}, btn('Close', close, 'vd-primary'))));
        overlay.append(dialog);
        overlay.addEventListener('mousedown', e => { if (e.target === overlay) close(); });
        document.body.append(overlay);
    }

    function addKeysButton() {
        const nav = document.querySelector('.nav-bar');
        if (!nav || nav.querySelector('li.vd-keys-btn')) return;
        const li = document.createElement('li');
        li.className = 'vd-navitem vd-keys-btn';
        li.title = 'Keyboard shortcuts (?)';
        const ns = 'http://www.w3.org/2000/svg';
        const svg = document.createElementNS(ns, 'svg');
        svg.setAttribute('viewBox', '0 0 24 24');
        svg.setAttribute('width', '24');
        svg.setAttribute('height', '24');
        svg.setAttribute('fill', 'none');
        svg.setAttribute('stroke', 'currentColor');
        svg.setAttribute('stroke-width', '1.8');
        svg.setAttribute('stroke-linecap', 'round');
        const rect = document.createElementNS(ns, 'rect');
        [['x', 2.5], ['y', 6], ['width', 19], ['height', 12], ['rx', 2]].forEach(([k, v]) => rect.setAttribute(k, v));
        const keys = document.createElementNS(ns, 'path');
        keys.setAttribute('d', 'M6 9.5h.01M9 9.5h.01M12 9.5h.01M15 9.5h.01M18 9.5h.01M6 12h.01M9 12h.01M12 12h.01M15 12h.01M18 12h.01M8 15h8');
        svg.append(rect, keys);
        li.append(svg);
        li.addEventListener('click', showShortcuts);
        const after = nav.querySelector('li.vd-column-count');
        if (after) after.after(li); else nav.insertBefore(li, nav.querySelector('li.btn-search'));
        positionSearch();
    }

    document.addEventListener('keydown', e => {
        if (e.key === 'Escape') {
            const overlay = document.querySelector('.vd-dialog-overlay');
            if (overlay) { overlay.remove(); e.preventDefault(); }
            return;
        }
        if (e.ctrlKey || e.altKey || e.metaKey || e.repeat) return;
        const a = e.target;
        if (a && (a.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(a.tagName))) return;
        if (document.querySelector('.vd-dialog-overlay')) return;
        if (W.$ && W.$('#modal-video').is(':visible')) return;            // a video is open
        if (e.key === '?' || (e.shiftKey && e.code === 'Slash')) { e.preventDefault(); showShortcuts(); return; }
        const key = e.key.toLowerCase();
        if (!['w', 'h', 'f'].includes(key)) return;
        const tile = tileUnderMouse();
        if (!tile) return;
        e.preventDefault();
        if (key === 'w') {
            if (e.shiftKey) markFromHere(tile);
            else { const eye = tile.querySelector('.video-watched-toggle'); if (eye) eye.click(); }   // the deck's own toggle
        } else if (e.shiftKey) {
            return;
        } else if (key === 'h') {
            if (VD.hideGameTile) VD.hideGameTile(tile);     // game on GameTrailers, movie on other trailer channels
        } else if (key === 'f') {
            if (VD.addChannelFilter) VD.addChannelFilter(tile);
        }
    }, true);

    // ============================================================
    // "Scroll to last video" button (every column header)
    // ============================================================

    // With watched videos hidden, the last *visible* video is the oldest unwatched one. Find it first by
    // reading the channel's upload list from YouTube (50 per request, nothing drawn), so we only load that far.
    // Its whole Shorts list is read at the same time, so Shorts deep in the column don't count as unwatched.
    // Skips watched videos, Shorts, hidden games and channel filters, and private or deleted entries.
    // Resolves null if the list can't be read (then everything is loaded, as before).
    // Memory per column (GM 'uploadScans'): the page bookmarks from the last full read, the channel's
    // total then, and where the oldest unwatched video was. Nothing older than that was unwatched, so the
    // next check starts there (moved down by the number of new uploads) and reads pages back toward the
    // newest until one has an unwatched video: usually 1-2 requests instead of up to 200. Shift+click = full.
    const SCAN_KEY = 'uploadScans';
    function saveScan(col, data) {
        const all = GM_getValue(SCAN_KEY, {});
        all[col] = Object.assign({}, data, { at: Date.now() });
        Object.keys(all).sort((a, b) => all[b].at - all[a].at).slice(60).forEach(k => delete all[k]);
        GM_setValue(SCAN_KEY, all);
    }

    function unwatchedTest(deck, col) {
        const shorts = GM_getValue('shortIds', {});
        const isShort = id => (VD.isShort ? VD.isShort(id) : !!shorts[id]);
        const sets = {};
        const watchedIn = ch => sets[ch] || (sets[ch] = new Set(deck.H[ch] || []));
        return v => !!v.id && !!v.owner &&                                 // not private/deleted
            !watchedIn(col).has(v.id) && !watchedIn(v.owner).has(v.id) && !isShort(v.id) &&
            !(VD.isFilteredTitle && VD.isFilteredTitle(col, v.title));
    }

    // From the remembered spot. Resolves null if it can't (no memory, a bookmark fails): then full read.
    async function quickScan(deck, col, playlistId, memo, onPage, isCancelled) {
        if (!memo || memo.playlistId !== playlistId || !Array.isArray(memo.tokens) || !memo.tokens.length) return null;
        const totalNow = +((deck.a[col] || {}).videoCount) || memo.total || 0;
        const shift = Math.max(0, totalNow - (memo.total || totalNow));    // new uploads since
        const boundary = memo.lastIndex + shift;                            // nothing older is unwatched
        const isUnwatched = unwatchedTest(deck, col);
        if (boundary < 0) return { lastId: null, lastIndex: -1, scanned: memo.scanned, quick: true, pages: 0 };
        // one page deeper than needed, in case the total was a little stale
        let p = Math.min(Math.floor(boundary / 50) + 1, memo.tokens.length - 1);
        let pages = 0;
        for (; p >= 0; p--) {
            if (isCancelled()) return null;
            const token = memo.tokens[p];
            if (p > 0 && !token) return null;
            const page = await readPage(deck, playlistId, token);
            if (!page) return null;
            onPage(++pages);
            for (let i = page.items.length - 1; i >= 0; i--) {
                if (!isUnwatched(page.items[i])) continue;
                const lastIndex = p * 50 + i;
                saveScan(col, Object.assign({}, memo, { total: page.total || totalNow, lastIndex, lastId: page.items[i].id }));
                return { lastId: page.items[i].id, lastIndex, scanned: memo.scanned, quick: true, pages };
            }
        }
        saveScan(col, Object.assign({}, memo, { total: totalNow, lastIndex: -1, lastId: null }));
        return { lastId: null, lastIndex: -1, scanned: memo.scanned, quick: true, pages };
    }

    async function scanForLastUnwatched(deck, section, onProgress, isCancelled, full, onQuickPage) {
        const col = section.id;
        const playlistId = uploadsPlaylist(deck, col);
        if (!playlistId) return null;
        const shortsDone = VD.loadAllShorts ? VD.loadAllShorts(col) : Promise.resolve();
        if (!full) {
            const memo = GM_getValue(SCAN_KEY, {})[col];
            if (memo) {
                await shortsDone;                    // Shorts must be known before deciding
                const quick = await quickScan(deck, col, playlistId, memo, onQuickPage || (() => {}), isCancelled);
                if (quick || isCancelled()) return quick;
            }
        }
        const meta = {};
        const [list] = await Promise.all([readUploadList(deck, section, onProgress, isCancelled, meta), shortsDone]);
        if (!list) return null;
        const isUnwatched = unwatchedTest(deck, col);
        let lastId = null, lastIndex = -1;
        list.forEach((v, i) => { if (isUnwatched(v)) { lastId = v.id; lastIndex = i; } });
        saveScan(col, { playlistId, tokens: meta.tokens, total: meta.total || list.length, scanned: list.length, lastIndex, lastId });
        return { lastId, lastIndex, scanned: list.length, quick: false };
    }

    // Load the column down to its last video, then scroll to the end. With watched videos hidden that's
    // the oldest unwatched video (found by scanForLastUnwatched); when they're shown, it's the channel's
    // last video (up to MAX_VIDEOS). Clicking the button again (or Stop) cancels.
    function loadToLast(section, full) {
        if (loadAllJob) {
            const same = loadAllJob.section === section;
            loadAllJob.cancelled = true;
            if (same) return;
        }
        if (Restore.active()) return;
        whenDeck(deck => {
            if (!isDeckOk()) return;
            const cc = section.querySelector('.column-container');
            if (!cc) return;
            const id = section.id;
            const name = section.dataset.vdTitle ||
                (section.querySelector('.column-header strong[title]') || {}).title || 'this column';
            const btn = section.querySelector('.vd-last-btn');
            const job = { section, cancelled: false };
            loadAllJob = job;
            if (btn) btn.classList.add('vd-busy');
            const note = toast(`Loading ${name} to the last video…`, {
                sticky: true, action: 'Stop', onAction: () => { job.cancelled = true; }
            });
            const sleep = ms => new Promise(r => setTimeout(r, ms));
            const tileCount = () => section.querySelectorAll('article.video-template').length;

            (async () => {
                let count = 0, lastGrowth = Date.now(), reason = '';
                let scan = null;
                if (!showWatched) {
                    note.setText(`Checking ${name} for older unwatched videos…`);
                    if (full) note.setText(`Full check of ${name} for older unwatched videos…`);
                    scan = await scanForLastUnwatched(deck, section,
                        n => note.setText(n >= MAX_VIDEOS
                            ? `Checking ${name}… ${n.toLocaleString()} checked (the most it reads); checking Shorts…`
                            : `Checking ${name} for older unwatched videos… ${n.toLocaleString()} checked`),
                        () => job.cancelled, full,
                        n => note.setText(`Checking ${name} from where it stopped last time… page ${n}`));
                }
                const target = scan && scan.lastId;
                if (scan && !target) reason = 'none';             // nothing unwatched left to load
                else if (target && section.querySelector(`article.video-template[data-id="${CSS.escape(target)}"]`)) {
                    reason = 'none';                              // the last unwatched video is already drawn
                }
                while (!reason && !job.cancelled && section.isConnected) {
                    const n = tileCount();
                    if (n > count) { count = n; lastGrowth = Date.now(); }
                    note.setText(target
                        ? `Loading ${name} to the last unwatched video… ${count.toLocaleString()} / ${(scan.lastIndex + 1).toLocaleString()}`
                        : `Loading ${name} to the last video… ${count.toLocaleString()} videos`);
                    if (target && (section.querySelector(`article.video-template[data-id="${CSS.escape(target)}"]`) ||
                                   count > scan.lastIndex + 30)) { reason = 'target'; break; }
                    if (count >= MAX_VIDEOS) { reason = 'limit'; break; }
                    const spinner = section.querySelector('article.spinner-article');
                    const fetched = (deck.b[id] || []).length;
                    // everything fetched is drawn and YouTube said there's no next page
                    if (!spinner && count >= fetched && deck.C && deck.C[id] === false) { reason = 'end'; break; }
                    if (Date.now() - lastGrowth > 20000) { reason = 'stalled'; break; }
                    if (!spinner) deck.Dc(cc);                   // the deck's own "reached the bottom" loader
                    await sleep(150);
                }
                note.close();
                if (btn) btn.classList.remove('vd-busy');
                if (loadAllJob === job) loadAllJob = null;
                if (job.cancelled || !section.isConnected) {
                    if (job.cancelled) toast(`Stopped loading ${name} at ${count.toLocaleString()} videos.`, { timeout: 4000 });
                    return;
                }
                if (W.$ && cc.classList.contains('mCustomScrollbar')) {
                    W.$(cc).mCustomScrollbar('update');
                    // callbacks off: landing at the bottom shouldn't start the deck's loader again
                    W.$(cc).mCustomScrollbar('scrollTo', 'bottom', { scrollInertia: 0, callbacks: false });
                }
                loadThumbs(section);
                const total = +((deck.a && deck.a[id] && deck.a[id].videoCount) || 0);
                const msg = {
                    none: `No older unwatched videos in ${name} (checked the newest ${scan && scan.scanned.toLocaleString()}${total > (scan && scan.scanned) ? ` of ${total.toLocaleString()}` : ''}). This is the last one.`,
                    target: total > (scan && scan.scanned)
                        ? `Reached the last unwatched video in ${name}'s newest ${scan.scanned.toLocaleString()} (of ${total.toLocaleString()}; the script stops at ${MAX_VIDEOS.toLocaleString()}).`
                        : `Reached the last unwatched video in ${name}.`,
                    limit: `Stopped at ${MAX_VIDEOS.toLocaleString()} videos in ${name} (the script's safety limit).`,
                    end: `Reached the last video in ${name} (${count.toLocaleString()} videos).`
                }[reason] || `No more videos came in for ${name} (${count.toLocaleString()} loaded). Scrolled to the last one.`;
                toast(msg, { timeout: 6000 });
            })();
        });
    }

    function addLastButton(section) {
        const header = section.querySelector('header.column-header');
        if (!header) return;
        let btn = header.querySelector('.vd-last-btn');
        if (!btn) {
            btn = document.createElement('a');
            btn.className = 'vd-last-btn tooltip';
            btn.setAttribute('original-title', 'Scroll to last video (Shift+click: full check)');
            // down arrow in a circle
            const ns = 'http://www.w3.org/2000/svg';
            const svg = document.createElementNS(ns, 'svg');
            svg.setAttribute('viewBox', '0 0 24 24');
            svg.setAttribute('fill', 'none');
            svg.setAttribute('stroke', 'currentColor');
            svg.setAttribute('stroke-width', '2.4');
            svg.setAttribute('stroke-linecap', 'round');
            svg.setAttribute('stroke-linejoin', 'round');
            const circle = document.createElementNS(ns, 'circle');
            [['cx', 12], ['cy', 12], ['r', 9]].forEach(([k, v]) => circle.setAttribute(k, v));
            const line = document.createElementNS(ns, 'line');
            [['x1', 12], ['y1', 7], ['x2', 12], ['y2', 16]].forEach(([k, v]) => line.setAttribute(k, v));
            const head = document.createElementNS(ns, 'polyline');
            head.setAttribute('points', '8 12 12 16 16 12');
            svg.append(circle, line, head);
            btn.append(svg);
            btn.addEventListener('click', e => {
                e.preventDefault();
                e.stopPropagation();
                VD.clearTooltips();
                loadToLast(section, e.shiftKey);              // Shift+click: full check, ignore the memory
            });
            header.append(btn);                            // floats right, left of the eye
        }
        // The deck gives each header button its tooltip when it draws the column; copy those settings.
        if (W.$ && !W.$.data(btn, 'tipsy')) {
            const eye = header.querySelector('.column-watched-btn');
            const tip = eye && W.$.data(eye, 'tipsy');
            if (tip && W.$.fn.tipsy) W.$(btn).tipsy(tip.options);
        }
    }

    // ============================================================
    // Init
    // ============================================================

    VD_Events.onColumnChange(section => {
        updateCollapse(section);
        updateCount();
        // Tiles hidden by CSS (marked watched, Shorts, hidden games) make the column shorter, but the deck's
        // scrollbar keeps its old height and position: blank space at the bottom, and scrolling stops where
        // the old content ended. Re-measure it (this also slides the column down so the last video sits at
        // the bottom, like the deck does on its own).
        if (!section.classList.contains('vd-collapsed')) updateScrollbar(section);
        loadThumbs(section);
        addLastButton(section);
        updateUnwatched(section);
        Autofill.check(section.id);         // every column: fill it if hidden videos left it short
    });

    onReady(() => {
        const waitNav = () => (document.querySelector('.nav-bar')
            ? (setupNavBar(), addKeysButton(), ensureRefreshButton()) : setTimeout(waitNav, 200));
        setupMoreMenu();
        waitNav();
        Restore.resume();
    });
})();
