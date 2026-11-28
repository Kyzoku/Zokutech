// ==UserScript==
// @name         YouTube: Tweaks
// @version      2026.11.26.3
// @license      none
// @description  Combined YouTube tweaks (replaces 5 separate scripts).
//               URL Cleaner: removes &list from loaded video URLs (keeps the timestamp) and strips tracking params.
//               Layout: limits the frosted-glass header to 56px and removes unwanted modules.
//               Deck Link: adds a VideoDeck entry to the full and collapsed sidebar.
//               Force Play: starts the video when it enters fullscreen.
// @author       Kryzalin
// @match        *://*.youtube.com/*
// @grant        GM_addStyle
// @run-at       document-start
// @noframes
// @downloadURL  https://raw.githubusercontent.com/Kyzoku/Zokutech/main/userscripts/YouTube-%20Tweaks.user.js
// @updateURL    https://raw.githubusercontent.com/Kyzoku/Zokutech/main/userscripts/YouTube-%20Tweaks.user.js
// ==/UserScript==

(function () {
    'use strict';

    const IS_WWW = location.hostname === 'www.youtube.com';
    const DEBUG = false; // true = log every hidden/removed element to the console

    // Runs fn once document.body exists (the script starts at document-start).
    function onReady(fn) {
        if (document.body) fn();
        else document.addEventListener('DOMContentLoaded', fn, { once: true });
    }

    // Calls fn at most once per animation frame, however many mutations arrive.
    function throttleToFrame(fn) {
        let pending = false;
        return () => {
            if (pending) return;
            pending = true;
            requestAnimationFrame(() => { pending = false; fn(); });
        };
    }

    // ————————————————————————————————————————————————————————————
    // URL Cleaner: a loaded /watch URL with &list is reloaded as a plain
    // video URL. Only the timestamp (t) is kept.
    // ————————————————————————————————————————————————————————————
    (function YT_UrlCleaner() {
        if (!IS_WWW) return;

        // Tracking/referral params that do nothing for playback. Removed from
        // the address bar without reloading, on load and after in-app navigation.
        const TRACKING_PARAMS = [
            'si',                       // share tracking ID (who shared the link)
            'pp',                       // search-ranking data on links from search
            'feature',                  // where the link was clicked (feature=shared etc.)
            'ab_channel',               // channel name label
            'embeds_referring_euri',    // embed referrer
            'embeds_referring_origin',
            'source_ve_path',
        ];

        const url = new URL(location.href);
        const videoId = url.searchParams.get('v');

        if (videoId && url.searchParams.has('list')) {
            const clean = new URL('/watch', location.origin);
            clean.searchParams.set('v', videoId);
            const t = url.searchParams.get('t');
            if (t) clean.searchParams.set('t', t);
            location.replace(clean.href);
            return;
        }

        function stripTracking() {
            const u = new URL(location.href);
            let changed = false;
            for (const p of TRACKING_PARAMS) {
                if (u.searchParams.has(p)) { u.searchParams.delete(p); changed = true; }
            }
            if (changed) history.replaceState(history.state, '', u.pathname + u.search + u.hash);
        }

        stripTracking();
        document.addEventListener('yt-navigate-finish', stripTracking);
    })();

    // ————————————————————————————————————————————————————————————
    // Layout: header height fix (all YouTube hosts) and element remover
    // (www only).
    //  - HIDE_CSS: plain selectors, hidden by CSS from the first paint.
    //  - TARGETS: rules that need text matching or a "closest div" parent,
    //    handled in JS.
    // ————————————————————————————————————————————————————————————
    (function YT_Layout() {
        // Header Height Fix (formerly "YouTube: Header Height Fix")
        GM_addStyle(`
            div#frosted-glass {
                height: 56px !important;
            }
        `);

        if (!IS_WWW) return;

        // Playlists hidden from the "Save to playlist" dialog
        const HIDDEN_PLAYLISTS = [
            '00’s Digital Jams, Public',
            '10’s Streaming Sessions, Public',
            '20’s Wireless Waves, Public',
            '60’s Radio Reveries, Public',
            '70’s Vinyl Vibes, Public',
            '80’s Cassette Classics, Public',
            '90’s Mix Tape, Public',
            'OLD Rebecca\'s Playlist, Unlisted • Collaborative',
            'Rebecca\'s Playlist, Unlisted • Collaborative',
            'Watch later, Private',
        ];

        // Video page buttons, hidden with their yt-button-view-model wrapper
        const HIDDEN_BUTTONS = ['Ask', 'Clip', 'Thanks'];

        const HIDE_CSS = [
            // General
            'div#secondary',
            ...HIDDEN_PLAYLISTS.map(p =>
                `yt-list-item-view-model:has(button[aria-label="${p.replace(/"/g, '\\"')}, Not selected"])`),
            // Home page
            'div.ysm-tags',
            // Collapsed sidebar icons. The label can be on the entry or on its
            // link depending on YouTube's layout, so match both.
            'ytd-mini-guide-entry-renderer[aria-label="Shorts"]',
            'ytd-mini-guide-entry-renderer:has(a[aria-label="Shorts"])',
            'ytd-mini-guide-entry-renderer[aria-label="YouTube Music"]',
            'ytd-mini-guide-entry-renderer:has(a[aria-label="YouTube Music"])',
            'ytd-rich-shelf-renderer',
            'ytd-talk-to-recs-flow-renderer',
            // Playlist page
            'ytd-menu-service-item-download-renderer',
            // Shorts page
            'div#remix-button',
            // Video page
            ...HIDDEN_BUTTONS.map(b => `yt-button-view-model:has(button[aria-label="${b}"])`),
            'div#panels-full-bleed-container',
            'div#show-hide-button.style-scope.ytd-live-chat-frame',
            'div#teaser-carousel',
        ];

        GM_addStyle(`${HIDE_CSS.join(',\n')} { display: none !important; }`);

        // JS rules. Options:
        //  matchText:    the element's trimmed text must equal this
        //  removeParent: true = closest <div>; string = closest(selector)
        //  hideOnly:     hide (display:none) instead of removing. Hidden items
        //                are shown again if YouTube reuses them for other text.
        //  keepInWatchMenu: don't hide it in the "..." menu of the video page's
        //                own button bar (Share moves there when the bar is narrow).
        const TARGETS = [
            // General: video card "..." menus (home page, new menu style)
            ...['Add to queue', 'Save to Watch later', 'Download'].map(text => (
                { selector: 'yt-list-item-view-model[role="presentation"]', hideOnly: true, matchText: text })),
            { selector: 'yt-list-item-view-model[role="presentation"]', hideOnly: true, matchText: 'Share', keepInWatchMenu: true },
            { selector: 'yt-list-item-view-model[role="menuitem"] .yt-list-item-view-model__title',
              removeParent: 'yt-list-item-view-model', hideOnly: true, matchText: 'Save to Watch later' },
            // Home page
            { selector: 'a#endpoint[title="Groups"]', removeParent: true },
            { selector: 'ytd-chips-shelf-with-video-shelf-renderer', removeParent: true },
            { selector: 'ytd-feed-filter-chip-bar-renderer', removeParent: true },
            // Search results and playlist page: "..." menus (older menu style)
            ...['Add to queue', 'Save to Watch later', 'Set as playlist thumbnail'].map(text => (
                { selector: 'ytd-menu-service-item-renderer yt-formatted-string',
                  removeParent: 'ytd-menu-service-item-renderer', hideOnly: true, matchText: text })),
            { selector: 'ytd-menu-service-item-renderer yt-formatted-string',
              removeParent: 'ytd-menu-service-item-renderer', hideOnly: true, matchText: 'Share', keepInWatchMenu: true },
            { selector: 'ytd-menu-navigation-item-renderer yt-formatted-string',
              removeParent: 'ytd-menu-navigation-item-renderer', hideOnly: true, matchText: 'Share', keepInWatchMenu: true },
        ];

        let hidden = new Set(); // elements this script has hidden

        // True while the open popup menu came from the video page's own
        // button bar (ytd-watch-metadata) rather than a video card.
        let watchMenuOpen = false;

        function applyTargets() {
            const nowHidden = new Set();

            for (const { selector, removeParent, matchText, hideOnly, keepInWatchMenu } of TARGETS) {
                if (keepInWatchMenu && watchMenuOpen) continue;
                for (const el of document.querySelectorAll(selector)) {
                    if (matchText && el.textContent.trim() !== matchText) continue;

                    let target = el;
                    if (removeParent === true) target = el.closest('div');
                    else if (typeof removeParent === 'string') target = el.closest(removeParent);
                    if (!target) continue;

                    if (hideOnly) {
                        nowHidden.add(target);
                        if (!hidden.has(target)) {
                            target.style.display = 'none';
                            if (DEBUG) console.log(`[YT Tweaks] Hidden: ${selector} (${matchText || 'no text match'})`);
                        }
                    } else {
                        target.remove();
                        if (DEBUG) console.log(`[YT Tweaks] Removed: ${selector}`);
                    }
                }
            }

            // YouTube reuses menu items: show again any item that no longer matches.
            for (const el of hidden) {
                if (!nowHidden.has(el) && el.isConnected) el.style.display = '';
            }
            hidden = nowHidden;
        }

        onReady(() => {
            const schedule = throttleToFrame(applyTargets);
            applyTargets();
            new MutationObserver(schedule)
                .observe(document.body, { childList: true, subtree: true });

            // Note where each menu was opened from. Clicks inside the open
            // popup don't count. YouTube reuses the popup, so re-check shortly
            // after the click even if nothing in the DOM changes.
            document.addEventListener('click', e => {
                const t = e.target;
                if (!(t instanceof Element) || t.closest('ytd-popup-container')) return;
                watchMenuOpen = !!t.closest('ytd-watch-metadata');
                schedule();
                setTimeout(schedule, 150);
            }, true);
        });
    })();

    // ————————————————————————————————————————————————————————————
    // Deck Link: VideoDeck entry at the end of the first sidebar guide section.
    // ————————————————————————————————————————————————————————————
    (function YT_DeckLink() {
        if (!IS_WWW) return;

        const DECK_URL = 'https://youtube.videodeck.net';

        GM_addStyle(`
            .deck-entry {
                line-height: 24px;
                width: 84%;
                padding: 0 12px;
                border-radius: 9px;
                overflow: hidden;
                display: flex;
                align-items: center;
            }
            .deck-entry:hover {
                background-color: rgba(39, 39, 39, 1);
            }
            .deck-entry a {
                display: flex;
                align-items: center;
                width: 100%;
                height: 100%;
                text-decoration: none;
                color: var(--yt-spec-text-primary);
            }
            .deck-entry img {
                width: 24px;
                height: 24px;
                margin-right: 24px;
                border-radius: 50%;
                flex-shrink: 0;
            }
            .deck-entry span {
                font-size: 14px;
                font-weight: 400;
                line-height: 36px;
            }

            /* Collapsed sidebar (mini guide): sized like YouTube's own entries */
            .deck-mini {
                width: 64px;
                border-radius: 10px;
                overflow: hidden;
            }
            .deck-mini:hover {
                background-color: rgba(39, 39, 39, 1);
            }
            .deck-mini a {
                display: flex;
                flex-direction: column;
                align-items: center;
                padding: 16px 0 14px;
                text-decoration: none;
                color: var(--yt-spec-text-primary);
            }
            .deck-mini img {
                width: 24px;
                height: 24px;
                border-radius: 50%;
            }
            .deck-mini span {
                margin-top: 6px;
                max-width: 60px;
                font-size: 10px;
                line-height: 16px;
                white-space: nowrap;
                overflow: hidden;
                text-overflow: ellipsis;
            }
        `);

        // Built with DOM methods: YouTube's Trusted Types policy blocks
        // innerHTML / insertAdjacentHTML.
        function buildEntry(className) {
            const entry = document.createElement('div');
            entry.className = className;
            const link = document.createElement('a');
            link.href = DECK_URL;
            link.target = '_blank';
            const icon = document.createElement('img');
            icon.src = `${DECK_URL}/favicon.ico`;
            const label = document.createElement('span');
            label.textContent = 'Video Deck';
            link.append(icon, label);
            entry.append(link);
            return entry;
        }

        function inject() {
            // Full sidebar: end of the first section
            const guide = document.querySelector('ytd-guide-section-renderer #items');
            if (guide && !guide.querySelector('.deck-entry')) guide.append(buildEntry('deck-entry'));

            // Collapsed sidebar: just above Subscriptions, to match the full sidebar
            // (falls back to the end if Subscriptions isn't there).
            const mini = document.querySelector('ytd-mini-guide-renderer #items');
            if (mini) {
                const entry = mini.querySelector('.deck-mini') || buildEntry('deck-mini');
                const subs = mini.querySelector('a[href="/feed/subscriptions"]')
                    ?.closest('ytd-mini-guide-entry-renderer');
                if (subs) {
                    if (entry.nextElementSibling !== subs) subs.before(entry);
                } else if (!entry.isConnected) {
                    mini.append(entry);
                }
            }
        }

        onReady(() => {
            inject();
            new MutationObserver(throttleToFrame(inject))
                .observe(document.body, { childList: true, subtree: true });
        });
    })();

    // ————————————————————————————————————————————————————————————
    // Force Play: plays the main video when it goes fullscreen.
    // (Originally a Vivaldi workaround.) Event-based instead of polling
    // every 120 ms; the size check is kept as a fallback for browsers
    // that don't report fullscreen properly.
    // ————————————————————————————————————————————————————————————
    (function YT_ForcePlay() {
        if (!IS_WWW) return;

        let wasFullscreen = false;

        function check() {
            const video = document.querySelector('video.html5-main-video');
            if (!video) return;

            const isFullscreen = !!document.fullscreenElement
                || video.getBoundingClientRect().height > window.innerHeight * 0.9;

            if (!wasFullscreen && isFullscreen && video.paused) {
                video.play().catch(() => {});
                if (DEBUG) console.log('[YT Tweaks] Force Play: fullscreen detected');
            }
            wasFullscreen = isFullscreen;
        }

        document.addEventListener('fullscreenchange', check);
        window.addEventListener('resize', check);
    })();

})();
